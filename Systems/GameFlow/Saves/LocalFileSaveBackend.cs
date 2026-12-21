using System;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Application.persistentDataPath/saves/slot_{n}.json に JsonUtility で保存。
///
/// 書き込みはアトミック（tmp へ書いてから File.Replace で差し替え）。
/// 直前の内容は .bak に退避されるため、書き込み中のクラッシュ・電源断で
/// 本体が壊れてもバックアップから復旧できる。
/// </summary>
public sealed class LocalFileSaveBackend : ISaveBackend
{
    // セーブ先フォルダ。Application.persistentDataPath の直下に置く。
    //
    //   製品版          : saves               ← 2026-08-26 確定・変更禁止
    //   製品版エディタ  : saves_editor
    //   体験版          : saves_demo
    //   体験版エディタ  : saves_demo_editor
    //   TGS 版          : saves_tgs
    //   TGS 版エディタ  : saves_tgs_editor
    //
    // TGS 版は DIMAZE_DEMO と DIMAZE_TGS の両方が定義された体験版の派生。
    // 判定は必ず TGS を先に見る（DEMO も同時に立っているため）。
    // 展示台では前の客のセーブが次の客に見えてはいけないので、体験版とも隔離する。
    //
    // Editor とビルドで persistentDataPath が同一のため、検証用セーブがビルドのスロットに
    // 現れてしまう。エディタ実行時だけ別フォルダへ隔離する。
    //
    // 体験版を製品版と同じフォルダにしてはいけない。DIMAZE は死亡時に TryDeleteSlot で
    // .bak ごとセーブを消すため、体験版で死ぬと製品版の進行が復旧不能で消える。
    //
    // companyName / productName（= persistentDataPath 自体）は変更しない。
    // 隔離はこの下のサブフォルダ名だけで行う。
#if DIMAZE_TGS
#if UNITY_EDITOR
    public const string SaveFolderName = "saves_tgs_editor";
#else
    public const string SaveFolderName = "saves_tgs";
#endif
#elif DIMAZE_DEMO
#if UNITY_EDITOR
    public const string SaveFolderName = "saves_demo_editor";
#else
    public const string SaveFolderName = "saves_demo";
#endif
#else
#if UNITY_EDITOR
    public const string SaveFolderName = "saves_editor";
#else
    public const string SaveFolderName = "saves";
#endif
#endif

    /// <summary>
    /// 体験版ビルドか。UI の出し分けと、定義シンボルの付け忘れ／消し忘れの検出に使う。
    /// TGS 版も体験版の派生なので true になる。
    /// </summary>
#if DIMAZE_DEMO
    public const bool IsDemoBuild = true;
#else
    public const bool IsDemoBuild = false;
#endif

    /// <summary>
    /// TGS（展示会）用ビルドか。ウィッシュリスト誘導を出さず自動でタイトルへ戻す等、
    /// 「無人で回り続ける」ための出し分けに使う。
    /// </summary>
#if DIMAZE_TGS
    public const bool IsTgsBuild = true;
#else
    public const bool IsTgsBuild = false;
#endif
    const string SlotFilePrefix = "slot_";
    const string SlotFileExtension = ".json";

    /// <summary>書き込み中の一時ファイル。差し替え成功時に消える。</summary>
    public const string TempSuffix = ".tmp";

    /// <summary>直前に保存が成功した内容。本体が壊れたときの復旧元。</summary>
    public const string BackupSuffix = ".bak";

    public static LocalFileSaveBackend Instance { get; } = new LocalFileSaveBackend();

    static bool _loggedSaveLocation;

    /// <summary>
    /// テスト専用。null 以外ならセーブ先フォルダをここに差し替える（本物のセーブに触れずに読み書きを試すため）。
    /// 使ったら必ず null に戻すこと。テストアセンブリから見えるよう public にしてある。
    /// </summary>
    public static string DirectoryOverrideForTests;

    // 再生開始のたびに差し替えを外す（テストが戻し忘れても持ち越さない）
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetTestOverride() => DirectoryOverrideForTests = null;

    /// <summary>
    /// 初回アクセス時に一度だけログを出す。プレイヤーログを見れば
    /// 「製品ビルドなのに saves_demo に書いている」等のビルド事故が即わかる。
    /// </summary>
    public string SaveDirectoryPath
    {
        get
        {
#if UNITY_EDITOR
            // エディタだけ有効（製品ビルドでは差し替えを見ない）
            string over = DirectoryOverrideForTests;
            if (!string.IsNullOrEmpty(over))
                return over;
#endif

            string path = Path.Combine(Application.persistentDataPath, SaveFolderName);

            if (!_loggedSaveLocation)
            {
                _loggedSaveLocation = true;
                Debug.Log("[LocalFileSaveBackend] build=" + (IsDemoBuild ? "DEMO" : "RETAIL")
                    + " saveDir=" + path);
            }

            return path;
        }
    }

    public SaveLoadOutcome LastLoadOutcome { get; private set; } = SaveLoadOutcome.Empty;

    enum FileReadResult
    {
        Missing,
        Unreadable,
        FutureVersion,
        Ok,
    }

    // ------------------------------------------------------------------ Load

    public bool TryLoadSlot(int slotIndex, out GameSlotSaveData data)
    {
        data = null;
        LastLoadOutcome = SaveLoadOutcome.Empty;

        if (!IsValidSlotIndex(slotIndex))
            return false;

        string path = GetSlotFilePath(slotIndex);
        string backupPath = path + BackupSuffix;

        FileReadResult main = ReadSlotFile(path, slotIndex, out GameSlotSaveData parsed);

        if (main == FileReadResult.Ok)
        {
            data = parsed;
            bool occupied = parsed.state != SlotSaveState.Empty;
            LastLoadOutcome = occupied ? SaveLoadOutcome.Success : SaveLoadOutcome.Empty;
            return occupied;
        }

        if (main == FileReadResult.FutureVersion)
        {
            // 新しいバージョンで作られたセーブ。読んで保存し直すと、
            // 新バージョンで増えたフィールドが JsonUtility に無視されて消える。
            LastLoadOutcome = SaveLoadOutcome.FutureVersion;
            return false;
        }

        bool backupExists = File.Exists(backupPath);

        if (main == FileReadResult.Missing && !backupExists)
        {
            // 純粋な新規スロット。破損ではない。
            LastLoadOutcome = SaveLoadOutcome.Empty;
            return false;
        }

        // 本体が壊れている（または消えている）が .bak がある → 復旧を試みる
        FileReadResult backup = ReadSlotFile(backupPath, slotIndex, out GameSlotSaveData recovered);

        if (backup == FileReadResult.Ok)
        {
            data = recovered;
            bool occupied = recovered.state != SlotSaveState.Empty;
            LastLoadOutcome = occupied ? SaveLoadOutcome.RecoveredFromBackup : SaveLoadOutcome.Empty;

            if (occupied)
            {
                Debug.LogWarning("[LocalFileSaveBackend] slot=" + slotIndex
                    + " の本体が読めないため、バックアップから復旧しました。直前の保存分まで巻き戻る可能性があります。");
            }
            return occupied;
        }

        if (backup == FileReadResult.FutureVersion)
        {
            LastLoadOutcome = SaveLoadOutcome.FutureVersion;
            return false;
        }

        LastLoadOutcome = SaveLoadOutcome.Corrupted;
        Debug.LogError("[LocalFileSaveBackend] slot=" + slotIndex
            + " のセーブデータが破損しています（バックアップからも復旧できませんでした）。");
        return false;
    }

    FileReadResult ReadSlotFile(string path, int slotIndex, out GameSlotSaveData data)
    {
        data = null;

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return FileReadResult.Missing;

        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return FileReadResult.Unreadable;

            GameSlotSaveData parsed = JsonUtility.FromJson<GameSlotSaveData>(json);
            if (parsed == null)
                return FileReadResult.Unreadable;

            if (parsed.schemaVersion > GameSlotSaveData.CurrentSchemaVersion)
            {
                Debug.LogWarning("[LocalFileSaveBackend] " + Path.GetFileName(path)
                    + " はこのバージョンより新しいセーブです (schemaVersion=" + parsed.schemaVersion
                    + " > " + GameSlotSaveData.CurrentSchemaVersion
                    + ")。データ保護のため読み込みません。");
                return FileReadResult.FutureVersion;
            }

            Normalize(parsed, slotIndex);
            data = parsed;
            return FileReadResult.Ok;
        }
        catch (Exception ex)
        {
            Debug.LogError("[LocalFileSaveBackend] 読み込み失敗 " + Path.GetFileName(path) + ": " + ex.Message);
            return FileReadResult.Unreadable;
        }
    }

    /// <summary>
    /// 旧セーブの補正と欠損フィールドの補填。
    ///
    /// schemaVersion を上げる変更をしたら、ここにバージョン分岐を足すこと。
    ///     if (loadedVersion &lt; 4) Migrate_3_to_4(parsed);
    /// 旧フィールドは削除せず残すこと。JsonUtility は欠損フィールドを既定値で埋めるため、
    /// 消すと旧セーブのデータが黙って失われる。
    ///
    /// <para>
    /// <b>読むだけの経路（タイトルの概要など）からも呼ばれる。</b>何も書かない・消さない（PlayerPrefs も）。
    /// 何度呼んでも同じ結果になること（冪等）。
    /// </para>
    /// </summary>
    static void Normalize(GameSlotSaveData parsed, int slotIndex)
    {
        int loadedVersion = parsed.schemaVersion;

        // v4 で難易度（EASY / HARD）を追加した。
        // v3 以前のセーブは全て「死んだら消える」ルールで遊ばれているので、
        // 読み込んだ瞬間に救済されないよう明示的に HARD へ倒す。
        if (loadedVersion < 4)
            parsed.difficulty = RunDifficulty.Hard;

        if (parsed.run == null)
            parsed.run = new RunSaveData();

        if (parsed.run.dungeonCarry == null)
            parsed.run.dungeonCarry = new InventorySnapshotSave();
        if (parsed.run.guildPendingStash == null)
            parsed.run.guildPendingStash = new InventorySnapshotSave();
        if (parsed.run.companion == null)
            parsed.run.companion = new CompanionRunSnapshotSave();
        if (parsed.run.partyCompanions == null)
            parsed.run.partyCompanions = new System.Collections.Generic.List<CompanionRunSnapshotSave>();

        if (parsed.persistentLearnedSkillIds == null)
            parsed.persistentLearnedSkillIds = new System.Collections.Generic.List<string>();

        if (parsed.unlockedInventorySlots < GameSlotSaveData.DefaultInventorySlots)
            parsed.unlockedInventorySlots = GameSlotSaveData.DefaultInventorySlots;

        if (parsed.unlockedHotbarSlots < GameSlotSaveData.DefaultHotbarSlots)
            parsed.unlockedHotbarSlots = GameSlotSaveData.DefaultHotbarSlots;

        parsed.unlockedInventorySlots = Mathf.Clamp(
            parsed.unlockedInventorySlots,
            GameSlotSaveData.DefaultInventorySlots,
            GameSlotSaveData.MaxInventorySlots);

        parsed.unlockedHotbarSlots = Mathf.Clamp(
            parsed.unlockedHotbarSlots,
            GameSlotSaveData.DefaultHotbarSlots,
            GameSlotSaveData.MaxHotbarSlots);

        parsed.MigrateLegacyStaminaPurchases();

        // v5 でスペルイーターの枝（eater）と図鑑（codex）をスロットのセーブへ移した。
        // JsonUtility は欠損フィールドを初期化子の値のまま残すので、「eater が null か」では旧セーブを見分けられない。loadedVersion で決める。
        if (parsed.eater == null)
            parsed.eater = new SpellEaterSaveData();
        if (parsed.eater.branches == null)
            parsed.eater.branches = new System.Collections.Generic.List<SpellEaterBranchSave>();
        if (parsed.eater.resonances == null)
            parsed.eater.resonances = new System.Collections.Generic.List<string>();
        if (parsed.eater.resonancesOff == null)
            parsed.eater.resonancesOff = new System.Collections.Generic.List<string>();

        if (parsed.codex == null)
            parsed.codex = new SpellCodexSaveData();
        if (parsed.codex.seen == null)
            parsed.codex.seen = new System.Collections.Generic.List<string>();
        if (parsed.codex.eatenIds == null)
            parsed.codex.eatenIds = new System.Collections.Generic.List<string>();
        if (parsed.codex.eatenCounts == null)
            parsed.codex.eatenCounts = new System.Collections.Generic.List<int>();
        if (parsed.codex.autoFeed == null)
            parsed.codex.autoFeed = new System.Collections.Generic.List<string>();
        if (parsed.codex.userSkill == null)
            parsed.codex.userSkill = new System.Collections.Generic.List<string>();
        if (parsed.codex.userName == null)
            parsed.codex.userName = new System.Collections.Generic.List<string>();

        // v4 以前: PlayerPrefs に残っている旧データを、読み取り専用で取り込む（旧キーは書き換えも削除もしない＝冪等）。
        // 取り込んだ中身は、次の SaveCheckpoint でこのスロットの v5 セーブとして書かれる。
        if (loadedVersion < 5)
        {
            // PlayerPrefs が読めなくても（メインスレッド外など）、セーブ本体を「読めない」扱いにはしない
            try
            {
                string legacyEater = PlayerPrefs.GetString(SpellEaterTree.LegacyPrefsKey, "");
                if (!string.IsNullOrEmpty(legacyEater))
                    parsed.eater = SpellEaterTree.ParseLegacyCsv(legacyEater);

                string legacyCodex = PlayerPrefs.GetString(SpellCodex.LegacyPrefsKey, "");
                if (!string.IsNullOrEmpty(legacyCodex))
                    parsed.codex = SpellCodex.ParseLegacyJson(legacyCodex);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[LocalFileSaveBackend] 旧セーブの枝・図鑑（PlayerPrefs）を読めませんでした: " + ex.Message);
            }
        }

        parsed.slotIndex = slotIndex;
    }

    // ------------------------------------------------------------------ Save

    public bool TrySaveSlot(GameSlotSaveData data) => TrySaveSlot(data, durable: true);

    /// <summary>
    /// <paramref name="durable"/> が false のとき <c>Flush(true)</c>（OS への fsync）を省く。
    ///
    /// fsync は環境によって数十 ms 止まる。探索中の定期オートセーブでこれを毎回走らせると
    /// 目に見えるヒッチになるので、そこだけ省いている。省いても書き込み自体は OS のキャッシュに
    /// 載るため、ゲームがクラッシュしても内容は残る。失うのは電源断・強制再起動のときだけ。
    /// シーン遷移・ゲーム終了のような取り返しのつかない節目では必ず true で呼ぶこと。
    /// </summary>
    public bool TrySaveSlot(GameSlotSaveData data, bool durable)
    {
        if (data == null || !IsValidSlotIndex(data.slotIndex))
            return false;

        string path = GetSlotFilePath(data.slotIndex);
        string tempPath = path + TempSuffix;
        string backupPath = path + BackupSuffix;

        try
        {
            Directory.CreateDirectory(SaveDirectoryPath);
            data.schemaVersion = GameSlotSaveData.CurrentSchemaVersion;
            string json = JsonUtility.ToJson(data, prettyPrint: true);

            // 1) 一時ファイルへ書く。ここで落ちても本体は無傷。
            //    durable のときだけ OS のライトキャッシュまで押し込む（下の注記を参照）。
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                if (durable)
                    stream.Flush(true);
            }

            // 2) 差し替え。File.Replace は本体→.bak の退避と tmp→本体の差し替えを
            //    まとめて行うため、途中状態が残らない。
            if (File.Exists(path))
                ReplaceWithFallback(tempPath, path, backupPath);
            else
                File.Move(tempPath, path);

            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[LocalFileSaveBackend] Save failed slot=" + data.slotIndex + ": " + ex.Message);
            TryDeleteFile(tempPath);
            return false;
        }
    }

    /// <summary>
    /// File.Replace は一部の環境（ネットワークドライブ、一部のウイルス対策ソフト下）で失敗する。
    /// その場合はアトミック性を諦め、順序を工夫して「両方失う」だけは避ける。
    /// </summary>
    static void ReplaceWithFallback(string tempPath, string path, string backupPath)
    {
        try
        {
            File.Replace(tempPath, path, backupPath, ignoreMetadataErrors: true);
            return;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[LocalFileSaveBackend] File.Replace が使えないため代替手順で保存します: " + ex.Message);
        }

        // 旧 .bak を退かし、現本体を .bak にしてから tmp を本体へ。
        TryDeleteFile(backupPath);
        File.Move(path, backupPath);
        File.Move(tempPath, path);
    }

    // ---------------------------------------------------------------- Delete

    public bool TryDeleteSlot(int slotIndex)
    {
        if (!IsValidSlotIndex(slotIndex))
            return false;

        string path = GetSlotFilePath(slotIndex);

        // .bak も必ず消す。残すと、死亡時のセーブ消去後に
        // 次回ロードでバックアップから「復旧」して死んだランが蘇ってしまう。
        bool ok = true;
        ok &= TryDeleteFile(path);
        ok &= TryDeleteFile(path + BackupSuffix);
        ok &= TryDeleteFile(path + TempSuffix);
        return ok;
    }

    static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[LocalFileSaveBackend] Delete failed " + Path.GetFileName(path) + ": " + ex.Message);
            return false;
        }
    }

    // ----------------------------------------------------------------- Query

    public bool SlotExists(int slotIndex)
    {
        if (!IsValidSlotIndex(slotIndex))
            return false;

        string path = GetSlotFilePath(slotIndex);

        // 本体が壊れていても .bak から復旧できるなら「存在する」扱いにする。
        // ここで false を返すと、復旧可能なデータを新規ゲームで上書きしてしまう。
        return File.Exists(path) || File.Exists(path + BackupSuffix);
    }

    public string GetSlotFilePath(int slotIndex) =>
        Path.Combine(SaveDirectoryPath, SlotFilePrefix + slotIndex + SlotFileExtension);

    public string GetSlotSidecarFilePath(int slotIndex, string suffix) =>
        Path.Combine(SaveDirectoryPath, SlotFilePrefix + slotIndex + suffix);

    public static bool IsValidSlotIndex(int slotIndex) =>
        slotIndex >= 0 && slotIndex < GameSlotSaveData.SlotCount;
}
