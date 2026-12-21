using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 照準（画面中央のカーソル）のまわりに出す、スペルイーターの「生え直し」の輪（2026-11-12 夕方）。
///
/// <para>
/// 戦闘中の目は照準から動かない（DrainHoleCenterPrompt と同じ考え方）。手の甲のつぼみは三人称のカメラでは小さく、
/// 右下の HUD は周辺視野でしか見えない。外した後の 5 秒は「押しても出ない時間」なので、押す場所＝照準のそばで見せる。
/// 参考: オーバーウォッチの照準まわりのクールダウン表示、セキロの「弾けない間」をはっきり見せる考え方。
/// </para>
/// <list type="bullet">
/// <item>外した・引きちぎられた: 照準のまわりに細い紫の輪が出て、ブルッと揺れる。輪は生え直すにつれて時計回りに満ちる</item>
/// <item>生え直した: 輪がパッと明るくふくらんで消える（音の「ポン」と同じ時刻）</item>
/// <item>食べた・ふだん: 何も出さない（照準のまわりを散らかさない）</item>
/// </list>
/// </summary>
public sealed class SpellEaterReticleRing : MonoBehaviour
{
    public static bool Enabled = true;
    public static float Diameter = 66f;
    // 紫の床・紫の魔法の上でも見えるよう、明るい藤色＋暗い下地（初版の紫×紫は床に溶けた）
    public static Color FillColor = new Color(0.93f, 0.84f, 1f, 0.95f);
    public static Color TrackColor = new Color(0.05f, 0.02f, 0.08f, 0.55f);

    static SpellEaterReticleRing s_instance;
    Canvas _canvas;
    RectTransform _root;
    Image _track, _fill;
    RectTransform _cursor;
    float _nextFind;
    float _shakeAt = -99f;
    float _prevWilt;
    float _ateAt = -99f;
    float _lastRejectAge = 999f;
    Image _pulse;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        var go = new GameObject("__SpellEaterReticleRing");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SpellEaterReticleRing>();
        // 食べた: 照準で小さな輪がパッと広がって消える（もうすぐ出せる、の合図。サムスのカウンター成功で次の一手がすぐ用意される感じ）
        PlayerDrainHoleSkill.AteAndReady += () => { if (s_instance != null) s_instance._ateAt = Time.unscaledTime; };
    }

    /// <summary>食べた合図の輪の長さ（秒）。</summary>
    public static float AtePulseSeconds = 0.28f;
    /// <summary>つぼみが増えたときの輪の長さ（秒）。</summary>
    public static float GrowSeconds = 0.7f;

    void Build()
    {
        _canvas = SpellEaterUiKit.OverlayCanvas("SpellEaterReticleRingCanvas", 32600);   // カーソル（32767）の下、ほかの HUD より上
        _canvas.transform.SetParent(transform, false);
        _root = SpellEaterUiKit.Rect("Ring", _canvas.transform);
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
        _root.sizeDelta = new Vector2(Diameter, Diameter);
        _track = SpellEaterUiKit.Img("Track", _root, TrackColor, SpellEaterUiKit.ThickRing);
        SpellEaterUiKit.Stretch(_track.rectTransform);
        _fill = SpellEaterUiKit.Img("Fill", _root, FillColor, SpellEaterUiKit.ThickRing);
        SpellEaterUiKit.Stretch(_fill.rectTransform, 2f);   // 下地の縁が少し見えて、満ちていない所との差が出る
        _fill.type = Image.Type.Filled;
        _fill.fillMethod = Image.FillMethod.Radial360;
        _fill.fillOrigin = (int)Image.Origin360.Top;
        _fill.fillClockwise = true;
        _root.gameObject.SetActive(false);
        _pulse = SpellEaterUiKit.Img("AtePulse", _canvas.transform, Color.white, SpellEaterUiKit.Ring);
        _pulse.rectTransform.anchorMin = _pulse.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        _pulse.gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        if (!Enabled || !SpellEaterMinimalRules.Enabled) { if (_root != null) _root.gameObject.SetActive(false); return; }
        if (_root == null) Build();

        float wilt = SpellEaterMoodFx.WiltAmount;
        float ra = SpellEaterMoodFx.ReadyAge;
        bool readyFlash = ra >= 0f && ra < 0.35f;
        if (wilt > 0.001f && _prevWilt <= 0.001f) _shakeAt = Time.unscaledTime;   // 外した瞬間
        float rj = SpellEaterMoodFx.RejectedAge;
        if (rj >= 0f && rj < _lastRejectAge) _shakeAt = Time.unscaledTime;        // 生え直す前に押した（新しく押されたら秒が巻き戻る）
        _lastRejectAge = rj >= 0f ? rj : 999f;
        _prevWilt = wilt;

        bool menu = UiCursorPolicy.ShouldUseMenuCursor() || !PlayerInputModeState.AllowsCombatInput;
        float pa = Time.unscaledTime - _ateAt;
        bool pulse = !menu && pa >= 0f && pa < AtePulseSeconds && wilt <= 0.001f;
        // つぼみが増えた: 緑の大きな輪がゆっくり咲く（食べたパルスより大きく長く）
        float ga = SpellEaterMoodFx.GrewAge;
        bool grow = !menu && ga >= 0f && ga < GrowSeconds;
        if (_pulse.gameObject.activeSelf != (pulse || grow)) _pulse.gameObject.SetActive(pulse || grow);
        bool show = !menu && (wilt > 0.001f || readyFlash);
        if (_root.gameObject.activeSelf != show) _root.gameObject.SetActive(show);
        if (!show && !pulse && !grow) return;

        // カーソルの上に重ねる（カーソルが中央に固定されていない場面でもついていく）
        if (_cursor == null && Time.unscaledTime >= _nextFind)
        {
            _nextFind = Time.unscaledTime + 1f;
            var c = GameObject.Find("CursorImage");
            _cursor = c != null ? c.transform as RectTransform : null;
        }
        Vector2 screen = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        if (_cursor != null && _cursor.gameObject.activeInHierarchy)
        {
            var cv = _cursor.GetComponentInParent<Canvas>();
            Camera cam = cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay ? cv.worldCamera : null;
            screen = RectTransformUtility.WorldToScreenPoint(cam, _cursor.position);
        }
        var canvasRt = (RectTransform)_canvas.transform;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, screen, null, out Vector2 local);

        // 外した瞬間ブルッと揺れる
        float st = Time.unscaledTime - _shakeAt;
        Vector2 shake = st < 0.22f ? new Vector2(Mathf.Sin(st * 90f), 0f) * 5f * (1f - st / 0.22f) : Vector2.zero;
        _root.anchoredPosition = local + shake;
        if (grow)
        {
            float k = ga / GrowSeconds;
            float e = 1f - (1f - k) * (1f - k) * (1f - k);
            _pulse.rectTransform.anchoredPosition = local;
            _pulse.rectTransform.sizeDelta = Vector2.one * Mathf.Lerp(Diameter * 0.6f, Diameter * 2.6f, e);
            var gc = Color.Lerp(new Color(0.85f, 1f, 0.8f, 1f), new Color(0.45f, 0.95f, 0.5f, 1f), k); gc.a = (1f - k * k) * 0.95f;
            _pulse.color = gc;
        }
        else if (pulse)
        {
            float k = pa / AtePulseSeconds;
            float e = 1f - (1f - k) * (1f - k);
            _pulse.rectTransform.anchoredPosition = local;
            // 続けて食べるほど大きく・金色に（4 秒以内の連続。SpellEaterMoodFx.Chain）
            float chain = Mathf.Min(SpellEaterMoodFx.Chain, 5);
            _pulse.rectTransform.sizeDelta = Vector2.one * Mathf.Lerp(Diameter * 0.55f, Diameter * (1.35f + 0.15f * chain), e);
            var pc = Color.Lerp(Color.Lerp(Color.white, new Color(1f, 0.85f, 0.45f, 1f), chain / 5f), FillColor, k); pc.a = (1f - k) * 0.9f;
            _pulse.color = pc;
        }
        if (!show) return;

        if (readyFlash)
        {
            float k = ra / 0.35f;
            _fill.fillAmount = 1f;
            var c = Color.Lerp(Color.white, FillColor, k); c.a = 1f - k;
            _fill.color = c;
            var tc = TrackColor; tc.a *= 1f - k;
            _track.color = tc;
            _root.sizeDelta = Vector2.one * Diameter * (1f + 0.45f * Mathf.Sin(Mathf.Min(1f, k * 1.4f) * Mathf.PI * 0.5f));
        }
        else
        {
            _fill.fillAmount = 1f - wilt;
            _fill.color = FillColor;
            _track.color = TrackColor;
            _root.sizeDelta = Vector2.one * Diameter;
        }
    }
}
