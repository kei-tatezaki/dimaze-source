using NUnit.Framework;

/// <summary>スペルイーターのレベルで魔力の上限が増える決まり（2026-11-18）。</summary>
[Category("Quick")]
public class ManaCapByLevelTests
{
    [Test]
    public void レベル0は増えない()
    {
        Assert.AreEqual(0f, PlayerMana.LevelCapBonusFor(0), 0.0001f);
    }

    [Test]
    public void レベル1で10増える()
    {
        Assert.AreEqual(10f, PlayerMana.LevelCapBonusFor(1), 0.0001f);
    }

    [Test]
    public void レベル15で150増える()
    {
        Assert.AreEqual(150f, PlayerMana.LevelCapBonusFor(15), 0.0001f);
    }

    [Test]
    public void レベル30でも150で止まる()
    {
        Assert.AreEqual(150f, PlayerMana.LevelCapBonusFor(30), 0.0001f);
    }

    [Test]
    public void 負のレベルは0()
    {
        Assert.AreEqual(0f, PlayerMana.LevelCapBonusFor(-3), 0.0001f);
    }

    [Test]
    public void 旧ルールではレベルを足さない()
    {
        bool savedRules = PlayerMana.NoHoardRules;
        bool savedLevel = PlayerMana.LevelCapEnabled;
        try
        {
            PlayerMana.NoHoardRules = false;
            PlayerMana.LevelCapEnabled = true;
            Assert.AreEqual(PlayerMana.DefaultCap + RunBoons.ManaCapBonus(), PlayerMana.Cap, 0.0001f);
        }
        finally { PlayerMana.NoHoardRules = savedRules; PlayerMana.LevelCapEnabled = savedLevel; }
    }
}
