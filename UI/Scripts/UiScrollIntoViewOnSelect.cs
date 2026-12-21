using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// パッドで焦点が乗ったとき、その要素が見えるところまでスクロールを寄せる。
///
/// <para>
/// リストの中を選択式で降りていくと、**選ばれている物が画面の外に出る。**
/// 枠は付いているのに見えないので、押している側からは反応が消えたように見える。
/// <c>SettingsRowNav</c> が同じことを自前でやっていたが、あれは設定行専用だった。
/// スクロールの中に置く押せる物すべてに付けられるよう切り出してある。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class UiScrollIntoViewOnSelect : MonoBehaviour, ISelectHandler
{
    [Tooltip("上下に残す余白（px）。0 だと端にぴったり張り付いて次の行が見えない。")]
    [SerializeField] float padding = 24f;

    ScrollRect _scrollRect;

    public void OnSelect(BaseEventData eventData)
    {
        // マウスで押したときも Unity は「選択」を飛ばしてくる（PointerEventData 付き）。
        // それで寄せると、端の行をクリックしただけで一覧が少し動く（2026-10-16 ショップ）。
        // 寄せるのはパッド・キーで焦点を動かしたときだけ。
        if (eventData is PointerEventData)
            return;
        ScrollToView();
    }

    public void ScrollToView()
    {
        if (_scrollRect == null)
            _scrollRect = GetComponentInParent<ScrollRect>();

        if (_scrollRect == null)
            return;

        RectTransform content = _scrollRect.content;
        RectTransform viewport = _scrollRect.viewport != null
            ? _scrollRect.viewport
            : _scrollRect.transform as RectTransform;

        if (content == null || viewport == null || transform is not RectTransform self)
            return;

        Vector3 localPos = content.InverseTransformPoint(self.position);
        float top = localPos.y + self.rect.height * (1f - self.pivot.y) + padding;
        float bottom = localPos.y - self.rect.height * self.pivot.y - padding;

        float contentY = content.anchoredPosition.y;
        float viewTop = -contentY;
        float viewBottom = viewTop - viewport.rect.height;

        float delta = 0f;
        if (top > viewTop)
            delta = top - viewTop;
        else if (bottom < viewBottom)
            delta = bottom - viewBottom;

        if (Mathf.Approximately(delta, 0f))
            return;

        // 端を越えて動かさない。行き過ぎると、いちばん上／下の行を選んだときに
        // 中身が枠から浮いて**選んだ物の周りが空白になる。**
        float scrollable = Mathf.Max(0f, content.rect.height - viewport.rect.height);
        float target = Mathf.Clamp(contentY + delta, 0f, scrollable);

        content.anchoredPosition = new Vector2(content.anchoredPosition.x, target);
    }
}
