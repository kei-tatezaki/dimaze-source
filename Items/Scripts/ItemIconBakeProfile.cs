using UnityEngine;

/// <summary>
/// Items/Prefabs/Icons 用。Visual 子の Transform と合わせてアイコン PNG の写し方を調整する。
/// </summary>
public class ItemIconBakeProfile : MonoBehaviour
{
    [Tooltip("小さいほど大きく写る。0.1=かなり寄る / 0.5=全体")]
    [Min(0.05f)] public float zoom = 0.15f;

    [Tooltip("1=Bounds 上端（刃先）寄り / 0=中心")]
    [Range(0f, 1f)] public float tipFocus = 0.8f;

    [Tooltip("カメラの向き（度）。Scene ビューで Prefab を回しながら調整")]
    public Vector3 viewEuler = new(12f, -28f, 0f);

    [Tooltip("カメラ距離の追加オフセット")]
    [Min(0f)] public float cameraDistance = 0.55f;
}
