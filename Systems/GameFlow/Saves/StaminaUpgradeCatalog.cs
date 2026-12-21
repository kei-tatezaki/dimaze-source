using UnityEngine;
/// <summary>スタミナ強化の段階と価格。最大値と回復速度は別々に購入する。</summary>
[CreateAssetMenu(fileName = "StaminaUpgradeCatalog", menuName = "RogueAI/Stamina Upgrade Catalog")]
public sealed class StaminaUpgradeCatalog : ScriptableObject
{
    public enum Track
    {
        MaxStamina = 0,
        Regen = 1,
    }

    [Header("最大スタミナ")]
    [Min(0f)] public float maxStaminaPerPurchase = 5f;
    [Tooltip("0 なら上限なし")]
    [Min(0)] public int maxStaminaPurchaseLimit;
    [Min(0)] public int maxStaminaCostBase = 25;
    [Min(0)] public int maxStaminaCostLinear = 8;
    [Min(0)] public int maxStaminaCostQuadratic = 3;

    [Header("回復速度")]
    [Min(0f)] public float regenPerPurchase = 0.2f;
    [Tooltip("0 なら上限なし")]
    [Min(0)] public int regenPurchaseLimit;
    [Min(0)] public int regenCostBase = 25;
    [Min(0)] public int regenCostLinear = 8;
    [Min(0)] public int regenCostQuadratic = 3;

    public int NormalizePurchases(Track track, int value)
    {
        value = Mathf.Max(0, value);
        int limit = GetPurchaseLimit(track);
        if (limit > 0)
            value = Mathf.Min(value, limit);
        return value;
    }

    public bool TryGetNextPurchase(Track track, int currentPurchases, out int clearPointCost)
    {
        clearPointCost = 0;
        int normalized = NormalizePurchases(track, currentPurchases);
        int limit = GetPurchaseLimit(track);
        if (limit > 0 && normalized >= limit)
            return false;

        clearPointCost = ComputePurchaseCost(track, normalized);
        return true;
    }

    public int ComputePurchaseCost(Track track, int currentPurchases)
    {
        int step = Mathf.Max(1, NormalizePurchases(track, currentPurchases) + 1);
        GetCostCoefficients(track, out int costBase, out int costLinear, out int costQuadratic);
        long cost = (long)costBase + (long)costLinear * step + (long)costQuadratic * step * step;
        return (int)Mathf.Clamp(cost, 1, int.MaxValue);
    }

    public void ComputeBonuses(int maxPurchases, int regenPurchases, out float maxStaminaBonus, out float regenBonus)
    {
        maxStaminaBonus = maxStaminaPerPurchase * NormalizePurchases(Track.MaxStamina, maxPurchases);
        regenBonus = regenPerPurchase * NormalizePurchases(Track.Regen, regenPurchases);
    }

    public float BonusPerPurchase(Track track) =>
        track == Track.MaxStamina ? maxStaminaPerPurchase : regenPerPurchase;

    int GetPurchaseLimit(Track track) =>
        track == Track.MaxStamina ? maxStaminaPurchaseLimit : regenPurchaseLimit;

    void GetCostCoefficients(Track track, out int costBase, out int costLinear, out int costQuadratic)
    {
        if (track == Track.MaxStamina)
        {
            costBase = maxStaminaCostBase;
            costLinear = maxStaminaCostLinear;
            costQuadratic = maxStaminaCostQuadratic;
            return;
        }

        costBase = regenCostBase;
        costLinear = regenCostLinear;
        costQuadratic = regenCostQuadratic;
    }
}
