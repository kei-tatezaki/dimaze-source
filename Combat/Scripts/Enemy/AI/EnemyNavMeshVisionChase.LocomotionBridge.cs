using UnityEngine;

/// <summary>
/// <see cref="EnemyNavMeshVisionChase"/> のロコモーション API（本体ファイルとの取りこぼし防止）。
/// </summary>
public partial class EnemyNavMeshVisionChase
{
    /// <summary>
    /// <see cref="EnemyController.UpdateChaseAnimator"/> と二重に Speed/Move を触らないための判定。
    /// </summary>
    public bool OwnsLocomotionParametersFromNavDriver =>
        isActiveAndEnabled
        && driveLocomotionAnimator
        && locomotionAnimator != null
        && locomotionAnimator.isActiveAndEnabled;
}
