using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 状況に合わせたボタンの指示（2026-11-10 本人「マリオオデッセイみたいに状況によってボタンの指示を出したい。
/// アイテムを持った時ホットバーの上に『使用 1 キー』とか『左クリック』とか」）。
/// ホットバーの真ん中の上に固定で、キーの絵＋やることを横に並べる（08:36 本人「横に出そう。真ん中固定で」）。いつも出す（本人選択）。
///   ・使えるアイテム …… [1] 使う（パッドは「アイテムを使う」のボタン）
///   ・杭（しまっている）… [1] 構える
///   ・杭（構えている）… [左クリック] 投げる / [右クリック] 食いつく（届く杭が無いときは薄く）/ [1] しまう
///   ・空中ジャンプが残っている … [Space] 空中ジャンプ（いちばん左）
/// キーの絵は <see cref="ActionGlyph"/>（キー設定・パッドに合わせて変わる）。
/// <see cref="PlayerItemHotbarHud"/> と同じ物に付く（Awake で自動）。
/// </summary>
[DisallowMultipleComponent]
public sealed class HotbarContextPrompt : MonoBehaviour
{
    public static bool Enabled = true;

    const float GlyphHeight = 30f;
    const float RowHeight = 38f;
    const float RowGap = 5f;
    const float LabelSize = 21f;
    const float Gap = 8f;
    const float PadX = 10f;

    struct Row
    {
        public string glyph;
        public string label;
        public bool dim;
    }

    PlayerItemHotbarHud _hud;
    RectTransform _root;
    string _lastKey;
    readonly List<Row> _rows = new List<Row>();
    readonly List<CanvasGroup> _rowGroups = new List<CanvasGroup>();
    GameObject _player;
    SimplePlayerController _move;
    PlayerDrainHoleSkill _drain;

    void Awake() => _hud = GetComponent<PlayerItemHotbarHud>();

    void OnDisable() => Hide();

    void LateUpdate()
    {
        if (!Enabled || _hud == null)
        {
            Hide();
            return;
        }

        int idx = PlayerItemHotbarHud.SelectedIndex;
        RectTransform slot = _hud.GetSlotRoot(idx);
        bool can = slot != null && slot.gameObject.activeInHierarchy
                   && PlayerInputModeState.IsGameplay
                   && !ItemBoxUI.IsInventoryOpen;
        _rows.Clear();
        if (can)
            CollectRows(idx);
        if (_rows.Count == 0)
        {
            Hide();
            return;
        }

        string key = MakeKey(idx);
        if (_root == null || _root.parent != slot.parent || key != _lastKey)
            Rebuild(slot, key);
        PlaceAtCenter(slot);
        if (!_root.gameObject.activeSelf)
            _root.gameObject.SetActive(true);

        for (int i = 0; i < _rowGroups.Count && i < _rows.Count; i++)
        {
            float a = _rows[i].dim ? 0.38f : 1f;
            _rowGroups[i].alpha = Mathf.MoveTowards(_rowGroups[i].alpha, a, Time.unscaledDeltaTime * 8f);
        }
    }

    void CollectRows(int idx)
    {
        ResolvePlayer();
        bool pad = ActionGlyph.IsPad;

        // 空中ジャンプ（杭・結晶で着いたあと 1 回）
        if (_move != null && _move.IsAirborne && _move.HasAirJump && !MagicStakeGrapple.IsPulling)
            Add(ActionGlyph.ResolveGlyphKey("Player/Crouch", pad, pad ? "A" : "Space"), GameStrings.T("空中ジャンプ", "Air jump", "Pulo aéreo"), false);

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null || idx < 0)
            return;
        string id = box.GetHotbarItemId(idx);
        if (string.IsNullOrEmpty(id))
            return;
        ItemData data = box.GetItemData(id);
        if (data == null)
            return;

        string useKey = pad ? ActionGlyph.ResolveGlyphKey("Player/UseItem", true, "DpadRight") : SlotKey(idx);

        if (data.itemId == PlayerHeldStakeVisual.StakeItemId)
        {
            if (PlayerHeldStakeVisual.IsHeld)
            {
                Add(ActionGlyph.ResolveGlyphKey("Player/Attack", pad, pad ? "X" : "MouseLeft"),
                    PlayerHeldStakeVisual.IsAiming ? GameStrings.T("離して投げる", "Release to throw", "Solte para arremessar") : GameStrings.T("押して構える", "Hold to aim", "Segure para mirar"), false);
                if (_drain != null && _drain.isActiveAndEnabled && _drain.IsUsable)
                {
                    bool canBite = _player != null && MagicStakeGrapple.HasTarget(_player.transform);
                    Add(ActionGlyph.ResolveGlyphKey("Player/Decoy", pad, pad ? "RT" : "MouseRight"), GameStrings.T("食いつく", "Bite", "Morder"), !canBite);
                }
                Add(useKey, GameStrings.T("しまう", "Put away", "Guardar"), false);
            }
            else
            {
                Add(useKey, GameStrings.T("構える", "Ready", "Empunhar"), false);
            }
            return;
        }

        if (ItemUseService.HasUsePipeline(data))
            Add(useKey, GameStrings.T("使う", "Use", "Usar"), false);
    }

    void Add(string glyph, string label, bool dim) => _rows.Add(new Row { glyph = glyph, label = label, dim = dim });

    static string SlotKey(int idx) => idx < 9 ? (idx + 1).ToString() : "0";

    void ResolvePlayer()
    {
        if (_player != null)
            return;
        _player = GameObject.FindGameObjectWithTag("Player");
        if (_player == null)
            return;
        _move = _player.GetComponent<SimplePlayerController>();
        _drain = _player.GetComponentInChildren<PlayerDrainHoleSkill>(true);
    }

    string MakeKey(int idx)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(idx).Append(ActionGlyph.IsPad ? 'p' : 'k');
        foreach (Row r in _rows)
            sb.Append('|').Append(r.glyph).Append(':').Append(r.label);
        return sb.ToString();
    }

    float MeasureGlyph(string glyph, bool pad, TMP_FontAsset font)
    {
        var go = new GameObject("measure", typeof(RectTransform));
        go.transform.SetParent(transform, false);
        float w = ActionGlyph.Rebuild((RectTransform)go.transform, glyph, pad, GlyphHeight, font);
        Destroy(go);
        return w;
    }

    static float MeasureLabel(string text, TMP_FontAsset font)
    {
        var go = new GameObject("measure", typeof(RectTransform), typeof(TextMeshProUGUI));
        var t = go.GetComponent<TextMeshProUGUI>();
        UiTheme.StyleBody(t, UiTheme.TextBody, bold: true);
        if (font != null) t.font = font;
        t.fontSize = LabelSize;
        float w = t.GetPreferredValues(text).x;
        Destroy(go);
        return w;
    }

    void Hide()
    {
        if (_root != null && _root.gameObject.activeSelf)
            _root.gameObject.SetActive(false);
    }

    /// <summary>ホットバーの真ん中（見えている枠の左右の中点）の上に固定で置く。選んだ枠には付いていかない。</summary>
    void PlaceAtCenter(RectTransform slot)
    {
        Transform bar = slot.parent;
        float minX = float.MaxValue, maxX = float.MinValue;
        for (int i = 0; i < 10; i++)
        {
            RectTransform s = _hud.GetSlotRoot(i);
            if (s == null || s.parent != bar || !s.gameObject.activeSelf)
                continue;
            float x = s.anchoredPosition.x;
            minX = Mathf.Min(minX, x);
            maxX = Mathf.Max(maxX, x);
        }
        if (minX > maxX)
            return;
        float slotH = slot.rect.height > 1f ? slot.rect.height : 100f;
        // 枠の上端＋選んだ枠が持ち上がる分（38）＋すき間
        float baseY = BaseY(slot) + slotH * (1f - slot.pivot.y) + 38f + 14f;
        _root.anchoredPosition = new Vector2((minX + maxX) * 0.5f, baseY);
    }

    float _baseY = float.NaN;
    float BaseY(RectTransform slot)
    {
        // 持ち上がる動きで揺れないよう、選ばれていない枠の高さを使う
        for (int i = 0; i < 10; i++)
        {
            RectTransform s = _hud.GetSlotRoot(i);
            if (s != null && s.parent == slot.parent && s.gameObject.activeSelf && i != PlayerItemHotbarHud.SelectedIndex)
            {
                _baseY = s.anchoredPosition.y;
                return _baseY;
            }
        }
        return float.IsNaN(_baseY) ? slot.anchoredPosition.y : _baseY;
    }

    void Rebuild(RectTransform slot, string key)
    {
        _lastKey = key;
        if (_root != null)
            Destroy(_root.gameObject);
        _rowGroups.Clear();

        var rootGo = new GameObject("ContextPrompt", typeof(RectTransform));
        _root = (RectTransform)rootGo.transform;
        _root.SetParent(slot.parent, false);
        _root.anchorMin = slot.anchorMin;
        _root.anchorMax = slot.anchorMax;
        _root.pivot = new Vector2(0.5f, 0f);
        _root.sizeDelta = Vector2.zero;
        _root.SetAsLastSibling();

        bool pad = ActionGlyph.IsPad;
        TMP_FontAsset font = UiTheme.FontBodyBold;
        const float ItemGap = 12f;

        // 横に並べる。まず各項目を作って幅を測り、全体を真ん中にそろえる
        var items = new List<RectTransform>();
        float totalW = 0f;
        for (int i = 0; i < _rows.Count; i++)
        {
            Row r = _rows[i];
            var itemGo = new GameObject("Item_" + i, typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
            var item = (RectTransform)itemGo.transform;
            item.SetParent(_root, false);
            item.anchorMin = item.anchorMax = new Vector2(0.5f, 0f);
            item.pivot = new Vector2(0.5f, 0f);
            var bg = itemGo.GetComponent<Image>();
            bg.color = UiTheme.WithAlpha(UiTheme.HudPanel, 0.72f);
            bg.raycastTarget = false;

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var lrt = (RectTransform)labelGo.transform;
            lrt.SetParent(item, false);
            var label = labelGo.GetComponent<TextMeshProUGUI>();
            UiTheme.StyleBody(label, UiTheme.TextBody, bold: true);
            if (font != null) label.font = font;
            label.fontSize = LabelSize;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.raycastTarget = false;
            label.text = r.label;
            float lw = label.GetPreferredValues(r.label).x;

            RectTransform host = ActionGlyph.EnsureHost(item, "Glyph", new Vector2(0.5f, 0.5f), Vector2.zero);
            float gw = ActionGlyph.Rebuild(host, r.glyph, pad, GlyphHeight, font);

            float w = PadX + gw + Gap + lw + PadX;
            item.sizeDelta = new Vector2(w, RowHeight);
            host.anchoredPosition = new Vector2(-w * 0.5f + PadX + gw * 0.5f, 0f);
            lrt.anchorMin = lrt.anchorMax = new Vector2(0.5f, 0.5f);
            lrt.pivot = new Vector2(0f, 0.5f);
            lrt.sizeDelta = new Vector2(lw + 4f, RowHeight);
            lrt.anchoredPosition = new Vector2(-w * 0.5f + PadX + gw + Gap, 0f);

            var cg = itemGo.GetComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            cg.interactable = false;
            cg.alpha = r.dim ? 0.38f : 1f;
            _rowGroups.Add(cg);
            items.Add(item);
            totalW += w + (i > 0 ? ItemGap : 0f);
        }

        float x = -totalW * 0.5f;
        foreach (RectTransform item in items)
        {
            float w = item.sizeDelta.x;
            item.anchoredPosition = new Vector2(x + w * 0.5f, 0f);
            x += w + ItemGap;
        }
    }
}
