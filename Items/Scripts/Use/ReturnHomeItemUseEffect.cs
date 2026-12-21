using UnityEngine;

[CreateAssetMenu(fileName = "Effect_ReturnHome", menuName = "Items/Use Effects/Return Home")]
public sealed class ReturnHomeItemUseEffect : ItemUseEffect
{
    public override bool CanExecute(in ItemUseContext context, out string failReason) =>
        ReturnHomeItemUseLogic.CanExecute(context.Item, out failReason);

    public override bool Execute(in ItemUseContext context, out string failReason) =>
        ReturnHomeItemUseLogic.Execute(context.Item, out failReason);
}

/// <summary>帰還スクロール（廃止）。</summary>
public static class ReturnHomeItemUseLogic
{
    public static bool CanExecute(ItemData item, out string failReason)
    {
        failReason = GameStrings.Get("error.cannot_use_item");
        return false;
    }

    public static bool Execute(ItemData item, out string failReason) =>
        CanExecute(item, out failReason);
}
