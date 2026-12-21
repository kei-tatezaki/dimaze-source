using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 魔力の決まり（PlayerMana）。設計: design/魔力とスキル_再設計.md
/// 再生しなくても回る（EditMode）。
/// </summary>
[Category("Quick")]
public class ManaRulesTests
{
    float _saved;
    bool _savedRules;

    [SetUp]
    public void SetUp()
    {
        // あふれ・上限 100 の決まりを確かめるテストなので、溜め込ませない決まり（2026-11-16）は切って回す
        _savedRules = PlayerMana.NoHoardRules;
        PlayerMana.NoHoardRules = false;
        _saved = PlayerMana.Current;
        PlayerMana.Set(0f, PlayerMana.Reason.Debug);
    }

    [TearDown]
    public void TearDown() { PlayerMana.Set(_saved, PlayerMana.Reason.Debug); PlayerMana.NoHoardRules = _savedRules; }

    [Test]
    public void 上限の1_5倍までしか溜まらない()
    {
        PlayerMana.Add(1000f, PlayerMana.Reason.Absorb);
        Assert.AreEqual(PlayerMana.Cap * PlayerMana.OverflowRatio, PlayerMana.Current, 0.01f);
        Assert.IsTrue(PlayerMana.IsOverflowing);
    }

    [Test]
    public void 足りないときは払わず_減らない()
    {
        PlayerMana.Set(10f, PlayerMana.Reason.Debug);
        Assert.IsFalse(PlayerMana.TrySpend(25f));
        Assert.AreEqual(10f, PlayerMana.Current, 0.001f);
    }

    [Test]
    public void ちょうどの量なら払える()
    {
        PlayerMana.Set(25f, PlayerMana.Reason.Debug);
        Assert.IsTrue(PlayerMana.TrySpend(25f));
        Assert.AreEqual(0f, PlayerMana.Current, 0.001f);
    }

    [Test]
    public void あふれている分も普通に撃てる()
    {
        PlayerMana.Set(140f, PlayerMana.Reason.Debug);
        Assert.IsTrue(PlayerMana.TrySpend(30f));
        Assert.AreEqual(110f, PlayerMana.Current, 0.001f);
    }

    [Test]
    public void あふれそうの判定は上限の9割から()
    {
        PlayerMana.Set(PlayerMana.Cap * PlayerMana.NearOverflowRatio - 1f, PlayerMana.Reason.Debug);
        Assert.IsFalse(PlayerMana.IsNearOverflow);
        PlayerMana.Set(PlayerMana.Cap * PlayerMana.NearOverflowRatio, PlayerMana.Reason.Debug);
        Assert.IsTrue(PlayerMana.IsNearOverflow);
    }

    [Test]
    public void 撃てる回数は_魔力割る1回ぶんの切り捨て()
    {
        var skill = ScriptableObject.CreateInstance<PlayerSkillDefinition>();
        try
        {
            skill.manaPerUse = 25;
            PlayerMana.Set(74f, PlayerMana.Reason.Debug);
            Assert.AreEqual(2, PlayerSkillRegistry.ManaUnitsFor(skill));
            PlayerMana.Set(75f, PlayerMana.Reason.Debug);
            Assert.AreEqual(3, PlayerSkillRegistry.ManaUnitsFor(skill));
            PlayerMana.Set(24.9f, PlayerMana.Reason.Debug);
            Assert.AreEqual(0, PlayerSkillRegistry.ManaUnitsFor(skill));
        }
        finally
        {
            Object.DestroyImmediate(skill);
        }
    }

    [Test]
    public void リセットで0になる()
    {
        PlayerMana.Set(80f, PlayerMana.Reason.Debug);
        PlayerMana.ResetToZero();
        Assert.AreEqual(0f, PlayerMana.Current, 0.001f);
    }
}
