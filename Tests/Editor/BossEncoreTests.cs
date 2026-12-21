using NUnit.Framework;

/// <summary>2 度目のマジャーク（10 層）の強化判定の純粋関数。</summary>
[Category("Quick")]
public class BossEncoreTests
{
    [Test]
    public void 深さ9以上のボス層だけ強化版()
    {
        Assert.IsTrue(BossEncoreRules.IsEncoreDepth(9, true));
        Assert.IsTrue(BossEncoreRules.IsEncoreDepth(14, true));
    }

    [Test]
    public void 第5層のボスと体験版は強化されない()
    {
        Assert.IsFalse(BossEncoreRules.IsEncoreDepth(4, true));
        Assert.IsFalse(BossEncoreRules.IsEncoreDepth(2, true));
    }

    [Test]
    public void ボス層でなければ深くても強化されない()
    {
        Assert.IsFalse(BossEncoreRules.IsEncoreDepth(9, false));
        Assert.IsFalse(BossEncoreRules.IsEncoreDepth(10, false));
    }

    [Test]
    public void 倍率は妥当な範囲()
    {
        Assert.Greater(BossEncoreRules.HpScale, 1f);
        Assert.Less(BossEncoreRules.AttackIntervalScale, 1f);
        Assert.Greater(BossEncoreRules.AttackIntervalScale, 0f);
    }
}
