using System.Collections.Generic;

/// <summary>
/// 「いま、渦で飲める攻撃が来ている」を1箇所で持つ旗。
///
/// <b>なぜ要るのか。</b>
/// 飲める物に印を付けても、遊んだ人は「何が吸えるか分からない」と言った。
/// 理由は2つあって、片方は印の出るタイミングが間違っていたこと（発射した瞬間に消えていた）。
/// もう片方は、<b>「印が無い＝吸えない」は知覚できない</b>ということ。
/// 人は<b>無い物に気づけない</b>ので、突進が来たときに
/// 「シャードが出ていないから物理だ」と読むのは、ルールを暗記した人にしかできない。
///
/// なので敵側だけでなく<b>プレイヤーの手元</b>にも出す。
/// 常に視界にある自分の UI が反応すれば、反応しない時との差が体で分かる ――
/// 「無い」を読ませるのではなく、「有る」を毎回見せて差を作る。
///
/// この旗はその出どころ。誰が飲める脅威を出しているかは問わず、
/// <b>1つでも生きていれば true</b> になる。
/// </summary>
public static class AbsorbableThreatSignal
{
    /// <summary>
    /// 生きている脅威。数ではなく実体で持つ ―― 数だけだと、
    /// 破棄の経路が増えたときに Release の呼び忘れで永久に立ちっぱなしになる。
    /// 実体で持てば、消えた物を掃除して自然に戻せる。
    /// </summary>
    static readonly HashSet<UnityEngine.Object> s_sources = new();

    /// <summary>飲める攻撃が1つでも出ているか。</summary>
    public static bool IsActive
    {
        get
        {
            Prune();
            return s_sources.Count > 0;
        }
    }

    public static void Retain(UnityEngine.Object source)
    {
        if (source != null)
            s_sources.Add(source);
    }

    public static void Release(UnityEngine.Object source)
    {
        if (source != null)
            s_sources.Remove(source);
    }

    /// <summary>
    /// 今生きている脅威を写す（2026-10-26 HUD の渦が「何の魔法が来ているか」を出すため）。
    /// 中身は EnemySkillRewardOnDeath（溜め）・EnemyRangedProjectile（飛んでいる弾）・MagicWall など。
    /// </summary>
    public static void CopySources(List<UnityEngine.Object> into)
    {
        if (into == null)
            return;
        into.Clear();
        Prune();
        into.AddRange(s_sources);
    }

    /// <summary>シーン遷移などで丸ごと消えたときの保険。</summary>
    public static void Clear() => s_sources.Clear();

    /// <summary>
    /// 破棄済みの参照を落とす。
    /// Unity の破棄済みオブジェクトは <c>== null</c> が true になるが
    /// HashSet からは自動で消えないので、読むたびに掃除する。
    /// </summary>
    static void Prune()
    {
        if (s_sources.Count == 0)
            return;

        s_sources.RemoveWhere(o => o == null);
    }
}
