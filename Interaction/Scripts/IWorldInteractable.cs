using System.Collections.Generic;
using UnityEngine;

/// <summary>プレイヤーが E で実行できるワールド上の対象。</summary>
public interface IWorldInteractable
{
    bool IsAvailable(Transform player);
    string GetDisplayLabel();
    Sprite GetDisplayIcon();
    float GetDistanceSqr(Transform player);
    bool TryExecute(Transform player);
}

/// <summary>シーン内の <see cref="IWorldInteractable"/> を集約する。</summary>
public static class WorldInteractableRegistry
{
    static readonly List<IWorldInteractable> Entries = new();

    public static IReadOnlyList<IWorldInteractable> All => Entries;

    public static void Register(IWorldInteractable interactable)
    {
        if (interactable == null || Entries.Contains(interactable))
            return;

        Entries.Add(interactable);
    }

    public static void Unregister(IWorldInteractable interactable)
    {
        if (interactable == null)
            return;

        Entries.Remove(interactable);
    }
}
