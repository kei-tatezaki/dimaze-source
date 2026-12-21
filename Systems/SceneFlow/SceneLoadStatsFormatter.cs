using System.Collections.Generic;

/// <summary>
/// ロード画面オーバーレイ用のプレイ時間・習得スキル表示。
/// </summary>
public static class SceneLoadStatsFormatter
{
    public static string FormatFromActiveSession()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return string.Empty;

        return FormatFromSave(session.ActiveSave, session.ActiveSlotIndex);
    }

    public static string FormatFromSlot(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return string.Empty;

        if (!LocalFileSaveBackend.Instance.TryLoadSlot(slotIndex, out GameSlotSaveData data))
            return string.Empty;

        if (data.state == SlotSaveState.Empty)
            return string.Empty;

        return FormatFromSave(data, slotIndex);
    }

    /// <summary>新規ゲーム起動時（セーブ上書き前）。引き継ぎスキルのみ表示。</summary>
    public static string FormatForNewGame(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return string.Empty;

        int skillCount = PlayerSlotLearnedSkillsStore.Read(slotIndex).Count;
        return BuildLine(0f, skillCount);
    }

    public static string FormatFromSave(GameSlotSaveData data, int slotIndex)
    {
        if (data == null || data.state == SlotSaveState.Empty)
            return string.Empty;

        int skillCount = CountLearnedSkills(data, slotIndex);
        return BuildLine(data.totalPlayTimeSeconds, skillCount);
    }

    static int CountLearnedSkills(GameSlotSaveData data, int slotIndex)
    {
        List<string> fromSave = data.persistentLearnedSkillIds;
        List<string> fromSidecar = PlayerSlotLearnedSkillsStore.Read(slotIndex);
        return PlayerSlotLearnedSkillsStore.MergeUnique(fromSave, fromSidecar).Count;
    }

    static string BuildLine(float totalPlayTimeSeconds, int skillCount)
    {
        return GameStrings.Format("save.stats_line", FormatPlayTime(totalPlayTimeSeconds), skillCount);
    }

    public static string FormatPlayTime(float totalSeconds)
    {
        if (totalSeconds < 0f)
            totalSeconds = 0f;

        int total = (int)totalSeconds;
        int hours = total / 3600;
        int minutes = (total % 3600) / 60;
        int seconds = total % 60;

        if (hours > 0)
            return $"{hours}:{minutes:D2}:{seconds:D2}";

        return $"{minutes}:{seconds:D2}";
    }
}
