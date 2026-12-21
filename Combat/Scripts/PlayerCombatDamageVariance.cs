using UnityEngine;

/// <summary>
/// 攻撃力に対する段ごとの固定％で実ダメージを決める。
/// プレイヤーに1つ付け、剣・近接ヒットボックスから参照する。
/// </summary>
[DisallowMultipleComponent]
public class PlayerCombatDamageVariance : MonoBehaviour
{
    [SerializeField] bool useStageMultipliers = true;
    [Header("段ごとの固定ダメージ％（基礎攻撃力 × % / 100）")]
    [SerializeField, Min(0f)] float firstHitPercent = 80f;
    [SerializeField, Min(0f)] float secondHitPercent = 100f;
    [SerializeField, Min(0f)] float thirdHitFinisherPercent = 140f;

    public bool UseVariance => useStageMultipliers;

    /// <summary>
    /// 段ごとの％だけを掛ける。層の修飾（ディムグリフ「攻撃 2倍」）は<b>ここでは掛けない</b> ――
    /// 剣だけが出口ではないので、<see cref="Health.TakeDamage"/> 側で一括して掛けている。
    /// </summary>
    public float Roll(float baseAttack, int comboStageIndex)
    {
        if (!useStageMultipliers || baseAttack <= 0f)
            return baseAttack;

        float percent = ResolvePercent(comboStageIndex);
        return Mathf.Max(0f, baseAttack * (percent / 100f));
    }

    /// <summary>段ごとの％。表示にも使う。</summary>
    public float ResolvePercent(int comboStageIndex)
    {
        return comboStageIndex switch
        {
            1 => secondHitPercent,
            >= 2 => thirdHitFinisherPercent,
            _ => firstHitPercent,
        };
    }

    public static PlayerCombatDamageVariance FindFor(Transform from)
    {
        if (from == null)
            return null;

        return from.GetComponentOrNull<PlayerCombatDamageVariance>()
            ?? from.GetComponentInParent<PlayerCombatDamageVariance>(true);
    }

    public static int ResolveComboStageFromDealer(Transform dealerRoot)
    {
        if (dealerRoot == null)
            return 0;

        SimpleSwordAttack sword = dealerRoot.GetComponentOrNull<SimpleSwordAttack>()
            ?? dealerRoot.GetComponentInParent<SimpleSwordAttack>(true)
            ?? dealerRoot.GetComponentInChildren<SimpleSwordAttack>(true);
        if (sword == null)
            return 0;

        return sword.ActiveComboStageIndex;
    }
}
