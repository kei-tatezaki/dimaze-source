using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 持ち物のドラッグ＆ドロップ（2026-10-08 復活）。
///
/// 中身の移動はクリック移動（<see cref="InventoryMoveMode"/> → <see cref="InventoryEquipClickRouter"/>）をそのまま使う。
/// キーマウのクリックは押した瞬間に出る（CustomUiCursor）ので、掴んだ時点で移動元はもう選ばれている。
/// 離した場所の枠を「クリックしたことにする」だけで、持ち物どうし・ホットバー・装備枠への移動／入れ替えが
/// クリック移動と同じ規則で決まる（装備できない枠なら赤く光る、など）。
/// </summary>
public static class InventoryDragDrop
{
    /// <summary>
    /// 掴んだ。2026-10-08 マイクラ風: 押した瞬間のクリックで手に持っているので、
    /// カーソルに付くアイコンは ItemBoxUI の「手に持っている物」がそのまま出す（ここでは何も出さない）。
    /// </summary>
    public static void Begin(PointerEventData eventData, string itemId)
    {
    }

    public static void Drag(PointerEventData eventData)
    {
    }

    /// <summary>離した。離した先の枠を左クリックしたことにする。</summary>
    public static void Finish(PointerEventData eventData, GameObject source)
    {
        ItemBoxUI.instance?.EndDragVisual();

        if (eventData == null || !ItemBoxUI.AllowsInventoryItemManipulation || !InventoryMoveMode.IsActive)
            return;

        GameObject under = eventData.pointerCurrentRaycast.gameObject;
        GameObject target = under != null ? ExecuteEvents.GetEventHandler<IPointerClickHandler>(under) : null;
        if (target == null)
        {
            // 枠の外で離した → 手の物を元に戻す
            InventoryMoveMode.Cancel();
            return;
        }

        // 元の枠の上で離した → クリックで選んだのと同じ（移動モードのまま）
        if (source != null && (target == source || target.transform.IsChildOf(source.transform)
            || source.transform.IsChildOf(target.transform)))
            return;

        EventSystem es = EventSystem.current;
        if (es == null)
            return;

        var click = new PointerEventData(es)
        {
            position = eventData.position,
            pressPosition = eventData.position,
            button = PointerEventData.InputButton.Left,
            clickCount = 1,
            pointerPress = target,
            rawPointerPress = under,
            pointerCurrentRaycast = eventData.pointerCurrentRaycast,
            pointerPressRaycast = eventData.pointerCurrentRaycast,
        };
        ExecuteEvents.Execute(target, click, ExecuteEvents.pointerClickHandler);
    }
}
