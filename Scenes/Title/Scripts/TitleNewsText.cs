using TMPro;
using UnityEngine;

/// <summary>
/// タイトル右側の文言。GameStrings のキーを持ち、言語を切り替えたら <see cref="TitleNewsPanel"/> が差し替える。
/// fitWidth を入れると、その枠の横幅を文字の幅に合わせる（アイコンの名前札用）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TMP_Text))]
public class TitleNewsText : MonoBehaviour
{
    public string key;
    [Tooltip("文字の幅に合わせて横幅を変える枠。空なら何もしない")]
    public RectTransform fitWidth;
    public float fitPadding = 30f;

    public void Apply()
    {
        var t = GetComponent<TMP_Text>();
        if (t == null || string.IsNullOrEmpty(key))
            return;
        t.text = GameStrings.Get(key);
        if (fitWidth != null)
            fitWidth.sizeDelta = new Vector2(t.GetPreferredValues(t.text).x + fitPadding, fitWidth.sizeDelta.y);
    }
}
