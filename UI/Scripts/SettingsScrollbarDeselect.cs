using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// つまみを離したあと EventSystem の選択がバーに残ると、色が「選択中」のまま戻らず、
/// パッドに持ち替えたときに焦点がバーから始まる。離したら選択を外す。
/// </summary>
[DisallowMultipleComponent]
public sealed class SettingsScrollbarDeselect : MonoBehaviour, IPointerUpHandler, IEndDragHandler
{
    public void OnPointerUp(PointerEventData eventData) => Deselect();

    public void OnEndDrag(PointerEventData eventData) => Deselect();

    void Deselect()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem != null && eventSystem.currentSelectedGameObject == gameObject)
            eventSystem.SetSelectedGameObject(null);
    }
}
