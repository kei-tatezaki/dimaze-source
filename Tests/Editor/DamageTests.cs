using NUnit.Framework;
using UnityEngine;

/// <summary>
/// ダメージの入口（Health の芯・CombatHit）の決まり（2026-10-16）。
/// ・効いたかどうかが返る。弾かれたら HP は減らず false。
/// ・防御無視の経路も、同じ決まり（ガード・死亡済み）を通る。
/// </summary>
[Category("Quick")]
public class DamageTests
{
    GameObject _go;
    Health _hp;

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("TestEnemy");
        _hp = _go.AddComponent<Health>();
        _hp.maxHealth = 100f;
        _hp.ResetHealthToMax();
        _hp.ReresolveDamageGuards();
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_go);

    [Test]
    public void 効いたらHPが減ってtrue()
    {
        Assert.IsTrue(_hp.TryTakeDamage(30f, default));
        Assert.AreEqual(70f, _hp.CurrentHealth, 0.01f);
    }

    [Test]
    public void ガードで弾かれたら_HPは減らずfalse()
    {
        var guard = _go.AddComponent<FakeDamageGuard>();
        _hp.ReresolveDamageGuards();
        Assert.IsFalse(_hp.TryTakeDamage(30f, default));
        Assert.AreEqual(100f, _hp.CurrentHealth, 0.01f);
        Assert.AreEqual(1, guard.Blocked);
    }

    [Test]
    public void 防御無視でもガードは効く()
    {
        _go.AddComponent<FakeDamageGuard>();
        _hp.ReresolveDamageGuards();
        Assert.IsFalse(_hp.TryTakeDamage(30f, default, ignoreDefense: true));
        Assert.AreEqual(100f, _hp.CurrentHealth, 0.01f);
    }

    [Test]
    public void 倒れた相手には効かない()
    {
        Assert.IsTrue(_hp.TryTakeDamage(1000f, default));
        Assert.IsTrue(_hp.IsDead);
        Assert.IsFalse(_hp.TryTakeDamage(10f, default));
    }

    [Test]
    public void 命中の入口は_弾かれたらfalse_効いたらtrue()
    {
        var guard = _go.AddComponent<FakeDamageGuard>();
        _hp.ReresolveDamageGuards();
        Assert.IsFalse(CombatHit.Apply(_hp, 20f, default, HitFeedback.DamageOnly));
        guard.Block = false;
        Assert.IsTrue(CombatHit.Apply(_hp, 20f, default, HitFeedback.DamageOnly));
        Assert.AreEqual(80f, _hp.CurrentHealth, 0.01f);
    }

    [Test]
    public void 古い呼び方も同じ芯を通る()
    {
        _hp.TakeDamage(10f);
        _hp.TakeDamageIgnoringDefense(10f);
        Assert.AreEqual(80f, _hp.CurrentHealth, 0.01f);
    }
}
