using UnityEngine;

/// <summary>
/// シーン配置プレイヤー／スポーン直後の微小落下でノックバック着地硬直に入らないよう初期化する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-80)]
public class PlayerSpawnLocomotionWarmup : MonoBehaviour
{
    [SerializeField] bool snapToGroundOnStart = true;

    void Start()
    {
        if (snapToGroundOnStart)
            PlayerSpawnUtility.SnapCharacterControllerToGround(transform);

        PlayerKnockbackController knockback = GetComponent<PlayerKnockbackController>();
        if (knockback != null)
            knockback.ResetForSpawn();

        SimplePlayerController locomotion = GetComponent<SimplePlayerController>();
        if (locomotion != null)
            locomotion.ResetGroundContactStateForSpawn();
    }
}
