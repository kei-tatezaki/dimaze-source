using UnityEngine;

/// <summary>
/// 契約費ルール: 就寝 1 回 = 1 日。受付でいつでも納金可能（300G = 猶予 +3 日）。
/// 猶予切れ（accrued ≥ graceUntil）のときだけ出撃不可。日数・所持は継続（0/3 → 3/6 …）。
/// contractDaysSettledThrough は猶予の起点日（graceUntil = settledThrough + 3）。
/// </summary>
public static class ContractFeeRules
{
    /// <summary>1 日あたりの契約費。</summary>
    public const float DailyFeePerDay = 100f;

    /// <summary>1 回の納金で延長する猶予日数。</summary>
    public const int DaysPerCollectionPeriod = 3;

    public static int GetUnsettledDays(int contractDaysAccrued, int contractDaysSettledThrough) =>
        Mathf.Max(0, contractDaysAccrued - contractDaysSettledThrough);

    /// <summary>UI 用。猶予期限日（3, 6, 9 …）。</summary>
    public static int GetGraceUntilDay(int contractDaysSettledThrough) =>
        contractDaysSettledThrough + DaysPerCollectionPeriod;

    /// <summary>UI 用。次の清算マイルストーン（GetGraceUntilDay の別名）。</summary>
    public static int GetNextMilestoneDay(int contractDaysSettledThrough) =>
        GetGraceUntilDay(contractDaysSettledThrough);

    public static int GetGraceDaysRemaining(int contractDaysAccrued, int contractDaysSettledThrough) =>
        Mathf.Max(0, GetGraceUntilDay(contractDaysSettledThrough) - contractDaysAccrued);

    public static float ComputeUnsettledFee(int contractDaysAccrued, int contractDaysSettledThrough) =>
        GetUnsettledDays(contractDaysAccrued, contractDaysSettledThrough) * DailyFeePerDay;

    public const float SettlementPaymentGrowth = 1.5f;

    public static int GetSettlementCount(int contractDaysSettledThrough) =>
        contractDaysSettledThrough / DaysPerCollectionPeriod;

    /// <summary>次回納金額。納金のたびに 1.5 倍（初回 300G）。</summary>
    public static float GetSettlementPayment(int contractDaysSettledThrough)
    {
        int paidCount = GetSettlementCount(contractDaysSettledThrough);
        return DaysPerCollectionPeriod * DailyFeePerDay
               * Mathf.Pow(SettlementPaymentGrowth, paidCount);
    }

    public static float GetSettlementPayment() => GetSettlementPayment(0);

    /// <summary>受付で納金できるか（日数に関係なく常時可能）。</summary>
    public static bool CanSettle(int contractDaysAccrued, int contractDaysSettledThrough) => true;

    public static bool MustSettleBeforeDepart(int contractDaysAccrued, int contractDaysSettledThrough) =>
        contractDaysAccrued >= GetGraceUntilDay(contractDaysSettledThrough);

    public static string FormatProgress(int contractDaysAccrued, int contractDaysSettledThrough) =>
        contractDaysAccrued + "/" + GetGraceUntilDay(contractDaysSettledThrough);

    /// <summary>HUD 用。契約進捗のみ（例: 0/3）。</summary>
    public static string FormatHudLabel(int contractDaysAccrued, int contractDaysSettledThrough) =>
        FormatProgress(contractDaysAccrued, contractDaysSettledThrough);

    /// <summary>インタラクション一覧の見出し。</summary>
    public static string FormatInteractionLabel(
        int contractDaysAccrued,
        int contractDaysSettledThrough,
        bool mustSettleBeforeDepart)
    {
        if (mustSettleBeforeDepart)
            return GameStrings.Get("interact.reception.label_required");

        return GameStrings.Format(
            "interact.reception.label_progress",
            FormatProgress(contractDaysAccrued, contractDaysSettledThrough));
    }

    /// <summary>サブメニュー用。納品アクションのラベル。</summary>
    public static string FormatSettleSubActionLabel(float settlementPayment, bool canAfford) =>
        GameStrings.Format(
            canAfford ? "interact.reception.settle" : "interact.reception.settle_insufficient",
            settlementPayment.ToString("F0"));

    /// <summary>受付ワールド表示。「納品」+ 金額 + 猶予。</summary>
    public static string FormatReceptionWorldLabel(
        int contractDaysAccrued,
        int contractDaysSettledThrough,
        float settlementPayment,
        bool mustSettleBeforeDepart)
    {
        string header = mustSettleBeforeDepart
            ? GameStrings.Get("contract.reception.urgent_header")
            : GameStrings.Get("contract.reception.header");
        return header + "\n" + settlementPayment.ToString("F0") + "G"
               + "\n" + FormatProgress(contractDaysAccrued, contractDaysSettledThrough);
    }

    /// <summary>受付ワールド表示・サブメニュー用（後方互換）。</summary>
    public static string FormatReceptionUi(int contractDaysAccrued, int contractDaysSettledThrough, float settlementPayment) =>
        FormatReceptionWorldLabel(contractDaysAccrued, contractDaysSettledThrough, settlementPayment, false);
}
