using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// インベントリスロット（Slot0〜）のドロップ先。
/// 現時点では「スロットに必ず付いている」ことを保証するための土台（挙動は最小）。
/// </summary>
public class InventorySlotDropTarget : MonoBehaviour, IDropHandler
{
    // ドラッグ＆ドロップは廃止し、クリック移動に一本化した。互換のため残すが何もしない。
    public void OnDrop(PointerEventData eventData)
    {
        DragRuntimeState.Clear();
    }
}

