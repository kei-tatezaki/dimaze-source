using UnityEngine;

/// <summary>
/// バックパックの中で動くチュートリアルが重ならないようにするための、共有の札（2026-11-18）。
///
/// <para>
/// バックパックの中で説明を出すものは（例: 将来の「2 本目の武器を拾った」チュートリアル）、出す前に <see cref="TryClaim"/> で札を取り、
/// 終わったら <see cref="Release"/> で返す。札を持てるのは同時に 1 つだけ。
/// </para>
/// <para>
/// スペルイーターのポイントのチュートリアル（<see cref="SpellEaterPointTutorial"/>）は譲る側。バックパックが開いてから少し（0.35 秒）待って札を取りに行くので、
/// 開いた瞬間に札を取るチュートリアルが必ず先に出る。札が埋まっていたら、次にバックパックを開き直した時まで待つ。
/// </para>
/// </summary>
public static class BackpackTutorialGate
{
    /// <summary>札を持っているものの id。誰も持っていなければ null。</summary>
    public static string Owner { get; private set; }

    public static bool IsBusy => Owner != null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Owner = null; }

    /// <summary>札を取る。空いているか、すでに自分が持っていれば true。</summary>
    public static bool TryClaim(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        if (Owner == null || Owner == id)
        {
            Owner = id;
            return true;
        }
        return false;
    }

    /// <summary>札を返す。持ち主が id のときだけ返る（他人の札は外さない）。</summary>
    public static void Release(string id)
    {
        if (Owner != null && Owner == id) Owner = null;
    }

    /// <summary>シーンの切り替え・テスト用: 持ち主に関係なく空にする。</summary>
    public static void ForceClear() { Owner = null; }
}
