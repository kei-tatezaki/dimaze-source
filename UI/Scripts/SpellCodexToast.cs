using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 初めて食べた魔法が図鑑に載った瞬間の、小さな知らせ（2026-11-12 夜）。
///
/// <para>
/// 前は図鑑を開くまで何も分からなかった（図鑑の升に赤い「NEW」の点が付くだけ）。集める楽しさは「載った瞬間」に一番強い
/// （ポケモンの「図鑑に登録されます」・Hollow Knight の狩人の日誌の「新しい項目」の知らせ）。
/// 戦闘の邪魔にならないよう、右下のスキルの上に小さく出して 2 秒ほどで消える。音は鳴らさない（食べた音がもう鳴っている）。
/// 2 つ続けて載ったら順番に出す。メニュー・バッグを開いている間は隠して、時間も止める。
/// </para>
/// 切る: <c>SpellCodexToast.Enabled = false</c>
/// </summary>
public sealed class SpellCodexToast : MonoBehaviour
{
    public static bool Enabled = true;
    public static float HoldSeconds = 2.2f;
    const float FadeIn = 0.18f, FadeOut = 0.45f;

    static SpellCodexToast s_instance;
    readonly Queue<string> _queue = new Queue<string>();
    Canvas _canvas;
    RectTransform _panel;
    CanvasGroup _group;
    Image _swatch, _icon;
    TextMeshProUGUI _head, _name;
    float _age = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        var go = new GameObject("__SpellCodexToast");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SpellCodexToast>();
        SpellCodex.FirstEaten += id => { if (s_instance != null && Enabled) s_instance._queue.Enqueue(id); };
    }

    /// <summary>確認用: 今すぐこの魔法の知らせを出す。</summary>
    public static void DebugShow(string id) { if (s_instance != null) s_instance._queue.Enqueue(id); }

    /// <summary>出ている間の秒（出ていなければ負）。</summary>
    public static float Age => s_instance != null ? s_instance._age : -1f;

    void Build()
    {
        if (_canvas != null) return;
        _canvas = SpellEaterUiKit.OverlayCanvas("SpellCodexToastCanvas", 880);
        _canvas.transform.SetParent(transform, false);
        _panel = SpellEaterUiKit.Img("Panel", _canvas.transform, UiTheme.HudPanel).rectTransform;
        _panel.anchorMin = _panel.anchorMax = new Vector2(1f, 0f); _panel.pivot = new Vector2(1f, 0f);
        _panel.anchoredPosition = new Vector2(-470f, 336f); _panel.sizeDelta = new Vector2(380f, 78f);
        SpellEaterUiKit.Border(_panel, UiTheme.Brass, 1.5f);
        _group = _panel.gameObject.AddComponent<CanvasGroup>();
        _group.blocksRaycasts = false; _group.interactable = false;
        _swatch = SpellEaterUiKit.Img("Swatch", _panel, Color.white, SpellEaterUiKit.Ring);
        _swatch.rectTransform.anchorMin = _swatch.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        _swatch.rectTransform.anchoredPosition = new Vector2(40f, 0f); _swatch.rectTransform.sizeDelta = new Vector2(58f, 58f);
        _icon = SpellEaterUiKit.Img("Icon", _swatch.rectTransform, Color.white);
        SpellEaterUiKit.Stretch(_icon.rectTransform, 8f); _icon.preserveAspect = true;
        _head = SpellEaterUiKit.Text("Head", _panel, "", 17f, UiTheme.BrassLight, TextAlignmentOptions.Left);
        _head.rectTransform.anchorMin = new Vector2(0f, 1f); _head.rectTransform.anchorMax = new Vector2(1f, 1f); _head.rectTransform.pivot = new Vector2(0f, 1f);
        _head.rectTransform.anchoredPosition = new Vector2(80f, -9f); _head.rectTransform.sizeDelta = new Vector2(-92f, 24f);
        _name = SpellEaterUiKit.Text("Name", _panel, "", 26f, UiTheme.TextStrong, TextAlignmentOptions.Left);
        _name.rectTransform.anchorMin = new Vector2(0f, 0f); _name.rectTransform.anchorMax = new Vector2(1f, 0f); _name.rectTransform.pivot = new Vector2(0f, 0f);
        _name.rectTransform.anchoredPosition = new Vector2(80f, 8f); _name.rectTransform.sizeDelta = new Vector2(-92f, 36f);
        _name.enableAutoSizing = true; _name.fontSizeMin = 16f; _name.fontSizeMax = 26f;
        _canvas.gameObject.SetActive(false);
    }

    bool Show(string id)
    {
        var cat = Resources.Load<PlayerSkillDefinitionCatalog>(PlayerSkillDefinitionCatalog.ResourcePath);
        if (cat == null) return false;
        int no = 0; PlayerSkillDefinition def = null;
        var seen = new List<PlayerSkillDefinition>();
        foreach (var s in cat.skills)
        {
            if (s == null || !s.HasValidId || seen.Contains(s)) continue;   // 図鑑の升と同じ数え方（同じものは 1 つ）
            seen.Add(s);
            if (s.skillId == id) { def = s; no = seen.Count; break; }
        }
        if (def == null) return false;
        Build();
        Color col = SpellEaterUiKit.SpellColor(def);
        _swatch.color = col;
        _icon.sprite = def.icon; _icon.enabled = def.icon != null;
        _head.text = GameStrings.T("図鑑に載った", "Added to the Codex", "Adicionado ao Códice") + "  <color=#BAAD9C>No." + no.ToString("00") + "</color>";
        _name.text = def.ResolveDisplayName();
        _age = 0f;
        _canvas.gameObject.SetActive(true);
        return true;
    }

    void Update()
    {
        if (!Enabled || !SpellEaterMinimalRules.Enabled)
        {
            _queue.Clear(); _age = -1f;
            if (_canvas != null && _canvas.gameObject.activeSelf) _canvas.gameObject.SetActive(false);
            return;
        }
        bool menu = UiCursorPolicy.ShouldUseMenuCursor() || ItemBoxUI.IsInventoryOpen || PlayerInputModeState.IsCinematicBlockActive;   // 演出中も待つ
        if (_age < 0f)
        {
            if (menu) return;
            while (_queue.Count > 0 && _age < 0f) Show(_queue.Dequeue());
            if (_age < 0f) return;
        }
        if (_canvas.enabled == menu) _canvas.enabled = !menu;
        if (menu) return;   // メニューの間は止めておく

        _age += Time.unscaledDeltaTime;
        float total = FadeIn + HoldSeconds + FadeOut;
        if (_age >= total) { _age = -1f; _canvas.gameObject.SetActive(false); return; }
        float a = _age < FadeIn ? _age / FadeIn : _age > FadeIn + HoldSeconds ? 1f - (_age - FadeIn - HoldSeconds) / FadeOut : 1f;
        _group.alpha = Mathf.Clamp01(a);
        // 右から少し滑り込み、アイコンがポンとふくらむ
        float k = Mathf.Clamp01(_age / FadeIn);
        _panel.anchoredPosition = new Vector2(-470f + (1f - k) * (1f - k) * 40f, 336f);   // 300 ではスキルの「V」の札に触れていた
        float pop = _age < 0.35f ? 1f + Mathf.Sin(_age / 0.35f * Mathf.PI) * 0.18f : 1f;
        _swatch.rectTransform.localScale = Vector3.one * pop;
    }
}
