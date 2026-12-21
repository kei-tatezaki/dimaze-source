using UnityEngine;

/// <summary>
/// スキル1回発動分の実行コンテキスト。
/// </summary>
public readonly struct PlayerSkillEffectContext
{
    public readonly PlayerSwordQiSkill caster;
    public readonly PlayerSkillDefinition definition;
    public readonly Transform casterTransform;
    public readonly Transform launchAnchor;
    public readonly Camera aimCamera;
    public readonly UnitStats unitStats;
    public readonly Health health;
    public readonly Vector3 fireDirection;
    public readonly float resolvedDamage;
    /// <summary>長押しで注ぎ込んだ段階（1 = 普通の 1 発）。PlayerSkillDefinition.holdToChargeStacks。</summary>
    public readonly int chargeLevel;
    /// <summary>段階ぶんの大きさの倍率（見た目・当たり・着弾の輪に掛ける）。1 = そのまま。</summary>
    public readonly float chargeSizeScale;
    /// <summary>撃つ位置の上書き（溜めで頭上に掲げた魔法から撃つ）。hasMuzzleOverride が false なら効果が自分で解く。</summary>
    public readonly bool hasMuzzleOverride;
    public readonly Vector3 muzzleOverride;

    public PlayerSkillEffectContext(
        PlayerSwordQiSkill caster,
        PlayerSkillDefinition definition,
        Transform casterTransform,
        Transform launchAnchor,
        Camera aimCamera,
        UnitStats unitStats,
        Health health,
        Vector3 fireDirection,
        float resolvedDamage,
        int chargeLevel = 1,
        float chargeSizeScale = 1f,
        bool hasMuzzleOverride = false,
        Vector3 muzzleOverride = default)
    {
        this.caster = caster;
        this.definition = definition;
        this.casterTransform = casterTransform;
        this.launchAnchor = launchAnchor;
        this.aimCamera = aimCamera;
        this.unitStats = unitStats;
        this.health = health;
        this.fireDirection = fireDirection;
        this.resolvedDamage = resolvedDamage;
        this.chargeLevel = Mathf.Max(1, chargeLevel);
        this.chargeSizeScale = Mathf.Max(0.1f, chargeSizeScale);
        this.hasMuzzleOverride = hasMuzzleOverride;
        this.muzzleOverride = muzzleOverride;
    }

    /// <summary>
    /// 照準・予兆を解くぶんだけ取り出す。<b>実弾も予兆もここを通す。</b>
    /// 効果が「発射のときは全部入りの文脈、予兆のときは薄い文脈」を別々に見ると、
    /// いつか片方だけ条件が増えて予兆が嘘になる。
    /// </summary>
    /// <summary>撃つ位置の上書きがあれば、照準の解（狙う点はそのまま）を、その位置から撃つ形に直す。</summary>
    public PlayerProjectileAimSolution ApplyMuzzleOverride(in PlayerProjectileAimSolution solution)
    {
        if (!hasMuzzleOverride)
            return solution;
        Vector3 dir = solution.targetPoint - muzzleOverride;
        if (dir.sqrMagnitude < 0.25f)
            dir = solution.direction;
        return new PlayerProjectileAimSolution(muzzleOverride, solution.targetPoint, dir.normalized);
    }

    public PlayerAimPreviewContext ToAimPreviewContext() =>
        new(casterTransform, launchAnchor, aimCamera, fireDirection);
}

/// <summary>
/// スキル効果のベース。PlayerSkillDefinition.effects から順に実行される。
/// </summary>
public abstract class PlayerSkillEffect : ScriptableObject
{
    public abstract void Execute(in PlayerSkillEffectContext context);
}
