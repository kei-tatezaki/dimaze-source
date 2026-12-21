using NUnit.Framework;

/// <summary>
/// 「必須だが最小」のチュートリアル（2026-11-18）の取り決めを止める。
/// カードは drain_hole の 1 枚だけ・ガイドの ON/OFF は無い・文言は 3 言語そろっている。
/// </summary>
[Category("Quick")]
public class TutorialMinimalTests
{
    [Test]
    public void ガイドのカードは_drain_hole_だけ()
    {
        Assert.AreEqual(new[] { GameplayGuideBeatIds.DrainHole }, GameplayGuideBeatIds.All);
        Assert.AreEqual("drain_hole", GameplayGuideBeatIds.DrainHole);
        Assert.AreEqual(1, GameplayGuideBeatIds.TotalCount);
    }

    [Test]
    public void ガイドは常にオン_OFFにしようとしても変わらない()
    {
        GameSettings.SetGameplayGuideEnabled(false);
        Assert.IsTrue(GameSettings.GameplayGuideEnabled);
        GameSettings.SetTgsTutorialEnabled(false);
        Assert.IsTrue(GameSettings.GameplayGuideEnabled);
    }

    [Test]
    public void 廃止したカードは積めない()
    {
        Assert.IsFalse(GameplayGuideDirector.RequestAttackBeat());
        Assert.IsFalse(GameplayGuideDirector.RequestKeyholderBeat());
        Assert.IsFalse(GameplayGuideDirector.RequestStolenSkillBeat());
        Assert.IsFalse(GameplayGuideDirector.RequestUseItemBeat());
        Assert.IsFalse(GameplayGuideDirector.RequestOpenBackpackBeat());
    }

    [TestCase(GameLanguage.Japanese)]
    [TestCase(GameLanguage.English)]
    [TestCase(GameLanguage.Portuguese)]
    public void 変えた文言は3言語とも空でない(GameLanguage lang)
    {
        foreach (string key in new[] { "guide.drain_hole.title", "guide.drain_hole.body", "guide.drain_hole.prompt", "keyshot.skip" })
        {
            Assert.IsTrue(GameStrings.TryGetRawForTests(lang, key, out string value), lang + " に " + key + " が無い");
            Assert.IsFalse(string.IsNullOrWhiteSpace(value), lang + " の " + key + " が空");
        }
    }

    [TestCase(GameLanguage.Japanese)]
    [TestCase(GameLanguage.English)]
    [TestCase(GameLanguage.Portuguese)]
    public void スペルイーターのカードは2行(GameLanguage lang)
    {
        GameStrings.TryGetRawForTests(lang, "guide.drain_hole.body", out string body);
        Assert.AreEqual(2, body.Split('\n').Length, lang + " の本文が 2 行でない: " + body);
    }
}
