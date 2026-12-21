using UnityEngine;

/// <summary>
/// ドレインバイト: この敵がプレイヤーに与えたダメージ分だけ、自分の体力を回復する。
///
/// 回復量は「与えようとしたダメージ」ではなく **相手の HP が実際に減った量**。
/// 防御・軽減で減った分まで吸うと、硬い相手に噛みつくほど得をする逆転した挙動になる。
///
/// **吸えたときだけ**エフェクトを出す。空振りや吸収で光ると、
/// 効いていないのに効いた顔をすることになって、吸収した手応えが嘘になる。
/// （吸収で弾かれた接触は <see cref="MeleeDamageHitbox.EnemyHitPlayer"/> 自体が飛ばない）
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyDrainOnHit : MonoBehaviour
{
    [Header("吸収")]
    [Tooltip("与えたダメージのうち、何割を自分の回復に回すか。1 で全部。")]
    [SerializeField, Range(0f, 2f)] float drainRatio = 1f;
    [Tooltip("1回のヒットで回復できる上限。0 で無制限。")]
    [SerializeField, Min(0f)] float maxHealPerHit;
    [Tooltip("満タンでも吸収エフェクトを出すか。OFF なら回復の余地があるときだけ出す。")]
    [SerializeField] bool showEffectWhenFull = true;

    [Header("エフェクト")]
    [SerializeField] DrainAbsorbVfx absorbVfxPrefab;
    [Tooltip("吸収の始点の高さ（相手の足元から）。")]
    [SerializeField] float fromHeight = 1.1f;
    [Tooltip("吸収の終点の高さ（自分の足元から）。蜘蛛は背が低いので低め。")]
    [SerializeField] float toHeight = 0.9f;

    [Header("参照（空なら自動取得）")]
    [SerializeField] Health selfHealth;

    void Awake()
    {
        if (selfHealth == null)
            selfHealth = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
    }

    void OnEnable() => MeleeDamageHitbox.EnemyHitPlayer += OnEnemyHitPlayer;
    void OnDisable() => MeleeDamageHitbox.EnemyHitPlayer -= OnEnemyHitPlayer;

    void OnEnemyHitPlayer(Transform attacker, Health victim, float dealt)
    {
        // 他の敵が殴ったぶんまで吸わないよう、自分の攻撃かを確かめる
        if (attacker == null || victim == null || dealt <= 0f)
            return;
        if (attacker != transform && !attacker.IsChildOf(transform))
            return;
        if (selfHealth == null || selfHealth.IsDead)
            return;

        float heal = dealt * drainRatio;
        if (maxHealPerHit > 0f)
            heal = Mathf.Min(heal, maxHealPerHit);

        bool hasRoom = selfHealth.CurrentHealth < selfHealth.maxHealth - 0.01f;
        if (heal > 0f && hasRoom)
            selfHealth.Heal(heal);

        if (absorbVfxPrefab == null)
            return;
        if (!hasRoom && !showEffectWhenFull)
            return;

        DrainAbsorbVfx.Play(
            absorbVfxPrefab,
            victim.transform.position + Vector3.up * fromHeight,
            transform,
            Vector3.up * toHeight);
    }
}
