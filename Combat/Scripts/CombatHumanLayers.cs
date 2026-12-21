using UnityEngine;

/// <summary>
/// TagManager の User Layer「Human」と同期。視界取得やマスクの共通定義。
/// </summary>
public static class CombatHumanLayers
{
    public const string LayerName = "Human";

    public static int Index => LayerMask.NameToLayer(LayerName);

    public static bool IsDefined => Index >= 0;

    /// <summary>Human レイヤーのみ。未定義時は 0（マスク無効）。</summary>
    public static LayerMask MaskOnly =>
        IsDefined ? (1 << Index) : default;

    public static bool GameObjectIsOnHumanLayer(GameObject go)
    {
        if (go == null || !IsDefined)
            return false;
        return go.layer == Index;
    }
}
