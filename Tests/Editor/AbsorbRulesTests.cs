using NUnit.Framework;
using UnityEngine;

/// <summary>吸ったときに「覚えるか・魔力がいくつ入るか」（PlayerSkillAbsorbSteal.ResolveGain）。</summary>
[Category("Quick")]
public class AbsorbRulesTests
{
    PlayerSkillDefinition _skill;
    bool _savedNoHoard;

    [SetUp]
    public void SetUp()
    {
        // 「溜め込ませない決まり」（11/16。食べた魔力 ×2）を切って、元の決まりの数を確かめる（2026-11-18: 決まりが入ってから落ちていた）
        _savedNoHoard = PlayerMana.NoHoardRules;
        PlayerMana.NoHoardRules = false;
        _skill = ScriptableObject.CreateInstance<PlayerSkillDefinition>();
        _skill.manaPerUse = 20;
        _skill.manaOnAbsorb = 10;
    }

    [TearDown]
    public void TearDown()
    {
        PlayerMana.NoHoardRules = _savedNoHoard;
        Object.DestroyImmediate(_skill);
    }

    [Test]
    public void 魔法陣を吸うと_覚えて_魔力は弾と同じか1発ぶん()
    {
        _skill.learnFromCircleOnly = true;
        var g = PlayerSkillAbsorbSteal.ResolveGain(_skill, fromCircle: true, known: false);
        Assert.IsTrue(g.Learn);
        Assert.AreEqual(Mathf.Max(_skill.manaOnAbsorb * PlayerSkillAbsorbSteal.CircleManaMultiplier, _skill.ManaUnit), g.Mana, 0.001f);
    }

    [Test]
    public void 魔法陣でしか覚えない技は_弾を吸っても覚えない()
    {
        _skill.learnFromCircleOnly = true;
        var g = PlayerSkillAbsorbSteal.ResolveGain(_skill, fromCircle: false, known: false);
        Assert.IsFalse(g.Learn);
        Assert.AreEqual(10f, g.Mana, 0.001f);
    }

    [Test]
    public void 魔法陣を出さない技は_弾でも覚える()
    {
        _skill.learnFromCircleOnly = false;
        var g = PlayerSkillAbsorbSteal.ResolveGain(_skill, fromCircle: false, known: false);
        Assert.IsTrue(g.Learn);
    }

    [Test]
    public void 初めて覚えたときは_少なくとも1発ぶん入る()
    {
        _skill.learnFromCircleOnly = false;
        _skill.manaPerUse = 30;
        _skill.manaOnAbsorb = 10;
        var g = PlayerSkillAbsorbSteal.ResolveGain(_skill, fromCircle: false, known: false);
        Assert.IsTrue(g.Learn);
        Assert.AreEqual(30f, g.Mana, 0.001f);
    }

    [Test]
    public void 覚えている技は_もう一度は覚えない()
    {
        var g = PlayerSkillAbsorbSteal.ResolveGain(_skill, fromCircle: true, known: true);
        Assert.IsFalse(g.Learn);
        Assert.AreEqual(_skill.manaOnAbsorb * PlayerSkillAbsorbSteal.CircleManaMultiplier, g.Mana, 0.001f);   // 魔法陣でも弾と同じ
    }
}
