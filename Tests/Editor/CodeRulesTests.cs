using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// 書き方の決まりを、ソースを読んで確かめる（2026-10-16）。新しく書いたコードが決まりを外れたら落ちる。
///
/// 1. HP を直接減らさない（.TakeDamage / .TakeDamageIgnoringDefense）。
///    プレイヤーの攻撃は CombatHit.Apply を通す（効いたときだけ反応が出る・記録が漏れない）。
///    今ある直接呼び出し（敵・罠・状態異常など）は下の一覧に載せてある。新しい場所で直接呼ぶなら、
///    CombatHit を使うか、理由を書いてこの一覧に足すこと。
/// 2. 敵のコードで transform.root を使わない。敵は部屋の親の下にいるので、root は敵 1 体ではない。
///    CombatRoot.Of を使う。
/// </summary>
[Category("Quick")]
public class CodeRulesTests
{
    const string Root = "Assets/_Project/RogueAI";

    // 直接 HP を減らしてよい（今はまだそうなっている）ファイル。プレイヤー → 敵以外の経路が中心。
    static readonly HashSet<string> DirectDamageAllowed = new HashSet<string>
    {
        "Health.cs", "CombatHit.cs",
        // 敵 → プレイヤー（PlayerDamageReceiveGate を通してから当てる）
        "MeleeDamageHitbox.cs", "EnemyRangedProjectile.cs", "WizardFireBoltAttack.cs", "CombatAIController.cs",
        "ElderContaminatedTreantRootEruptionAttack.cs", "ElderContaminatedTreantRootSpikeLaneAttack.cs",
        // 罠
        "Icicle.cs", "MagicSigilTrap.cs", "MagmaVent.cs", "StoneBallTrap.cs", "TrapRollingBall.cs",
        // 状態異常・ダウン・部位
        "EnemyPoisonDot.cs", "EnemyElementStatus.cs", "EnemyDownGauge.cs", "PlayerStatusAilmentController.cs", "BodyPart.cs",
        // 仲間・乗り物・デバッグ（後で CombatHit へ）
        "NpcCompanionCodeMeleeAttack.cs", "BikeVehicleController.cs", "HpDebugKeyInputRuntime.cs",
        // 炎の突進の燃える床（2026-10-22。プレイヤーへは PlayerDamageReceiveGate を通す）
        "ElementRushTrail.cs",
    };

    // 敵のフォルダで .root を使っている既知のファイル（後で CombatRoot へ）。
    static readonly HashSet<string> EnemyRootAllowed = new HashSet<string>
    {
        "WizardFireBoltAttack.cs",            // 視線チェック・プレイヤー判定
        "EnemyCombatThreatTargeting.cs",      // プレイヤー側のルートを探す（プレイヤーは一番上なので可）
        "EnemyVisionHumanTargetAcquirer.cs",  // 人の判定（プレイヤー・仲間）
        "EnemyCombatVitality.cs",             // 踏ん張り音の床判定
        "SpawnMajakAirSlashSkillEffect.cs",   // プレイヤーが撃つ技（持ち主はプレイヤー）
    };

    static readonly Regex DirectDamage = new Regex(@"\.TakeDamage(IgnoringDefense)?\(");
    static readonly Regex DotRoot = new Regex(@"\.root\b");

    static IEnumerable<(string path, string file, string line, int no)> CodeLines()
    {
        foreach (string f in Directory.GetFiles(Root, "*.cs", SearchOption.AllDirectories))
        {
            string p = f.Replace('\\', '/');
            if (p.Contains("/Tests/") || p.Contains("~"))
                continue;
            string[] lines = File.ReadAllLines(f);
            for (int i = 0; i < lines.Length; i++)
            {
                string s = lines[i].Trim();
                if (s.StartsWith("//") || s.StartsWith("*"))
                    continue;
                yield return (p, Path.GetFileName(p), s, i + 1);
            }
        }
    }

    [Test]
    public void HPを直接減らすのは決まった場所だけ()
    {
        var bad = new StringBuilder();
        foreach (var l in CodeLines())
            if (DirectDamage.IsMatch(l.line) && !DirectDamageAllowed.Contains(l.file))
                bad.AppendLine($"{l.path}:{l.no}  {l.line}");
        Assert.IsTrue(bad.Length == 0, "\nCombatHit.Apply（または Health.TryTakeDamage）を使う:\n" + bad);
    }

    [Test]
    public void 敵のコードでtransform_rootを使わない()
    {
        var bad = new StringBuilder();
        foreach (var l in CodeLines())
        {
            bool enemyCode = l.path.Contains("/Characters/Enemies/") || l.path.Contains("/Combat/Scripts/Enemy/");
            if (enemyCode && DotRoot.IsMatch(l.line) && !EnemyRootAllowed.Contains(l.file))
                bad.AppendLine($"{l.path}:{l.no}  {l.line}");
        }
        Assert.IsTrue(bad.Length == 0, "\nCombatRoot.Of を使う:\n" + bad);
    }
}
