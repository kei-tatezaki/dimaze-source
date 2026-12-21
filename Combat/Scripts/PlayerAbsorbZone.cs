using UnityEngine;

/// <summary>
/// 吸収判定の危険範囲。プレイヤーに付けた <see cref="BoxCollider"/> の bounds が判定の唯一の基準。
/// </summary>
[DisallowMultipleComponent]
public class PlayerAbsorbZone : MonoBehaviour
{
    [SerializeField]
    [Tooltip("必須。プレイヤーに付けた Box Collider（Trigger 推奨）。未設定なら子の BoxCollider を自動検索。")]
    BoxCollider dangerZoneBox;

    static PlayerAbsorbZone s_playerZone;

    public static PlayerAbsorbZone PlayerZone => s_playerZone;

    public BoxCollider DangerZoneBox => dangerZoneBox;

    public bool IsConfigured => dangerZoneBox != null;

    void Awake()
    {
        TryResolveBoxCollider();
    }

    void OnEnable()
    {
        if (HasPlayerContext())
            s_playerZone = this;

        ValidateBox();
    }

    void OnDisable()
    {
        if (s_playerZone == this)
            s_playerZone = null;
    }

    bool HasPlayerContext()
    {
        return GetComponent<Health>() != null
            || GetComponent<CharacterController>() != null
            || GetComponent<PlayerDodgeController>() != null
            || GetComponentInParent<Health>(true) != null;
    }

    void OnValidate()
    {
        if (dangerZoneBox == null)
            TryResolveBoxCollider();
    }

    void TryResolveBoxCollider()
    {
        if (dangerZoneBox != null)
            return;

        BoxCollider[] boxes = GetComponentsInChildren<BoxCollider>(true);
        for (int i = 0; i < boxes.Length; i++)
        {
            if (boxes[i].isTrigger)
            {
                dangerZoneBox = boxes[i];
                return;
            }
        }

        if (boxes.Length > 0)
            dangerZoneBox = boxes[0];
    }

    void ValidateBox()
    {
        if (dangerZoneBox != null)
            return;

        Debug.LogError(
            $"[PlayerAbsorbZone] {name}: Box Collider が未設定です。プレイヤーに付けた Box Collider を Danger Zone Box に割り当ててください。",
            this);
    }

    public bool TryGetDangerBoxBounds(out Bounds bounds)
    {
        bounds = default;
        if (dangerZoneBox == null || !dangerZoneBox.enabled)
            return false;

        bounds = dangerZoneBox.bounds;
        return bounds.size.sqrMagnitude > 0f;
    }

    public static bool TryResolveFromHealth(Health health, out PlayerAbsorbZone zone)
    {
        zone = null;
        if (health == null)
            return false;

        zone = health.GetComponentOrNull<PlayerAbsorbZone>()
            ?? health.GetComponentInParent<PlayerAbsorbZone>(true);
        if (zone == null)
            return false;

        zone.TryResolveBoxCollider();
        return zone.IsConfigured;
    }

    /// <summary>吸収判定専用の危険範囲コライダー。罠ダメージ等の本体判定には使わない。</summary>
    public static bool IsDangerZoneCollider(Collider collider)
    {
        if (collider == null)
            return false;

        PlayerAbsorbZone zone = collider.GetComponentOrNull<PlayerAbsorbZone>()
            ?? collider.GetComponentInParent<PlayerAbsorbZone>(true);
        if (zone == null || zone.DangerZoneBox == null)
            return false;

        return zone.DangerZoneBox == collider;
    }
}
