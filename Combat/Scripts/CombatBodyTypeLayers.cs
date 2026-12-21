using UnityEngine;

/// <summary>
/// TagManager の User Layer「BodyType」と同期。敵固体当たり（プレイヤー押し返し専用）用。
/// </summary>
public static class CombatBodyTypeLayers
{
    public const string LayerName = "BodyType";

    public static int Index => LayerMask.NameToLayer(LayerName);

    public static bool IsDefined => Index >= 0;

    public static LayerMask MaskOnly =>
        IsDefined ? (1 << Index) : default;

    public static bool GameObjectIsOnBodyTypeLayer(GameObject go)
    {
        if (go == null || !IsDefined)
            return false;
        return go.layer == Index;
    }
}
