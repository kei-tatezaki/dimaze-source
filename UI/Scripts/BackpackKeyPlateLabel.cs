using TMPro;
using UnityEngine;

/// <summary>
/// バックパックの絵（<c>BackpackBadge_Brass</c>）の下にある真鍮プレートに、
/// 「持ち物を開く」ボタンの名前を載せる。
///
/// <para>
/// 以前はプレートに「TAB」が絵として焼き込まれていて、パッドで遊んでも TAB のままだった。
/// 2026-09-15 に絵から文字を消し（元絵は <c>_ClaudeBackup/2026-09-15_backpack_badge/</c>）、ここで描くようにした。
/// </para>
///
/// <para>
/// 文字は Player/OpenInventory の実際の割り当てから引く。キーボードなら TAB、パッドなら LT
/// （表記は <see cref="GamepadGlyphStyle"/> に従う）。キー設定で割り当てを変えても嘘にならない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class BackpackKeyPlateLabel : MonoBehaviour
{
    [Tooltip("プレートの位置。絵（256px 四方）に対する割合。絵を差し替えたらここを合わせる。")]
    [SerializeField] Vector2 plateAnchorMin = new Vector2(90f / 256f, 1f - 226f / 256f);
    [SerializeField] Vector2 plateAnchorMax = new Vector2(167f / 256f, 1f - 200f / 256f);

    [Tooltip("文字色。元の焼き込み文字に合わせた焦げ茶。")]
    [SerializeField] Color textColor = new Color(0.12f, 0.10f, 0.08f, 1f);

    [Tooltip("ボタン名を引くアクション。")]
    [SerializeField] string actionPath = "Player/OpenInventory";

    const string LabelName = "KeyPlateLabel";

    TextMeshProUGUI label;

    void OnEnable()
    {
        EnsureLabel();
        Refresh();
        GameSettings.InteractionInputDeviceChanged += HandleDeviceChanged;
        InputRebindRow.BindingsChanged += Refresh;
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= HandleDeviceChanged;
        InputRebindRow.BindingsChanged -= Refresh;
    }

    void HandleDeviceChanged(GameSettings.InteractionInputDevice _) => Refresh();

    void EnsureLabel()
    {
        if (label != null)
            return;

        Transform found = transform.Find(LabelName);
        if (found != null)
            label = found.GetComponent<TextMeshProUGUI>();

        if (label == null)
        {
            var go = new GameObject(LabelName, typeof(RectTransform));
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(transform, false);
            label = go.AddComponent<TextMeshProUGUI>();
        }

        var rt = label.rectTransform;
        rt.anchorMin = plateAnchorMin;
        rt.anchorMax = plateAnchorMax;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
        rt.SetAsLastSibling();

        if (UiTheme.FontNumeric != null)
            label.font = UiTheme.FontNumeric;
        label.color = textColor;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.enableAutoSizing = true;
        label.fontSizeMin = 6f;
        label.fontSizeMax = 40f;
        label.fontStyle = FontStyles.Bold;
        label.margin = new Vector4(2f, 0f, 2f, 0f);
        label.raycastTarget = false;
    }

    /// <summary>今のデバイスと割り当てで文字を貼り直す。</summary>
    public void Refresh()
    {
        if (label == null)
            return;

        bool pad = ActionGlyph.IsPad;
        string key = ActionGlyph.ResolveGlyphKey(actionPath, pad, pad ? "LT" : "Tab");
        string text = pad ? InputGlyphVisuals.ResolveDisplayText(key, true) : key;
        text = string.IsNullOrEmpty(text) ? string.Empty : text.ToUpperInvariant();

        if (label.text != text)
            label.text = text;
    }
}
