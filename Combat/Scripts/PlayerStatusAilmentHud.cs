using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 今プレイヤーにかかっているものを、四角アイコンの行で出す。
///
/// <para>
/// 出どころは 2 つある。<see cref="PlayerStatusAilmentController"/>（火傷・毒）と
/// <see cref="PlayerBuffStatusRegistry"/>（速度アップなどのバフ）。
/// <b>置き場所は 1 つにする。</b>「効果中かどうか」を 2 箇所に散らすと、
/// プレイヤーは毎回どちらを見ればいいか判断させられる。
/// </para>
///
/// <para>
/// 枠は実行時にここが作る。かかっている数はランごとに変わるので、
/// Canvas に空枠を並べておくと必ず余るか足りない。
/// 置き場所と大きさだけ Main Canvas の RectTransform で決め、中身は毎フレームここが詰める。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class PlayerStatusAilmentHud : MonoBehaviour
{
    const float BindTimeoutSeconds = 12f;

    [SerializeField] PlayerStatusAilmentController ailmentController;

    [Tooltip("Canvas 上に置いた表示ルート。位置は RectTransform で手動調整する。空なら自分自身。")]
    [SerializeField] RectTransform hudRoot;

    [Header("並べ方")]
    [Tooltip("アイコン 1 つの一辺（px）。")]
    [SerializeField, Min(12f)] float iconSize = 34f;
    [Tooltip("アイコン同士の間隔（px）。")]
    [SerializeField, Min(0f)] float spacing = 6f;
    [Tooltip("同時に出す上限。超えたぶんは出さない。")]
    [SerializeField, Range(1, 8)] int maxVisible = 6;

    [Header("状態異常")]
    // 火傷・毒のアイコン色はここでは持たない。PlayerStatusAilmentPalette が唯一の出どころ。
    // 画面ふち・HP バーの削れ跡と同じ色でないと、同じ出来事だと分かってもらえない。
    [Tooltip("ON: 毒も同じ行に出す。")]
    [SerializeField] bool showPoison = true;

    [Header("ティックの脈")]
    [Tooltip("継続ダメージで削られた瞬間、そのアイコンだけ跳ねる倍率。1 で跳ねない。\n\n"
        + "「今どれが削っているか」を出すのはここの担当。"
        + "画面ふちは 1 色しか出せないので、内訳はアイコンの行でしか言えない。")]
    [SerializeField, Range(1f, 1.8f)] float tickPunchScale = 1.28f;

    [Tooltip("跳ねが元に戻るまでの秒数。ティック間隔（毒で 0.8 秒）より必ず短くする。"
        + "長いと戻りきる前に次が来て、跳ねが定常状態になり、跳ねている意味が消える。")]
    [SerializeField, Min(0.05f)] float tickPunchSeconds = 0.22f;

    [Tooltip("毒アイコンの差し替え。<b>未設定ならコード生成の雫を使う。</b>\n\n"
        + "手続き生成の雫は『アイコンが無いよりまし』として置いたもので、"
        + "他の UI と画風が揃わない。描いた素材があるならここへ差す。")]
    [SerializeField] Sprite poisonIconOverride;

    [Tooltip("炎（火傷）アイコンの差し替え。未設定ならコード生成。")]
    [SerializeField] Sprite burnIconOverride;

    // 色は UiTheme。枠はスロット絵（真鍮・暗の縁＋墨の地）に色が焼いてあるので白で使う。
    static Color frameColor => Color.white;
    // 経過ぶんを覆う色。クールダウンと同じ向きに時計回りで暗くなる。
    static Color drainOverlayColor => UiTheme.WithAlpha(UiTheme.Ink, 0.62f);
    // アイコンが無いバフの代わりに枠へ出す色。
    static Color iconlessColor => UiTheme.WithAlpha(UiTheme.BrassDim, 0.6f);
    static Color secondsColor => UiTheme.TextStrong;

    [Header("見た目")]
    [SerializeField, Min(6f)] float secondsFontSize = 15f;

    [Header("消えぎわ")]
    [Tooltip("残りがこの秒数を切ったら点滅する。0 で点滅しない。")]
    [SerializeField, Min(0f)] float blinkUnderSeconds = 3f;
    [SerializeField, Min(0.5f)] float blinkHz = 3.5f;

    // ── 内部 ──────────────────────────────────────

    /// <summary>行に出す 1 件ぶん。状態異常もバフも、ここまで来たら同じ扱い。</summary>
    struct Entry
    {
        public Sprite Icon;
        public Color Tint;
        public float Remaining;
        public float Total;
        public int Level;

        /// <summary>直近ティックからの跳ね（0=平常, 1=跳ねた直後）。バフは常に 0。</summary>
        public float Punch01;
    }

    sealed class Slot
    {
        public GameObject Root;
        public RectTransform Rect;
        public Image Frame;
        public Image Icon;
        public Image DrainOverlay;
        public TextMeshProUGUI Seconds;
        public CanvasGroup Group;
        public Image Warn;
        public Sprite LastIcon;
        public float LastRemaining;
        public Color LastTint;
    }

    /// <summary>切れた瞬間に、その場でふくらんで消える残像（2026-10-12）。</summary>
    sealed class Ghost
    {
        public Image Image;
        public float Born;
    }

    readonly List<Ghost> ghosts = new();
    const float GhostSeconds = 0.42f;

    readonly List<Slot> slots = new();
    readonly List<Entry> entries = new();
    readonly List<PlayerBuffStatusRegistry.Entry> buffBuffer = new();

    /// <summary>種別ごとの最後のティック時刻（unscaled）。跳ねの残りを出すのに使う。</summary>
    readonly Dictionary<PlayerStatusAilmentKind, float> lastTickAt = new();

    /// <summary>今イベントを購読している相手。プレイヤーが差し替わったら張り直す。</summary>
    PlayerStatusAilmentController subscribedController;

    Coroutine bindRoutine;
    Sprite flameSprite;
    Sprite poisonSprite;

    void OnEnable()
    {
        ResolveHudRoot();
        if (bindRoutine != null)
            StopCoroutine(bindRoutine);
        bindRoutine = StartCoroutine(BindWhenReady());
    }

    void OnDisable()
    {
        if (bindRoutine != null)
        {
            StopCoroutine(bindRoutine);
            bindRoutine = null;
        }

        Unsubscribe();
        lastTickAt.Clear();

        // 隠れている間に残った枠が、次に出たとき古い残り秒を一瞬見せるのを防ぐ。
        for (int i = 0; i < slots.Count; i++)
            SetSlotVisible(slots[i], false);
    }

    /// <summary>
    /// ティック購読の張り替え。<see cref="ailmentController"/> は
    /// コルーチンで後から見つかることも、シーン跨ぎで差し替わることもあるので、
    /// 毎フレーム「今の相手」と突き合わせる。
    /// </summary>
    void SyncSubscription()
    {
        if (subscribedController == ailmentController)
            return;

        Unsubscribe();

        subscribedController = ailmentController;
        if (subscribedController != null)
            subscribedController.AilmentTickDamage += HandleTickDamage;
    }

    void Unsubscribe()
    {
        if (subscribedController != null)
            subscribedController.AilmentTickDamage -= HandleTickDamage;

        subscribedController = null;
    }

    void HandleTickDamage(PlayerStatusAilmentKind kind, int level, float amount)
    {
        if (amount <= 0f)
            return;

        lastTickAt[kind] = Time.unscaledTime;
    }

    /// <summary>跳ねの残り。0=平常、1=削られた瞬間。</summary>
    float ResolvePunch01(PlayerStatusAilmentKind kind)
    {
        if (!lastTickAt.TryGetValue(kind, out float at))
            return 0f;

        float elapsed = Time.unscaledTime - at;
        if (elapsed < 0f || elapsed >= tickPunchSeconds)
            return 0f;

        // 立ち上がりは即、戻りは滑らか。逆にすると「削られた」より前に動き出して見え、
        // 原因と結果の順序が狂う。
        return 1f - Mathf.Clamp01(elapsed / Mathf.Max(0.05f, tickPunchSeconds));
    }

    IEnumerator BindWhenReady()
    {
        float deadline = Time.unscaledTime + BindTimeoutSeconds;
        while (ailmentController == null && Time.unscaledTime < deadline)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player != null)
                ailmentController = player.GetComponentOrNull<PlayerStatusAilmentController>()
                    ?? player.GetComponentInChildren<PlayerStatusAilmentController>(true);

            if (ailmentController != null)
                break;

            yield return null;
        }

        bindRoutine = null;
    }

    void LateUpdate()
    {
        ResolveHudRoot();
        if (hudRoot == null)
            return;

        SyncSubscription();
        CollectEntries();

        int count = Mathf.Min(entries.Count, maxVisible);
        SpawnGhostsForExpired(count);
        while (slots.Count < count)
            slots.Add(CreateSlot(slots.Count));

        for (int i = 0; i < slots.Count; i++)
        {
            if (i >= count)
            {
                SetSlotVisible(slots[i], false);
                continue;
            }

            ApplyEntry(slots[i], i, entries[i]);
        }

        UpdateGhosts();
    }

    /// <summary>
    /// 前のフレームに出ていて、残りわずかだったアイコンが今のフレームで消えていたら、
    /// その位置にふくらんで消える残像を出す。「いつの間にか消えていた」を無くすため。
    /// </summary>
    void SpawnGhostsForExpired(int count)
    {
        for (int i = 0; i < slots.Count; i++)
        {
            Slot slot = slots[i];
            if (slot.Root == null || !slot.Root.activeSelf || slot.LastIcon == null || slot.LastRemaining > 1.2f)
                continue;
            bool stillThere = false;
            for (int j = 0; j < count; j++)
                if (entries[j].Icon == slot.LastIcon) { stillThere = true; break; }
            if (stillThere)
                continue;

            var go = new GameObject("ExpireGhost", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(hudRoot, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(iconSize, iconSize);
            rect.anchoredPosition = slot.Rect.anchoredPosition + new Vector2(iconSize * 0.5f, 0f);
            var img = go.GetComponent<Image>();
            img.sprite = slot.LastIcon;
            img.preserveAspect = true;
            img.raycastTarget = false;
            img.color = slot.LastTint;
            ghosts.Add(new Ghost { Image = img, Born = Time.unscaledTime });
            slot.LastIcon = null;
        }
    }

    void UpdateGhosts()
    {
        for (int i = ghosts.Count - 1; i >= 0; i--)
        {
            Ghost g = ghosts[i];
            float t = (Time.unscaledTime - g.Born) / GhostSeconds;
            if (g.Image == null || t >= 1f)
            {
                if (g.Image != null) Destroy(g.Image.gameObject);
                ghosts.RemoveAt(i);
                continue;
            }
            float ease = 1f - (1f - t) * (1f - t);
            g.Image.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 1.8f, ease);
            Color c = g.Image.color;
            c.a = 0.9f * (1f - t);
            g.Image.color = c;
        }
    }

    /// <summary>
    /// 状態異常 → バフ の順で拾う。悪いものを先頭に固定するのは、
    /// <b>まず消したいのは悪いほう</b>だから。並び順が入れ替わると探す時間が要る。
    /// </summary>
    void CollectEntries()
    {
        entries.Clear();

        AddAilment(PlayerStatusAilmentKind.Burn, ResolveFlameSprite(), PlayerStatusAilmentPalette.Burn);
        if (showPoison)
            AddAilment(PlayerStatusAilmentKind.Poison, ResolvePoisonSprite(), PlayerStatusAilmentPalette.Poison);

        PlayerBuffStatusRegistry.CollectActive(buffBuffer);
        for (int i = 0; i < buffBuffer.Count; i++)
        {
            PlayerBuffStatusRegistry.Entry b = buffBuffer[i];
            entries.Add(new Entry
            {
                Icon = b.Icon,
                Tint = b.Tint.a > 0f ? b.Tint : Color.white,
                Remaining = b.RemainingSeconds,
                Total = b.TotalSeconds,
                Level = 0,
            });
        }
    }

    void AddAilment(PlayerStatusAilmentKind kind, Sprite icon, Color tint)
    {
        if (ailmentController == null || !ailmentController.IsActive(kind))
            return;

        entries.Add(new Entry
        {
            Icon = icon,
            Tint = tint,
            Remaining = ailmentController.GetRemainingSeconds(kind),
            Total = ailmentController.GetTotalSeconds(kind),
            Level = ailmentController.GetLevel(kind),
            Punch01 = ResolvePunch01(kind),
        });
    }

    void ApplyEntry(Slot slot, int index, Entry entry)
    {
        SetSlotVisible(slot, true);

        slot.Rect.sizeDelta = new Vector2(iconSize, iconSize);
        slot.Rect.anchoredPosition = new Vector2(index * (iconSize + spacing), 0f);

        slot.Frame.color = frameColor;

        if (entry.Icon != null)
        {
            slot.Icon.sprite = entry.Icon;
            slot.Icon.color = entry.Tint;
        }
        else
        {
            // アイコン未設定でも「何かかかっている」ことは見せる。黙って消えるより良い。
            slot.Icon.sprite = UiSolidSprite.Get();
            slot.Icon.color = iconlessColor;
        }

        // 削られた瞬間、そのアイコンだけ跳ねる。枠ごとではなく中身だけ動かすのは、
        // 枠が動くと隣の枠との間隔が揺れて、行全体がざわついて見えるから。
        ApplyPunch(slot, entry.Punch01);

        slot.DrainOverlay.color = drainOverlayColor;
        slot.DrainOverlay.fillAmount = entry.Total > 0.001f
            ? 1f - Mathf.Clamp01(entry.Remaining / entry.Total)
            : 0f;

        int shown = Mathf.CeilToInt(entry.Remaining);
        // 魂の属性（死ぬまで付く。残り 99999 秒で持たせている）は秒を出さない（2026-11-15）
        string text = shown <= 0 || entry.Remaining >= 9000f
            ? string.Empty
            : entry.Level > 1 ? shown + " Lv" + entry.Level : shown.ToString();
        if (slot.Seconds.text != text)
            slot.Seconds.text = text;

        slot.Group.alpha = ResolveBlinkAlpha(entry.Remaining);
        ApplyExpiryWarning(slot, entry);

        slot.LastIcon = entry.Icon;
        slot.LastRemaining = entry.Remaining;
        slot.LastTint = slot.Icon.color;
    }

    /// <summary>
    /// 切れる直前の知らせ（2026-10-12「切れる直前の知らせを強める」）。点滅だけだと戦闘中に気づけないので、
    /// 残り <see cref="blinkUnderSeconds"/> 秒を切ったら:
    /// ・枠の外側にアイコンの色で光る輪が出て、切れる直前ほど速く強く脈打つ
    /// ・アイコンが脈に合わせてふくらむ
    /// ・残り秒数の数字が赤くなって少し大きくなる
    /// 切れた瞬間はふくらんで消える残像を出す（SpawnGhostsForExpired）。
    /// </summary>
    void ApplyExpiryWarning(Slot slot, Entry entry)
    {
        // 魂の属性（死ぬまで付く）: 時間切れの警告ではなく、属性の色でゆっくり息をする光の縁を付けて「魂」とわかるように（2026-11-16）
        if (entry.Remaining >= 9000f && slot.Warn != null)
        {
            slot.Warn.enabled = true;
            float wave = Mathf.Sin(Time.unscaledTime * 0.9f * Mathf.PI * 2f) * 0.5f + 0.5f;
            Color tint = entry.Tint.a > 0f ? entry.Tint : Color.white;
            tint = Color.Lerp(tint, Color.white, 0.25f);
            tint.a = Mathf.Lerp(0.65f, 1f, wave);
            slot.Warn.color = tint;
            float grow = Mathf.Lerp(4f, 8f, wave);   // 枠の後ろにあるので、外へはみ出す分だけが見える
            slot.Warn.rectTransform.offsetMin = new Vector2(-grow, -grow);
            slot.Warn.rectTransform.offsetMax = new Vector2(grow, grow);
            if (entry.Punch01 <= 0.001f)
                ((RectTransform)slot.Icon.transform).localScale = Vector3.one;
            if (slot.Seconds.color != secondsColor) slot.Seconds.color = secondsColor;
            return;
        }

        float k = blinkUnderSeconds > 0f && entry.Remaining > 0f && entry.Remaining <= blinkUnderSeconds
            ? 1f - entry.Remaining / blinkUnderSeconds
            : 0f;
        bool warn = k > 0f || (blinkUnderSeconds > 0f && entry.Remaining > 0f && entry.Remaining <= blinkUnderSeconds);

        if (slot.Warn != null)
        {
            slot.Warn.enabled = warn;
            if (warn)
            {
                float hz = blinkHz * Mathf.Lerp(1f, 2.2f, k);
                float wave = Mathf.Sin(Time.unscaledTime * hz * Mathf.PI * 2f) * 0.5f + 0.5f;
                Color tint = entry.Tint.a > 0f ? entry.Tint : Color.white;
                tint = Color.Lerp(tint, Color.white, 0.25f);
                tint.a = Mathf.Lerp(0.35f, 1f, wave) * Mathf.Lerp(0.6f, 1f, k);
                slot.Warn.color = tint;
                float grow = Mathf.Lerp(2f, 6f, wave);
                slot.Warn.rectTransform.offsetMin = new Vector2(-grow, -grow);
                slot.Warn.rectTransform.offsetMax = new Vector2(grow, grow);

                if (entry.Punch01 <= 0.001f)
                {
                    float s = 1f + 0.12f * wave * Mathf.Lerp(0.5f, 1f, k);
                    ((RectTransform)slot.Icon.transform).localScale = new Vector3(s, s, 1f);
                }
            }
        }

        Color secCol = warn ? Color.Lerp(secondsColor, new Color(1f, 0.36f, 0.26f), 0.6f + 0.4f * k) : secondsColor;
        if (slot.Seconds.color != secCol) slot.Seconds.color = secCol;
        float size = warn ? secondsFontSize * 1.18f : secondsFontSize;
        if (!Mathf.Approximately(slot.Seconds.fontSize, size)) slot.Seconds.fontSize = size;
    }

    /// <summary>
    /// ティックの跳ね。大きさと明るさを同時に動かす。
    /// 大きさだけだと小さいアイコンでは気づかれず、明るさだけだと点滅と区別がつかない。
    /// </summary>
    void ApplyPunch(Slot slot, float punch01)
    {
        if (slot.Icon == null)
            return;

        var iconRect = (RectTransform)slot.Icon.transform;

        if (punch01 <= 0.001f)
        {
            if (iconRect.localScale != Vector3.one)
                iconRect.localScale = Vector3.one;
            return;
        }

        float scale = Mathf.Lerp(1f, tickPunchScale, punch01);
        iconRect.localScale = new Vector3(scale, scale, 1f);

        Color c = slot.Icon.color;
        slot.Icon.color = Color.Lerp(c, Color.white, punch01 * 0.45f);
    }

    /// <summary>残りわずかで点滅させる。数字を読まなくても「そろそろ切れる」が分かる。</summary>
    float ResolveBlinkAlpha(float remainingSeconds)
    {
        if (blinkUnderSeconds <= 0f || remainingSeconds > blinkUnderSeconds)
            return 1f;

        float wave = Mathf.Sin(Time.unscaledTime * blinkHz * Mathf.PI * 2f) * 0.5f + 0.5f;

        // 切れる直前ほど深く点滅させる。ずっと同じ強さだと、ただのノイズになる。
        float depth = Mathf.Lerp(0.55f, 0.15f, Mathf.Clamp01(remainingSeconds / blinkUnderSeconds));
        return Mathf.Lerp(1f - depth, 1f, wave);
    }

    Slot CreateSlot(int index)
    {
        var root = new GameObject("Status_" + index, typeof(RectTransform), typeof(CanvasGroup));
        var rect = (RectTransform)root.transform;
        rect.SetParent(hudRoot, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(iconSize, iconSize);

        // 切れる直前に外側で光る輪（普段は出さない）
        Image warnRing = CreateStretchedImage(rect, "ExpireWarn", 0f);
        if (UiTheme.SlotSelected != null)
        {
            warnRing.sprite = UiTheme.SlotSelected;
            warnRing.type = Image.Type.Sliced;
            warnRing.pixelsPerUnitMultiplier = 2f;
        }
        warnRing.enabled = false;

        Image frame = CreateStretchedImage(rect, "Frame", 0f);
        if (UiTheme.Slot != null)
        {
            frame.sprite = UiTheme.Slot;
            frame.type = Image.Type.Sliced;
            // 34px の枠に 20px の角を 1:1 で置くと角だけで埋まるので、角を半分に縮める。
            frame.pixelsPerUnitMultiplier = 2f;
        }
        // 枠の太さに合わせて余白も大きさに比例させる（34px のとき 5px）
        Image icon = CreateStretchedImage(rect, "Icon", Mathf.Round(iconSize * 0.12f));
        icon.preserveAspect = true;

        Image drain = CreateStretchedImage(rect, "DrainOverlay", 1f);
        drain.type = Image.Type.Filled;
        drain.fillMethod = Image.FillMethod.Radial360;
        drain.fillOrigin = (int)Image.Origin360.Top;
        drain.fillClockwise = true;

        var labelGo = new GameObject("Seconds", typeof(RectTransform), typeof(TextMeshProUGUI));
        var labelRect = (RectTransform)labelGo.transform;
        labelRect.SetParent(rect, false);
        // 枠からはみ出させない。以前は左右 8px ずつ張り出していて、
        // 間隔 6px の隣の枠と数字どうしが重なっていた。
        // 2026-10-12: 数字がアイコンの絵に重なって読めなかったので、枠のすぐ下に出す。
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 0f);
        labelRect.pivot = new Vector2(0.5f, 1f);
        labelRect.offsetMin = new Vector2(-2f, -secondsFontSize - 2f);
        labelRect.offsetMax = new Vector2(2f, 1f);

        var label = labelGo.GetComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Top;
        label.enableAutoSizing = false;
        label.fontSizeMin = 9f;
        label.overflowMode = TextOverflowModes.Overflow;
        label.fontSize = secondsFontSize;
        UiTheme.StyleNumeric(label, secondsColor);
        label.outlineWidth = 0.2f;
        label.outlineColor = UiTheme.Ink;
        label.raycastTarget = false;

        return new Slot
        {
            Root = root,
            Rect = rect,
            Frame = frame,
            Icon = icon,
            DrainOverlay = drain,
            Seconds = label,
            Group = root.GetComponent<CanvasGroup>(),
            Warn = warnRing,
        };
    }

    static Image CreateStretchedImage(RectTransform parent, string name, float inset)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);

        var image = go.GetComponent<Image>();

        // sprite が null だと Image.Type.Filled が無視されてただの四角になる。
        image.sprite = UiSolidSprite.Get();
        image.raycastTarget = false;
        return image;
    }

    static void SetSlotVisible(Slot slot, bool visible)
    {
        if (slot?.Root == null)
            return;

        if (slot.Root.activeSelf != visible)
            slot.Root.SetActive(visible);
    }

    void ResolveHudRoot()
    {
        if (hudRoot == null && TryGetComponent(out RectTransform selfRoot))
            hudRoot = selfRoot;
    }

    Sprite ResolveFlameSprite()
    {
        if (burnIconOverride != null)
            return burnIconOverride;

        if (flameSprite == null)
            flameSprite = CreateFlameSprite();
        return flameSprite;
    }

    Sprite ResolvePoisonSprite()
    {
        if (poisonIconOverride != null)
            return poisonIconOverride;

        if (poisonSprite == null)
            poisonSprite = CreateDropletSprite();
        return poisonSprite;
    }

    static Sprite CreateFlameSprite()
    {
        const int size = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        Color clear = new(0f, 0f, 0f, 0f);
        Color core = new(1f, 0.95f, 0.55f, 1f);
        Color outer = new(1f, 0.35f, 0.05f, 1f);
        Vector2 center = new(size * 0.5f, size * 0.42f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new(x + 0.5f, y + 0.5f);
                float dx = Mathf.Abs(p.x - center.x) / (size * 0.22f);
                float dy = (center.y - p.y) / (size * 0.48f);
                float shape = dx + Mathf.Max(0f, dy);
                if (shape > 1.15f)
                {
                    texture.SetPixel(x, y, clear);
                    continue;
                }

                texture.SetPixel(x, y, Color.Lerp(core, outer, Mathf.Clamp01(shape)));
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    /// <summary>毒のしずく。炎と見分けがつくよう、上が尖って下が丸い形にする。</summary>
    static Sprite CreateDropletSprite()
    {
        const int size = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        Color clear = new(0f, 0f, 0f, 0f);
        Color core = new(0.85f, 1f, 0.7f, 1f);
        Color outer = new(0.25f, 0.65f, 0.2f, 1f);
        Vector2 center = new(size * 0.5f, size * 0.38f);
        float radius = size * 0.30f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new(x + 0.5f, y + 0.5f);
                float dy = p.y - center.y;
                float widen = dy <= 0f ? 1f : Mathf.Clamp01(1f - dy / (size * 0.46f));
                float dx = Mathf.Abs(p.x - center.x) / Mathf.Max(0.001f, radius * widen);
                float dist = Mathf.Sqrt(dx * dx + (dy < 0f ? (dy / radius) * (dy / radius) : 0f));
                if (dist > 1f || p.y - center.y > size * 0.46f)
                {
                    texture.SetPixel(x, y, clear);
                    continue;
                }

                texture.SetPixel(x, y, Color.Lerp(core, outer, Mathf.Clamp01(dist)));
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

#if UNITY_EDITOR
    void OnValidate() => ResolveHudRoot();
#endif
}
