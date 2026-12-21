using UnityEngine;

/// <summary>E で開き、同じ一覧 UI 内でサブ操作を選ぶ <see cref="IWorldInteractable"/>。</summary>
public interface IWorldInteractableSubMenu : IWorldInteractable
{
    int SubActionCount { get; }
    string GetSubActionLabel(int index);
    bool IsSubActionBack(int index);
    bool TryExecuteSubAction(Transform player, int index);
}
