using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 同時に攻撃できる敵の数を絞る「順番の札」（2026-11-11 テスター「敵に隙がなくて強すぎる」→ 本人 OK の案 D）。
///
/// 攻撃を始める前に札を取り、攻撃が終わったら返す。札が無い敵は攻撃を始めず、間合いの外で様子を見る。
/// 数が多い部屋でも「今こっちに来ているのは 2 体」と読めるようにする（アクションゲームの定番）。
/// 札は 2 つの束に分ける: 普通の敵（ゴロツキなど）と、群れの雑魚（子ゴロツキ）。雑魚は普通の敵の札を取らない。
/// </summary>
public static class EnemyAttackTokens
{
    public enum Pool { Main, Minor, None }

    /// <summary>普通の敵が同時に攻撃できる数。</summary>
    public static int MaxMain = 2;
    /// <summary>群れの雑魚が同時に攻撃できる数。</summary>
    public static int MaxMinor = 3;
    /// <summary>false で札を使わない（全員が好きに攻撃する。前の動き）。</summary>
    public static bool Enabled = true;

    static readonly List<Object> s_main = new List<Object>();
    static readonly List<Object> s_minor = new List<Object>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_main.Clear();
        s_minor.Clear();
    }

    static List<Object> ListFor(Pool pool) => pool == Pool.Minor ? s_minor : s_main;
    static int MaxFor(Pool pool) => pool == Pool.Minor ? MaxMinor : MaxMain;

    /// <summary>札を取る（もう持っていれば true）。取れなければ false＝今は攻撃しない。</summary>
    public static bool TryAcquire(Object holder, Pool pool)
    {
        if (!Enabled || pool == Pool.None || holder == null)
            return true;
        var list = ListFor(pool);
        list.RemoveAll(o => o == null);   // 倒された・消えた敵の札を回収
        if (list.Contains(holder))
            return true;
        if (list.Count >= Mathf.Max(1, MaxFor(pool)))
            return false;
        list.Add(holder);
        return true;
    }

    /// <summary>札を返す（持っていなければ何もしない）。</summary>
    public static void Release(Object holder)
    {
        if (holder == null)
            return;
        s_main.Remove(holder);
        s_minor.Remove(holder);
    }

    public static bool Holds(Object holder) => holder != null && (s_main.Contains(holder) || s_minor.Contains(holder));

    /// <summary>確認用: 今札を持っている数。</summary>
    public static int CountHeld(Pool pool)
    {
        var list = ListFor(pool);
        list.RemoveAll(o => o == null);
        return list.Count;
    }
}
