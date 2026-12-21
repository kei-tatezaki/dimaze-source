using System.Collections;
using UnityEngine;

public enum WizardAttackBand
{
    /// <summary>離れて撃つ呪文。ウィザードの基本。</summary>
    Ranged,
    /// <summary>密着されたときの緊急手段（後退つき近接、自己バフなど）。</summary>
    Melee,
}

/// <summary>
/// Wizard の呪文1つ分（射程・CD・詠唱・発射・硬直）の基底。
/// WizardCombatAI が距離帯 → CanUse / スコアで選び、Execute を流す。
///
/// 上位個体を作るときは、この派生コンポーネントを同じ GameObject に足すだけでよい。
/// AttackId は EnemySkillRewardOnDeath.stealSkills[] のキーになるので、
/// 「ジャストドッジで盗めるスキル」を紐づけたい呪文には必ず一意な ID を付けること。
/// </summary>
public abstract class WizardAttackBase : MonoBehaviour
{
    [Header("共通")]
    [Tooltip("EnemySkillRewardOnDeath.stealSkills[] のキー。ジャストドッジ強奪の紐づけに使う。")]
    [SerializeField] string attackId = "Wizard_Attack";
    [SerializeField] WizardAttackBand attackBand = WizardAttackBand.Ranged;
    [SerializeField] bool attackEnabled = true;

    [Header("射程")]
    [SerializeField, Min(0f)] float minRange;
    [SerializeField, Min(0.1f)] float maxRange = 10f;
    [Tooltip("0 なら WizardCombatAI の attackMaxFacingDeltaDegrees を使う。")]
    [SerializeField, Range(0f, 90f)] float maxFacingDeltaDegrees;

    [Header("テンポ")]
    [SerializeField, Min(0f)] float cooldownSeconds = 3f;
    [SerializeField, Min(0f)] float recoverySeconds = 0.45f;
    [Tooltip("複数候補が使えるとき、大きいほど優先。")]
    [SerializeField] int selectionPriority;

    [Header("吸収された時")]
    [Tooltip("吸収（＝スキル奪取）されたときの畳み方。\n"
        + "CancelWholeAttack: 詠唱・攻撃ごと打ち切る（単発の呪文）\n"
        + "CancelDodgedInstanceOnly: 吸収された1発だけ消す（炎の雨のような多段呪文）\n"
        + "None: 中断しない")]
    [UnityEngine.Serialization.FormerlySerializedAs("justDodgeCancelMode")]
    [SerializeField] EnemyAbsorbCancelMode absorbCancelMode =
        EnemyAbsorbCancelMode.CancelWholeAttack;

    float _nextAvailableTime;

    public virtual EnemyAbsorbCancelMode AbsorbCancelMode => absorbCancelMode;

    /// <summary>
    /// <see cref="EnemyAbsorbCancelMode.CancelDodgedInstanceOnly"/> のときに呼ばれる。
    /// 既定は吸収された弾だけを消す。呪文ごとに違う畳み方が要るなら override する。
    /// </summary>
    public virtual bool CancelDodgedInstance(
        WizardAttackContext ctx, in EnemyAbsorbCancelInfo info) =>
        EnemyAbsorbCancelUtility.CancelDodgedInstance(in info);

    public string AttackId => attackId;
    public WizardAttackBand AttackBand => attackBand;
    public bool IsAttackEnabled => attackEnabled;
    public bool IsReady => Time.time >= _nextAvailableTime;
    public float MinRange => minRange;
    public float MaxRange => maxRange;
    public float RecoverySeconds => recoverySeconds;
    public float CooldownSeconds => cooldownSeconds;

    public float GetMaxFacingDeltaDegrees(float combatDefault) =>
        maxFacingDeltaDegrees > 0.01f ? maxFacingDeltaDegrees : combatDefault;

    public bool IsInRange(float planarDistance) =>
        planarDistance >= minRange && planarDistance <= maxRange;

    public virtual bool CanUse(WizardAttackContext ctx, float planarDistance) =>
        attackEnabled && IsReady && IsInRange(planarDistance) && CanPayCost(ctx);

    /// <summary>MP などのコストを払えるか（消費はしない）。</summary>
    protected virtual bool CanPayCost(WizardAttackContext ctx) => true;

    /// <summary>実際にコストを消費する。失敗したら発動しない。</summary>
    public virtual bool TryPayCost(WizardAttackContext ctx) => true;

    public float GetSelectionScore(WizardAttackContext ctx, float planarDistance)
    {
        if (!CanUse(ctx, planarDistance))
            return float.NegativeInfinity;
        return selectionPriority + GetDistanceSelectionBias(planarDistance);
    }

    /// <summary>距離による優先度補正。遠距離向きの呪文は遠いほど加点する、など。</summary>
    protected virtual float GetDistanceSelectionBias(float planarDistance) => 0f;

    public abstract IEnumerator Execute(WizardAttackContext ctx, Transform target);

    /// <summary>中断されたときの後始末（詠唱エフェクトの消去など）。</summary>
    public virtual void Cancel(WizardAttackContext ctx) { }

    public void MarkUsed() => _nextAvailableTime = Time.time + cooldownSeconds;
    /// <summary>すぐ撃てるようにする（ウィザードが転移した直後。2026-10-22）。</summary>
    public void ResetCooldown() => _nextAvailableTime = 0f;

    public void ApplyGlobalGap(float gapSeconds) =>
        _nextAvailableTime = Mathf.Max(_nextAvailableTime, Time.time + gapSeconds);
}
