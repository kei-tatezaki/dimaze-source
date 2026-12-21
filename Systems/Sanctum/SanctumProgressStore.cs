using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 拠点「塔の聖域」の直した段階（2026-11-09）。設計: design/拠点_塔の聖域_直して広げる_設計.md
/// スロットごとの別ファイル（{slot}_sanctum_progress.json）。メタ進行と同じく、ゲームオーバーでも消えない。
/// 中身は「設備の ID → 段階（0 = 壊れている）」と、専用の素材「聖域のかけら」の所持数。
/// </summary>
public static class SanctumProgressStore
{
    const string FileSuffix = "_sanctum_progress.json";

    [Serializable]
    sealed class Entry { public string id; public int level; }

    [Serializable]
    sealed class FileData
    {
        public List<Entry> stations = new List<Entry>();
        public int shards;
        // 2026-11-17: 設備を直すのに使う素材（id → 数）と、拠点で一度拾った落とし物。古いセーブには無いので空で読める
        public List<Entry> materials = new List<Entry>();
        public List<string> collected = new List<string>();
    }

    static int s_cachedSlot = int.MinValue;
    static FileData s_cache;

    /// <summary>段階が変わったとき（拠点の見た目を差し替える合図）。</summary>
    public static event Action<string, int> LevelChanged;
    public static event Action<int> ShardsChanged;
    /// <summary>素材の数が変わったとき（かけらも含む）。</summary>
    public static event Action MaterialsChanged;

    /// <summary>「聖域のかけら」を素材として数える時の ID。</summary>
    public const string ShardMaterialId = "shard";

    static int ActiveSlot => GameSessionState.Instance != null && GameSessionState.Instance.HasActiveSlot
        ? GameSessionState.Instance.ActiveSlotIndex : 0;

    static string PathFor(int slot) => LocalFileSaveBackend.Instance.GetSlotSidecarFilePath(slot, FileSuffix);

    // 2026-11-18: 在るのに読めなかったスロットは、空のまま動かすが上書きしない（進行を消さない）
    static bool s_loadFailed;
    static bool s_blockLogged;
    // 2026-11-18: 変更はメモリだけ。ファイルへは再開地点の保存と同じ瞬間（FlushIfDirty）にだけ書く
    static bool s_dirty;

    /// <summary>まだファイルに書いていない変更があるか。</summary>
    public static bool IsDirty => s_dirty;

    /// <summary>
    /// 読めなかったときに保存を止めるか。fileExists は本体か .bak のどちらかが在る事。
    /// 在るのにどちらも読めない時だけ止める（初回でファイルが無いだけなら保存してよい）。
    /// </summary>
    public static bool ShouldBlockSave(bool fileExists, bool mainReadable, bool bakReadable) =>
        fileExists && !mainReadable && !bakReadable;

    static bool TryReadFile(string path, out FileData data)
    {
        data = null;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return false;
            data = JsonUtility.FromJson<FileData>(json);
            return data != null;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[SanctumProgressStore] 読めなかった " + Path.GetFileName(path) + ": " + ex.Message);
            data = null;
            return false;
        }
    }

    static FileData Load()
    {
        int slot = ActiveSlot;
        if (s_cache != null && s_cachedSlot == slot)
            return s_cache;
        // 未コミットの変更はスロット替えで捨てる（巻き戻した再開地点と揃える）
        if (s_dirty)
            Debug.LogWarning("[SanctumProgressStore] スロット替えで、前のスロット " + s_cachedSlot + " の未保存の拠点の変更を捨てました");
        s_dirty = false;
        s_cachedSlot = slot;
        s_cache = new FileData();
        s_loadFailed = false;
        s_blockLogged = false;
        SanctumEffects.MarkDirty();   // スロットが替わったので効果の集計を作り直す
        if (!LocalFileSaveBackend.IsValidSlotIndex(slot))
            return s_cache;

        string path = PathFor(slot);
        string bakPath = path + ".bak";
        bool exists = false;
        try { exists = File.Exists(path) || File.Exists(bakPath); }
        catch (Exception) { exists = true; }

        bool mainOk = TryReadFile(path, out FileData parsed);
        bool bakOk = false;
        if (!mainOk)
        {
            bakOk = TryReadFile(bakPath, out FileData recovered);
            if (bakOk)
            {
                parsed = recovered;
                Debug.LogWarning("[SanctumProgressStore] 本体が読めないため .bak から復旧しました slot=" + slot);
            }
        }

        if (mainOk || bakOk)
            s_cache = parsed;
        else if (ShouldBlockSave(exists, mainOk, bakOk))
        {
            // 壊れた物を .corrupt へ退かせたら、空から始めて保存してよい（退かせない＝一時的に掴まれているなら、上書きしない）。
            // 止めたままだと、その後に預けた素材や直した設備まで保存されずに消えるため（2026-11-18 レビュー）
            bool moved = TryQuarantine(path) & TryQuarantine(bakPath);
            s_loadFailed = !moved;
            Debug.LogError("[SanctumProgressStore] slot=" + slot + " の拠点の進行ファイルが読めません。"
                + (moved ? "壊れたファイルを .corrupt へ退避し、空から始めます。" : "退避もできないため、今回は保存しません。"));
        }
        return s_cache;
    }

    /// <summary>読めないファイルを「名前.corrupt」へ移す。無ければ成功扱い。移せなければ false。</summary>
    static bool TryQuarantine(string path)
    {
        try
        {
            if (!File.Exists(path)) return true;
            string dst = path + ".corrupt";
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(path, dst);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[SanctumProgressStore] 退避できなかった " + Path.GetFileName(path) + ": " + ex.Message);
            return false;
        }
    }

    // まとめ書き: 変更はメモリだけになったので何もしない（呼び出し側の互換のために残してある）
    public static void BeginBatch() { }

    public static void EndBatch() { }

    /// <summary>
    /// 未保存の変更をファイルへ書く。再開地点の保存（SaveCheckpoint）の直前と、拠点の変更の直後に呼ぶ。
    /// 変更が無ければ true。書けなければ false（呼び出し側は再開地点を進めない）。
    /// </summary>
    public static bool FlushIfDirty()
    {
        if (!s_dirty) return true;
        if (s_cache == null) { s_dirty = false; return true; }
        bool ok = WriteCache(s_cachedSlot);
        if (ok) s_dirty = false;
        return ok;
    }

    /// <summary>
    /// s_cache を slot のファイルへ書く。読めなかったスロットは上書きせず、変更を捨てて true（以前の Save と同じ「保存しない」扱いで、再開地点は止めない）。
    /// </summary>
    static bool WriteCache(int slot)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slot) || s_cache == null)
        {
            s_dirty = false;
            return true;
        }
        if (s_loadFailed)
        {
            // まず退避を再試行する（掴みが解けていれば空から始めて保存できる）
            string failedPath = PathFor(slot);
            if (TryQuarantine(failedPath) & TryQuarantine(failedPath + ".bak"))
            {
                s_loadFailed = false;
                s_blockLogged = false;
                Debug.LogWarning("[SanctumProgressStore] slot=" + slot + " の壊れたファイルを退避できたので、保存を再開します。");
            }
            else
            {
                if (!s_blockLogged)
                {
                    s_blockLogged = true;
                    Debug.LogError("[SanctumProgressStore] slot=" + slot + " の拠点の進行ファイルが読めなかったため、上書きしません（今回の変更は保存されません）。");
                }
                SaveFailureNotice.Report();   // 画面にも知らせる（中で間引かれる）
                s_dirty = false;
                return true;
            }
        }

        string path = PathFor(slot);
        string tmpPath = path + ".tmp";
        string bakPath = path + ".bak";
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonUtility.ToJson(s_cache, true);

            // 1) tmp へ書いて fsync。ここで落ちても本体は無傷
            using (var stream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(true);
            }

            // 2) 差し替え（本体 → .bak、tmp → 本体）
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmpPath, path, bakPath, true);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[SanctumProgressStore] File.Replace が使えないため代替手順で保存します: " + ex.Message);
                    // Replace が途中まで進んで本体がもう .bak へ移っている場合がある。その時は .bak を消さない
                    if (File.Exists(path))
                    {
                        if (File.Exists(bakPath)) File.Delete(bakPath);
                        File.Move(path, bakPath);
                    }
                    File.Move(tmpPath, path);
                }
            }
            else
            {
                File.Move(tmpPath, path);
            }
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[SanctumProgressStore] 書けなかった: " + ex.Message);
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (Exception) { }
            return false;
        }
    }

    /// <summary>
    /// 拠点での変更（素材・かけら・設備）の直後に、持ち物も含めた再開地点を書く。拠点（AtGuildHub かつ拠点シーン）の中だけ。
    /// 拠点側のファイルも SaveCheckpoint の中で同時に書かれる（持ち物だけ・拠点だけが進むのを防ぐ）。
    /// 拠点シーンの外・AtGuildHub でない時は、拠点側のファイルだけを今すぐ書く。
    /// </summary>
    public static void SaveHubCheckpoint(string reason)
    {
        var session = GameSessionState.Instance;
        var save = session != null && session.HasActiveSlot ? session.ActiveSave : null;
        // 死亡後の保存禁止中は SaveCheckpoint を通さず、拠点側のファイルだけ書く
        bool inHub = save != null && !GameSessionState.SavingBlockedByDeath && GameSessionState.IsActiveHubScene()
            && save.HasActiveRun && save.run != null && save.run.phase == RunPhase.AtGuildHub;
        if (inHub)
            session.SaveCheckpoint("拠点: " + reason);   // 中で拠点側も書く
        else
            FlushIfDirty();
    }

    public static int GetLevel(string stationId)
    {
        foreach (var e in Load().stations)
            if (e.id == stationId) return Mathf.Max(0, e.level);
        return 0;
    }

    public static void SetLevel(string stationId, int level)
    {
        var data = Load();
        var e = data.stations.Find(x => x.id == stationId);
        if (e == null) { e = new Entry { id = stationId }; data.stations.Add(e); }
        if (e.level == level) return;
        e.level = Mathf.Max(0, level);
        s_dirty = true;
        LevelChanged?.Invoke(stationId, e.level);
    }

    public static int Shards => Load().shards;

    public static void AddShards(int amount)
    {
        if (amount == 0) return;
        var data = Load();
        data.shards = Mathf.Max(0, data.shards + amount);
        s_dirty = true;
        ShardsChanged?.Invoke(data.shards);
    }

    /// <summary>かけらを払って段を上げる。書き込みは 1 回（間で落ちてかけらだけ減るのを防ぐ）。</summary>
    public static bool TrySpendShardsAndSetLevel(string stationId, int level, int shardCost)
    {
        var data = Load();
        shardCost = Mathf.Max(0, shardCost);
        if (data.shards < shardCost) return false;
        var e = data.stations.Find(x => x.id == stationId);
        if (e == null) { e = new Entry { id = stationId }; data.stations.Add(e); }
        int newLevel = Mathf.Max(0, level);
        bool levelChanged = e.level != level;   // SetLevel と同じ比較
        if (shardCost <= 0 && !levelChanged) return true;
        data.shards -= shardCost;
        e.level = newLevel;
        s_dirty = true;
        if (shardCost > 0) ShardsChanged?.Invoke(data.shards);
        if (levelChanged) LevelChanged?.Invoke(stationId, e.level);
        return true;
    }

    public static bool TrySpendShards(int amount)
    {
        var data = Load();
        if (data.shards < amount) return false;
        data.shards -= amount;
        s_dirty = true;
        ShardsChanged?.Invoke(data.shards);
        return true;
    }

    // ───────── 素材（2026-11-17）
    public static int GetMaterial(string materialId)
    {
        if (string.IsNullOrEmpty(materialId)) return 0;
        if (materialId == ShardMaterialId) return Shards;
        var list = Load().materials;
        if (list == null) return 0;
        foreach (var e in list)
            if (e.id == materialId) return Mathf.Max(0, e.level);
        return 0;
    }

    public static void AddMaterial(string materialId, int amount)
    {
        if (string.IsNullOrEmpty(materialId) || amount == 0) return;
        if (materialId == ShardMaterialId) { AddShards(amount); MaterialsChanged?.Invoke(); return; }
        var data = Load();
        if (data.materials == null) data.materials = new List<Entry>();
        var e = data.materials.Find(x => x.id == materialId);
        if (e == null) { e = new Entry { id = materialId }; data.materials.Add(e); }
        e.level = Mathf.Max(0, e.level + amount);
        s_dirty = true;
        MaterialsChanged?.Invoke();
    }

    public static bool TrySpendMaterial(string materialId, int amount)
    {
        if (amount <= 0) return true;
        if (materialId == ShardMaterialId)
        {
            bool ok = TrySpendShards(amount);
            if (ok) MaterialsChanged?.Invoke();
            return ok;
        }
        if (GetMaterial(materialId) < amount) return false;
        AddMaterial(materialId, -amount);
        return true;
    }

    public static bool IsCollected(string pickupId)
    {
        var list = Load().collected;
        return list != null && list.Contains(pickupId);
    }

    public static void MarkCollected(string pickupId)
    {
        if (string.IsNullOrEmpty(pickupId)) return;
        var data = Load();
        if (data.collected == null) data.collected = new List<string>();
        if (data.collected.Contains(pickupId)) return;
        data.collected.Add(pickupId);
        s_dirty = true;
    }

    /// <summary>
    /// そのスロットの拠点の進行ファイル（本体・.bak・.tmp）を消す。はじめから／スロット削除用。
    /// メモリ上の分は書かずに捨てる（消すファイルを書かない）。.corrupt は触らない。
    /// </summary>
    public static void DeleteSlotFiles(int slot)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slot))
            return;

        // 先にメモリを捨てる（dirty のまま後で書き戻されないように）。別スロットの分は残す
        if (s_cachedSlot == slot)
        {
            ClearCache();
            SanctumEffects.MarkDirty();
        }

        string path = PathFor(slot);
        TryDeleteIfExists(path);
        TryDeleteIfExists(path + ".bak");
        TryDeleteIfExists(path + ".tmp");
    }

    static void TryDeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            Debug.LogError("[SanctumProgressStore] 消せなかった " + Path.GetFileName(path) + ": " + ex.Message);
        }
    }

    /// <summary>スロットが替わったとき・テスト用。</summary>
    public static void ClearCache()
    {
        // 未保存の変更は捨てる（巻き戻した再開地点と揃える）。次の参照で今のスロットを読み直す
        s_cache = null; s_cachedSlot = int.MinValue;
        s_dirty = false;
        s_loadFailed = false; s_blockLogged = false;
    }
}
