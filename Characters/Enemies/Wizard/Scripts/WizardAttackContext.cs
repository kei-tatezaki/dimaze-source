using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Wizard 呪文モジュール共通の実行コンテキスト。WizardCombatAI が組み立てて各呪文に渡す。
/// Treant / AngryMushroom と同じ形。
/// </summary>
public sealed class WizardAttackContext
{
    public Transform Self;
    public NavMeshAgent Agent;
    public Health Health;
    public EnemyCombatVitality Vitality;
    public Animator Animator;
    public Transform CastOrigin;
    public float AngularSpeed = 720f;
    public string PlayerTag = "Player";

    Transform _playerCache;

    public Transform FindPlayer()
    {
        if (_playerCache != null)
            return _playerCache;

        GameObject go = GameObject.FindGameObjectWithTag(PlayerTag);
        if (go != null)
            _playerCache = go.transform;
        return _playerCache;
    }

    /// <summary>呪文の発射位置。CastOrigin 未設定なら胸元あたりで代用。</summary>
    public Vector3 ResolveCastPosition()
    {
        if (CastOrigin != null)
            return CastOrigin.position;
        return Self.position + Vector3.up * 1.3f + Self.forward * 0.4f;
    }

    public float PlanarDistance(Vector3 world)
    {
        Vector3 d = world - Self.position;
        d.y = 0f;
        return d.magnitude;
    }

    public void StopForAttack()
    {
        if (Agent == null || !Agent.isActiveAndEnabled || !Agent.isOnNavMesh)
            return;
        Agent.isStopped = true;
        Agent.ResetPath();
    }

    public void FaceTarget(Vector3 worldPos)
    {
        Vector3 to = worldPos - Self.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-6f)
            return;

        Quaternion target = Quaternion.LookRotation(to.normalized, Vector3.up);
        Self.rotation = Quaternion.RotateTowards(Self.rotation, target, AngularSpeed * Time.deltaTime);
    }

    public void FaceTargetImmediate(Vector3 worldPos)
    {
        Vector3 to = worldPos - Self.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-6f)
            return;

        Self.rotation = Quaternion.LookRotation(to.normalized, Vector3.up);
    }

    /// <summary>
    /// 詠唱を中断すべきか。weight 1 の想定なので、プレイヤーの剣ヒットスタンでここが true になり
    /// 詠唱が潰れる（＝近づいて殴れば止まる、という設計上の約束）。
    /// </summary>
    public bool IsInterrupted =>
        EnemyCombatStateGuards.IsHierarchyDownedOrStunned(Self)
        || (Health != null && Health.IsDead);

    public float GetPlanarFacingDeltaDegrees(Vector3 worldPos)
    {
        Vector3 to = worldPos - Self.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-6f)
            return 0f;

        return Vector3.Angle(Self.forward, to.normalized);
    }

    public bool IsFacing(Vector3 worldPos, float maxDeltaDegrees) =>
        GetPlanarFacingDeltaDegrees(worldPos) <= maxDeltaDegrees;

    /// <summary>攻撃力。プロファイル未設定でも呪文が 0 ダメージにならないようフォールバックを持つ。</summary>
    public float ResolveAttackDamage(float fallback)
    {
        if (Vitality != null)
            return Vitality.Attack;
        return fallback;
    }

    /// <summary>
    /// 呪文のダメージ。Magic ステータスは廃止したので Attack のみを見る。
    /// 杖は殴らない武器なので、杖の weaponPower はそのまま呪文の威力を意味する。
    /// </summary>
    public float ResolveSpellDamage(float fallback) => ResolveAttackDamage(fallback);
}
