using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スペルイーターが届く杭の上に、食いつくキー（右クリック／RT など）を出す（2026-11-11）。
///
/// 本人「杭にスペルイーターが届く時杭の上にスペルイーターのキーのUIをつけたい。原神とか色んなゲームもそんな感じでキーは見せてることは多いから真似しよう」。
/// 届くかどうかは杭が光ることでも分かるが、何を押せばいいかは画面の下（ホットバーの上の案内）を見ないと分からなかった。
/// 目は杭を見ているので、押すキーもそこに出す。
///
/// 出す条件: スペルイーターが使える（取得済み・ガイド待ちでない）・<see cref="MagicStakeGrapple"/> が杭を狙っている・引っ張っていない。
/// キーは割り当てから引く（<see cref="ActionGlyph"/>、"Player/Decoy"）。パッドならパッドの刻印。
/// 置き場はゲームの HUD のキャンバス（ホットバーと同じ）。HUD を隠すと一緒に隠れる。
/// </summary>
[DisallowMultipleComponent]
public sealed class MagicStakeBitePrompt : MonoBehaviour
{
    const float GlyphHeight = 44f;
    const float BackSize = 78f;
    const float LiftMeters = 0.5f;       // 食いつく点からどれだけ上に出すか
    const float PopSeconds = 0.18f;
    const float FadeOutSeconds = 0.12f;
    const float PressSeconds = 0.22f;
    const float AutoAimLiftMeters = 0.35f;   // オートエイムの狙う点からどれだけ上に出すか（2026-11-19）

    /// <summary>OFF でオートエイムの狙う物の上にはキーを出さない（杭のぶんは前のまま）。</summary>
    public static bool ShowAutoAim = true;

    static MagicStakeBitePrompt s_instance;

    RectTransform _rect, _host;
    Image _ring;
    CanvasGroup _group;
    Canvas _canvas;
    GameObject _player;
    PlayerDrainHoleSkill _drain;
    string _glyphKey;
    bool _glyphPad;
    MagicStake _shown;
    float _popT = 99f, _pressT = 99f;
    Vector3 _lastWorld;
    bool _wasPulling;
    Component _shownAuto;      // オートエイムの狙う物を出している間
    bool _wasAutoCast;

    /// <summary>もう作ってあるか（スペルイーターが 1 秒ごとの作り直しを止めるのに使う）。</summary>
    public static bool Exists => s_instance != null;

    /// <summary>まだ無ければ HUD のキャンバスに作る（MagicStakeGrapple が杭を見つけたときに呼ぶ）。</summary>
    public static void Ensure()
    {
        if (s_instance != null) return;
        Canvas canvas = null;
        var hotbar = Object.FindFirstObjectByType<PlayerItemHotbarHud>();
        if (hotbar != null) canvas = hotbar.GetComponentInParent<Canvas>();
        if (canvas != null) canvas = canvas.rootCanvas;
        if (canvas == null) return;
        var go = new GameObject("MagicStakeBitePrompt", typeof(RectTransform), typeof(CanvasGroup), typeof(MagicStakeBitePrompt));
        go.hideFlags = HideFlags.DontSave;
        var rt = (RectTransform)go.transform;
        rt.SetParent(canvas.transform, false);
        rt.SetAsFirstSibling();   // ほかの HUD より後ろ（メニューやホットバーに被らない）
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = Vector2.zero;
        var p = go.GetComponent<MagicStakeBitePrompt>();
        p._canvas = canvas;
        s_instance = p;
    }

    void Awake()
    {
        _rect = (RectTransform)transform;
        _group = GetComponent<CanvasGroup>();
        _group.alpha = 0f;
        _group.interactable = false;
        _group.blocksRaycasts = false;
        // 暗い丸の上にキー（明るい杭の光の上でも読める）。縁は杭と同じ水色の細い輪
        var disc = new GameObject("Back", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        disc.hideFlags = HideFlags.DontSave;
        var drt = (RectTransform)disc.transform;
        drt.SetParent(transform, false);
        drt.sizeDelta = new Vector2(BackSize, BackSize);
        var dimg = disc.GetComponent<Image>();
        dimg.sprite = InputGlyphVisualFactory.FaceButtonBackground;
        dimg.color = new Color(0.04f, 0.04f, 0.07f, 0.72f);
        dimg.raycastTarget = false;
        var ring = new GameObject("Ring", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        ring.hideFlags = HideFlags.DontSave;
        var rrt = (RectTransform)ring.transform;
        rrt.SetParent(transform, false);
        rrt.sizeDelta = new Vector2(BackSize + 6f, BackSize + 6f);
        _ring = ring.GetComponent<Image>();
        _ring.sprite = UiRingSprite.Ring();
        _ring.color = new Color(MagicStake.GlowColor.r, MagicStake.GlowColor.g, MagicStake.GlowColor.b, 0.85f);
        _ring.raycastTarget = false;
        _host = ActionGlyph.EnsureHost(transform, "Glyph", new Vector2(0.5f, 0.5f), Vector2.zero);
    }

    void OnDestroy()
    {
        if (s_instance == this) s_instance = null;
    }

    void ResolvePlayer()
    {
        if (_player != null) return;
        _player = GameObject.FindGameObjectWithTag("Player");
        _drain = _player != null ? _player.GetComponentInChildren<PlayerDrainHoleSkill>(true) : null;
    }

    void LateUpdate()
    {
        ResolvePlayer();
        float dt = Time.unscaledDeltaTime;
        bool pulling = MagicStakeGrapple.IsPulling;
        MagicStake target = null;
        bool uiOk = UiCursorPolicy.IsMoveMode && !PlayerInputModeState.IsCinematicBlockActive && !ItemBoxUI.IsInventoryOpen;
        if (uiOk && _player != null && _drain != null && _drain.isActiveAndEnabled && _drain.IsUsable && !_drain.IsCharging && !pulling)
            target = MagicStakeGrapple.CurrentTarget(_player.transform);

        // 杭が無いとき、スペルイーターが自動で向く先（食べられる物）があればそこにキーを出す（2026-11-19）
        Component autoTarget = null;
        if (target == null && ShowAutoAim && uiOk && _drain != null && !pulling && _drain.HasAutoAimTarget)
            autoTarget = _drain.AutoAimSource;
        bool anyTarget = target != null || autoTarget != null;
        bool autoCast = _drain != null && (_drain.IsCharging || _drain.IsNetActive);

        // 押した瞬間: 少しふくらんで消える（押せたことの手応え）
        if (pulling && !_wasPulling && _shown != null) _pressT = 0f;
        if (autoCast && !_wasAutoCast && _shownAuto != null && _shown == null) _pressT = 0f;
        _wasPulling = pulling;
        _wasAutoCast = autoCast;

        if (target != null)
        {
            _shownAuto = null;
            if (target != _shown) { _shown = target; _popT = 0f; _pressT = 99f; }
            _lastWorld = target.BitePoint + Vector3.up * LiftMeters;
            RebuildGlyphIfNeeded();
        }
        else if (autoTarget != null)
        {
            _shown = null;
            if (autoTarget != _shownAuto) { _shownAuto = autoTarget; _popT = 0f; _pressT = 99f; }
            _lastWorld = _drain.AutoAimPoint + Vector3.up * AutoAimLiftMeters;
            RebuildGlyphIfNeeded();
        }
        else if (_pressT > PressSeconds && _group.alpha <= 0.001f)
        {
            _shown = null;
            _shownAuto = null;
        }

        // 透明度・大きさ
        float alpha, scale;
        if (_pressT < PressSeconds)
        {
            _pressT += dt;
            float u = Mathf.Clamp01(_pressT / PressSeconds);
            alpha = 1f - u;
            scale = 1f + 0.35f * Mathf.Sin(u * Mathf.PI * 0.5f);
        }
        else if (anyTarget)
        {
            _popT += dt;
            float u = Mathf.Clamp01(_popT / PopSeconds);
            alpha = Mathf.Clamp01(u * 2f);
            // ぽんと出る: 0.55 → 1.12 → 1.0
            scale = u < 0.65f ? Mathf.Lerp(0.55f, 1.12f, u / 0.65f) : Mathf.Lerp(1.12f, 1f, (u - 0.65f) / 0.35f);
            // 待っている間はかすかに上下する（目に留まる）
            scale *= 1f + 0.03f * Mathf.Sin(Time.unscaledTime * 6f);
            if (_ring != null) _ring.rectTransform.localScale = Vector3.one * (1f + 0.06f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f)));
        }
        else
        {
            alpha = Mathf.MoveTowards(_group.alpha, 0f, dt / FadeOutSeconds);
            scale = _rect.localScale.x;
        }
        _group.alpha = alpha;
        _rect.localScale = Vector3.one * scale;

        if (alpha <= 0.001f || _shown == null && _shownAuto == null && _pressT >= PressSeconds) return;
        Place(_lastWorld);
    }

    void Place(Vector3 world)
    {
        Camera cam = Camera.main;
        if (cam == null || _canvas == null) { _group.alpha = 0f; return; }
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z <= 0.1f) { _group.alpha = 0f; return; }   // カメラの後ろ
        var parent = (RectTransform)_rect.parent;
        Camera uiCam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, sp, uiCam, out Vector2 local))
            _rect.anchoredPosition = local - parent.rect.center;   // アンカーは親の中心
        // 画面の端に寄りすぎたら内側に留める
        Rect r = parent.rect;
        Vector2 a = _rect.anchoredPosition;
        a.x = Mathf.Clamp(a.x, -r.width * 0.5f + 60f, r.width * 0.5f - 60f);
        a.y = Mathf.Clamp(a.y, -r.height * 0.5f + 60f, r.height * 0.5f - 60f);
        _rect.anchoredPosition = a;
    }

    void RebuildGlyphIfNeeded()
    {
        bool pad = ActionGlyph.IsPad;
        string key = ActionGlyph.ResolveGlyphKey("Player/Decoy", pad, pad ? "RT" : "MouseRight");
        if (key == _glyphKey && pad == _glyphPad && _host.childCount > 0) return;
        _glyphKey = key;
        _glyphPad = pad;
        TMP_FontAsset font = UiTheme.FontBodyBold;
        ActionGlyph.Rebuild(_host, key, pad, GlyphHeight, font);
    }
}
