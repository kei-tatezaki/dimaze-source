using System.Collections.Generic;

/// <summary>
/// 奪取済みスキルのセーブスロット永続化（旧・永久習得用）。廃止。
/// ワンタイムストック制では書き込まない。Clear のみ掃除用に残す。
/// </summary>
public static class StolenSkillPersistence
{
    public static List<string> ReadForSlot(int slotIndex) =>
        PlayerSlotLearnedSkillsStore.Read(slotIndex);

    public static bool IsStolenInSlot(int slotIndex, string skillId) => false;

    /// <summary>廃止。永続記録しない（ワンタイムストックはランタイムのみ）。</summary>
    public static void RecordStolenSkill(string skillId)
    {
    }

    /// <summary>死亡時など — 旧 sidecar / セーブの永続スキル記録を空にする。</summary>
    public static void ClearForActiveSlot()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return;

        int slotIndex = session.ActiveSlotIndex;
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;

        PlayerSlotLearnedSkillsStore.Delete(slotIndex);

        GameSlotSaveData save = session.ActiveSave;
        if (save?.persistentLearnedSkillIds != null)
            save.persistentLearnedSkillIds.Clear();
    }
}
