using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 装備枠のホバー／パッド選択で、バックパックのスロットと同じ説明を情報欄へ出す。
/// あわせて右クリック（パッドは Y）でコンテキストメニューを開く。
/// </summary>
[DisallowMultipleComponent]
public sealed class EquipmentSlotInfoHover : MonoBehaviour,
    IPointerEnterHandler,
    ISelectHandler,
    IPointerDownHandler
{
    /// <summary>装備スロット index（0=武器, 1〜4=体, 5=左手）。</summary>
    public int equipIndex = -1;

    public void Setup(int index) => equipIndex = index;

    public void OnPointerEnter(PointerEventData eventData)
    {
        // キーマウはカーソル位置で更新。パッドの Selection は EventSystem 側に任せる。
        if (InputDevicePreference.UsesGamepadInput() && UiInputMode.IsSelectionMode)
            return;

        ShowInfo();
    }

    public void OnSelect(BaseEventData eventData) => ShowInfo();

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData == null || eventData.dragging)
            return;

        if (eventData.button != PointerEventData.InputButton.Right)
            return;

        if (equipIndex < 0 || ItemBoxUI.instance == null)
            return;

        ItemBoxUI.instance.ShowEquipmentSlotContextMenu(equipIndex, eventData.position);
        eventData.Use();
    }

    void ShowInfo()
    {
        if (equipIndex < 0)
            return;

        ItemBoxUI.instance?.ShowEquipmentSlotInfo(equipIndex);
    }
}
