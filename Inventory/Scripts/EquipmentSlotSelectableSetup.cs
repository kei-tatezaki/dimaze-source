using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 装備枠をパッドで選択できるようにする共通セットアップ。
/// Selectable が無い枠（体装備枠）には見た目を変えない Button を足し、
/// 「今ここ」枠（UiGamepadSelectionFeedback）も付ける。
/// </summary>
public static class EquipmentSlotSelectableSetup
{
    /// <param name="equipIndex">装備スロット index（0=武器, 1〜4=体, 5=左手）。</param>
    public static void Ensure(GameObject slot, int equipIndex)
    {
        Ensure(slot);

        if (slot == null)
            return;

        EquipmentSlotInfoHover hover = slot.GetComponent<EquipmentSlotInfoHover>();
        if (hover == null)
            hover = slot.AddComponent<EquipmentSlotInfoHover>();

        hover.Setup(equipIndex);
    }

    public static void Ensure(GameObject slot)
    {
        if (slot == null)
            return;

        Selectable selectable = slot.GetComponent<Selectable>();
        if (selectable == null)
        {
            Button button = slot.AddComponent<Button>();
            // 既存のスプライト表示を変えないよう、トランジションは切る。
            button.transition = Selectable.Transition.None;
            button.targetGraphic = slot.GetComponent<Image>();
            selectable = button;
        }

        Navigation nav = selectable.navigation;
        if (nav.mode == Navigation.Mode.None)
        {
            nav.mode = Navigation.Mode.Automatic;
            selectable.navigation = nav;
        }

        UiGamepadSelectionFeedback feedback = slot.GetComponent<UiGamepadSelectionFeedback>();
        if (feedback == null)
            feedback = slot.AddComponent<UiGamepadSelectionFeedback>();

        // 装備枠は localScale が 0.3 前後なので、そのままだと線が 1px 未満になって
        // 端の 1 本しか見えない。実スケールを打ち消し、枠の内側に引き直す。
        feedback.ConfigureOutlineScaleCompensated(screenPadding: -3f, screenThickness: 3f);
    }

    /// <summary>
    /// Button.onClick へ二重登録しない形でクリック処理を繋ぐ。
    /// Prefab の Inspector 側に同じメソッドが登録済みなら何もしない
    /// （RemoveListener では persistent call を消せず、1 クリックで 2 回走ってしまうため）。
    /// </summary>
    public static void BindClickOnce(GameObject slot, UnityEngine.Events.UnityAction handler, string methodName)
    {
        if (slot == null || handler == null)
            return;

        Button button = slot.GetComponent<Button>();
        if (button == null)
            return;

        if (HasPersistentCall(button, methodName))
            return;

        button.onClick.RemoveListener(handler);
        button.onClick.AddListener(handler);
    }

    static bool HasPersistentCall(Button button, string methodName)
    {
        int count = button.onClick.GetPersistentEventCount();
        for (int i = 0; i < count; i++)
        {
            if (button.onClick.GetPersistentTarget(i) == null)
                continue;

            if (string.Equals(button.onClick.GetPersistentMethodName(i), methodName, System.StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
