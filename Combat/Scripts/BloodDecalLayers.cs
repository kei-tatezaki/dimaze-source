using UnityEngine;

/// <summary>
/// 血痕デカール用 Rendering Layer（TagManager と同期）。
/// 床・壁 = ReceiveBloodDecal (bit 4)、プレイヤー身上 = ReceivePlayerBloodDecal (bit 5)。
/// </summary>
public static class BloodDecalLayers
{
    public const int ReceiveEnvironmentBloodIndex = 4;
    public const int ReceivePlayerBloodIndex = 5;

    public const uint ReceiveEnvironmentBloodMask = 1u << ReceiveEnvironmentBloodIndex;
    public const uint ReceivePlayerBloodMask = 1u << ReceivePlayerBloodIndex;
    public const uint AllBloodDecalMask = ReceiveEnvironmentBloodMask | ReceivePlayerBloodMask;
}
