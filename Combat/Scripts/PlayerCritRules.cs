using UnityEngine;

/// <summary>
/// プレイヤーの会心率（2026-11-18 本人「クリティカルは確率にして」）。
/// 素の値 + 流れ + 武器のオプション。近接の抽選（SimpleSwordAttack）も、技の抽選（Health）もここを見る。
/// </summary>
public static class PlayerCritRules
{
    /// <summary>何も無い時の会心率（素の値）。</summary>
    public static float BaseChance = 0.05f;

    /// <summary>いまのプレイヤーの会心率 = 素の値 + 流れ + 武器のオプション（上限あり）。</summary>
    public static float CurrentChance()
    {
        WeaponAffixSettings s = WeaponAffixRules.Settings;
        float cap = s != null ? s.maxTotalCritChance : 0.6f;
        return Mathf.Min(cap, BaseChance + ComboFlowState.CritChance + PlayerWeaponAffixState.Current.CritChance + RunBoons.CritBonus());   // 「鋭い目」
    }
}
