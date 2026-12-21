using DungeonGen;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 層の性質（殻の層・群れの層・飢えの層。2026-11-18）の数値と解除の確認。
/// </summary>
[Category("Quick")]
public class FloorTraitsNewTests
{
    [TearDown]
    public void TearDown()
    {
        FloorTraits.DebugForce = null;
        FloorTraits.Apply(-1);   // 効果を戻す
    }

    [Test]
    public void ShellLayer_OnlyShellDamageScales()
    {
        Assert.Less(FloorTraits.ShellLayerDamageScaleFor(FloorTraits.Trait.ShellLayer), 1f);
        Assert.AreEqual(1f, FloorTraits.ShellLayerDamageScaleFor(FloorTraits.Trait.Swarm));
        Assert.AreEqual(1f, FloorTraits.EnemyHpScaleFor(FloorTraits.Trait.ShellLayer));
    }

    [Test]
    public void Swarm_MoreEnemiesAndLessHp()
    {
        Assert.AreEqual(0.8f, FloorTraits.EnemyHpScaleFor(FloorTraits.Trait.Swarm), 1e-5f);
        Assert.AreEqual(0, FloorTraits.SwarmExtraCountFor(0));
        Assert.AreEqual(1, FloorTraits.SwarmExtraCountFor(1));   // 最低 1 体は増える
        Assert.AreEqual(1, FloorTraits.SwarmExtraCountFor(3));
        Assert.AreEqual(2, FloorTraits.SwarmExtraCountFor(5));
        Assert.AreEqual(4, FloorTraits.SwarmExtraCountFor(10));
        Assert.AreEqual(1f, FloorTraits.EnemyHpScaleFor(FloorTraits.Trait.Fog));
    }

    [Test]
    public void Hunger_DrainsAndRewardsEating()
    {
        Assert.Greater(FloorTraits.ManaDecayPerSecondFor(FloorTraits.Trait.Hunger), 0f);
        Assert.Greater(FloorTraits.AbsorbGainScaleFor(FloorTraits.Trait.Hunger), 1f);
        Assert.AreEqual(0f, FloorTraits.ManaDecayPerSecondFor(FloorTraits.Trait.Fog));
        Assert.AreEqual(1f, FloorTraits.AbsorbGainScaleFor(FloorTraits.Trait.Swarm));
    }

    [Test]
    public void EnumValues_KeepOldNumbers()
    {
        Assert.AreEqual(0, (int)FloorTraits.Trait.Fog);
        Assert.AreEqual(1, (int)FloorTraits.Trait.FastCast);
        Assert.AreEqual(2, (int)FloorTraits.Trait.ShellLayer);
    }

    [Test]
    public void Names_AreNotEmpty()
    {
        foreach (FloorTraits.Trait t in System.Enum.GetValues(typeof(FloorTraits.Trait)))
            Assert.IsFalse(string.IsNullOrEmpty(FloorTraits.Name(t)), t.ToString());
    }

    // 区切り 2（表の 2 番目）の層の深さ。index は区切り内の位置
    static int Sec2(int index) => FloorSectionPlan.SectionLength + index;

    [Test]
    public void Section2_FirstFloorIsEmpty()
    {
        if (FloorTraits.IsDemoLike()) Assert.Ignore("体験版は区切り 2 の性質を出さない");
        for (int i = 0; i < 50; i++)
            Assert.AreEqual(0, FloorTraits.RollTraits(Sec2(0), new System.Random(i)).Count);
    }

    [Test]
    public void Section2_LaterFloorsHaveOneTrait()
    {
        if (FloorTraits.IsDemoLike()) Assert.Ignore("体験版は区切り 2 の性質を出さない");
        for (int idx = 1; idx < FloorSectionPlan.SectionLength; idx++)
        {
            int depth = Sec2(idx);
            if (DungeonBossFloorRule.IsBossDepth(depth)) continue;
            Assert.AreEqual(1, FloorTraits.RollTraits(depth, new System.Random(idx)).Count, "depth=" + depth);
        }
    }

    [Test]
    public void Hunger_NotBeforeDepth7()
    {
        var rng = new System.Random(7);
        for (int i = 0; i < 100; i++)
            CollectionAssert.DoesNotContain(FloorTraits.RollTraits(FloorTraits.HungerMinDepth - 1, rng), FloorTraits.Trait.Hunger);
    }

    [Test]
    public void BossFloor_IsEmpty()
    {
        var rng = new System.Random(9);
        for (int s = 0; s < 6; s++)
        {
            int depth = FloorSectionPlan.SectionLength * (s + 1) - 1;
            Assert.IsTrue(DungeonBossFloorRule.IsBossDepth(depth));
            Assert.AreEqual(0, FloorTraits.RollTraits(depth, rng).Count, "depth=" + depth);
        }
    }

    [Test]
    public void Demo_FirstThreeFloorsHaveNoTraits()
    {
        for (int depth = 0; depth < 3; depth++)
            Assert.AreEqual(0, FloorTraits.RollTraits(depth, new System.Random(depth)).Count);
    }

    [Test]
    public void Apply_SetsAndClearsEffects()
    {
        // 区切り 3 以降（traitCount >= 1）の通常層。DebugForce で固定
        int depth = FloorSectionPlan.SectionLength * 2 + 1;
        FloorTraits.DebugForce = new System.Collections.Generic.List<FloorTraits.Trait>
        {
            FloorTraits.Trait.ShellLayer, FloorTraits.Trait.Swarm, FloorTraits.Trait.Hunger
        };
        FloorTraits.Apply(-1);
        FloorTraits.Apply(depth);
        if (DungeonBossFloorRule.IsBossDepth(depth)) Assert.Inconclusive("ボス層");
        Assert.Less(FloorTraits.ShellDamageMul, 1f);
        Assert.Less(FloorTraits.EnemyHpMul, 1f);
        Assert.Greater(FloorTraits.ManaDecayPerSecond, 0f);
        Assert.Greater(FloorTraits.AbsorbGainMul, 1f);

        // ダンジョンを出る（ラン終了）と全部戻る
        FloorTraits.Apply(-1);
        Assert.AreEqual(1f, FloorTraits.ShellDamageMul);
        Assert.AreEqual(1f, FloorTraits.EnemyHpMul);
        Assert.AreEqual(0f, FloorTraits.ManaDecayPerSecond);
        Assert.AreEqual(1f, FloorTraits.AbsorbGainMul);
    }
}
