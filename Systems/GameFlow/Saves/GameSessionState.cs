using System.Collections.Generic;
using System.Text;
using DungeonGen;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// アクティブスロットと Run セーブのランタイム所有者（Persistent 配置想定）。
/// GL-1: ローカル JSON 读写 + 契約日数/費用のログ用 API。
/// </summary>
[DefaultExecutionOrder(-435)]
public class GameSessionState : MonoBehaviour
{
    public static GameSessionState Instance { get; private set; }

    ISaveBackend _backend;
    GameSlotSaveData _active;
    int _activeSlotIndex = GameFlowBootIntent.NoSlot;

    // ランタイムのスペルイーターの枝・図鑑を、どのセーブから Import したか（2026-11-18）。
    // SaveCheckpoint は「_active から Import した物」だけを書き戻す（別のセーブに他のスロットの中身を書かないため）。
    GameSlotSaveData _eaterBoundSave;

    /// <summary>図鑑 → 枝の順に入れる（胃袋が生える条件が図鑑の種類数を見るため、図鑑が先）。</summary>
    void ImportEaterFromActive()
    {
        SpellCodex.Import(_active.codex);
        SpellEaterTree.Import(_active.eater);
        _eaterBoundSave = _active;
    }

    /// <summary>ランタイムの枝・図鑑を空に戻し、セーブとの結びつきを切る（スロットが無くなったとき）。</summary>
    void UnbindEater()
    {
        _eaterBoundSave = null;
        SpellEaterTree.ResetToEmpty();
        SpellCodex.ResetToEmpty();
    }

    public int ActiveSlotIndex => _activeSlotIndex;
    public bool HasActiveSlot => _active != null && _activeSlotIndex >= 0;

    /// <summary>
    /// 死亡した瞬間から新規ゲーム / ロードまでの間、セーブ書き込みを禁止する。
    /// 暗転中のシーン遷移などが死亡後の状態を書き戻すのを防ぐ。
    /// </summary>
    public static bool SavingBlockedByDeath { get; private set; }

    public static void BlockSavingAfterDeath() => SavingBlockedByDeath = true;

    static void AllowSavingAgain() => SavingBlockedByDeath = false;

    public bool NeedsSleepBeforeDepart =>
        _active != null && _active.HasActiveRun && _active.run.needsSleepBeforeDepart;
    public GameSlotSaveData ActiveSave => _active;
    public ISaveBackend Backend => _backend;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        // 作られたときのアクティブシーンに入ってしまうと、層を上がってシーンが入れ替わった時に
        // 一緒に消えて CanTradeAtGuild が常に false になる（拠点の売買が反応しなくなる）。常駐させる。
        if (transform.parent == null)
            DontDestroyOnLoad(gameObject);
        _backend = ResolveBackend();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    // セーブは「層・拠点に入ったとき」だけ（SaveCheckpoint）。2026-09-16 自分の決定。
    //
    // 以前は 60 秒ごとのオートセーブと、終了・背面化のたびの保存があった。
    // 途中の状態を書くと、持ち物・スキルが半端に反映されたまま残ったり
    // （中断→再開で消える）、どこから再開するのかが分かりにくくなる。
    // やめたとき・死んだときは、最後に層か拠点に入った時点から再開する。

    void Update()
    {
        if (_active == null || _activeSlotIndex < 0)
            return;

        _active.totalPlayTimeSeconds += Time.unscaledDeltaTime;

        // 通算の記録（2026-10-14）。生きている時間と、到達した一番深い層。
        SlotLifetimeStatsSave stats = _active.stats ?? (_active.stats = new SlotLifetimeStatsSave());
        if (!GameOverSequenceController.IsPlaying)
            stats.currentLifeSeconds += Time.unscaledDeltaTime;
        RunSaveData run = _active.run;
        if (run != null && run.phase == RunPhase.InDungeon && run.dungeonDepth > stats.deepestDepth)
            stats.deepestDepth = run.dungeonDepth;
    }

    ISaveBackend ResolveBackend() => LocalFileSaveBackend.Instance;

    public static GameSessionState EnsureExists()
    {
        if (Instance != null)
            return Instance;

        GameSessionState existing = FindFirstObjectByType<GameSessionState>();
        if (existing != null)
            return existing;

        var go = new GameObject(nameof(GameSessionState));
        return go.AddComponent<GameSessionState>();
    }

    public GameSlotSummary GetSlotSummary(int slotIndex) => GameSlotSaveReader.GetSummary(slotIndex);

    public bool TryLoadSlot(int slotIndex)
    {
        if (!_backend.TryLoadSlot(slotIndex, out GameSlotSaveData data))
            return false;

        AllowSavingAgain();
        SanctumProgressStore.ClearCache();   // 巻き戻す再開地点と揃えるため、未保存の拠点の変更は捨てる
        RunBoons.ResetForRun();   // 前のスロットのラン中の恵みを持ち越さない
        RunSaveRuntimeBridge.ResetRuntimeSyncForLoadedSave();
        _activeSlotIndex = slotIndex;
        _active = data;
        if (_active.persistentLearnedSkillIds == null)
            _active.persistentLearnedSkillIds = new List<string>();

        // 枝・図鑑を入れる。下の「サイドカーをマージして保存」より前（その保存にも、魔力の復元にも先立つ）
        ImportEaterFromActive();

        _active.MigrateLegacyStaminaPurchases();

        // 難易度は HARD に一本化した（2026-10-14）。旧 EASY のセーブも読んだ時点で HARD 扱いにする。
        _active.difficulty = RunDifficulty.Hard;
        // 撃破永久習得廃止: sidecar / セーブの永続スキルは読み込まない。
        PlayerSlotLearnedSkillsStore.Delete(slotIndex);
        _active.persistentLearnedSkillIds = new List<string>();
        if (PlayerSlotMetaProgressStore.MergeIntoSaveAndDeleteSidecar(_active))
            _backend.TrySaveSlot(_active);

        MigrateLoadedRun(_active.run);
        _active.TouchPlayed();
        return true;
    }

    static void MigrateLoadedRun(RunSaveData run)
    {
        if (run == null)
            return;

        if (!run.active)
            run.active = true;

        if (run.phase == RunPhase.AwaitingSettlement)
            run.phase = RunPhase.AtGuildHub;

        run.needsSleepBeforeDepart = false;

        SyncContractFeeAccrued(run);
        CompanionPartySaveUtility.MigrateLegacyCompanion(run);
    }

    public const string NewGameStartSceneName = "DungeonScene";
    public const string ShopSceneName = "ShopScene";

    /// <summary>死亡後 Continue の復帰先シーン（将来の拠点差し替え用）。</summary>
    public const string DeathReturnSceneName = ShopSceneName;

    /// <summary>A1: 新規ゲーム。既存ファイルは上書き。</summary>
    public bool StartNewGame(int slotIndex, float startingGold = 0f) =>
        StartNewGame(slotIndex, RunDifficulty.Hard, startingGold);

    /// <summary>A1: 新規ゲーム。難易度はここで固定され、以後変更しない。</summary>
    /// <param name="carryEater">死亡の作り直しで引き継ぐ枝（null なら空から）。</param>
    /// <param name="carryCodex">死亡の作り直しで引き継ぐ図鑑（null なら空から）。</param>
    /// <param name="resetAllProgress">
    /// true = プレイヤーが選んだ「はじめから」。拠点・ガイド既読・ロード画面の既読・初回取得の記録も全部消す。
    /// false（既定）= 死亡の作り直しなど。それらは残す。
    /// </param>
    public bool StartNewGame(int slotIndex, RunDifficulty difficulty, float startingGold = 0f,
        SpellEaterSaveData carryEater = null, SpellCodexSaveData carryCodex = null,
        bool resetAllProgress = false)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return false;

        AllowSavingAgain();
        SanctumProgressStore.ClearCache();   // 未保存の拠点の変更は捨てる（次に触る時にファイルから読み直す）
        RunBoons.ResetForRun();   // 前のランの恵みを持ち越さない
        RunSaveRuntimeBridge.ResetRuntimeSyncForLoadedSave();

        // はじめから: 進行ファイルを、新しいセーブを作る前・どのストアも読む前に消す。
        // 上の ClearCache でメモリの拠点も空なので、末尾の SaveCheckpoint が古い内容を書き戻すことは無い
        if (resetAllProgress)
            DeleteAllSlotProgress(slotIndex);

        _backend.TryDeleteSlot(slotIndex);

        PlayerSlotLearnedSkillsStore.Delete(slotIndex);
        PlayerSlotMetaProgressStore.Read(
            slotIndex,
            out int preservedClearPoints,
            out int preservedUnlockedSlots,
            out int preservedUnlockedHotbar,
            out int preservedStaminaMaxPurchases,
            out int preservedStaminaRegenPurchases);
        _active = GameSlotSaveData.CreateNew(slotIndex, difficulty);
        // 枝・図鑑: 引き継ぎがあればそれ、無ければ空（旧 PlayerPrefs はここでは取り込まない）。
        // 末尾の SaveCheckpoint が Export して書くので、その前に必ず Import しておく（さもないと空で上書きされる）
        if (carryEater != null) _active.eater = carryEater;
        if (carryCodex != null) _active.codex = carryCodex;
        ImportEaterFromActive();
        _active.walletGold = Mathf.Max(0f, startingGold);
        _active.stats = new SlotLifetimeStatsSave { firstPlayedUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        _active.persistentLearnedSkillIds = new List<string>();
        _active.clearPoints = preservedClearPoints;
        _active.unlockedInventorySlots = preservedUnlockedSlots;
        _active.unlockedHotbarSlots = preservedUnlockedHotbar;
        _active.staminaMaxUpgradePurchases = preservedStaminaMaxPurchases;
        _active.staminaRegenUpgradePurchases = preservedStaminaRegenPurchases;
        PlayerSlotMetaProgressStore.MergeIntoSaveAndDeleteSidecar(_active);

        RunSaveData run = _active.run;
        run.phase = RunPhase.InDungeon;
        run.lastSceneName = NewGameStartSceneName;
        run.guildPendingStash = new InventorySnapshotSave();
        DungeonRunSaveBridge.InitializeForNewDepart(run);

        // 初期携行品はここでは配らない。ItemBox がまだ無いので、セーブへ書いても
        // 渡る前にシーン遷移の保存で消える。旗だけ立てて NewGameStartingKit に任せる。
        run.pendingStartingKit = true;

        // ドレインホールは 1 層のスタート部屋で拾う（2026-10-14 に「最初から持つ」をやめて元に戻した）。
        // SaveCheckpoint は保存前にランタイムから拾い直すので、前のランの所持が残っていたらここで落とす。
        // 死んで起き上がるときは RespawnAfterDeathKeepingEquipment がこの後で持たせ直す。
        run.skillState = new RunSkillStateSave();
        DrainHoleGrantState.RevokeForNewRun();

        FloorEntrySnapshotService.Capture(run);

        _activeSlotIndex = slotIndex;
        _active.TouchPlayed();

        return SaveCheckpoint("新規ゲーム");
    }

    /// <summary>
    /// セーブ → ランタイム反映が終わった直後に呼ぶ。まだ実インベントリから撮れていない
    /// 階層の控えを、ここで一度だけ撮り直す。
    ///
    /// <para>
    /// <see cref="StartNewGame(int, RunDifficulty, float, SpellEaterSaveData, SpellCodexSaveData, bool)"/> の控えは ItemBox がまだ
    /// 存在しない時点で撮っているため、中身は「初期携行品リスト」そのもの。
    /// それが実際にプレイヤーへ渡ったかは別の話で、渡る前にオートセーブが挟まると
    /// 携行品は消えるのに控えだけが残る。死ぬと、手に入れていない鉄の剣が湧くのはこれ。
    /// </para>
    /// </summary>
    public void EnsureFloorEntrySnapshotFromRuntime()
    {
        if (_active?.run == null)
            return;

        FloorEntrySnapshotService.EnsureCapturedFromRuntime(_active.run);
    }

    /// <summary>
    /// <b>ファイルには書かない。</b>ランタイム（持ち物・スキル等）をメモリ上のセーブへ写すだけ。
    ///
    /// <para>
    /// 名前は昔の「保存」のまま残してある（呼び出し元が 30 か所ほどある）。
    /// ファイルに書くのは <see cref="SaveCheckpoint"/> だけ。層・拠点に入ったとき以外に書くと、
    /// やめて再開したときに途中の半端な状態から始まってしまう。
    /// </para>
    /// </summary>
    public bool FlushActiveSlot() => SyncActiveSlotFromRuntime();

    /// <summary>旧シグネチャ。<see cref="FlushActiveSlot()"/> と同じくファイルには書かない。</summary>
    public bool FlushActiveSlot(bool durable) => SyncActiveSlotFromRuntime();

    /// <summary>ランタイム → メモリ上のセーブ。ファイルには書かない。</summary>
    public bool SyncActiveSlotFromRuntime()
    {
        if (SavingBlockedByDeath)
            return false;

        if (_active == null || _activeSlotIndex < 0)
            return false;

        SyncContinueLocationFromActiveScene();
        _active.TouchPlayed();
        RunSaveRuntimeBridge.CaptureActiveRunFromRuntime(_active);
        return true;
    }

    /// <summary>
    /// 再開地点の保存。<b>ファイルに書くのはここだけ。</b>
    ///
    /// <para>
    /// 呼ぶのは「新規ゲーム開始」「層に入ったとき（出撃・層の移動）」「拠点に入ったとき」。
    /// やめた・死んだ（EASY）あとは、ここで書いた内容をそのまま読み直して再開する。
    /// 持ち物・スキル・所持金もこの時点のものに戻る。位置は層・拠点の入口。
    /// </para>
    /// </summary>
    public bool SaveCheckpoint(string reason)
    {
        if (!SyncActiveSlotFromRuntime())
            return false;

        // 枝・図鑑はここでだけ書き出す（Sync では書き出さない）。このセーブから Import した時だけ（束縛が違えば他の中身で上書きしない）
        if (_active != null && _eaterBoundSave == _active)
        {
            _active.eater = SpellEaterTree.Export();
            _active.codex = SpellCodex.Export();
        }

        // 拠点（聖域）の進行も同じ瞬間に確定する。
        // 拠点では書けないなら本体も進めない（持ち物だけ拠点より先に進まないように）。
        // 拠点変更は拠点でしか起きないので、ダンジョン等では止めない（掴まれた sidecar で毎回の保存を止めない）。dirty は残り次回再試行
        if (!SanctumProgressStore.FlushIfDirty())
        {
            bool atHub = _active != null && _active.run != null && _active.run.phase == RunPhase.AtGuildHub;
            Debug.LogError("[Save] 拠点の進行を書けなかった（" + reason + "） slot=" + _activeSlotIndex
                + (atHub ? " 拠点なので再開地点は保存しません" : " 拠点外なので本体の保存は続けます"));
            SaveFailureNotice.Report();
            if (atHub)
                return false;
        }

        bool saved = _backend.TrySaveSlot(_active, true);
        Debug.Log("[Save] 再開地点を保存しました（" + reason + "） slot=" + _activeSlotIndex
            + " scene=" + (_active.run != null ? _active.run.lastSceneName : "-")
            + " depth=" + (_active.run != null ? (_active.run.dungeonDepth + 1).ToString() : "-")
            + " gold=" + _active.walletGold.ToString("F0")
            + " 成否=" + saved);
        if (!saved)
            SaveFailureNotice.Report();   // 画面にも知らせる
        return saved;
    }

    /// <summary>ギルド拠点のシーン遷移時など、Continue 復帰先を更新する。</summary>
    public void SyncContinueLocation(string sceneName, string spawnId = null)
    {
        if (_active == null || !_active.HasActiveRun || string.IsNullOrWhiteSpace(sceneName))
            return;

        RunSaveData run = _active.run;
        if (run.phase != RunPhase.AtGuildHub)
            return;

        string trimmedScene = sceneName.Trim();
        if (!IsContinueHubScene(trimmedScene))
            return;

        run.lastSceneName = trimmedScene;
        if (spawnId != null)
            run.lastSpawnId = spawnId;
    }

    void SyncContinueLocationFromActiveScene()
    {
        if (_active == null || !_active.HasActiveRun)
            return;

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid())
            return;

        string sceneName = scene.name;
        if (sceneName == "PersistentBootstrap" || sceneName == TitleSceneIntent.TitleScene)
            return;

        RunSaveData run = _active.run;
        if (run.phase == RunPhase.AtGuildHub)
        {
            if (!IsContinueHubScene(sceneName))
                return;
        }
        else if (run.phase == RunPhase.InDungeon)
        {
            if (IsContinueHubScene(sceneName))
                return;
        }
        else
        {
            return;
        }

        run.lastSceneName = sceneName;
    }

    public static bool IsContinueHubScene(string sceneName) =>
        sceneName == ShopSceneName || sceneName == LegacyGuildSceneName;

    /// <summary>旧セーブに残っている拠点シーン名。読み込み時の読み替えにのみ使う。</summary>
    public const string LegacyGuildSceneName = "GuildScene";

    public static bool IsActiveHubScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        return scene.IsValid() && IsContinueHubScene(scene.name);
    }

    /// <summary>死亡・破産等 — スロットセーブを消す。Death は sidecar も含めて全消去。</summary>
    public bool WipeActiveSlot(GameOverReason reason)
    {
        if (_activeSlotIndex < 0)
            return false;

        int slot = _activeSlotIndex;
        Debug.Log("[GameFlow] GameOver slot=" + slot + " reason=" + reason + " → wipe");

        _backend.TryDeleteSlot(slot);

        if (reason == GameOverReason.Death)
        {
            // 死亡は完全消去。メタ進行 sidecar も残さない。
            PlayerSlotLearnedSkillsStore.Delete(slot);
            PlayerSlotMetaProgressStore.Delete(slot);
        }
        else
        {
            // 撃破永久習得廃止: スキル sidecar は残さない。
            PlayerSlotLearnedSkillsStore.Delete(slot);
            int preservedClearPoints = _active?.clearPoints ?? 0;
            int preservedUnlockedSlots = _active?.unlockedInventorySlots ?? GameSlotSaveData.DefaultInventorySlots;
            int preservedUnlockedHotbar = _active?.unlockedHotbarSlots ?? GameSlotSaveData.DefaultHotbarSlots;
            int preservedStaminaMaxPurchases = _active?.staminaMaxUpgradePurchases ?? 0;
            int preservedStaminaRegenPurchases = _active?.staminaRegenUpgradePurchases ?? 0;
            PlayerSlotMetaProgressStore.Write(
                slot,
                preservedClearPoints,
                preservedUnlockedSlots,
                preservedUnlockedHotbar,
                preservedStaminaMaxPurchases,
                preservedStaminaRegenPurchases);
        }

        // セーブを消したのと同じ場所で、ランタイムの所持物も落とす。
        //
        // 以前はスキルの全消しが Health.OnDeath に直結していたが、
        // 死んだ瞬間はまだ「そのランが終わったか」が決まっていない
        // （復活アイテムやダンジョン内リスポーンでランは続く）。
        // 早すぎるリセットのせいで、復活したのに手ぶらになっていた。
        // 消してよいのはここ ―― 実際にスロットを破棄した瞬間だけ。
        PlayerSkillRegistry.ResetRuntimeForRunTeardown();

        // 拠点の進行は死んでも残す。最後の層で増えた分も含め、スロットを外す前に書く（外すと保存先が 0 番に替わる）
        if (!SanctumProgressStore.FlushIfDirty())
        {
            Debug.LogError("[Save] 拠点の進行を書けないままスロットを外します slot=" + slot);
            SaveFailureNotice.Report();
        }

        _active = null;
        _activeSlotIndex = GameFlowBootIntent.NoSlot;
        SanctumProgressStore.ClearCache();
        UnbindEater();   // 枝・図鑑もこのスロットの物。次のスロットへ持ち越さない（死亡の作り直しは先に控えてある）
        return true;
    }

    /// <summary>
    /// 死亡（2026-10-14 からの唯一のルール）: <b>装備していた物だけ</b>を持って、1 層から起き上がる。
    ///
    /// <para>
    /// 残すのは装備枠（手の武器・背中の控え・防具）だけ。鞄・ホットバー・所持金・仲間・スキル・
    /// 拠点で買った強化・到達階層はすべて失う。中身は「セーブを消して新規ゲームを作り、装備枠だけ書き戻す」。
    /// </para>
    ///
    /// <para>
    /// 作り直したあとも保存は禁止したままにする。タイトルへ戻る途中のシーン破棄で、
    /// 死んだ時点のランタイム（持ち物満載の ItemBox）が新しいセーブへ書き戻るのを防ぐため。
    /// 次に読み込んだ（<see cref="TryLoadSlot"/>）時点で解ける。
    /// </para>
    /// </summary>
    public bool RespawnAfterDeathKeepingEquipment(string deathCause = null)
    {
        if (_activeSlotIndex < 0)
            return false;

        int slot = _activeSlotIndex;
        List<string> kept = CaptureEquippedForRespawn();
        int gameOvers = (_active?.totalGameOvers ?? 0) + 1;
        int runsCleared = _active?.totalRunsCleared ?? 0;
        float playTime = _active?.totalPlayTimeSeconds ?? 0f;

        // ドレインホールは一度拾ったら死んでも失わない（2026-10-14）。死んだ時点で持っていれば、1 層から持ったまま起き上がる。
        // まだ拾っていなければ、1 層のスタート部屋で拾う（球・レバーの要求・目標「渦に触れろ」はいつもどおり出る）。
        bool keepDrainHole = DrainHoleGrantState.IsGranted
            || (_active != null && _active.run != null && _active.run.skillState != null && _active.run.skillState.drainHoleGranted);

        // 覚えたスキルは死んでも残す。魔力は 0（2026-10-16 魔力制）。Wipe の前に控える。
        var keptSkillIds = new List<string>();
        var keptSkillStocks = new List<int>();
        var keptSkillInfinite = new List<bool>();
        int keptWheelSelected = 0, keptWheelStep = 0;
        PlayerSkillRegistry keptRegistry = PlayerSkillRegistry.FindPlayerInstance();
        if (keptRegistry != null)
        {
            keptRegistry.CaptureRuntimeSkillState(keptSkillIds, keptSkillStocks, keptSkillInfinite, out keptWheelSelected, out keptWheelStep);
        }
        else if (_active != null && _active.run != null && _active.run.skillState != null && _active.run.skillState.skillIds != null)
        {
            keptSkillIds.AddRange(_active.run.skillState.skillIds);
            keptWheelSelected = _active.run.skillState.wheelSelectedIndex;
            keptWheelStep = _active.run.skillState.wheelVisualStep;
        }
        keptSkillStocks.Clear();
        keptSkillInfinite.Clear();
        for (int i = 0; i < keptSkillIds.Count; i++)
        {
            keptSkillStocks.Add(0);
            keptSkillInfinite.Add(false);
        }

        // 通算の記録は丸ごと引き継ぐ。今の命の長さを「最長」と比べてから 0 に戻す。
        SlotLifetimeStatsSave stats = (_active?.stats ?? new SlotLifetimeStatsSave()).Clone();
        stats.longestLifeSeconds = Mathf.Max(stats.longestLifeSeconds, stats.currentLifeSeconds);
        stats.currentLifeSeconds = 0f;
        stats.lastDeathDepth = _active?.run != null ? Mathf.Max(0, _active.run.dungeonDepth) : 0;
        if (!string.IsNullOrEmpty(deathCause))
            stats.lastDeathCause = deathCause;

        // 枝・図鑑も死んでも残す。Wipe がランタイムを空にするので、その前に控える。
        // 結びついているセーブからだけ Export（結びついていなければセーブの中身をそのまま渡す）
        SpellEaterSaveData keptEater = null;
        SpellCodexSaveData keptCodex = null;
        if (_active != null)
        {
            if (_eaterBoundSave == _active)
            {
                keptEater = SpellEaterTree.Export();
                keptCodex = SpellCodex.Export();
            }
            else
            {
                keptEater = _active.eater;
                keptCodex = _active.codex;
            }
        }

        WipeActiveSlot(GameOverReason.Death);

        if (!StartNewGame(slot, RunDifficulty.Hard, 0f, keptEater, keptCodex))
        {
            Debug.LogError("[GameFlow] 死亡後の作り直しに失敗しました slot=" + slot);
            BlockSavingAfterDeath();
            return false;
        }

        _active.totalGameOvers = gameOvers;
        _active.totalRunsCleared = runsCleared;
        _active.totalPlayTimeSeconds = playTime;
        _active.stats = stats;

        RunSaveData run = _active.run;
        run.dungeonCarry = new InventorySnapshotSave();
        run.dungeonCarry.equippedItemIds.AddRange(kept);
        run.pendingDeathRespawnWake = true;
        // スキル枠は空のまま、ドレインホールの所持だけ書く。読み込み時に RestoreFromSave で戻る
        // （拾った演出・操作ガイド待ちのロックは掛からない）。1 層の球とレバーの要求も、持っていれば出ない。
        run.skillState = new RunSkillStateSave
        {
            captured = true,
            drainHoleGranted = keepDrainHole,
            skillIds = keptSkillIds,
            skillStockCounts = keptSkillStocks,
            skillInfiniteFlags = keptSkillInfinite,
            wheelSelectedIndex = keptWheelSelected,
            wheelVisualStep = keptWheelStep,
            mana = 0f,
        };
        FloorEntrySnapshotService.Capture(run);

        // Wipe でランタイムのスキルも消えている。SaveCheckpoint がランタイムから拾い直すので、ここで戻しておく。
        PlayerSkillRegistry respawnRegistry = PlayerSkillRegistry.FindPlayerInstance();
        if (respawnRegistry != null && keptSkillIds.Count > 0)
            respawnRegistry.RestoreRuntimeSkillState(keptSkillIds, keptSkillStocks, keptSkillInfinite, keptWheelSelected, keptWheelStep);
        PlayerMana.ResetToZero();

        // SaveCheckpoint は保存の前にランタイムから拾い直す（CaptureRunSkillState）。
        // Wipe で落ちたままだと「持っていない」で上書きされるので、ランタイム側にも戻しておく。
        if (keepDrainHole)
            DrainHoleGrantState.RestoreFromSave();

        bool saved = SaveCheckpoint("死亡 → 装備だけ持って 1 層から");
        BlockSavingAfterDeath();

        int keptCount = 0;
        for (int i = 0; i < kept.Count; i++)
            if (!string.IsNullOrEmpty(kept[i]))
                keptCount++;
        Debug.Log("[GameFlow] 死亡 " + gameOvers + " 回目。装備 " + keptCount + " 点を持って 1 層から。 [" + string.Join(", ", kept) + "] ドレインホール=" + keepDrainHole
            + " スキル=[" + string.Join(", ", keptSkillIds) + "]");
        return saved;
    }

    /// <summary>
    /// 死んだ瞬間の装備枠（raw のまま。レア度・個体値を落とさない）。
    /// ItemBox がセーブと同期済みならそちら、まだならセーブ側の控えから取る。
    /// </summary>
    List<string> CaptureEquippedForRespawn()
    {
        var kept = new List<string>();
        ItemBox box = ItemBox.ResolveInstance();
        if (box != null && RunSaveRuntimeBridge.IsItemBoxSyncedWithSave(box))
        {
            kept.AddRange(RunSaveRuntimeBridge.CaptureFromItemBox(box).equippedItemIds);
            return kept;
        }

        List<string> saved = _active?.run?.dungeonCarry?.equippedItemIds;
        if (saved != null)
            kept.AddRange(saved);
        return kept;
    }

    public bool ShouldPlayerDeathTriggerGameOver()
    {
        return _active != null && _active.HasActiveRun;
    }

    /// <summary>GL-3: 死亡 — セーブ全消去後タイトルへ。</summary>
    public bool TryConsumePlayerDeathAsGameOver()
    {
        if (!ShouldPlayerDeathTriggerGameOver())
            return false;

        WipeActiveSlot(GameOverReason.Death);
        LoadTitleSceneAfterGameOver();
        return true;
    }

    /// <summary>ゲームオーバー / メニューからタイトルへ（Single 読み込み）。</summary>
    public static void LoadTitleSceneAfterGameOver(string titleSceneName = null)
    {
        TitleSceneIntent.Clear();
        GameFlowBootIntent.Clear();
        PlayerSpawnUtility.ClearPreferredSpawn();
        PlayerAbsorbState.ClearForDisable();
        PlayerParryState.ClearForDisable();

        string scene = string.IsNullOrWhiteSpace(titleSceneName)
            ? TitleSceneIntent.TitleScene
            : titleSceneName.Trim();

        SceneFlowCoordinator coord = SceneFlowCoordinator.Instance;
        if (coord != null)
            coord.RequestFullGameRestartFromSceneName(scene);
        else
        {
            PersistentSceneLoadFlow.TearDownAllGameplayHosts();
            UnityEngine.SceneManagement.SceneManager.LoadScene(scene, UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }

    public bool DeleteSlotFile(int slotIndex)
    {
        if (_activeSlotIndex == slotIndex)
        {
            // 拠点の進行はこの後ファイルごと消すので、ここでは書かない（消すファイルを書かない）
            _active = null;
            _activeSlotIndex = GameFlowBootIntent.NoSlot;
            SanctumProgressStore.ClearCache();
            UnbindEater();   // 消したスロットの枝・図鑑をランタイムに残さない
        }

        // 明示的なスロット削除は全消し。死亡ワイプ (WipeActiveSlot) と違い、
        // 拠点・ガイド記録なども残さない（一覧は DeleteAllSlotProgress に一本化）。
        DeleteAllSlotProgress(slotIndex);
        return _backend.TryDeleteSlot(slotIndex);
    }

    /// <summary>
    /// スロットごとの「進行」を全部消す（はじめから / スロット削除用。本体のセーブファイルは消さない）。
    /// 死亡の作り直しからは呼ばない（拠点・ガイド記録などは死んでも残す）。
    /// 設定（音量・言語・キー割り当てなど）は進行ではないので触らない。
    /// 新しい進行ファイルをここに足したら、必ずこの関数に足す。
    /// </summary>
    public static void DeleteAllSlotProgress(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;

        // 拠点: メモリの未保存分も書かずに捨てる（消した後に書き戻さない）
        SanctumProgressStore.DeleteSlotFiles(slotIndex);

        // ガイド既読: ファイルとメモリ上の既読集合の両方
        GameplayGuideDirector.ResetSeenBeatsForSlot(slotIndex);
        PlayerSlotGuideProgressStore.Delete(slotIndex);   // 念のため（Reset 側が消している）

        LoadingTipContext.DeleteSlot(slotIndex);
        PlayerSlotMetaProgressStore.Delete(slotIndex);
        PlayerSlotLearnedSkillsStore.Delete(slotIndex);

        // 初めて手に入れた種類の記録（PlayerPrefs・スロットを分けていない）と赤い丸
        BackpackNewBadge.ResetAllForNewGame();
    }

    /// <summary>ギルド拠点で売買可能か。</summary>
    public static bool CanTradeAtGuild()
    {
        if (Instance == null || !Instance.HasActiveSlot || !Instance.ActiveSave.HasActiveRun)
            return false;

        RunPhase phase = Instance.ActiveSave.run.phase;
        if (phase == RunPhase.AtGuildHub)
            return true;

        return phase == RunPhase.InDungeon && IsActiveHubScene();
    }

    /// <summary>ダンジョン階層クリア（ソウルポイント消費・配布ポイント付与・ドロップ回収）。</summary>
    public bool TryCompleteDungeonFloorToShop(out string blockReason)
    {
        blockReason = null;
        if (_active == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        return DungeonFloorClearService.TryCompleteFloorClear(_active, out blockReason);
    }

    /// <summary>
    /// ダンジョン内死亡 Revive 用: 次回生成を 1 階目（depth 0）に戻す。階層解放進捗は維持。
    /// </summary>
    /// <remarks>EASY の導入で通常の死亡経路からは使わなくなった。デバッグ・旧経路用に残す。</remarks>
    public void ResetActiveRunDungeonToFirstFloor()
    {
        if (_active?.run == null || _active.run.phase != RunPhase.InDungeon)
            return;

        _active.run.dungeonDepth = 0;
        DungeonRunSaveBridge.ClearCheckpoint(_active.run);
        FlushActiveSlot();
    }

    /// <summary>
    /// EASY の死亡 Revive 用: 今いる階層の入口からやり直す。
    ///
    /// depth は動かさない。マップ形状と探索済みフラグだけ捨てて、
    /// 「その階層に足を踏み入れた瞬間」に戻す。所持品・所持金・レベルには一切触らない
    /// （<see cref="WipeActiveSlot"/> を通らないので、放っておけばそのまま残る）。
    /// </summary>
    /// <returns>やり直す階層。ダンジョン内でなければ負値。</returns>
    public int RestartActiveRunAtCurrentFloor()
    {
        if (_active?.run == null || _active.run.phase != RunPhase.InDungeon)
            return -1;

        RunSaveData run = _active.run;
        int depth = Mathf.Max(0, run.dungeonDepth);

        // ClearCheckpoint はシードを 0 にするので、その後に新しいシードを入れる。
        // 同じ形のまま復活させると「入口からやり直す」ではなく「死んだ場所の巻き戻し」になり、
        // 覚えた配置をなぞるだけの作業になる。
        DungeonRunSaveBridge.ClearCheckpoint(run);
        run.dungeonDepth = depth;
        run.dungeonMasterSeed = UnityEngine.Random.Range(1, int.MaxValue);
        run.lastSpawnId = "";

        // 所持品とスキルを入場時へ戻す。
        // FlushActiveSlot より必ず先に。あちらは ItemBox からランタイムを拾い直すので、
        // 後にすると死亡時点の持ち物がそのまま書き戻る。
        FloorEntrySnapshotService.TryRestore(run, depth);

        FlushActiveSlot();
        return depth;
    }

    /// <summary>上りゲートでショップへ。クリア depth を解放し、階層選択可能にする。</summary>
    public bool TryEnterShopFromFloorGate(int clearedDepth, string shopSceneName, out string blockReason)
    {
        blockReason = null;
        if (_active == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        if (!TryCompleteDungeonFloorToShop(out blockReason))
            return false;

        RunSaveData run = EnsureRun();
        DungeonRunSaveBridge.RecordFloorCleared(run, clearedDepth);
        run.active = true;
        run.phase = RunPhase.AtGuildHub;
        run.lastSceneName = string.IsNullOrWhiteSpace(shopSceneName) ? ShopSceneName : shopSceneName.Trim();
        run.needsSleepBeforeDepart = false;
        // マップは消すが階層解放は残す。
        DungeonRunSaveBridge.ClearCheckpoint(run);
        bool saved = SaveCheckpoint("拠点に入った（ゲート）");
        if (saved)
            RefreshSlotExpansionUi();
        return saved;
    }

    /// <summary>ショップで選んだ階層へダンジョン再入場。</summary>
    public bool TryDepartToSelectedFloor(int depth, string dungeonSceneName, out string blockReason)
    {
        blockReason = null;
        if (_active == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        if (!CanDepartToDungeon(out blockReason))
            return false;

        RunSaveData run = EnsureRun();
        if (!DungeonRunSaveBridge.TrySelectFloorForDepart(run, depth, out blockReason))
            return false;

        RunSaveRuntimeBridge.PrepareDepartToDungeon(run);
        DungeonRunSaveBridge.InitializeForNewDepart(run);
        run.dungeonDepth = depth;
        run.active = true;
        run.phase = RunPhase.InDungeon;
        run.lastSceneName = string.IsNullOrWhiteSpace(dungeonSceneName) ? "DungeonScene" : dungeonSceneName.Trim();
        run.lastSpawnId = "";
        DungeonRunController.PendingRegenerateOnEnter = true;
        FloorEntrySnapshotService.Capture(run);
        QuestSignals.Raise(QuestSignalTypes.DepartedToDungeon, depth);
        return SaveCheckpoint("出撃（層を選んで）");
    }

    /// <summary>階段降下でショップへ移動するときのセーブ更新（帰還ではない。就寝必須にしない）。</summary>
    public bool TryEnterShopFromStair(string shopSceneName = ShopSceneName)
    {
        return TryEnterShopFromStair(shopSceneName, out _);
    }

    public bool TryEnterShopFromStair(string shopSceneName, out string blockReason, bool skipFloorClear = false)
    {
        blockReason = null;
        if (_active == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        if (!skipFloorClear && !TryCompleteDungeonFloorToShop(out blockReason))
            return false;

        RunSaveData run = EnsureRun();
        run.active = true;
        run.phase = RunPhase.AtGuildHub;
        run.lastSceneName = string.IsNullOrWhiteSpace(shopSceneName) ? ShopSceneName : shopSceneName.Trim();
        run.needsSleepBeforeDepart = false;
        DungeonRunSaveBridge.ClearCheckpoint(run);
        bool saved = SaveCheckpoint("拠点に入った（階段）");
        if (saved)
            RefreshSlotExpansionUi();
        return saved;
    }

    public bool TryEnterGuildHubFromStair(string guildSceneName = ShopSceneName) =>
        TryEnterShopFromStair(guildSceneName);

    /// <summary>所持金でホットバースロットを 1 つ拡張する。</summary>
    public bool TryPurchaseHotbarSlotExpansion(SlotExpansionCatalog catalog, out string blockReason)
    {
        blockReason = null;
        if (!CanTradeAtGuild())
        {
            blockReason = GameStrings.Get("error.guild_only_buy");
            return false;
        }

        if (_active == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        if (catalog == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        int current = catalog.NormalizeHotbarUnlocked(_active.unlockedHotbarSlots);
        if (!catalog.TryGetNextHotbarTier(current, out SlotExpansionTierEntry tier) || tier == null)
        {
            blockReason = GameStrings.Get("error.inventory_slots_maxed");
            return false;
        }

        if (_active.walletGold + 0.001f < tier.clearPointCost)
        {
            blockReason = GameStrings.Format(
                "error.insufficient_gold_upgrade",
                tier.clearPointCost,
                _active.walletGold.ToString("F0"));
            return false;
        }

        _active.walletGold -= tier.clearPointCost;
        _active.unlockedHotbarSlots = tier.slotCount;
        FlushActiveSlot();
        RefreshSlotExpansionUi();
        return true;
    }

    /// <summary>所持金でバックパックスロットを 1 つ拡張する。</summary>
    public bool TryPurchaseBackpackSlotExpansion(SlotExpansionCatalog catalog, out string blockReason)
    {
        blockReason = null;
        if (!CanTradeAtGuild())
        {
            blockReason = GameStrings.Get("error.guild_only_buy");
            return false;
        }

        if (_active == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        if (catalog == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        int current = catalog.NormalizeBackpackUnlocked(_active.unlockedInventorySlots);
        if (!catalog.TryGetNextBackpackTier(current, out SlotExpansionTierEntry tier) || tier == null)
        {
            blockReason = GameStrings.Get("error.inventory_slots_maxed");
            return false;
        }

        if (_active.walletGold + 0.001f < tier.clearPointCost)
        {
            blockReason = GameStrings.Format(
                "error.insufficient_gold_upgrade",
                tier.clearPointCost,
                _active.walletGold.ToString("F0"));
            return false;
        }

        _active.walletGold -= tier.clearPointCost;
        _active.unlockedInventorySlots = tier.slotCount;
        FlushActiveSlot();
        RefreshSlotExpansionUi();
        return true;
    }

    /// <summary>所持金でスタミナを 1 段階強化する（最大値 / 回復速度を別々に購入）。</summary>
    public bool TryPurchaseStaminaUpgrade(
        StaminaUpgradeCatalog catalog,
        StaminaUpgradeCatalog.Track track,
        out string blockReason)
    {
        blockReason = null;
        if (!CanTradeAtGuild())
        {
            blockReason = GameStrings.Get("error.guild_only_buy");
            return false;
        }

        if (_active == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        if (catalog == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        _active.MigrateLegacyStaminaPurchases();

        int current = track == StaminaUpgradeCatalog.Track.MaxStamina
            ? catalog.NormalizePurchases(track, _active.staminaMaxUpgradePurchases)
            : catalog.NormalizePurchases(track, _active.staminaRegenUpgradePurchases);

        if (!catalog.TryGetNextPurchase(track, current, out int clearPointCost))
        {
            blockReason = track == StaminaUpgradeCatalog.Track.MaxStamina
                ? GameStrings.Get("upgrade.stamina_max_limit")
                : GameStrings.Get("upgrade.stamina_regen_limit");
            return false;
        }

        if (_active.walletGold + 0.001f < clearPointCost)
        {
            blockReason = GameStrings.Format(
                "error.insufficient_gold_upgrade",
                clearPointCost,
                _active.walletGold.ToString("F0"));
            return false;
        }

        _active.walletGold -= clearPointCost;
        if (track == StaminaUpgradeCatalog.Track.MaxStamina)
            _active.staminaMaxUpgradePurchases = current + 1;
        else
            _active.staminaRegenUpgradePurchases = current + 1;

        FlushActiveSlot();
        RefreshSlotExpansionUi();
        StaminaUpgradeRuntime.ApplyPurchases(
            _active.staminaMaxUpgradePurchases,
            _active.staminaRegenUpgradePurchases,
            catalog);
        return true;
    }

    /// <summary>旧 API。非推奨。</summary>
    public bool TryPurchaseInventorySlotExpansion(out string blockReason)
    {
        blockReason = GameStrings.Get("error.no_session");
        return false;
    }

    static void RefreshSlotExpansionUi()
    {
        ItemBoxUI.instance?.RefreshAllSlotsUI();
        PlayerItemHotbarHud.RefreshIfActive();
        GuildUpgradeShopPanelUI.Instance?.RefreshWalletAndPages();
        PlayerWalletGoldHud.RefreshIfActive();
    }

    public readonly struct ContractProgressView
    {
        public ContractProgressView(
            int daysAccrued,
            int daysSettledThrough,
            int nextMilestoneDay,
            int unsettledDays,
            float unsettledFee,
            float settlementPayment,
            bool canSettle,
            bool mustSettleBeforeDepart)
        {
            DaysAccrued = daysAccrued;
            DaysSettledThrough = daysSettledThrough;
            NextMilestoneDay = nextMilestoneDay;
            UnsettledDays = unsettledDays;
            UnsettledFee = unsettledFee;
            SettlementPayment = settlementPayment;
            CanSettle = canSettle;
            MustSettleBeforeDepart = mustSettleBeforeDepart;
        }

        public int DaysAccrued { get; }
        public int DaysSettledThrough { get; }
        public int NextMilestoneDay { get; }
        public int UnsettledDays { get; }
        public float UnsettledFee { get; }
        public float SettlementPayment { get; }
        public bool CanSettle { get; }
        public bool MustSettleBeforeDepart { get; }

        public string ProgressLabel => DaysAccrued + "/" + NextMilestoneDay;
    }

    public ContractProgressView GetContractProgress()
    {
        if (_active == null || !_active.HasActiveRun)
            return default;

        RunSaveData run = _active.run;
        int unsettled = ContractFeeRules.GetUnsettledDays(run.contractDaysAccrued, run.contractDaysSettledThrough);
        int next = ContractFeeRules.GetNextMilestoneDay(run.contractDaysSettledThrough);
        bool canSettle = ContractFeeRules.CanSettle(run.contractDaysAccrued, run.contractDaysSettledThrough);
        bool mustSettle = ContractFeeRules.MustSettleBeforeDepart(
            run.contractDaysAccrued, run.contractDaysSettledThrough);
        return new ContractProgressView(
            run.contractDaysAccrued,
            run.contractDaysSettledThrough,
            next,
            unsettled,
            ContractFeeRules.ComputeUnsettledFee(run.contractDaysAccrued, run.contractDaysSettledThrough),
            ContractFeeRules.GetSettlementPayment(run.contractDaysSettledThrough),
            canSettle,
            mustSettle);
    }

    public bool CanDepartToDungeon(out string blockReason)
    {
        blockReason = null;
        return true;
    }

    /// <summary>ダンジョン出撃。3 日分未清算のときはブロック。</summary>
    public bool BeginDungeonRun(string dungeonSceneName = "DungeonScene", string spawnId = "")
    {
        if (_active == null)
            return false;

        if (!CanDepartToDungeon(out string blockReason))
        {
            Debug.LogWarning("[GameFlow] BeginDungeonRun blocked: " + blockReason);
            return false;
        }

        RunSaveData run = EnsureRun();
        RunSaveRuntimeBridge.PrepareDepartToDungeon(run);
        DungeonRunSaveBridge.InitializeForNewDepart(run);
        run.dungeonDepth = DungeonRunSaveBridge.GetPendingDepartDepth(run);
        run.active = true;
        run.phase = RunPhase.InDungeon;
        run.lastSceneName = dungeonSceneName;
        run.lastSpawnId = spawnId ?? "";
        DungeonRunController.PendingRegenerateOnEnter = true;
        FloorEntrySnapshotService.Capture(run);
        QuestSignals.Raise(QuestSignalTypes.DepartedToDungeon, run.dungeonDepth);
        return SaveCheckpoint("出撃");
    }

    /// <summary>ギルド拠点で就寝。1 日経過し、次の出撃が可能になる。</summary>
    public bool CanSleepAtGuild(out string blockReason)
    {
        blockReason = null;
        if (_active == null || !_active.HasActiveRun)
        {
            blockReason = GameStrings.Get("flow.block.no_active_run");
            return false;
        }

        RunSaveData run = _active.run;
        if (run.phase != RunPhase.AtGuildHub)
        {
            blockReason = GameStrings.Get("flow.block.sleep_guild_only");
            return false;
        }

        if (!run.needsSleepBeforeDepart)
        {
            blockReason = GameStrings.Get("flow.block.sleep_not_needed");
            return false;
        }

        return true;
    }

    public bool TrySleepAtGuild(out int newDay)
    {
        newDay = 0;
        if (!CanSleepAtGuild(out string blockReason))
        {
            Debug.LogWarning("[GameFlow] Sleep blocked: " + blockReason);
            return false;
        }

        RunSaveData run = _active.run;
        run.contractDaysAccrued++;
        run.needsSleepBeforeDepart = false;
        SyncContractFeeAccrued(run);

        if (TimeManager.instance != null)
            TimeManager.instance.currentDay = run.contractDaysAccrued;

        newDay = run.contractDaysAccrued;
        CompanionBoardGenerator.InvalidateListings(run);

        // 契約金は廃止した。就寝はもう納金も破産も起こさない。
        // 日数のカウント自体は仲間掲示板の更新周期がまだ参照しているので残してある。
        Debug.Log("[GameFlow] Slept at guild. day=" + newDay);

        return FlushActiveSlot();
    }

    /// <summary>バックパック番号で売る（従来の入口）。中身は UI 番号版に委譲する。</summary>
    public bool TrySellInventorySlots(
        System.Collections.Generic.IReadOnlyList<int> slotIndices,
        out int soldCount,
        out int totalGold,
        out string failReason)
    {
        var uiSlots = new System.Collections.Generic.List<int>(
            slotIndices != null ? slotIndices.Count : 0);
        if (slotIndices != null)
        {
            for (int i = 0; i < slotIndices.Count; i++)
                uiSlots.Add(ItemBoxUiSlots.BackpackToUiIndex(slotIndices[i]));
        }

        return TrySellUiSlots(uiSlots, out soldCount, out totalGold, out failReason);
    }

    /// <summary>
    /// UI 枠番号（0〜9 アイテムバー／10〜 バックパック）で売る。
    /// **アイテムバーもここから売れる**（ItemBox.ClearUiSlot がホットバー側の始末を持つ）。
    /// </summary>
    public bool TrySellUiSlots(
        System.Collections.Generic.IReadOnlyList<int> uiSlotIndices,
        out int soldCount,
        out int totalGold,
        out string failReason)
    {
        soldCount = 0;
        totalGold = 0;
        failReason = null;

        if (uiSlotIndices == null || uiSlotIndices.Count == 0)
        {
            failReason = GameStrings.Get("error.no_sell_targets");
            return false;
        }

        float walletBefore = _active.walletGold;
        for (int i = 0; i < uiSlotIndices.Count; i++)
        {
            int slot = uiSlotIndices[i];
            if (!TrySellUiSlot(slot, out failReason))
                return false;

            soldCount++;
        }

        totalGold = Mathf.RoundToInt(_active.walletGold - walletBefore);
        FlushActiveSlot();
        return true;
    }

    /// <summary>売る枠と、そこから何個売るか。</summary>
    public readonly struct SellOrder
    {
        public readonly int UiSlotIndex;
        public readonly int Quantity;

        public SellOrder(int uiSlotIndex, int quantity)
        {
            UiSlotIndex = uiSlotIndex;
            Quantity = quantity;
        }
    }

    /// <summary>
    /// 枠ごとに個数を指定して売る。
    ///
    /// <para>
    /// 「積んである物は丸ごと売るしかない」を無くすための入口。ポーション 5 個のうち
    /// 2 個だけ売る、ができないと、<b>売るために一度捨てる</b>という操作が要る。
    /// </para>
    /// </summary>
    public bool TrySellUiSlotOrders(
        System.Collections.Generic.IReadOnlyList<SellOrder> orders,
        out int soldCount,
        out int totalGold,
        out string failReason)
    {
        soldCount = 0;
        totalGold = 0;
        failReason = null;

        if (orders == null || orders.Count == 0)
        {
            failReason = GameStrings.Get("error.no_sell_targets");
            return false;
        }

        float walletBefore = _active.walletGold;
        for (int i = 0; i < orders.Count; i++)
        {
            SellOrder order = orders[i];
            if (!TrySellUiSlotQuantity(order.UiSlotIndex, order.Quantity, out failReason))
                return false;

            soldCount += order.Quantity;
        }

        totalGold = Mathf.RoundToInt(_active.walletGold - walletBefore);
        FlushActiveSlot();
        return true;
    }

    /// <summary>
    /// 1 つの枠から <paramref name="quantity"/> 個だけ売る。
    /// 積んでいる数以上を指定したら、丸ごと売るのと同じ扱いにする。
    /// </summary>
    public bool TrySellUiSlotQuantity(int uiSlotIndex, int quantity, out string failReason)
    {
        failReason = null;
        if (!CanTradeAtGuild())
        {
            failReason = GameStrings.Get("error.guild_only_sell");
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
        {
            failReason = GameStrings.Get("error.no_itembox");
            return false;
        }

        string itemId = box.GetUiSlotItemId(uiSlotIndex);
        if (string.IsNullOrEmpty(itemId))
        {
            failReason = GameStrings.Get("error.empty_slot");
            return false;
        }

        ItemData data = box.GetItemData(itemId);
        if (!ItemEconomyRules.CanSell(data))
        {
            failReason = GameStrings.Get("error.cannot_sell_item");
            return false;
        }

        int stackCount = Mathf.Max(1, box.GetUiSlotStackCount(uiSlotIndex));
        int sellCount = Mathf.Clamp(quantity, 1, stackCount);

        // 全部売るなら従来の経路へ。乗り物の連結枠など、枠を空にする作法が
        // ClearUiSlot にしか無いものがあるので、そこを迂回しない。
        if (sellCount >= stackCount)
            return TrySellUiSlot(uiSlotIndex, out failReason);

        // 合計から割り戻さず、単価 × 個数で出す。レア度の丸めで 1 個あたりがずれないように。
        int unitPrice = ItemEconomyRules.GetUnitSellPriceForUiSlot(box, uiSlotIndex);
        int price = unitPrice * sellCount;

        for (int i = 0; i < sellCount; i++)
        {
            if (box.TryRemoveOneFromUiSlot(uiSlotIndex))
                continue;

            // 途中で減らせなくなった。**払った分と減った分を合わせる。**
            // ここで打ち切らないと、金だけ増えて品が残る。
            price = unitPrice * i;
            if (i == 0)
            {
                failReason = GameStrings.Get("error.sell_failed");
                return false;
            }

            break;
        }

        _active.walletGold += price;
        CoinGainEvents.RaiseGoldGained(price);

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        FlushActiveSlot();

        Debug.Log("[Economy] Sell uiSlot=" + uiSlotIndex + " item=" + itemId
                  + " x" + sellCount + " +" + price + " G"
                  + " wallet=" + _active.walletGold.ToString("F0"));
        return true;
    }

    public bool TrySellInventorySlot(int slotIndex, out string failReason) =>
        TrySellUiSlot(ItemBoxUiSlots.BackpackToUiIndex(slotIndex), out failReason);

    public bool TrySellUiSlot(int uiSlotIndex, out string failReason)
    {
        failReason = null;
        if (!CanTradeAtGuild())
        {
            failReason = GameStrings.Get("error.guild_only_sell");
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
        {
            failReason = GameStrings.Get("error.no_itembox");
            return false;
        }

        string itemId = box.GetUiSlotItemId(uiSlotIndex);
        if (string.IsNullOrEmpty(itemId))
        {
            failReason = GameStrings.Get("error.empty_slot");
            return false;
        }

        ItemData data = box.GetItemData(itemId);
        if (!ItemEconomyRules.CanSell(data))
        {
            failReason = GameStrings.Get("error.cannot_sell_item");
            return false;
        }

        // レア度倍率と積んでいる個数を込みにした価格。**枠を空にする前に控える。**
        int price = ItemEconomyRules.GetSellPriceForUiSlot(box, uiSlotIndex);
        if (!box.ClearUiSlot(uiSlotIndex))
        {
            failReason = GameStrings.Get("error.sell_failed");
            return false;
        }

        _active.walletGold += price;

        // 売却も「金が増える」ことに変わりはない。ここを通していなかったので、
        // 拠点で売っても **+N のチップもカウントアップもパンチも起きず、数字が無言で飛んでいた**。
        // ダンジョンでの取得と同じ演出経路に乗せる。
        CoinGainEvents.RaiseGoldGained(price);

        ItemBoxUI.instance?.RefreshAllSlotsUI();
        FlushActiveSlot();

        Debug.Log("[Economy] Sell uiSlot=" + uiSlotIndex + " item=" + itemId + " +" + price + " G"
                  + " wallet=" + _active.walletGold.ToString("F0"));
        return true;
    }

    public bool TryBuyItem(string itemId, out string failReason)
    {
        failReason = null;
        if (!CanTradeAtGuild())
        {
            failReason = GameStrings.Get("error.guild_only_buy");
            return false;
        }

        if (_active == null)
        {
            failReason = GameStrings.Get("error.no_session");
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
        {
            failReason = GameStrings.Get("error.no_itembox");
            return false;
        }

        ItemData data = box.GetItemData(itemId);
        if (!ItemEconomyRules.CanBuy(data))
        {
            failReason = GameStrings.Get("error.cannot_buy_item");
            return false;
        }

        int price = ItemEconomyRules.GetBuyPrice(data);
        if (_active.walletGold + 0.001f < price)
        {
            failReason = GameStrings.Format("error.insufficient_gold_price", price);
            return false;
        }

        if (!box.TryAddItemToInventory(itemId))
        {
            failReason = GameStrings.Get("error.inventory_full");
            return false;
        }

        _active.walletGold -= price;
        ItemBoxUI.instance?.RefreshAllSlotsUI();
        FlushActiveSlot();
        BackpackNewBadge.AddItemIfNew(itemId);   // 店で買った物も「新しい」通知（初めての種類だけ・14:53）

        Debug.Log("[Economy] Buy item=" + itemId + " -" + price + " G"
                  + " wallet=" + _active.walletGold.ToString("F0"));
        return true;
    }

    public bool TryBuyCatalogEntry(GuildShopCatalog catalog, int entryIndex, out string failReason)
    {
        failReason = null;
        if (!CanTradeAtGuild())
        {
            failReason = GameStrings.Get("error.guild_only_buy");
            return false;
        }

        if (_active == null || !_active.HasActiveRun)
        {
            failReason = GameStrings.Get("error.no_session");
            return false;
        }

        if (catalog == null)
        {
            failReason = GameStrings.Get("error.no_shop_catalog");
            return false;
        }

        GuildShopCatalogEntry entry = catalog.GetEntry(entryIndex);
        if (entry == null || !entry.IsValidForSale())
        {
            failReason = GameStrings.Get("error.product_not_listed");
            return false;
        }

        ItemData data = entry.item;
        string itemId = data.itemId;
        int price = entry.ResolvePrice();
        if (price <= 0)
        {
            failReason = GameStrings.Get("error.product_cannot_buy");
            return false;
        }

        if (!GuildShopStockRules.HasStock(_active.run, entry))
        {
            failReason = GameStrings.Get("error.out_of_stock");
            return false;
        }

        if (_active.walletGold + 0.001f < price)
        {
            failReason = GameStrings.Format("error.insufficient_gold_price", price);
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
        {
            failReason = GameStrings.Get("error.no_itembox");
            return false;
        }

        // 武器は品ぞろえで決めたレア度で渡す（オプションもそのレア度の数だけ抽選される）
        bool added = entry.hasRolledWeaponRarity && WeaponRarityRules.SupportsRarity(data)
            ? box.TryAddWeaponToInventory(itemId, entry.rolledWeaponRarity, entry.rolledWeaponRoll)
            : box.TryAddItemToInventory(itemId);
        if (!added)
        {
            failReason = GameStrings.Get("error.inventory_full");
            return false;
        }

        if (!GuildShopStockRules.TryConsumeStock(_active.run, entry, 1, out failReason))
            return false;

        _active.walletGold -= price;
        ItemBoxUI.instance?.RefreshAllSlotsUI();
        FlushActiveSlot();
        BackpackNewBadge.AddItemIfNew(itemId);   // 店で買った物も「新しい」通知（初めての種類だけ・14:53）

        Debug.Log("[Economy] Buy catalog entry=" + entryIndex
                  + " item=" + itemId + " -" + price + " G"
                  + " wallet=" + _active.walletGold.ToString("F0"));
        return true;
    }

    static void SyncContractFeeAccrued(RunSaveData run)
    {
        run.contractFeeAccrued = ContractFeeRules.ComputeUnsettledFee(
            run.contractDaysAccrued,
            run.contractDaysSettledThrough);
    }

    /// <summary>デバッグ: 保管 Stash にアイテム 1 件追加。</summary>
    public void DebugAddStashItem(string itemId, int count = 1)
    {
        if (_active == null || !_active.HasActiveRun)
            return;

        RunSaveData run = _active.run;
        if (run.guildPendingStash.entries == null)
            run.guildPendingStash.entries = new System.Collections.Generic.List<InventoryEntrySave>();

        run.guildPendingStash.entries.Add(new InventoryEntrySave
        {
            itemId = itemId,
            count = Mathf.Max(1, count),
        });
    }

    /// <summary>
    /// 報酬などで所持金を加算し、セーブと所持金表示へ反映する。
    /// 有効なセーブスロットがない場合や加算量が不正な場合は何もしない。
    /// </summary>
    /// <param name="gainWorldPoint">増分が発生した場所。「+N」チップをそこから出す。無ければ null。</param>
    public bool TryAddGold(float amount, bool saveImmediately = true, Vector3? gainWorldPoint = null)
    {
        if (_active == null || _activeSlotIndex < 0 || amount <= 0f)
            return false;

        _active.walletGold = Mathf.Max(0f, _active.walletGold + amount);
        if (_active.stats == null)
            _active.stats = new SlotLifetimeStatsSave();
        _active.stats.goldEarned += amount;
        if (saveImmediately)
            FlushActiveSlot();
        RefreshSlotExpansionUi();

        // 加算そのものは即時。表示側の「+N が飛んでいく」演出だけをここから起こす。
        CoinGainEvents.RaiseGoldGained(Mathf.RoundToInt(amount), gainWorldPoint);
        return true;
    }

    /// <summary>デバッグ: 所持金を加算する。強化の購入可否表示も更新する。</summary>
    public void DebugAddGold(float amount)
    {
        TryAddGold(amount);
    }

    /// <summary>デバッグ: 現在周期の最終日（例 0→3/3）へ進める。</summary>
    public void DebugSetContractToLastDayOfPeriod()
    {
        if (_active?.run == null)
            return;

        RunSaveData run = _active.run;
        run.contractDaysAccrued = run.contractDaysSettledThrough + ContractFeeRules.DaysPerCollectionPeriod;
        CompanionBoardGenerator.InvalidateListings(run);
        FlushActiveSlot();
    }

    /// <summary>掲示板募集を契約日数に合わせて更新。</summary>
    public void EnsureCompanionBoardListings(CompanionBoardCatalog catalog)
    {
        if (_active == null || catalog == null || !_active.HasActiveRun)
            return;

        RunSaveData run = EnsureRun();
        CompanionBoardGenerator.EnsureListings(run, catalog, _activeSlotIndex);
    }

    public IReadOnlyList<CompanionBoardListingSave> GetCompanionBoardListings()
    {
        if (_active?.run?.boardListings == null)
            return System.Array.Empty<CompanionBoardListingSave>();

        return _active.run.boardListings;
    }

    public bool TryHireCompanionFromBoard(CompanionBoardCatalog catalog, int listingIndex, out string failReason)
    {
        failReason = null;
        if (_active == null || catalog == null)
        {
            failReason = GameStrings.Get("error.no_session");
            return false;
        }

        EnsureCompanionBoardListings(catalog);
        if (_active.run.boardListings == null
            || listingIndex < 0
            || listingIndex >= _active.run.boardListings.Count)
        {
            failReason = GameStrings.Get("error.invalid_listing");
            return false;
        }

        return CompanionBoardHireApplier.TryHireListing(
            catalog,
            _active.run.boardListings[listingIndex],
            out failReason);
    }

    public IReadOnlyList<CompanionRunSnapshotSave> GetPartyCompanions()
    {
        if (_active?.run == null)
            return System.Array.Empty<CompanionRunSnapshotSave>();

        CompanionPartySaveUtility.MigrateLegacyCompanion(_active.run);
        return CompanionPartySaveUtility.GetParty(_active.run);
    }

    public bool TryDismissPartyCompanion(int partyIndex, out string failReason) =>
        CompanionBoardHireApplier.TryDismissPartyMember(partyIndex, out failReason);

    /// <summary>ギルドで Run 開始（出撃前。GL-3 以前のデバッグ用）。</summary>
    public bool BeginRunAtGuild(string guildSceneName = ShopSceneName)
    {
        if (_active == null)
            return false;

        RunSaveData run = EnsureRun();
        run.phase = RunPhase.AtGuildHub;
        run.lastSceneName = guildSceneName;
        run.contractDaysAccrued = 0;
        run.contractDaysSettledThrough = 0;
        run.contractFeeAccrued = 0f;
        run.needsSleepBeforeDepart = false;
        return FlushActiveSlot();
    }

    /// <summary>タイトル / Persistent 起動時に <see cref="GameFlowBootIntent"/> を反映（GL-2）。</summary>
    public bool ApplyBootIntentIfAny()
    {
        int slot = GameFlowBootIntent.SelectedSlotIndex;
        if (!LocalFileSaveBackend.IsValidSlotIndex(slot))
            return false;

        bool ok;
        bool wasNewGame = GameFlowBootIntent.StartNewGame;
        bool wasContinue = GameFlowBootIntent.ContinueExisting;
        if (wasNewGame)
            ok = StartNewGame(slot, RunDifficulty.Hard, resetAllProgress: true);   // タイトルで選んだ「はじめから」は全部消す
        else if (wasContinue)
            ok = TryLoadSlot(slot);
        else
            return false;

        GameFlowBootIntent.Clear();
        if (ok)
        {
            Debug.Log(BuildActiveStateLog());
            return true;
        }

        Debug.LogError("[GameFlow] BootIntent failed slot=" + slot
                       + " new=" + wasNewGame
                       + " continue=" + wasContinue);
        return false;
    }

    public string BuildActiveStateLog()
    {
        if (_active == null)
            return "[GameFlow] No active slot.";

        var sb = new StringBuilder();
        sb.Append("[GameFlow] slot=").Append(_activeSlotIndex);
        sb.Append(" difficulty=").Append(_active.difficulty);
        sb.Append(" state=").Append(_active.state);
        sb.Append(" runsCleared=").Append(_active.totalRunsCleared);
        sb.Append(" gameOvers=").Append(_active.totalGameOvers);
        sb.Append(" gold=").Append(_active.walletGold.ToString("F0"));

        if (!_active.HasActiveRun)
        {
            sb.Append(" run=none");
            return sb.ToString();
        }

        RunSaveData run = _active.run;
        ContractProgressView progress = GetContractProgress();
        sb.Append(" phase=").Append(run.phase);
        sb.Append(" progress=").Append(progress.ProgressLabel);
        sb.Append(" settledThrough=").Append(run.contractDaysSettledThrough);
        sb.Append(" fee=").Append(run.contractFeeAccrued.ToString("F0"));
        sb.Append(" scene=").Append(run.lastSceneName);
        sb.Append(" carryItems=").Append(run.dungeonCarry.TotalItemCount);
        sb.Append(" stashItems=").Append(run.guildPendingStash.TotalItemCount);
        sb.Append(" level=").Append(run.playerLevel);
        return sb.ToString();
    }

    RunSaveData EnsureRun()
    {
        if (_active.run == null)
            _active.run = new RunSaveData();

        _active.run.active = true;
        if (_active.run.phase == RunPhase.None)
            _active.run.phase = RunPhase.AtGuildHub;

        if (_active.run.dungeonCarry == null)
            _active.run.dungeonCarry = new InventorySnapshotSave();
        if (_active.run.guildPendingStash == null)
            _active.run.guildPendingStash = new InventorySnapshotSave();
        if (_active.run.companion == null)
            _active.run.companion = new CompanionRunSnapshotSave();

        SyncContractFeeAccrued(_active.run);
        return _active.run;
    }
}

public enum GameOverReason
{
    Death,
    Bankrupt,
    Debug,
}
