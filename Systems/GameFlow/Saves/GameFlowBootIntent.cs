/// <summary>
/// タイトル → Persistent 起動時に渡す意図（GL-2）。
/// </summary>
public static class GameFlowBootIntent
{
    public const int NoSlot = -1;

    public static int SelectedSlotIndex { get; private set; } = NoSlot;
    public static bool StartNewGame { get; private set; }
    public static bool ContinueExisting { get; private set; }

    /// <summary>
    /// 新規ゲームで選ばれた難易度。Continue では使わない
    /// （既存スロットの難易度はセーブ側が持っていて、上書きしてはいけない）。
    /// </summary>
    public static RunDifficulty SelectedDifficulty { get; private set; } = RunDifficulty.Hard;

    public static void SetNewGame(int slotIndex, RunDifficulty difficulty = RunDifficulty.Hard)
    {
        SelectedSlotIndex = slotIndex;
        StartNewGame = true;
        ContinueExisting = false;
        SelectedDifficulty = difficulty;
    }

    public static void SetContinue(int slotIndex)
    {
        SelectedSlotIndex = slotIndex;
        StartNewGame = false;
        ContinueExisting = true;
    }

    public static void Clear()
    {
        SelectedSlotIndex = NoSlot;
        StartNewGame = false;
        ContinueExisting = false;
        SelectedDifficulty = RunDifficulty.Hard;
    }
}
