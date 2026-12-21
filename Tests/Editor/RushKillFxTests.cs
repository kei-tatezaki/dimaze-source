using System.IO;
using NUnit.Framework;
using UnityEngine;

/// <summary>突進で倒したときの「ぶっ飛んで弾ける」演出（2026-11-19）の、既定値と部品の最低限の確認。</summary>
[Category("Quick")]
public class RushKillFxTests
{
    [Test]
    public void 調整値の既定は_筋が通っている()
    {
        Assert.Greater(RushKillTuning.LaunchSpeed, 16f, "死体はプレイヤーの突進(16)より速く飛ぶ");
        Assert.GreaterOrEqual(RushKillTuning.SurvivorPushMeters, 1f);
        Assert.LessOrEqual(RushKillTuning.SurvivorPushMeters, 1.6f);
        Assert.Greater(RushKillTuning.AshDurationScale, 0f);
        Assert.LessOrEqual(RushKillTuning.AshDurationScale, 1f);
    }

    [Test]
    public void 灰化の再生は_対象が無くても例外なく終わる()
    {
        var it = EnemyAshDissolveEffect.CoPlayAndDestroy(null, 0.2f);
        Assert.IsFalse(it.MoveNext());
    }

    [Test]
    public void シェーダーのファイルがあり_名前が合っている()
    {
        string path = Path.Combine(Application.dataPath, "_Project/RogueAI/Combat/VFX/RushKill/Resources/RushKill/S_RushSprite.shader");
        Assert.IsTrue(File.Exists(path), path);
        StringAssert.Contains("\"DIMAZE/RushSprite\"", File.ReadAllText(path));
    }
}
