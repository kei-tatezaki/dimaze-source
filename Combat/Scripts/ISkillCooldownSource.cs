using System;

/// <summary>
/// クールダウン HUD が読む最小の口。
///
/// DIM DECOY（その場に凍結する囮）と ドレインホール（前方へ押し出す網）は同じ枠に出るので、
/// HUD 側がどちらか一方の具象型に縛られないようにここで挟む。
/// 敵が増えて囮を別枠のスキルとして復活させるときも、HUD を書き換えずに済む。
/// </summary>
public interface ISkillCooldownSource
{
    /// <summary>クールダウンの残り秒（実時間）。</summary>
    float CooldownRemainingSeconds { get; }

    /// <summary>クールダウンの全長（実時間）。残量の割合を出すのに使う。</summary>
    float CooldownTotalSeconds { get; }

    /// <summary>押したが出せなかったとき。「スカッ」の揺れに使う。</summary>
    event Action OnCastRejected;
}
