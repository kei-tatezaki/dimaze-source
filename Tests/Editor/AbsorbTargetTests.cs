using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 吸ったとき、反応するのは「攻撃した敵 1 体だけ」であること（2026-10-16 の不具合の再発防止）。
/// 部屋の親（LayerEnemies_0 など）の下に敵を 2 体並べて確かめる。
/// </summary>
[Category("Quick")]
public class AbsorbTargetTests
{
    GameObject _room, _a, _b, _hitbox;
    FakeAbsorbReceiver _ra, _rb;

    [SetUp]
    public void SetUp()
    {
        _room = new GameObject("TestRoom_LayerEnemies");
        _a = MakeEnemy("EnemyA");
        _b = MakeEnemy("EnemyB");
        _ra = _a.AddComponent<FakeAbsorbReceiver>();
        _rb = _b.AddComponent<FakeAbsorbReceiver>();
        _hitbox = new GameObject("MeleeHitbox", typeof(BoxCollider));
        _hitbox.transform.SetParent(_a.transform, false);
        _hitbox.AddComponent<MeleeDamageHitbox>();
    }

    GameObject MakeEnemy(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_room.transform, false);
        go.AddComponent<EnemyCombatVitality>();
        return go;
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_room);

    [Test]
    public void 近接判定の攻撃者は_部屋ではなく敵1体()
    {
        var hb = _hitbox.GetComponent<MeleeDamageHitbox>();
        // 生成のされ方によっては Awake で部屋の親が入る（以前の壊れ方）。それでも敵 1 体を返すこと。
        typeof(MeleeDamageHitbox).GetField("dealerRoot", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(hb, _room.transform);
        Assert.AreSame(_a.transform, hb.DealerRoot);
    }

    [Test]
    public void 子から敵の本体をたどれる()
    {
        Assert.AreSame(_a.transform, EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(_hitbox.transform));
    }

    [Test]
    public void 中断は吸われた敵にだけ届く()
    {
        EnemyAbsorbCancelDispatcher.Dispatch(_hitbox.transform, "Test", null);
        Assert.AreEqual(1, _ra.Count, "吸われた敵");
        Assert.AreEqual(0, _rb.Count, "隣の敵");
    }

    [Test]
    public void 部屋の親が来ても_誰にも中断を配らない()
    {
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
        EnemyAbsorbCancelDispatcher.Dispatch(_room.transform, "Test", null);
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
        Assert.AreEqual(0, _ra.Count);
        Assert.AreEqual(0, _rb.Count);
    }

    [Test]
    public void グリッチは敵1体だけ_部屋の親ならしない()
    {
        MethodInfo resolve = typeof(EnemyDimGlitch).GetMethod("ResolveEnemyRoot", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.AreSame(_a.transform, resolve.Invoke(null, new object[] { _hitbox.transform }));
        Assert.IsNull(resolve.Invoke(null, new object[] { _room.transform }));
    }
}
