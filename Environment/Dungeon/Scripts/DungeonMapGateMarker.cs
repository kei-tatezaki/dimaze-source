using System.Collections.Generic;
using DungeonGen;
using UnityEngine;

/// <summary>
/// ダンジョンマップ上に表示するマーカー種別。
/// 帰還ゲート（SceneGateway_ToGuild）は廃止済みのため扱わない。
/// </summary>
public enum DungeonMapGateKind
{
    /// <summary>階段部屋の進行ゲート（FloorAscendGateInteractable）。</summary>
    FloorAscend,
    /// <summary>鍵を持つ敵。探索済みかどうかに関わらず常に出す。</summary>
    Keyholder,
    /// <summary>宝物庫の松明を持つ石像（まだ点いていない）。石像のある部屋を開けたら出す（2026-11-16）。</summary>
    VaultStatue,
    /// <summary>点いた石像。暗い色で出す。</summary>
    VaultStatueLit,
    /// <summary>封印されし部屋（宝物庫）。宝物庫か、扉の前の部屋を開けたら出す（2026-11-16）。</summary>
    SealedVault,
}

public readonly struct DungeonMapGateMarker
{
    public readonly Vector3 worldPosition;
    public readonly DungeonMapGateKind kind;

    public DungeonMapGateMarker(Vector3 worldPosition, DungeonMapGateKind kind)
    {
        this.worldPosition = worldPosition;
        this.kind = kind;
    }
}

public static class DungeonMapGateCollector
{
    public static void Collect(
        IReadOnlyList<DungeonModule> modules,
        int depth,
        DungeonMapExplorationState exploration,
        List<DungeonMapGateMarker> outMarkers)
    {
        outMarkers.Clear();

        CollectFloorGateMarkers(modules, depth, exploration, outMarkers);
        if (ShowVaultMarkers)
            CollectVaultMarkers(modules, depth, exploration, outMarkers);
        CollectKeyholderMarker(outMarkers);
    }

    /// <summary>石像・宝物庫の印を出す。false で前の動き。</summary>
    public static bool ShowVaultMarkers = true;

    static void CollectVaultMarkers(
        IReadOnlyList<DungeonModule> modules,
        int depth,
        DungeonMapExplorationState exploration,
        List<DungeonMapGateMarker> outMarkers)
    {
        if (modules == null || modules.Count == 0 || exploration == null)
            return;

        // 石像: 石像が立っている部屋を開けたら出す
        IReadOnlyList<VaultTorch> torches = VaultTorch.Live;
        if (torches != null)
        {
            for (int i = 0; i < torches.Count; i++)
            {
                VaultTorch torch = torches[i];
                if (torch == null || !torch.isActiveAndEnabled)
                    continue;
                Vector3 p = torch.transform.position;
                if (!IsPointInExploredModule(p, modules, depth, exploration))
                    continue;
                p.y = 0f;
                outMarkers.Add(new DungeonMapGateMarker(p, torch.IsLit ? DungeonMapGateKind.VaultStatueLit : DungeonMapGateKind.VaultStatue));
            }
        }

        // 宝物庫: 宝物庫そのものか、扉の外（通路・手前の部屋）を開けたら出す
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || module.kind != ModuleKind.Vault)
                continue;
            DungeonTreasureVault vault = module.GetComponentInChildren<DungeonTreasureVault>(true);
            Vector3 mark = module.transform.position;
            bool seen = exploration.IsExplored(module, depth, modules);
            if (vault != null && vault.Door != null)
            {
                Transform door = vault.Door.transform;
                mark = door.position;
                if (!seen)
                {
                    Vector3 fwd = door.forward; fwd.y = 0f;
                    if (fwd.sqrMagnitude > 1e-4f)
                    {
                        fwd.Normalize();
                        seen = IsPointInExploredModule(door.position + fwd * 7f, modules, depth, exploration)
                            || IsPointInExploredModule(door.position + fwd * 10f, modules, depth, exploration);
                    }
                }
            }
            if (!seen)
                continue;
            mark.y = 0f;
            outMarkers.Add(new DungeonMapGateMarker(mark, DungeonMapGateKind.SealedVault));
        }
    }

    static bool IsPointInExploredModule(Vector3 p, IReadOnlyList<DungeonModule> modules, int depth, DungeonMapExplorationState exploration)
    {
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule m = modules[i];
            if (m != null && m.ContainsWorldPositionXZ(p) && exploration.IsExplored(m, depth, modules))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 生存中の鍵持ちを 1 件だけ出す。
    ///
    /// 他のマーカーと違い<b>探索済み判定を通さない</b>。
    /// 「どこへ行けばいいかは分かるが、どう行くかは分からない」を成立させるのが目的なので、
    /// 未踏の部屋にいても位置を見せる。倒すと Active が null になり、自然に消える。
    /// </summary>
    static void CollectKeyholderMarker(List<DungeonMapGateMarker> outMarkers)
    {
        // 鍵の祭壇（10/16）。鍵持ちの敵と同じ鍵の印で、取られるまで出す
        DungeonKeyAltar altar = DungeonKeyAltar.Active;
        if (altar != null && altar.isActiveAndEnabled && !altar.IsTaken)
        {
            Vector3 altarPos = altar.transform.position;
            altarPos.y = 0f;
            outMarkers.Add(new DungeonMapGateMarker(altarPos, DungeonMapGateKind.Keyholder));
            return;
        }

        DungeonKeyholder keyholder = DungeonKeyholder.Active;
        if (keyholder == null || !keyholder.isActiveAndEnabled)
            return;

        Vector3 position = keyholder.MapPosition;
        position.y = 0f;
        outMarkers.Add(new DungeonMapGateMarker(position, DungeonMapGateKind.Keyholder));
    }

    static void CollectFloorGateMarkers(
        IReadOnlyList<DungeonModule> modules,
        int depth,
        DungeonMapExplorationState exploration,
        List<DungeonMapGateMarker> outMarkers)
    {
        if (modules == null || modules.Count == 0 || exploration == null)
            return;

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || module.kind != ModuleKind.Stair || !exploration.IsExplored(module, depth, modules))
                continue;

            FloorAscendGateInteractable ascend = module.GetComponentInChildren<FloorAscendGateInteractable>(true);
            if (ascend == null || !ascend.isActiveAndEnabled)
                continue;

            outMarkers.Add(new DungeonMapGateMarker(
                ResolveInteractableMapPosition(ascend.transform),
                DungeonMapGateKind.FloorAscend));
        }
    }

    static Vector3 ResolveInteractableMapPosition(Transform source)
    {
        Vector3 position = source != null ? source.position : Vector3.zero;
        position.y = 0f;
        return position;
    }
}
