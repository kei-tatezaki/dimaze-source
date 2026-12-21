using NUnit.Framework;

/// <summary>聖域の円窓（map_reveal）で最初から見える部屋の判定。</summary>
[Category("Quick")]
public class SanctumMapRevealTests
{
    [Test]
    public void 段階0は何も見えない()
    {
        Assert.IsFalse(DungeonMapExplorationState.ShouldRevealAtStart(0, true, true));
        Assert.IsFalse(DungeonMapExplorationState.ShouldRevealAtStart(0, false, false));
    }

    [Test]
    public void 段階1は出口だけ()
    {
        Assert.IsTrue(DungeonMapExplorationState.ShouldRevealAtStart(1, true, false));
        Assert.IsFalse(DungeonMapExplorationState.ShouldRevealAtStart(1, false, true));
        Assert.IsFalse(DungeonMapExplorationState.ShouldRevealAtStart(1, false, false));
    }

    [Test]
    public void 段階2は出口と宝箱()
    {
        Assert.IsTrue(DungeonMapExplorationState.ShouldRevealAtStart(2, true, false));
        Assert.IsTrue(DungeonMapExplorationState.ShouldRevealAtStart(2, false, true));
        Assert.IsFalse(DungeonMapExplorationState.ShouldRevealAtStart(2, false, false));
    }

    [Test]
    public void 段階3は全部屋()
    {
        Assert.IsTrue(DungeonMapExplorationState.ShouldRevealAtStart(3, false, false));
    }
}
