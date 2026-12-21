using UnityEngine;

/// <summary>
/// 剣ヒットボックスの接触を SimpleSwordAttack へ中継する。
/// ヒット確定時はプレイヤーへ剣の反動（弾かれ）を与える。
/// 同一スイング内の多重ヒット防止は <see cref="SimpleSwordAttack"/> 側の ID 管理に任せる。
/// </summary>
public class SwordHitboxRelay : MonoBehaviour
{
    [Tooltip("ヒット時にプレイヤーが弾かれる初速（m/s）。10f/s の減速で止まる。0 で無効。")]
    [SerializeField, Min(0f)] float recoilSpeed = 1.2f;

    SimpleSwordAttack owner;
    SimplePlayerController playerController;
    CompanionEnemyBodySeparation companionSeparation;

    public void Initialize(SimpleSwordAttack attackOwner)
    {
        owner = attackOwner;
        playerController = attackOwner.GetComponentOrNull<SimplePlayerController>()
                        ?? attackOwner.GetComponentInParent<SimplePlayerController>();
        companionSeparation = attackOwner.GetComponentOrNull<CompanionEnemyBodySeparation>()
                              ?? attackOwner.GetComponentInChildren<CompanionEnemyBodySeparation>(true);
    }

    /// <summary>スイング終了時の互換フック（旧 HurtBody 無効化は廃止）。</summary>
    public void ReleaseSuppressedHurtVolumes() { }

    /// <summary>範囲攻撃判定（コライダー非使用）から命中時の弾かれを再現するための公開フック。</summary>
    public void ApplyRecoilFromEnemyCenter(Vector3 enemyCenter)
    {
        if (recoilSpeed > 0f)
            ApplyRecoilAwayFromEnemy(enemyCenter);
    }

    void OnTriggerEnter(Collider other)
    {
        if (owner == null || other == null)
            return;

        if (!owner.NotifySwordHit(other))
            return;

        if (recoilSpeed > 0f)
            ApplyRecoilAwayFromEnemy(other.bounds.center);
    }

    void ApplyRecoilAwayFromEnemy(Vector3 enemyCenter)
    {
        if (owner == null)
            return;

        Transform recoilRoot = owner.transform.root;
        Vector3 dir = recoilRoot.position - enemyCenter;
        dir.y = 0f;

        if (dir.sqrMagnitude < 0.001f)
            dir = -recoilRoot.forward;
        else
            dir.Normalize();

        if (companionSeparation != null)
        {
            companionSeparation.ApplySwordRecoil(dir, recoilSpeed);
            return;
        }

        if (playerController == null)
            return;

        playerController.ApplySwordHitRecoil(dir, recoilSpeed);
    }
}
