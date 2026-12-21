using System;
using NUnit.Framework;
using UnityEngine;

/// <summary>ラン中だけの恵み（2026-11-18）の計算と抽選。</summary>
[Category("Quick")]
public class RunBoonsTests
{
    [SetUp]
    public void SetUp() => RunBoons.ResetForRun();

    [TearDown]
    public void TearDown() => RunBoons.ResetForRun();

    [Test]
    public void スタック数から値が決まる()
    {
        Assert.AreEqual(1f, RunBoons.ReachMul(0), 0.0001f);
        Assert.AreEqual(1.25f, RunBoons.ReachMul(1), 0.0001f);
        Assert.AreEqual(1.25f * 1.25f * 1.25f, RunBoons.SizeMul(3), 0.0001f);
        Assert.AreEqual(3f, RunBoons.SuctionBonus(2), 0.0001f);
        Assert.AreEqual(60f, RunBoons.ManaCapBonus(3), 0.0001f);
        Assert.AreEqual(0.1f, RunBoons.CritBonus(1), 0.0001f);
        Assert.AreEqual(0.09f, RunBoons.HealFraction(3), 0.0001f);
    }

    [Test]
    public void 追加の4種はスタック数から値が決まる()
    {
        Assert.AreEqual(1f, RunBoons.DamageTakenMul(0), 0.0001f);
        Assert.AreEqual(0.92f, RunBoons.DamageTakenMul(1), 0.0001f);
        Assert.AreEqual(0.84f, RunBoons.DamageTakenMul(2), 0.0001f);
        Assert.AreEqual(0.76f, RunBoons.DamageTakenMul(3), 0.0001f);
        Assert.AreEqual(0.76f, RunBoons.DamageTakenMul(9), 0.0001f);

        Assert.AreEqual(1f, RunBoons.MoveSpeedMul(0), 0.0001f);
        Assert.AreEqual(1.06f, RunBoons.MoveSpeedMul(1), 0.0001f);
        Assert.AreEqual(1.12f, RunBoons.MoveSpeedMul(2), 0.0001f);
        Assert.AreEqual(1.18f, RunBoons.MoveSpeedMul(3), 0.0001f);

        Assert.AreEqual(10, RunBoons.ApplyGold(10, 0));
        Assert.AreEqual(12, RunBoons.ApplyGold(10, 1));
        Assert.AreEqual(14, RunBoons.ApplyGold(10, 2));
        Assert.AreEqual(16, RunBoons.ApplyGold(10, 3));
        Assert.AreEqual(1, RunBoons.ApplyGold(1, 1));    // 1 枚だけでは端数（0.2）なので増えない
        // 1G のコインを 5 枚拾うと、1 重ねで合計 6・3 重ねで合計 8（端数を持ち越す）
        float c1 = 0.0001f, c3 = 0.0001f; int sum1 = 0, sum3 = 0;
        for (int i = 0; i < 5; i++) { sum1 += RunBoons.ApplyGold(1, 1, ref c1); sum3 += RunBoons.ApplyGold(1, 3, ref c3); }
        Assert.AreEqual(6, sum1);
        Assert.AreEqual(8, sum3);

        Assert.AreEqual(0f, RunBoons.ManaSpringTarget(100f, 0), 0.0001f);
        Assert.AreEqual(20f, RunBoons.ManaSpringTarget(100f, 1), 0.0001f);
        Assert.AreEqual(40f, RunBoons.ManaSpringTarget(100f, 2), 0.0001f);
        Assert.AreEqual(60f, RunBoons.ManaSpringTarget(100f, 3), 0.0001f);
    }

    [Test]
    public void 今の持ち物の読み口は追加の4種にも効く()
    {
        Assert.AreEqual(1f, RunBoons.DamageTakenMul(), 0.0001f);
        Assert.AreEqual(10, RunBoons.ApplyGold(10));
        RunBoons.Grant(RunBoonId.ThickHide);
        RunBoons.Grant(RunBoonId.SwiftFeet);
        RunBoons.Grant(RunBoonId.SwiftFeet);
        RunBoons.Grant(RunBoonId.GoldNose);
        Assert.AreEqual(0.92f, RunBoons.DamageTakenMul(), 0.0001f);
        Assert.AreEqual(1.12f, RunBoons.MoveSpeedMul(), 0.0001f);
        Assert.AreEqual(12, RunBoons.ApplyGold(10));
    }

    [Test]
    public void 既存の番号は変わらず末尾に足されている()
    {
        Assert.AreEqual(0, (int)RunBoonId.LongNeck);
        Assert.AreEqual(7, (int)RunBoonId.FullStomach);
        Assert.AreEqual(8, (int)RunBoonId.EatToHeal);
        Assert.AreEqual(9, (int)RunBoonId.SharpEye);
        Assert.AreEqual(10, (int)RunBoonId.ThickHide);
        Assert.AreEqual(11, (int)RunBoonId.GoldNose);
        Assert.AreEqual(12, (int)RunBoonId.SwiftFeet);
        Assert.AreEqual(13, (int)RunBoonId.ManaSpring);
        Assert.AreEqual(14, RunBoons.Count);
        Assert.AreEqual(RunBoons.Count, Enum.GetValues(typeof(RunBoonId)).Length);
    }

    [Test]
    public void 古い10個のセーブを読めて追加分は0()
    {
        var old = new int[] { 1, 0, 0, 0, 0, 0, 0, 2, 0, 3 };
        RunBoons.RestoreFrom(old, 2);
        Assert.AreEqual(1, RunBoons.Stacks(RunBoonId.LongNeck));
        Assert.AreEqual(2, RunBoons.Stacks(RunBoonId.FullStomach));
        Assert.AreEqual(3, RunBoons.Stacks(RunBoonId.SharpEye));
        Assert.AreEqual(0, RunBoons.Stacks(RunBoonId.ThickHide));
        Assert.AreEqual(0, RunBoons.Stacks(RunBoonId.ManaSpring));

        var saved = new System.Collections.Generic.List<int>();
        RunBoons.CaptureTo(saved);
        Assert.AreEqual(14, saved.Count);
    }

    [Test]
    public void 外した後の待ちは下限1秒()
    {
        Assert.AreEqual(4f, RunBoons.ApplyMissCooldown(5f, 1), 0.0001f);
        Assert.AreEqual(2f, RunBoons.ApplyMissCooldown(5f, 3), 0.0001f);
        Assert.AreEqual(1f, RunBoons.ApplyMissCooldown(2f, 3), 0.0001f);
        Assert.AreEqual(0.5f, RunBoons.ApplyMissCooldown(0.5f, 3), 0.0001f);
    }

    [Test]
    public void 属性の倍率は属性ごと()
    {
        Assert.AreEqual(1.2f, RunBoons.ElementMul(ElementMask.Fire, 1, 0, 0), 0.0001f);
        Assert.AreEqual(1f, RunBoons.ElementMul(ElementMask.Ice, 1, 0, 0), 0.0001f);
        Assert.AreEqual(1.4f, RunBoons.ElementMul(ElementMask.Grass, 0, 0, 2), 0.0001f);
        Assert.AreEqual(1.6f, RunBoons.ElementMul(ElementMask.Ice, 0, 3, 0), 0.0001f);   // 足し算（掛け算なら 1.95）
        Assert.AreEqual(1f, RunBoons.ElementMul(ElementMask.None, 3, 3, 3), 0.0001f);
    }

    [Test]
    public void 食べて癒えるは1秒に1回()
    {
        Assert.IsTrue(RunBoons.CanHealNow(10f, float.NegativeInfinity));
        Assert.IsFalse(RunBoons.CanHealNow(10.5f, 10f));
        Assert.IsTrue(RunBoons.CanHealNow(11f, 10f));
        Assert.IsTrue(RunBoons.CanHealNow(12f, 10f));
    }

    [Test]
    public void 必ず入れる恵みは1枚目に固定される()
    {
        var rng = new System.Random(3);
        for (int t = 0; t < 50; t++)
        {
            RunBoonId[] r = RunBoons.RollChoices(rng, 3, null, RunBoonId.IceTongue);
            Assert.AreEqual(3, r.Length);
            Assert.AreEqual(RunBoonId.IceTongue, r[0]);
            CollectionAssert.AllItemsAreUnique(r);
        }
    }

    [Test]
    public void 必ず入れる恵みが上限か除外なら固定しない()
    {
        var rng = new System.Random(4);
        var ex = new System.Collections.Generic.List<RunBoonId> { RunBoonId.IceTongue };
        for (int t = 0; t < 50; t++)
            CollectionAssert.DoesNotContain(RunBoons.RollChoices(rng, 3, ex, RunBoonId.IceTongue), RunBoonId.IceTongue);

        for (int i = 0; i < RunBoons.MaxStacks; i++) RunBoons.Grant(RunBoonId.IceTongue);
        for (int t = 0; t < 50; t++)
        {
            RunBoonId[] r = RunBoons.RollChoices(rng, 3, null, RunBoonId.IceTongue);
            Assert.AreEqual(3, r.Length);
            CollectionAssert.DoesNotContain(r, RunBoonId.IceTongue);
        }
    }

    [Test]
    public void 同じ恵みは3回まで()
    {
        for (int i = 0; i < 5; i++) RunBoons.Grant(RunBoonId.LongNeck);
        Assert.AreEqual(RunBoons.MaxStacks, RunBoons.Stacks(RunBoonId.LongNeck));
        Assert.AreEqual(RunBoons.ReachMul(3), RunBoons.ReachMul(), 0.0001f);
    }

    [Test]
    public void 抽選は重複なしで上限の物を除く()
    {
        for (int i = 0; i < RunBoons.MaxStacks; i++) RunBoons.Grant(RunBoonId.SharpEye);
        var rng = new System.Random(1);
        for (int t = 0; t < 50; t++)
        {
            RunBoonId[] r = RunBoons.RollChoices(rng, 3);
            Assert.AreEqual(3, r.Length);
            CollectionAssert.AllItemsAreUnique(r);
            CollectionAssert.DoesNotContain(r, RunBoonId.SharpEye);
        }
    }

    [Test]
    public void 抽選は残りが少なければ少なく返す()
    {
        for (int id = 0; id < RunBoons.Count - 2; id++)
            for (int i = 0; i < RunBoons.MaxStacks; i++) RunBoons.Grant((RunBoonId)id);
        Assert.AreEqual(2, RunBoons.RollChoices(new System.Random(2), 3).Length);
    }

    [Test]
    public void ResetForRunで全部0になる()
    {
        for (int id = 0; id < RunBoons.Count; id++) RunBoons.Grant((RunBoonId)id);
        RunBoons.ResetForRun();
        for (int id = 0; id < RunBoons.Count; id++) Assert.AreEqual(0, RunBoons.Stacks((RunBoonId)id));
    }

    [Test]
    public void セーブして消して戻すと元に戻る()
    {
        RunBoons.Grant(RunBoonId.FullStomach);
        RunBoons.Grant(RunBoonId.FullStomach);
        RunBoons.Grant(RunBoonId.SharpEye);
        RunBoons.LastOfferedDepth = 4;
        var saved = new System.Collections.Generic.List<int>();
        RunBoons.CaptureTo(saved);
        Assert.AreEqual(RunBoons.Count, saved.Count);
        RunBoons.ResetForRun();
        Assert.AreEqual(0, RunBoons.Stacks(RunBoonId.FullStomach));
        RunBoons.RestoreFrom(saved, 4);
        Assert.AreEqual(2, RunBoons.Stacks(RunBoonId.FullStomach));
        Assert.AreEqual(1, RunBoons.Stacks(RunBoonId.SharpEye));
        Assert.AreEqual(4, RunBoons.LastOfferedDepth);
    }

    [Test]
    public void 戻すとき長さ不足_超過_nullでも落ちず上限で切る()
    {
        RunBoons.RestoreFrom(new int[] { 2 }, 0);
        Assert.AreEqual(2, RunBoons.Stacks(RunBoonId.LongNeck));
        Assert.AreEqual(0, RunBoons.Stacks(RunBoonId.BigMouth));

        var longList = new System.Collections.Generic.List<int>();
        for (int i = 0; i < RunBoons.Count + 5; i++) longList.Add(99);
        RunBoons.RestoreFrom(longList, -3);
        for (int id = 0; id < RunBoons.Count; id++) Assert.AreEqual(RunBoons.MaxStacks, RunBoons.Stacks((RunBoonId)id));
        Assert.AreEqual(0, RunBoons.LastOfferedDepth);

        RunBoons.RestoreFrom(null, 0);
        for (int id = 0; id < RunBoons.Count; id++) Assert.AreEqual(0, RunBoons.Stacks((RunBoonId)id));

        RunBoons.RestoreFrom(new int[] { -5 }, 0);
        Assert.AreEqual(0, RunBoons.Stacks(RunBoonId.LongNeck));
    }

    [Test]
    public void 名前と説明が全部ある()
    {
        foreach (RunBoonId id in Enum.GetValues(typeof(RunBoonId)))
        {
            Assert.IsFalse(string.IsNullOrEmpty(RunBoons.NameOf(id)), id.ToString());
            Assert.IsFalse(string.IsNullOrEmpty(RunBoons.DescOf(id)), id.ToString());
        }
    }
}
