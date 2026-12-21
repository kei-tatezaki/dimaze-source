using UnityEngine;

/// <summary>
/// 属性の鎧を着ていない敵の弱点（2026-11-18 夜 本人「弱点属性で攻撃されるとクリティカル。条件は敵ごとに違う」）。
/// 弱点の属性で当てると必ず会心（Health が 2 倍にして印を付ける）。鎧の敵は <see cref="EnemyElementArmor"/> が弱点を決めるので、これは付けない。
/// 付け方は <see cref="EnemyWeaknessRules.EnsureOn"/>（Health の Awake）。表は <see cref="EnemyWeaknessRules.Resolve"/>。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyElementWeakness : MonoBehaviour, IGuaranteedCriticalSource
{
    [SerializeField] ElementMask weakness = ElementMask.None;

    // EnsureOn で付けたときは、最初の一撃で表から引く（魔法使いの技は Awake の後に揃うことがあるため）
    bool _pending;

    public ElementMask Weakness
    {
        get
        {
            ResolvePending();
            return weakness;
        }
    }

    /// <summary>弱点を決める（テストや実行時の生成用）。遅延解決は止める。</summary>
    public void Configure(ElementMask mask)
    {
        weakness = mask;
        _pending = false;
    }

    /// <summary>表から引く予約をする（<see cref="EnemyWeaknessRules.EnsureOn"/> 用）。</summary>
    internal void MarkPending() => _pending = true;

    void ResolvePending()
    {
        if (!_pending)
            return;
        _pending = false;
        weakness = EnemyWeaknessRules.Resolve(gameObject);
    }

    public bool GuaranteesCritical(in DamageHitContext context)
    {
        if (!EnemyWeaknessRules.Enabled)
            return false;
        ResolvePending();
        return weakness != ElementMask.None
            && (EnemyElementArmor.Normalize(context.Elements) & weakness) != 0;
    }
}
