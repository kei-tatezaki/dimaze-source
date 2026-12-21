using UnityEngine;

public enum SoulEquipSlot
{
    Head,
    Chest,
    Waist,
    Shoulder_L,
    Shoulder_R,
    Hand_L,
    Hand_R,
    Arm_L,
    Arm_R,
    Extra1,
    Extra2
}

/// <summary>
/// プレイヤーの骨の好きな場所に空のオブジェクトを作り、これをアタッチしてスロット（Headなど）を決定します。
/// </summary>
public class SoulEquipSocket : MonoBehaviour
{
    [Tooltip("このソケットの部位")]
    public SoulEquipSlot slot;
}
