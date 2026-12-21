using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵の「構え」で斬り落とせる、プレイヤーの魔法弾。
///
/// <para>
/// 斬れるのは<b>魔力を使う飛び道具だけ</b>（氷槍・火球・ヘドロ）。剣気（剣のスキル）は斬らない。
/// 「魔力を使うものだけ吸える」と同じ線引きにしておくと、
/// 吸える／斬られる の2つが同じルールで読める。
/// </para>
///
/// 光線（見張りのレーザー）は弾ではなく即着弾なので、ここには載らない ―― 構えを抜ける答えになる。
/// </summary>
public interface IMagicGuardCuttable
{
    /// <summary>当たり判定の中心（見た目の頭）。</summary>
    Vector3 GuardProbePosition { get; }

    /// <summary>今の速度（m/s）。先読みに使う。</summary>
    Vector3 GuardVelocity { get; }

    /// <summary>まだ飛んでいて、斬ってよいか。</summary>
    bool IsCuttableNow { get; }

    /// <summary>
    /// 斬り落とされた。ダメージも爆発も出さずに消える。
    /// 演出（火花・音）は斬った側が出す。
    /// </summary>
    void CutByMagicGuard(Vector3 cutPoint);
}

/// <summary>飛んでいる <see cref="IMagicGuardCuttable"/> の一覧。弾が自分で出入りする。</summary>
public static class MagicGuardCuttableRegistry
{
    static readonly List<IMagicGuardCuttable> s_active = new List<IMagicGuardCuttable>();

    public static IReadOnlyList<IMagicGuardCuttable> Active => s_active;

    public static void Register(IMagicGuardCuttable item)
    {
        if (item != null && !s_active.Contains(item))
            s_active.Add(item);
    }

    public static void Unregister(IMagicGuardCuttable item)
    {
        if (item != null)
            s_active.Remove(item);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnDomainReload() => s_active.Clear();
}
