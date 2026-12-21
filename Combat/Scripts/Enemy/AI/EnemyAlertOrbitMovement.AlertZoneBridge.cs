using UnityEngine;

/// <summary>
/// <see cref="EnemyAlertOrbitMovement"/> の警戒ゾーン API（本体との取りこぼし防止）。
/// </summary>
public partial class EnemyAlertOrbitMovement
{
    /// <summary>警戒コライダーが有効に設定されているか（ゾーン無しのときはゲート系ロジックを無効化する）。</summary>
    public bool HasActiveAlertZoneCollider =>
        alertZoneCollider != null && alertZoneCollider.enabled && alertZoneCollider.gameObject.activeInHierarchy;

    public float OrbitStrafeSpeedMetersPerSecond => Mathf.Max(0f, orbitStrafeSpeed);

    public float StrafeSign => strafeSign;

    /// <summary>攻撃ボックス内でも横歩きを許可するか（TwinDriver の strict 近接ゲートと揃える）。</summary>
    public bool AllowsOrbitStrafeInsideAttackZone => allowOrbitStrafeInsideAttackZone;
}
