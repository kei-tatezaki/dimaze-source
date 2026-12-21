using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 弱点属性は会心（2026-11-18 夜）。弱点の属性で当てると 2 倍、ほかの属性は 1 倍。止めれば 1 倍。表は何も無い物に弱点を付けない。
/// EditMode では EnsureOn が早く戻るので、部品を手で付けて Configure する。
/// </summary>
[Category("Quick")]
public class EnemyWeaknessTests
{
    GameObject _go;
    GameObject _player;
    Health _hp;
    float _savedBase;
    bool _savedEnabled;

    [SetUp]
    public void SetUp()
    {
        // Play した後のエディタでは、属性の見た目（火傷の火花など）の static な購読が残り、EditMode で Destroy のエラーを出す。試験の対象外なので無視する
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
        _savedBase = PlayerCritRules.BaseChance;
        _savedEnabled = EnemyWeaknessRules.Enabled;
        PlayerCritRules.BaseChance = 0f;
        EnemyWeaknessRules.Enabled = true;
        _player = new GameObject("TestPlayer");
        _player.tag = "Player";
        _go = new GameObject("TestEnemy");
        _hp = _go.AddComponent<Health>();
        _hp.maxHealth = 1000f;
        _hp.ResetHealthToMax();
        _go.AddComponent<EnemyElementWeakness>().Configure(ElementMask.Fire);
        _hp.ReresolveDamageGuards();
    }

    [TearDown]
    public void TearDown()
    {
        PlayerCritRules.BaseChance = _savedBase;
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
        EnemyWeaknessRules.Enabled = _savedEnabled;
        Object.DestroyImmediate(_go);
        Object.DestroyImmediate(_player);
    }

    DamageHitContext PlayerHit(ElementMask e) =>
        new DamageHitContext(null, false, -1, _player.transform, false, 0f, false).WithElements(e);

    [Test]
    public void 弱点の属性なら2倍_別の属性なら1倍()
    {
        Assert.IsTrue(_hp.TryTakeDamage(10f, PlayerHit(ElementMask.Fire)));
        Assert.AreEqual(980f, _hp.CurrentHealth, 0.01f);
        Assert.IsTrue(_hp.TryTakeDamage(10f, PlayerHit(ElementMask.Ice)));
        Assert.AreEqual(970f, _hp.CurrentHealth, 0.01f);
    }

    [Test]
    public void 弱点を止めると1倍()
    {
        EnemyWeaknessRules.Enabled = false;
        Assert.IsTrue(_hp.TryTakeDamage(10f, PlayerHit(ElementMask.Fire)));
        Assert.AreEqual(990f, _hp.CurrentHealth, 0.01f);
    }

    [Test]
    public void 何も付いていないオブジェクトは弱点なし()
    {
        var bare = new GameObject("Bare");
        try
        {
            Assert.AreEqual(ElementMask.None, EnemyWeaknessRules.Resolve(bare));
        }
        finally
        {
            Object.DestroyImmediate(bare);
        }
    }
}
