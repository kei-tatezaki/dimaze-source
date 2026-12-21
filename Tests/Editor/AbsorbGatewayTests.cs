using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 吸収の入口（PlayerAbsorbState.NotifyAbsorbSuccess）の決まり（2026-10-16）。
/// ・相手は敵 1 体に直す。部屋の親なら相手なし。
/// ・種類を記録する（渡されなければ推し量る）。
/// ・同じ詠唱は 2 回吸えない。次の攻撃ならまた吸える。
/// </summary>
[Category("Quick")]
public class AbsorbGatewayTests
{
    GameObject _room, _a, _b, _child;
    EnemySkillRewardOnDeath _rewardA;
    int _fired;
    float _savedTimeScale;

    void OnFired(Transform dealer) => _fired++;

    [SetUp]
    public void SetUp()
    {
        _savedTimeScale = Time.timeScale;
        PlayerAbsorbState.ClearAbsorbMemoryForTests();
        _room = new GameObject("TestRoom_LayerEnemies");
        _a = new GameObject("EnemyA");
        _a.transform.SetParent(_room.transform, false);
        _a.AddComponent<EnemyCombatVitality>();
        _rewardA = _a.AddComponent<EnemySkillRewardOnDeath>();
        _b = new GameObject("EnemyB");
        _b.transform.SetParent(_room.transform, false);
        _b.AddComponent<EnemyCombatVitality>();
        _child = new GameObject("Part");
        _child.transform.SetParent(_a.transform, false);
        _fired = 0;
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += OnFired;
    }

    [TearDown]
    public void TearDown()
    {
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= OnFired;
        PlayerAbsorbState.ClearAbsorbMemoryForTests();
        Object.DestroyImmediate(_room);
        Time.timeScale = _savedTimeScale;
    }

    [Test]
    public void 相手は敵1体の本体に直される()
    {
        PlayerAbsorbState.NotifyAbsorbSuccess(_child.transform, "X", null, AbsorbKind.Projectile);
        Assert.AreSame(_a.transform, PlayerAbsorbState.LastAbsorbDealer);
    }

    [Test]
    public void 部屋の親が来たら_相手なしになる()
    {
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
        PlayerAbsorbState.NotifyAbsorbSuccess(_room.transform, "X", null, AbsorbKind.Projectile);
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
        Assert.IsNull(PlayerAbsorbState.LastAbsorbDealer);
    }

    [Test]
    public void 種類が記録される_名前が_Castなら魔法陣()
    {
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "FireBall_Cast", null);
        Assert.AreEqual(AbsorbKind.Circle, PlayerAbsorbState.LastAbsorbKind);
        PlayerAbsorbState.ClearAbsorbMemoryForTests();
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "SpinCharge", null, AbsorbKind.Body);
        Assert.AreEqual(AbsorbKind.Body, PlayerAbsorbState.LastAbsorbKind);
    }

    [Test]
    public void 同じ詠唱は2回吸えない_魔法陣と体の両方から届いても1回()
    {
        _rewardA.BeginAttack("SpinCharge");
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "SpinCharge", null, AbsorbKind.Body);
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "SpinCharge", null, AbsorbKind.Circle);
        Assert.AreEqual(1, _fired);
    }

    [Test]
    public void 次の攻撃なら_また吸える()
    {
        _rewardA.BeginAttack("SpinCharge");
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "SpinCharge", null, AbsorbKind.Circle);
        _rewardA.EndAttack("SpinCharge");
        _rewardA.BeginAttack("SpinCharge");
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "SpinCharge", null, AbsorbKind.Circle);
        Assert.AreEqual(2, _fired);
    }

    [Test]
    public void 別の敵の詠唱は別に吸える()
    {
        _rewardA.BeginAttack("SpinCharge");
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "SpinCharge", null, AbsorbKind.Circle);
        PlayerAbsorbState.NotifyAbsorbSuccess(_b.transform, "SpinCharge", null, AbsorbKind.Circle);
        Assert.AreEqual(2, _fired);
    }

    [Test]
    public void 弾は何発でも吸える()
    {
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "Bolt", null, AbsorbKind.Projectile);
        PlayerAbsorbState.NotifyAbsorbSuccess(_a.transform, "Bolt", null, AbsorbKind.Projectile);
        Assert.AreEqual(2, _fired);
    }

    [Test]
    public void 戦闘の本体_敵は1体_それ以外はroot()
    {
        Assert.AreSame(_a.transform, CombatRoot.Of(_child.transform));
        Assert.IsTrue(CombatRoot.IsContainerOfEnemies(_room.transform));
        Assert.IsFalse(CombatRoot.IsContainerOfEnemies(_a.transform));
        Assert.IsFalse(CombatRoot.Same(_a.transform, _b.transform));
        var lone = new GameObject("Prop");
        try { Assert.AreSame(lone.transform, CombatRoot.Of(lone.transform)); }
        finally { Object.DestroyImmediate(lone); }
    }
}
