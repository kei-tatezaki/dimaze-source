using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 魔法陣を吸って、初めて魔法を覚えた瞬間（2026-10-20）。
/// 魔法陣が渦に吸い込まれきったところで世界を止め、手元に光が集まって魔法のアイコンになり、
/// HUD の枠へ飛んで収まるまでを見せる。文字は出さない（名前は ShowName で見比べ用に出せる）。
///
/// 設計: design/ドレインホール_手触り_必要な演出_一覧.md §8
///  ・初めての魔法のときだけ（2 回目からは普通に吸うだけ）
///  ・全部で約 1.9 秒。0.5 秒たったら、どのボタンでも飛ばせる
///  ・戻った直後の 0.5 秒は無敵
/// </summary>
public sealed class FirstSpellLearnCinematic : MonoBehaviour
{
    /// <summary>OFF で前のまま（スローの中でアイコンが敵から枠へ飛ぶだけ）。</summary>
    public static bool Enabled = true;
    /// <summary>魔法の名前を出すか（本人 10/20「名前は出さない、アイコンだけ。一回つけてオンオフで確認」）。</summary>
    public static bool ShowName = false;
    /// <summary>魔法陣が剥がれて渦に吸い込まれるのを待ってから止める（実時間）。PlayerDrainHoleSkill.circlePeelSeconds に合わせる。</summary>
    public static float WaitBeforeFreeze = 0.6f;
    public static float SkipAfterSeconds = 0.5f;
    public static float IFramesAfterSeconds = 0.5f;
    /// <summary>覚えたときだけ鳴らすフレーズ。空なら鳴らさない。</summary>
    public static AudioClip LearnClip;
    public static float LearnClipVolume = 0.9f;

    public static bool IsPlaying => s_instance != null && s_instance._running;

    static FirstSpellLearnCinematic s_instance;
    static Sprite s_dot, s_ring, s_spot, s_runes;
    bool _running;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; s_dot = null; s_ring = null; s_spot = null; s_runes = null; }

    public static bool TryPlay(PlayerSkillDefinition skill, int slotIndex)
    {
        if (!Enabled || skill == null || skill.icon == null || slotIndex < 0 || !Application.isPlaying)
            return false;
        if (s_instance == null)
        {
            var go = new GameObject("FirstSpellLearnCinematic");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<FirstSpellLearnCinematic>();
        }
        if (s_instance._running)
            return false;
        s_instance.StartCoroutine(s_instance.Co(skill, slotIndex));
        return true;
    }

    // 時間割（止めてからの実時間）
    const float TSparkEnd = 0.4f;     // 光が手元へ集まりきる
    const float TIconPop = 0.35f;     // アイコンが手元に現れる
    const float TFlyStart = 0.8f;     // 枠へ飛び始める
    const float TArrive = 1.3f;       // 枠に着く
    const float TFadeStart = 1.6f;    // 暗さが戻り始める
    const float TEnd = 1.9f;          // 世界が動き出す

    IEnumerator Co(PlayerSkillDefinition skill, int slotIndex)
    {
        _running = true;
        float w = 0f;
        PlayerSkillHotbarHud hud0 = PlayerSkillHotbarHud.FindActiveInstance();
        while (w < WaitBeforeFreeze)
        {
            w += Time.unscaledDeltaTime;
            if (hud0 != null && hud0.TryGetSkillSlotIcon(slotIndex, out Image waitIcon))
                waitIcon.canvasRenderer.SetAlpha(0f);
            yield return null;
        }

        EnsureSprites();
        Camera cam = Camera.main;
        // 光は胸へ集まり、アイコンは胸から頭の上へ浮かぶ（アイコンがキャラを隠さないように）
        Vector2 hand = ResolvePlayerBodyScreen(cam, ResolveHandScreen(cam));
        float px = Screen.height / 720f;
        Vector2 above = hand + new Vector2(0f, 175f * px);
        Vector2 slot = hand + new Vector2(300f, -300f);
        PlayerSkillHotbarHud hud = PlayerSkillHotbarHud.FindActiveInstance();
        if (hud != null && hud.TryGetSkillSlotScreenCenter(slotIndex, out Vector2 s)) slot = s;

        int hudOrder = 0;
        GameObject main = MainCanvasUtility.Find(includeInactive: true);
        Canvas mainCanvas = main != null ? main.GetComponentInParent<Canvas>() : null;
        if (mainCanvas != null) hudOrder = mainCanvas.rootCanvas.sortingOrder;

        // 暗幕は HUD の下（枠は明るいまま見える）、飛ぶ物は HUD の上
        Canvas dimCanvas = NewCanvas("FirstSpell_Dim", hudOrder - 1);
        Canvas fxCanvas = NewCanvas("FirstSpell_Fx", hudOrder + 60);
        // 暗幕はプレイヤーの周りだけ明るく残す（スポットライト）。キャラまで暗くすると「誰が手に入れたか」が消える
        float big = Mathf.Max(Screen.width, Screen.height) * 3.2f;
        Image dim = NewImage(dimCanvas.transform, s_spot, ResolvePlayerBodyScreen(cam, hand), new Vector2(big, big));
        dim.color = new Color(0f, 0f, 0f, 0f);

        Color gold = new Color(1f, 0.86f, 0.45f, 1f);
        Color glow = ResolveSkillColor(skill, gold);

        // 集まる光
        const int SparkCount = 16;
        var sparks = new Image[SparkCount];
        var sparkFrom = new Vector2[SparkCount];
        for (int i = 0; i < SparkCount; i++)
        {
            float a = i / (float)SparkCount * Mathf.PI * 2f + Random.Range(-0.15f, 0.15f);
            float r = Random.Range(220f, 320f);
            sparkFrom[i] = hand + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            sparks[i] = NewImage(fxCanvas.transform, s_dot, sparkFrom[i], new Vector2(26f, 26f));
            sparks[i].color = new Color(glow.r, glow.g, glow.b, 0f);
        }

        Image ringHand = NewImage(fxCanvas.transform, s_ring, hand, new Vector2(80f, 80f)); ringHand.color = Color.clear;
        Image ringSlot = NewImage(fxCanvas.transform, s_ring, slot, new Vector2(80f, 80f)); ringSlot.color = Color.clear;
        Image ringSlot2 = NewImage(fxCanvas.transform, s_ring, slot, new Vector2(80f, 80f)); ringSlot2.color = Color.clear;
        Image icon = NewImage(fxCanvas.transform, skill.icon, hand, new Vector2(96f, 96f));
        icon.preserveAspect = true; icon.color = new Color(1f, 1f, 1f, 0f);
        Image iconGlow = NewImage(fxCanvas.transform, s_dot, hand, new Vector2(220f, 220f)); iconGlow.color = Color.clear;
        iconGlow.transform.SetSiblingIndex(icon.transform.GetSiblingIndex());
        // アイコンの後ろで回る文字の輪（魔法陣の名残）
        Image runes = NewImage(fxCanvas.transform, s_runes, hand, new Vector2(230f, 230f)); runes.color = Color.clear;
        runes.transform.SetSiblingIndex(icon.transform.GetSiblingIndex());
        // 光が集まりきった瞬間の閃光
        Image flash = NewImage(fxCanvas.transform, s_dot, hand, new Vector2(420f, 420f)); flash.color = Color.clear;
        Vector3 slotIconBaseScale = Vector3.one; RectTransform slotIconRect = null;
        if (hud != null && hud.TryGetSkillSlotIcon(slotIndex, out Image si)) { slotIconRect = si.rectTransform; slotIconBaseScale = slotIconRect.localScale; }
        CameraFovPush.Begin(cam);

        Text nameLabel = null;
        if (ShowName)
        {
            var go = new GameObject("Name", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(fxCanvas.transform, false);
            nameLabel = go.GetComponent<Text>();
            nameLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            nameLabel.fontSize = 34; nameLabel.alignment = TextAnchor.MiddleCenter; nameLabel.raycastTarget = false;
            nameLabel.text = skill.displayName; nameLabel.color = new Color(1f, 1f, 1f, 0f);
            var rt = nameLabel.rectTransform; rt.anchorMin = rt.anchorMax = Vector2.zero; rt.sizeDelta = new Vector2(600f, 60f);
            rt.anchoredPosition = hand + new Vector2(0f, 90f);
        }

        if (LearnClip != null)
            GameSfx.PlayAtPoint(LearnClip, cam != null ? cam.transform.position : Vector3.zero, LearnClipVolume, 1f, GameSfxBus.NoDuck);

        float t = 0f;
        bool glowed = false;
        while (t < TEnd)
        {
            Time.timeScale = 0f; // 止めておく（他の仕組みが戻しても毎フレーム止め直す）
            // 枠のアイコンは、飛んできたアイコンが着くまで隠す（HUD はすぐ新しい魔法に変わるため）
            if (hud != null && hud.TryGetSkillSlotIcon(slotIndex, out Image slotIcon))
                slotIcon.canvasRenderer.SetAlpha(t < TArrive ? 0f : 1f);
            float dt = Time.unscaledDeltaTime;
            t += dt;
            if (t > SkipAfterSeconds && t < TFadeStart && AnyPressed())
                t = TFadeStart;

            // 暗幕
            float dimA = t < 0.25f ? t / 0.25f : (t < TFadeStart ? 1f : 1f - (t - TFadeStart) / (TEnd - TFadeStart));
            dim.color = new Color(0f, 0f, 0f, 0.72f * Mathf.Clamp01(dimA));
            CameraFovPush.Amount = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(dimA));

            // 光が手元へ集まる（終わりほど速い）
            for (int i = 0; i < SparkCount; i++)
            {
                float u = Mathf.Clamp01((t - i * 0.008f) / TSparkEnd);
                float e = u * u * u;
                sparks[i].rectTransform.anchoredPosition = Vector2.Lerp(sparkFrom[i], hand, e);
                float a = u < 0.15f ? u / 0.15f : (u < 1f ? 1f : 0f);
                sparks[i].color = new Color(glow.r, glow.g, glow.b, a);
                sparks[i].rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 0.4f, e);
            }

            // 手元で弾ける輪
            Ring(ringHand, t - TIconPop, 0.45f, 80f, 360f, glow);

            // アイコン: 手元に現れる → ふくらんで止まる → 枠へ弧を描いて飛ぶ → 収まる
            Vector2 pos = hand;
            float scale = 0f, alpha = 0f;
            if (t >= TIconPop)
            {
                float pop = Mathf.Clamp01((t - TIconPop) / 0.2f);
                scale = EaseOutBack(pop) * 1.5f;
                alpha = pop;
                float rise = Mathf.Clamp01((t - TIconPop) / 0.3f);
                pos = Vector2.Lerp(hand, above, 1f - (1f - rise) * (1f - rise));
            }
            if (t >= TFlyStart)
            {
                float f = Mathf.Clamp01((t - TFlyStart) / (TArrive - TFlyStart));
                float e = f * f * (3f - 2f * f);
                Vector2 mid = Vector2.Lerp(above, slot, 0.5f) + new Vector2(0f, 120f * px);
                pos = Vector2.Lerp(Vector2.Lerp(above, mid, e), Vector2.Lerp(mid, slot, e), e);
                scale = Mathf.Lerp(1.5f, 0.8f, e);
            }
            if (t >= TArrive)
            {
                float k = Mathf.Clamp01((t - TArrive) / 0.2f);
                scale = Mathf.Lerp(1.25f, 0.8f, k);
                alpha = 1f - k;
                if (!glowed) { glowed = true; PlayerSkillHotbarHud.BeginStolenSkillGlow(slotIndex); }
            }
            // 文字の輪: 現れてから飛び立つまで回る。飛ぶと縮んで消える
            float runeA = t < TIconPop ? 0f : (t < TFlyStart ? Mathf.Clamp01((t - TIconPop) / 0.2f) : Mathf.Clamp01(1f - (t - TFlyStart) / 0.2f));
            runes.rectTransform.anchoredPosition = pos;
            runes.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -t * 140f);
            runes.rectTransform.localScale = Vector3.one * Mathf.Max(0.01f, scale) * (t < TFlyStart ? 1f : 0.7f);
            runes.color = new Color(glow.r, glow.g, glow.b, runeA * 0.9f);
            // 閃光（集まりきった瞬間）
            float fl = t - (TSparkEnd - 0.04f);
            flash.color = fl < 0f || fl > 0.25f ? Color.clear : new Color(Mathf.Lerp(1f, glow.r, fl * 4f), Mathf.Lerp(1f, glow.g, fl * 4f), Mathf.Lerp(1f, glow.b, fl * 4f), (1f - fl / 0.25f) * 0.9f);
            flash.rectTransform.localScale = Vector3.one * (0.4f + fl * 3f);
            // 枠のアイコンが着いた瞬間にはねる
            if (slotIconRect != null)
            {
                float k2 = t - TArrive;
                float punch = k2 < 0f || k2 > 0.3f ? 0f : Mathf.Sin(k2 / 0.3f * Mathf.PI) * (1f - k2 / 0.3f);
                slotIconRect.localScale = slotIconBaseScale * (1f + 0.6f * punch);
            }
            icon.rectTransform.anchoredPosition = pos;
            icon.rectTransform.localScale = Vector3.one * scale;
            icon.color = new Color(1f, 1f, 1f, alpha);
            iconGlow.rectTransform.anchoredPosition = pos;
            iconGlow.rectTransform.localScale = Vector3.one * scale * (1f + 0.08f * Mathf.Sin(t * 18f));
            iconGlow.color = new Color(glow.r, glow.g, glow.b, alpha * 0.55f);
            if (nameLabel != null)
            {
                nameLabel.rectTransform.anchoredPosition = pos + new Vector2(0f, 90f * Mathf.Max(0.5f, scale));
                float na = t < TIconPop + 0.15f ? 0f : (t < TArrive ? 1f : 0f);
                nameLabel.color = new Color(1f, 1f, 1f, na);
            }

            // 枠に着いた: 輪が 2 回（「ここに入った・ここで撃てる」）
            Ring(ringSlot, t - TArrive, 0.4f, 70f, 260f, glow);
            Ring(ringSlot2, t - (TArrive + 0.22f), 0.4f, 70f, 200f, Color.white);

            yield return null;
        }

        if (hud != null && hud.TryGetSkillSlotIcon(slotIndex, out Image endIcon))
            endIcon.canvasRenderer.SetAlpha(1f);
        if (slotIconRect != null) slotIconRect.localScale = slotIconBaseScale;
        CameraFovPush.End();
        Destroy(dimCanvas.gameObject);
        Destroy(fxCanvas.gameObject);
        if (!glowed) PlayerSkillHotbarHud.BeginStolenSkillGlow(slotIndex);
        Time.timeScale = 1f;
        PlayerAbsorbState.CancelSlowdownHoldAndRestore();
        PlayerAbsorbState.ArmIFramesFor(IFramesAfterSeconds);
        _running = false;
    }

    static void Ring(Image ring, float t, float life, float from, float to, Color c)
    {
        if (t < 0f || t > life) { ring.color = Color.clear; return; }
        float u = t / life;
        float e = 1f - (1f - u) * (1f - u) * (1f - u);
        float d = Mathf.Lerp(from, to, e);
        ring.rectTransform.sizeDelta = new Vector2(d, d);
        ring.color = new Color(c.r, c.g, c.b, (1f - u) * 0.9f);
    }

    static bool AnyPressed()
    {
        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame) return true;
        if (Mouse.current != null && (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame)) return true;
        var pad = Gamepad.current;
        if (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame || pad.buttonWest.wasPressedThisFrame
            || pad.buttonNorth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame)) return true;
        return false;
    }

    static float EaseOutBack(float u)
    {
        const float c1 = 1.9f, c3 = c1 + 1f;
        float x = u - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }

    Canvas NewCanvas(string name, int order)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(transform, false);
        var c = go.GetComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.overrideSorting = true;
        c.sortingOrder = order;
        return c;
    }

    static Image NewImage(Transform parent, Sprite sprite, Vector2 screenPos, Vector2 size)
    {
        var go = new GameObject("Img", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = screenPos;
        return img;
    }

    static Vector2 ResolveHandScreen(Camera cam)
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        Vector3 world = p != null ? p.transform.position + Vector3.up * 1.2f : Vector3.zero;
        if (p != null)
        {
            Animator anim = p.GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman)
            {
                Transform h = anim.GetBoneTransform(HumanBodyBones.RightHand);
                if (h != null) world = h.position;
            }
        }
        if (cam == null) return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        Vector3 s = cam.WorldToScreenPoint(world);
        if (s.z <= 0f) return new Vector2(Screen.width * 0.5f, Screen.height * 0.45f);
        return new Vector2(s.x, s.y);
    }

    static Vector2 ResolvePlayerBodyScreen(Camera cam, Vector2 fallback)
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null || cam == null) return fallback;
        Vector3 s = cam.WorldToScreenPoint(p.transform.position + Vector3.up * 1.0f);
        return s.z > 0f ? new Vector2(s.x, s.y) : fallback;
    }

    /// <summary>細い輪に、短い刻みと点を並べた「文字の輪」（手続き生成）。</summary>
    static Sprite MakeRuneRing(int n)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx) / (Mathf.PI * 2f) + 0.5f;
                float a = 0f;
                a = Mathf.Max(a, 1f - Mathf.Abs(r - 0.92f) / 0.018f);       // 外の細い輪
                a = Mathf.Max(a, (1f - Mathf.Abs(r - 0.70f) / 0.012f) * 0.7f); // 内の細い輪
                // 外と内の間に刻み（24 個、長さ違い）
                float seg = ang * 24f; int si = Mathf.FloorToInt(seg); float sf = seg - si;
                float len = (si % 3 == 0) ? 0.16f : 0.08f;
                if (Mathf.Abs(sf - 0.5f) < 0.07f && r > 0.74f && r < 0.74f + len) a = Mathf.Max(a, 0.9f);
                // 点（12 個）
                float dseg = ang * 12f; float df = dseg - Mathf.Floor(dseg);
                float dd = new Vector2((df - 0.5f) * 0.52f * Mathf.PI * 2f * 0.81f / 12f * 12f, r - 0.81f).magnitude;
                if (dd < 0.03f) a = Mathf.Max(a, 1f - dd / 0.03f);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
    }

    static Color ResolveSkillColor(PlayerSkillDefinition skill, Color fallback)
    {
        // 魔法の色（溜めの色）。火球ならオレンジ。明るめに寄せる
        if (skill != null && skill.chargedCast != null)
        {
            Color c = skill.chargedCast.chargeColor;
            if (c.maxColorComponent > 0.05f)
            {
                c = Color.Lerp(c, Color.white, 0.25f);
                c.a = 1f;
                return c;
            }
        }
        return fallback;
    }

    static void EnsureSprites()
    {
        if (s_dot == null) s_dot = MakeSprite(64, (r) => Mathf.Pow(Mathf.Clamp01(1f - r), 2.2f));
        if (s_spot == null) s_spot = MakeSprite(256, (r) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.16f, r)));
        if (s_runes == null) s_runes = MakeRuneRing(256);
        if (s_ring == null) s_ring = MakeSprite(128, (r) => { float d = Mathf.Abs(r - 0.82f) / 0.1f; return Mathf.Clamp01(1f - d * d); });
    }

    static Sprite MakeSprite(int n, System.Func<float, float> alpha)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float a = alpha(Mathf.Sqrt(dx * dx + dy * dy));
                px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
    }
}


/// <summary>
/// 初めて覚える演出の間、カメラを少し寄せる（画角を狭める）。世界は止まっているので、
/// 始まったときの画角を基準に毎フレーム上書きし、終わったら必ず元の画角へ戻す。
/// </summary>
[DefaultExecutionOrder(32000)]
public sealed class CameraFovPush : MonoBehaviour
{
    public static float Amount;           // 0〜1
    public static float FovScale = 0.88f; // 寄りきったときの画角の倍率
    static CameraFovPush s_inst;
    Camera _cam;
    float _orig = -1f;

    public static void Begin(Camera cam)
    {
        if (cam == null) return;
        if (s_inst == null || s_inst._cam != cam)
        {
            s_inst = cam.gameObject.GetComponent<CameraFovPush>();
            if (s_inst == null) s_inst = cam.gameObject.AddComponent<CameraFovPush>();
        }
        s_inst._cam = cam;
        s_inst._orig = cam.fieldOfView;
        Amount = 0f;
        s_inst.enabled = true;
    }

    public static void End()
    {
        Amount = 0f;
        if (s_inst != null)
        {
            if (s_inst._cam != null && s_inst._orig > 0f)
                s_inst._cam.fieldOfView = s_inst._orig;
            s_inst._orig = -1f;
            s_inst.enabled = false;
        }
    }

    void LateUpdate()
    {
        if (_cam == null || _orig <= 0f) return;
        _cam.fieldOfView = _orig * Mathf.Lerp(1f, FovScale, Amount);
    }

    void OnDestroy() { if (s_inst == this) s_inst = null; }
}
