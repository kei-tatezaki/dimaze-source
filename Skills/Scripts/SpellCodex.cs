using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 魔法図鑑の記録（2026-11-12 設計 §5）。見た・食べた（回数）・「すぐ養分にする」。死んでも残る。
/// 2026-11-18 から<b>スロットのセーブ</b>（<see cref="GameSlotSaveData.codex"/>）に入る。ここは PlayerPrefs に書かない。
/// 中身はスロットを有効にしたとき <see cref="Import"/> で入り、<see cref="GameSessionState.SaveCheckpoint"/> が <see cref="Export"/> で書き出す。
/// </summary>
public static class SpellCodex
{
    /// <summary>旧セーブ（v4 以前）の置き場。読むだけ（移行用）。書かない・消さない。</summary>
    public const string LegacyPrefsKey = "DIMAZE.SpellCodex.v1";

    static SpellCodexSaveData s_data;
    static int s_reloading;
    public static event Action Changed;

    /// <summary>Import / ResetToEmpty の最中だけ true（聞き手が「食べた」ではなく読み込みだと分かるように）。</summary>
    public static bool IsReloading => s_reloading > 0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Changed = null; FirstEaten = null; Eaten = null;
        ResetToEmpty(false);   // ドメインリロードが切ってあっても、前の再生の中身を持ち越さない
    }
    /// <summary>初めて食べた（図鑑に新しく載った）魔法。図鑑の「NEW」の印に使う。</summary>
    public static event Action<string> FirstEaten;
    /// <summary>魔法を食べるたび（2026-11-16。死亡画面の「食べた魔法」を数える）。</summary>
    public static event Action<string> Eaten;

    static SpellCodexSaveData D
    {
        get
        {
            if (s_data == null) s_data = new SpellCodexSaveData();
            return s_data;
        }
    }

    /// <summary>ディスクには書かない（書き出しは SaveCheckpoint だけ）。変わったことを知らせるだけ。</summary>
    static void MarkChanged() => Changed?.Invoke();

    // ── セーブとのやり取り ──
    /// <summary>今の中身をコピーして返す（セーブへ書く用）。</summary>
    public static SpellCodexSaveData Export()
    {
        var d = D;
        var o = new SpellCodexSaveData();
        o.seen.AddRange(d.seen);
        o.eatenIds.AddRange(d.eatenIds);
        o.eatenCounts.AddRange(d.eatenCounts);
        o.autoFeed.AddRange(d.autoFeed);
        o.userSkill.AddRange(d.userSkill);
        o.userName.AddRange(d.userName);
        return o;
    }

    /// <summary>
    /// セーブの中身を入れる。整える: null → 空、対のリストは短い方に揃える、同じ id は回数を足して 1 つにする。
    /// 知らないスキル id は<b>残す</b>（スキルを消した版へ行って戻っても失わない）。
    /// <see cref="Changed"/> だけ鳴らす（FirstEaten / Eaten は鳴らさない）。
    /// </summary>
    public static void Import(SpellCodexSaveData data)
    {
        var n = new SpellCodexSaveData();
        if (data != null)
        {
            AddDistinct(n.seen, data.seen);
            AddDistinct(n.autoFeed, data.autoFeed);

            if (data.eatenIds != null)
            {
                int cnt = data.eatenCounts != null ? data.eatenCounts.Count : 0;
                if (cnt < data.eatenIds.Count)
                    Debug.LogWarning("[SpellCodex] eatenCounts が eatenIds より短い（または無い）。回数の無い id は 1 回として残す");
                int len = data.eatenIds.Count;
                for (int i = 0; i < len; i++)
                {
                    string id = data.eatenIds[i];
                    if (string.IsNullOrEmpty(id)) continue;
                    long c = i < cnt ? Mathf.Max(0, data.eatenCounts[i]) : 1;   // 回数が無ければ 1
                    int at = n.eatenIds.IndexOf(id);
                    if (at < 0) { n.eatenIds.Add(id); n.eatenCounts.Add((int)c); }
                    else n.eatenCounts[at] = (int)Math.Min((long)int.MaxValue, (long)n.eatenCounts[at] + c);
                }
            }

            if (data.userSkill != null && data.userName != null)
            {
                int len = Mathf.Min(data.userSkill.Count, data.userName.Count);
                for (int i = 0; i < len; i++)
                {
                    string skill = data.userSkill[i];
                    if (string.IsNullOrEmpty(skill)) continue;
                    string name = data.userName[i] ?? "";
                    bool dup = false;
                    for (int k = 0; k < n.userSkill.Count; k++)
                        if (n.userSkill[k] == skill && n.userName[k] == name) { dup = true; break; }
                    if (dup) continue;
                    n.userSkill.Add(skill); n.userName.Add(name);
                }
            }
        }
        s_data = n;
        s_reloading++;
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e); }   // 聞き手が投げても読み込みは止めない
        finally { s_reloading--; }
    }

    static void AddDistinct(List<string> to, List<string> from)
    {
        if (from == null) return;
        for (int i = 0; i < from.Count; i++)
            if (!string.IsNullOrEmpty(from[i]) && !to.Contains(from[i])) to.Add(from[i]);
    }

    /// <summary>空にする（スロットが無くなったとき・新しいスロットの前）。<see cref="Changed"/> だけ鳴らす。</summary>
    public static void ResetToEmpty() => ResetToEmpty(true);

    static void ResetToEmpty(bool notify)
    {
        s_data = new SpellCodexSaveData();
        if (!notify) return;
        s_reloading++;
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e); }   // 聞き手が投げても止めない
        finally { s_reloading--; }
    }

    /// <summary>旧 PlayerPrefs の JSON（v4 以前）を読む。何も書かない・壊れていたら空。整えるのは <see cref="Import"/>。</summary>
    public static SpellCodexSaveData ParseLegacyJson(string json)
    {
        SpellCodexSaveData d = null;
        if (!string.IsNullOrEmpty(json))
        {
            try { d = JsonUtility.FromJson<SpellCodexSaveData>(json); } catch { d = null; }
        }
        if (d == null) d = new SpellCodexSaveData();
        if (d.seen == null) d.seen = new List<string>();
        if (d.eatenIds == null) d.eatenIds = new List<string>();
        if (d.eatenCounts == null) d.eatenCounts = new List<int>();
        if (d.autoFeed == null) d.autoFeed = new List<string>();
        if (d.userSkill == null) d.userSkill = new List<string>();
        if (d.userName == null) d.userName = new List<string>();
        return d;
    }

    public static bool IsSeen(string id) => !string.IsNullOrEmpty(id) && (D.seen.Contains(id) || EatenCount(id) > 0);
    public static int EatenCount(string id) { int i = D.eatenIds.IndexOf(id); return i >= 0 ? D.eatenCounts[i] : 0; }
    /// <summary>食べた魔法の種類（1 回でも食べた物の数）。胃袋の茎が生える条件（2026-11-14）。</summary>
    public static int EatenKinds { get { int n = 0; for (int i = 0; i < D.eatenCounts.Count; i++) if (D.eatenCounts[i] > 0) n++; return n; } }
    public static bool IsAutoFeed(string id) => !string.IsNullOrEmpty(id) && D.autoFeed.Contains(id);

    public static void RecordSeen(string id)
    {
        if (string.IsNullOrEmpty(id) || D.seen.Contains(id)) return;
        D.seen.Add(id); MarkChanged();
    }

    /// <summary>
    /// 敵がこの魔法を唱え始めたのを見た（2026-11-12 設計 §5「見た: 敵が使うのを見た（名前と使う敵だけ）」）。使う敵の名前も覚える。
    /// </summary>
    public static void RecordSeenBy(string id, string enemyName)
    {
        if (string.IsNullOrEmpty(id)) return;
        bool changed = false;
        if (!D.seen.Contains(id)) { D.seen.Add(id); changed = true; }
        if (!string.IsNullOrEmpty(enemyName))
        {
            bool has = false;
            for (int i = 0; i < D.userSkill.Count && i < D.userName.Count; i++)
                if (D.userSkill[i] == id && D.userName[i] == enemyName) { has = true; break; }
            if (!has) { D.userSkill.Add(id); D.userName.Add(enemyName); changed = true; }
        }
        if (changed) MarkChanged();
    }

    /// <summary>使う敵の名前を GameStrings のキーで覚えるときの印（"key:enemy.gorotsuki.name"）。表示のときに今の言語で引く。</summary>
    public const string KeyPrefix = "key:";

    /// <summary>この魔法を使うのを見た敵の名前（見た順・今の言語）。</summary>
    public static List<string> UsersOf(string id)
    {
        var list = new List<string>();
        for (int i = 0; i < D.userSkill.Count && i < D.userName.Count; i++)
        {
            if (D.userSkill[i] != id) continue;
            string n = D.userName[i];
            if (n != null && n.StartsWith(KeyPrefix)) n = GameStrings.TryGet(n.Substring(KeyPrefix.Length), out string loc) ? loc : null;
            if (!string.IsNullOrEmpty(n) && !list.Contains(n)) list.Add(n);
        }
        return list;
    }

    public static void RecordEaten(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        int i = D.eatenIds.IndexOf(id);
        bool first = i < 0;
        if (i < 0) { D.eatenIds.Add(id); D.eatenCounts.Add(1); } else D.eatenCounts[i]++;
        if (!D.seen.Contains(id)) D.seen.Add(id);
        MarkChanged();
        if (first) FirstEaten?.Invoke(id);
        Eaten?.Invoke(id);
    }

    public static void SetAutoFeed(string id, bool on)
    {
        if (string.IsNullOrEmpty(id)) return;
        bool has = D.autoFeed.Contains(id);
        if (on && !has) D.autoFeed.Add(id);
        else if (!on && has) D.autoFeed.Remove(id);
        else return;
        MarkChanged();
    }

    /// <summary>テスト用: 全部消す（メモリ上だけ。ファイルには書かない）。</summary>
    public static void DebugClear() { s_data = new SpellCodexSaveData(); MarkChanged(); }
}
