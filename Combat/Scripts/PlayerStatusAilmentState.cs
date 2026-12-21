using System;

[Serializable]
public struct PlayerStatusAilmentState
{
    public PlayerStatusAilmentKind Kind;
    public int Level;
    public float RemainingSeconds;

    public PlayerStatusAilmentState(PlayerStatusAilmentKind kind, int level, float remainingSeconds)
    {
        Kind = kind;
        Level = level;
        RemainingSeconds = remainingSeconds;
    }
}
