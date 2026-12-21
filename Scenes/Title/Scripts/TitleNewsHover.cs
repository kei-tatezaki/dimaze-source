using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// タイトル右側のボタン用。マウスが乗っている／パッドで選んでいる間だけ色・大きさを変え、名前などを出す。
/// 拡大は scaleTarget のピボットを中心に効くので、押せる部品のピボットは中央にしておく
/// （左上ピボットだと右下へ膨らんで隣の UI に被る。2026-10-13）。
/// </summary>
[DisallowMultipleComponent]
public class TitleNewsHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler, IUiHoverVisualOwner
{
    public Graphic target;
    public Color normal = Color.white;
    public Color hot = Color.white;
    public GameObject showWhenHot;
    public RectTransform scaleTarget;
    public float hotScale = 1f;

    bool _pointer;
    bool _selected;

    public void OnPointerEnter(PointerEventData eventData) { _pointer = true; Apply(); }
    public void OnPointerExit(PointerEventData eventData) { _pointer = false; Apply(); }
    public void OnSelect(BaseEventData eventData) { _selected = true; Apply(); }
    public void OnDeselect(BaseEventData eventData) { _selected = false; Apply(); }

    void OnDisable()
    {
        _pointer = false;
        _selected = false;
        Apply();
    }

    void Apply()
    {
        bool h = _pointer || _selected;
        if (target != null) target.color = h ? hot : normal;
        if (showWhenHot != null) showWhenHot.SetActive(h);
        if (scaleTarget != null) scaleTarget.localScale = Vector3.one * (h ? hotScale : 1f);
    }
}
