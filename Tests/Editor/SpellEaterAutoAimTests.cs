using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>スペルイーターのオートエイムの選び方（SpellEaterAutoAimRules。2026-11-19）。シーンの物は使わない。</summary>
[Category("Quick")]
public class SpellEaterAutoAimTests
{
    static SpellEaterAutoAimRules.Candidate C(AutoAimKind kind, float distance, bool inRange = true, bool visible = true) =>
        new SpellEaterAutoAimRules.Candidate { kind = kind, distance = distance, inRange = inRange, visible = visible };

    [Test]
    public void 種類の優先順が先_遠くても魔法陣が勝つ()
    {
        var list = new List<SpellEaterAutoAimRules.Candidate>
        {
            C(AutoAimKind.Fairy, 1f),
            C(AutoAimKind.Soul, 1f),
            C(AutoAimKind.MagicWall, 1f),
            C(AutoAimKind.Projectile, 2f),
            C(AutoAimKind.MagicCircle, 9f),
        };
        Assert.AreEqual(4, SpellEaterAutoAimRules.Pick(list));
    }

    [Test]
    public void 優先順は_弾_魔法の壁_魂_妖精の順()
    {
        var list = new List<SpellEaterAutoAimRules.Candidate>
        {
            C(AutoAimKind.Fairy, 1f), C(AutoAimKind.Soul, 5f), C(AutoAimKind.MagicWall, 5f), C(AutoAimKind.Projectile, 5f),
        };
        Assert.AreEqual(3, SpellEaterAutoAimRules.Pick(list));
        list.RemoveAt(3);
        Assert.AreEqual(2, SpellEaterAutoAimRules.Pick(list));
        list.RemoveAt(2);
        Assert.AreEqual(1, SpellEaterAutoAimRules.Pick(list));
    }

    [Test]
    public void 同じ種類なら_近い物が勝つ()
    {
        var list = new List<SpellEaterAutoAimRules.Candidate>
        {
            C(AutoAimKind.Fairy, 6f), C(AutoAimKind.Fairy, 2f), C(AutoAimKind.Fairy, 4f),
        };
        Assert.AreEqual(1, SpellEaterAutoAimRules.Pick(list));
    }

    [Test]
    public void 届かない物_見えない物は選ばない_次点が選ばれる()
    {
        var list = new List<SpellEaterAutoAimRules.Candidate>
        {
            C(AutoAimKind.MagicCircle, 1f, inRange: false),
            C(AutoAimKind.MagicCircle, 1f, visible: false),
        };
        Assert.AreEqual(-1, SpellEaterAutoAimRules.Pick(list));
        list.Add(C(AutoAimKind.Fairy, 3f));
        Assert.AreEqual(2, SpellEaterAutoAimRules.Pick(list));
    }

    [Test]
    public void 候補が空なら_マイナス1()
    {
        Assert.AreEqual(-1, SpellEaterAutoAimRules.Pick(new List<SpellEaterAutoAimRules.Candidate>()));
        Assert.AreEqual(-1, SpellEaterAutoAimRules.Pick(null));
    }

    [Test]
    public void 上下の限界を超える向きは_限界に収まる()
    {
        Vector3 up = SpellEaterAutoAimRules.ClampPitch(new Vector3(0f, 10f, 1f), 65f);
        Assert.AreEqual(65f, Mathf.Asin(up.y) * Mathf.Rad2Deg, 0.01f);
        Assert.AreEqual(1f, up.magnitude, 0.001f);
        Assert.Greater(up.z, 0f);

        Vector3 down = SpellEaterAutoAimRules.ClampPitch(new Vector3(0f, -10f, 1f), 65f);
        Assert.AreEqual(-65f, Mathf.Asin(down.y) * Mathf.Rad2Deg, 0.01f);
    }

    [Test]
    public void 限界の内側の向きは_そのまま()
    {
        Vector3 d = new Vector3(0f, 1f, 1f).normalized;   // 45 度
        Vector3 r = SpellEaterAutoAimRules.ClampPitch(d, 65f);
        Assert.AreEqual(0f, (r - d).magnitude, 0.001f);
        Assert.AreEqual(Vector3.zero, SpellEaterAutoAimRules.ClampPitch(Vector3.zero, 65f));
    }
}
