using NUnit.Framework;

/// <summary>
/// セーブ失敗の通知と、死因の分類（2026-11-18）。
/// </summary>
[Category("Quick")]
public class SaveAndDeathTests
{
    [Test]
    public void セーブ失敗の通知は30秒以内の連続を無視する()
    {
        Assert.IsTrue(SaveFailureNotice.ShouldShow(100f, float.NegativeInfinity));
        Assert.IsFalse(SaveFailureNotice.ShouldShow(110f, 100f));
        Assert.IsFalse(SaveFailureNotice.ShouldShow(129.9f, 100f));
        Assert.IsTrue(SaveFailureNotice.ShouldShow(130f, 100f));
    }

    [Test]
    public void 死因は元が無ければ不明_敵の素性があれば敵_無ければ罠()
    {
        Assert.AreEqual(DeathCause.Unknown, RunResultCollector.ClassifyCause(false, false));
        Assert.AreEqual(DeathCause.Unknown, RunResultCollector.ClassifyCause(false, true));
        Assert.AreEqual(DeathCause.Enemy, RunResultCollector.ClassifyCause(true, true));
        Assert.AreEqual(DeathCause.Trap, RunResultCollector.ClassifyCause(true, false));
    }

    [Test]
    public void 毒と火傷の死因はDoTを当てている最中だけ採る()
    {
        Assert.AreEqual("poison", RunResultCollector.ResolveDotKey(true, PlayerStatusAilmentKind.Poison));
        Assert.AreEqual("burn", RunResultCollector.ResolveDotKey(true, PlayerStatusAilmentKind.Burn));
        Assert.IsNull(RunResultCollector.ResolveDotKey(false, PlayerStatusAilmentKind.Poison));
        Assert.IsNull(RunResultCollector.ResolveDotKey(false, PlayerStatusAilmentKind.Burn));
    }

    [Test]
    public void セーブ失敗と罠の文言が3言語にある()
    {
        foreach (var lang in new[] { GameLanguage.Japanese, GameLanguage.English, GameLanguage.Portuguese })
        {
            foreach (var key in new[] { "save.failed", "gameover.cause.trap", "gameover.cause.poison", "gameover.cause.burn", "title.slot_sub_recovered" })
            {
                Assert.IsTrue(GameStrings.TryGetRawForTests(lang, key, out string value), lang + ":" + key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(value), lang + ":" + key);
            }
        }
    }
}
