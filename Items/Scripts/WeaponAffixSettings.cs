using System;
using UnityEngine;

/// <summary>
/// 武器オプションの数値（2026-10-12）。置き場所は Resources/WeaponAffixSettings.asset。無ければ既定値で動く。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Weapon Affix Settings", fileName = "WeaponAffixSettings")]
public class WeaponAffixSettings : ScriptableObject
{
    [Serializable]
    public struct Range
    {
        public bool enabled;
        [Tooltip("抽選の下限（％・整数）")]
        public int min;
        [Tooltip("抽選の上限（％・整数。上限も出る）")]
        public int max;

        public Range(int min, int max)
        {
            enabled = true;
            this.min = min;
            this.max = max;
        }

        public int Roll() => UnityEngine.Random.Range(Mathf.Min(min, max), Mathf.Max(min, max) + 1);
    }

    [Header("レア度ごとの付く数")]
    [Tooltip("Common / Uncommon / Rare / Epic / Legendary の順。")]
    [SerializeField] int[] countByRarity = { 0, 1, 2, 3, 4 };

    [Header("種類ごとの幅（％）")]
    [Tooltip("攻撃力 +%")]
    public Range attack = new Range(3, 10);
    [Tooltip("会心率 +%（コンボの流れの会心率に足す）")]
    public Range crit = new Range(3, 8);
    [Tooltip("与えたダメージの何％を回復に回すか")]
    public Range lifeSteal = new Range(2, 5);
    [Tooltip("当てたときに毒にする確率（％）。毒の強さは ElementCatalog の毒と同じ")]
    public Range poison = new Range(10, 25);
    [Tooltip("鉱石を一撃で壊す")]
    public bool oreBreakerEnabled = true;

    [Header("合計の上限")]
    [Tooltip("会心率の合計（流れ＋オプション）の上限（0〜1）。")]
    [Range(0f, 1f)] public float maxTotalCritChance = 0.6f;

    public int CountFor(ItemRarity rarity)
    {
        int index = (int)WeaponRarityRules.Clamp(rarity);
        if (countByRarity == null || countByRarity.Length == 0)
            return 0;
        index = Mathf.Clamp(index, 0, countByRarity.Length - 1);
        return Mathf.Max(0, countByRarity[index]);
    }

    public int RollValue(WeaponAffixKind kind) => kind switch
    {
        WeaponAffixKind.AttackPercent => attack.Roll(),
        WeaponAffixKind.CritChance => crit.Roll(),
        WeaponAffixKind.LifeSteal => lifeSteal.Roll(),
        WeaponAffixKind.Poison => poison.Roll(),
        WeaponAffixKind.OreBreaker => 1,
        _ => 0,
    };
}
