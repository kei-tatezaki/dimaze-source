/// <summary>
/// タイトル等、Persistent 未起動時にスロット JSON を読む（GL-2）。
/// </summary>
public static class GameSlotSaveReader
{
    public static GameSlotSummary GetSummary(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return default;

        if (!LocalFileSaveBackend.Instance.TryLoadSlot(slotIndex, out GameSlotSaveData data))
        {
            // 読めなかった理由を UI へ伝える。
            // Empty（新規スロット）と Corrupted（破損）を同じ「空き」表示にすると、
            // プレイヤーにはセーブが消えたようにしか見えない。
            return new GameSlotSummary(
                slotIndex, false, SlotSaveState.Empty, 0, 0f, 0f, RunPhase.None, "",
                LocalFileSaveBackend.Instance.LastLoadOutcome);
        }

        RunSaveData run = data.run;
        bool hasRun = data.HasActiveRun;
        return new GameSlotSummary(
            slotIndex,
            true,
            data.state,
            data.totalRunsCleared,
            // プレイ時間はスロット単位の累積なので、Run の有無に関係なく出す。
            data.totalPlayTimeSeconds,
            hasRun ? run.contractFeeAccrued : 0f,
            hasRun ? run.phase : RunPhase.None,
            hasRun ? run.lastSceneName : "",
            LocalFileSaveBackend.Instance.LastLoadOutcome,
            // 到達階層は Run が生きていなくてもスロットの進行として出す。
            run != null ? run.dungeonHighestGeneratedDepth : 0,
            data.difficulty,
            data.stats,
            data.totalGameOvers,
            run != null ? run.dungeonDepth : 0,
            data.lastPlayedUtc);
    }

    public static bool TryDeleteSlot(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return false;

        // 明示的なスロット削除は全消し。死亡ワイプと違い拠点・ガイド記録なども残さない（一覧は一箇所に集約）。
        GameSessionState.DeleteAllSlotProgress(slotIndex);
        return LocalFileSaveBackend.Instance.TryDeleteSlot(slotIndex);
    }
}
