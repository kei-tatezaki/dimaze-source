using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 会心の決まり（2026-11-18）。
/// ・敵の「必ず会心」条件（IGuaranteedCriticalSource）を満たすと、プレイヤーの一撃は 2 倍で、印が付く。
/// ・持続ダメージは会心にしない。
/// ・条件が無く、素の会心率が 0 なら、技の一撃も 2 倍にならない。
/// </summary>
[Category("Quick")]
public class CriticalRulesTests
{
    GameObject _go;
    GameObject _player;
    Health _hp;
    float _savedBase;

    sealed class AlwaysCritSource : MonoBehaviour, IGuaranteedCriticalSource
    {
        public bool GuaranteesCritical(in DamageHitContext context) => true;
    }

    [SetUp]
    public void SetUp()
    {
        _savedBase = PlayerCritRules.BaseChance;
        _player = new GameObject("TestPlayer");
        _player.tag = "Player";
        _go = new GameObject("TestEnemy");
        _hp = _go.AddComponent<Health>();
        _hp.maxHealth = 1000f;
        _hp.ResetHealthToMax();
        _hp.ReresolveDamageGuards();
    }

    [TearDown]
    public void TearDown()
    {
        PlayerCritRules.BaseChance = _savedBase;
        Object.DestroyImmediate(_go);
        Object.DestroyImmediate(_player);
    }

    DamageHitContext PlayerHit(bool skill = false, bool dot = false) =>
        new DamageHitContext(null, false, -1, _player.transform, skill, 0f, dot);

    [Test]
    public void 必ず会心の条件を満たせば_2倍で印が付く()
    {
        _go.AddComponent<AlwaysCritSource>();
        _hp.ReresolveDamageGuards();
        DamageHitContext seen = default;
        _hp.DamageApplied += (d, c) => seen = c;
        Assert.IsTrue(_hp.TryTakeDamage(10f, PlayerHit()));
        Assert.AreEqual(980f, _hp.CurrentHealth, 0.01f);
        Assert.IsTrue(seen.IsCritical);
    }

    [Test]
    public void 持続ダメージは会心にならない()
    {
        _go.AddComponent<AlwaysCritSource>();
        _hp.ReresolveDamageGuards();
        Assert.IsTrue(_hp.TryTakeDamage(10f, PlayerHit(dot: true)));
        Assert.AreEqual(990f, _hp.CurrentHealth, 0.01f);
    }

    [Test]
    public void 条件が無く素の会心率が0なら_技の一撃は2倍にならない()
    {
        PlayerCritRules.BaseChance = 0f;
        Assert.IsTrue(_hp.TryTakeDamage(10f, PlayerHit(skill: true)));
        Assert.AreEqual(990f, _hp.CurrentHealth, 0.01f);
    }
}
