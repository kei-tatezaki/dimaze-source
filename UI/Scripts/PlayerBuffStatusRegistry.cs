using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 「今プレイヤーに何がかかっているか」の登録所。
///
/// <para>
/// HUD が各バフのコントローラを直接知りに行くと、バフを 1 つ足すたびに
/// HUD を書き換えることになる。ここを間に挟んで、<b>効果側が自分を名乗る</b>形にする。
/// HUD はこの一覧を読むだけで、どんなバフがあるかを知らない。
/// </para>
///
/// <para>
/// 残り時間は実時間（<c>Time.unscaledTime</c>）で持つ。吸収のスロー中に
/// バフの残りが伸びたら、絵と実際の効果時間がずれる。
/// </para>
/// </summary>
public static class PlayerBuffStatusRegistry
{
    public readonly struct Entry
    {
        public readonly string Key;
        public readonly Sprite Icon;
        public readonly Color Tint;
        public readonly float RemainingSeconds;
        public readonly float TotalSeconds;

        public Entry(string key, Sprite icon, Color tint, float remaining, float total)
        {
            Key = key;
            Icon = icon;
            Tint = tint;
            RemainingSeconds = remaining;
            TotalSeconds = total;
        }

        /// <summary>残り割合。リング表示に使う。</summary>
        public float Remaining01 =>
            TotalSeconds > 0.001f ? Mathf.Clamp01(RemainingSeconds / TotalSeconds) : 0f;
    }

    sealed class Record
    {
        public Sprite Icon;
        public Color Tint;
        public float TotalSeconds;
        public float ExpiresAtUnscaled;
        public int Order;
    }

    static readonly Dictionary<string, Record> s_records = new();
    static readonly List<string> s_expired = new();
    static int s_nextOrder;

    /// <summary>
    /// Play を押し直したときに前回の残骸が残らないようにする。
    /// static はドメインリロードを切っていると生き残るので、明示的に消す。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay() => ClearAll();

    /// <summary>
    /// バフを登録する。同じ key で呼び直すと期限を伸ばす（縮めない）。
    /// icon が空でも登録はする ―― HUD 側でアイコン無しとして扱う。
    /// </summary>
    public static void Set(string key, Sprite icon, Color tint, float durationSeconds)
    {
        if (string.IsNullOrEmpty(key) || durationSeconds <= 0f)
            return;

        float until = Time.unscaledTime + durationSeconds;

        if (s_records.TryGetValue(key, out Record record))
        {
            // 弱い薬を飲んで表示だけ先に消えるのを防ぐ。
            record.ExpiresAtUnscaled = Mathf.Max(record.ExpiresAtUnscaled, until);
            record.TotalSeconds = Mathf.Max(record.TotalSeconds, durationSeconds);
            if (icon != null)
                record.Icon = icon;
            record.Tint = tint;
            return;
        }

        s_records[key] = new Record
        {
            Icon = icon,
            Tint = tint,
            TotalSeconds = durationSeconds,
            ExpiresAtUnscaled = until,
            Order = s_nextOrder++,
        };
    }

    public static void Clear(string key)
    {
        if (!string.IsNullOrEmpty(key))
            s_records.Remove(key);
    }

    public static void ClearAll()
    {
        s_records.Clear();
        s_expired.Clear();
        s_nextOrder = 0;
    }

    public static bool IsActive(string key) =>
        s_records.TryGetValue(key, out Record record)
        && record.ExpiresAtUnscaled > Time.unscaledTime;

    /// <summary>
    /// 生きているバフを登録順に <paramref name="buffer"/> へ詰める。切れたものはここで捨てる。
    /// 毎フレーム呼ばれる想定なので、リストは呼び出し側で使い回す。
    /// </summary>
    public static int CollectActive(List<Entry> buffer)
    {
        if (buffer == null)
            return 0;

        buffer.Clear();
        if (s_records.Count == 0)
            return 0;

        float now = Time.unscaledTime;

        s_expired.Clear();
        foreach (KeyValuePair<string, Record> pair in s_records)
        {
            if (pair.Value.ExpiresAtUnscaled <= now)
                s_expired.Add(pair.Key);
        }

        for (int i = 0; i < s_expired.Count; i++)
            s_records.Remove(s_expired[i]);

        foreach (KeyValuePair<string, Record> pair in s_records)
        {
            Record record = pair.Value;
            buffer.Add(new Entry(
                pair.Key,
                record.Icon,
                record.Tint,
                record.ExpiresAtUnscaled - now,
                record.TotalSeconds));
        }

        // 登録順で並べる。順番が毎フレーム入れ替わると、アイコンが踊って読めない。
        buffer.Sort(CompareByOrder);
        return buffer.Count;
    }

    static int CompareByOrder(Entry a, Entry b)
    {
        int orderA = s_records.TryGetValue(a.Key, out Record ra) ? ra.Order : 0;
        int orderB = s_records.TryGetValue(b.Key, out Record rb) ? rb.Order : 0;
        return orderA.CompareTo(orderB);
    }
}
