using UnityEngine;

/// <summary>アイテム使用のゲームプレイ効果（演出は ItemUsePresentationDefinition 側）。</summary>
public abstract class ItemUseEffect : ScriptableObject
{
    public virtual bool CanExecute(in ItemUseContext context, out string failReason)
    {
        failReason = null;
        return true;
    }

    public abstract bool Execute(in ItemUseContext context, out string failReason);

    /// <summary>
    /// 持ち物の情報欄に出す 1 行（「HP を 5 回復」など）。出さないなら null。
    ///
    /// <para>
    /// <b>説明文を手で書かせないための口。</b>回復量や持続時間を別の文字列として持つと、
    /// 効果の数値をいじったときに説明だけ古いまま残る ―― プレイヤーから見れば
    /// 「効果が壊れている」のと区別がつかない。効果を持っている本人に喋らせる。
    /// </para>
    /// </summary>
    public virtual string DescribeForTooltip() => null;
}
