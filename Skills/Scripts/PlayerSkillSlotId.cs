/// <summary>スキルホットキー枠（1〜4。将来 Tab パネルで入れ替え）。</summary>
public enum PlayerSkillSlotId
{
    Slot1 = 0,
    Slot2 = 1,
    Slot3 = 2,
    Slot4 = 3,
}

public static class PlayerSkillSlotIdExtensions
{
    public static int ToDisplayNumber(this PlayerSkillSlotId slot) => (int)slot + 1;
}
