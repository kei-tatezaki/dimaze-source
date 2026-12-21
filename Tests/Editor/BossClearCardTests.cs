using NUnit.Framework;

/// <summary>ボス撃破の結果カード（2026-11-18）の純粋関数。</summary>
[Category("Quick")]
public class BossClearCardTests
{
    [Test]
    public void 時間は分秒と時分秒で出る()
    {
        Assert.AreEqual("0:00", BossClearCard.FormatTime(0f));
        Assert.AreEqual("0:00", BossClearCard.FormatTime(-5f));
        Assert.AreEqual("1:05", BossClearCard.FormatTime(65.9f));
        Assert.AreEqual("59:59", BossClearCard.FormatTime(3599f));
        Assert.AreEqual("1:00:00", BossClearCard.FormatTime(3600f));
        Assert.AreEqual("2:03:04", BossClearCard.FormatTime(7384f));
    }

    [Test]
    public void 塔の頂は10層だけ()
    {
        Assert.IsTrue(BossClearCard.IsTowerTop(10));
        Assert.IsFalse(BossClearCard.IsTowerTop(5));
        Assert.IsFalse(BossClearCard.IsTowerTop(15));
        Assert.IsFalse(BossClearCard.IsTowerTop(0));
    }

    [Test]
    public void 恵みの行は層数が2以上の時だけ倍率が付く()
    {
        string line = BossClearCard.BuildBoonLine(new[] { "A", "QQ", "C" }, new[] { 2, 0, 1 });
        StringAssert.Contains("A ×2", line);
        StringAssert.EndsWith("C", line);
        StringAssert.DoesNotContain("QQ", line);
    }

    [Test]
    public void 恵みが無ければ空()
    {
        Assert.AreEqual(string.Empty, BossClearCard.BuildBoonLine(new string[0], new int[0]));
        Assert.AreEqual(string.Empty, BossClearCard.BuildBoonLine(new[] { "A" }, new[] { 0 }));
        Assert.AreEqual(string.Empty, BossClearCard.BuildBoonLine(null, null));
    }

    [Test]
    public void 登頂回数は1以上の時だけ出る()
    {
        Assert.AreEqual(string.Empty, TitleSaveSlotRowUI.FormatTowerClears(null));
        Assert.AreEqual(string.Empty, TitleSaveSlotRowUI.FormatTowerClears(new SlotLifetimeStatsSave()));
        StringAssert.Contains("3", TitleSaveSlotRowUI.FormatTowerClears(new SlotLifetimeStatsSave { towerClears = 3 }));
    }
}
