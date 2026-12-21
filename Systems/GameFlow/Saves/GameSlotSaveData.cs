using System;
using System.Collections.Generic;

/// <summary>
/// GL-1: セーブ JSON スキーマ。Inventory / シーン同期は GL-7 で拡張。
/// </summary>
[Serializable]
public class GameSlotSaveData
{
    // v5（2026-11-18）: スペルイーターの枝（eater）と図鑑（codex）をスロットのセーブへ移した（それまでは PlayerPrefs）。
    // 出荷版を切るたびに、その版のセーブを Tests/Editor/EaterSaveTests.cs のような固定データ（fixture）として足すこと。
    public const int CurrentSchemaVersion = 5;
    public const int SlotCount = 1;
    // 2026-11-06 本人「ポーチは最初から少し広げる（5 枠・10 枠）」。SlotExpansionCatalog の既定値と揃えること
    public const int DefaultHotbarSlots = 5;
    public const int DefaultInventorySlots = 10;
    public const int MaxHotbarSlots = 10;
    public const int MaxInventorySlots = 30;
    public const int ClearPointsPerInventorySlot = 100;

    public int slotIndex;
    public SlotSaveState state = SlotSaveState.Empty;
    public int schemaVersion = CurrentSchemaVersion;

    /// <summary>
    /// 難易度。スロット作成時に選び、以後変更しない。
    ///
    /// 初期値を <see cref="RunDifficulty.Hard"/> にしてあるのは旧セーブ対策。
    /// v3 以前の JSON にはこのフィールドが無く、JsonUtility は欠損フィールドを
    /// 初期化子の値のまま残す。旧セーブは全て「死んだら消える」挙動で遊ばれていたので、
    /// ここが Easy だと読み込んだ瞬間にルールが書き換わってしまう。
    /// </summary>
    public RunDifficulty difficulty = RunDifficulty.Hard;

    public int totalRunsCleared;
    public int totalGameOvers;
    public long lastPlayedUtc;

    /// <summary>スロット単位の累積プレイ時間（秒）。旧セーブは 0。</summary>
    public float totalPlayTimeSeconds;

    /// <summary>レガシー（未使用）。強化の支払いは walletGold に統一済み。旧セーブ互換のため残す。</summary>
    public int clearPoints;

    /// <summary>使用可能なホットバースロット数（初期 3、購入で解放、最大 10）。死亡後も保持。</summary>
    public int unlockedHotbarSlots = DefaultHotbarSlots;

    /// <summary>使用可能なバックパックスロット数（初期 3、購入で解放、最大 30）。死亡後も保持。</summary>
    public int unlockedInventorySlots = DefaultInventorySlots;

    /// <summary>Guild Upgrade で購入した最大スタミナ強化回数。死亡後も保持。</summary>
    public int staminaMaxUpgradePurchases;

    /// <summary>Guild Upgrade で購入したスタミナ回復強化回数。死亡後も保持。</summary>
    public int staminaRegenUpgradePurchases;

    /// <summary>旧セーブ互換。読み込み時に上記 2 フィールドへ移行する。</summary>
    public int staminaUpgradePurchases;

    /// <summary>ギルド拠点用の所持金（清算・支払い検証用。ItemBox 同期は GL-7）。</summary>
    public float walletGold;

    /// <summary>死亡・ゲームオーバー後もスロットに残る習得スキル ID。</summary>
    public List<string> persistentLearnedSkillIds = new List<string>();

    public RunSaveData run = new RunSaveData();

    /// <summary>通算の記録（2026-10-14）。死んでも引き継ぐ。<see cref="SlotLifetimeStatsSave"/>。</summary>
    public SlotLifetimeStatsSave stats = new SlotLifetimeStatsSave();

    /// <summary>スペルイーターの枝（v5〜）。選んだ物だけを持つ。使っていないポイントは持たず、読み込み時に導く。</summary>
    public SpellEaterSaveData eater = new SpellEaterSaveData();

    /// <summary>魔法図鑑（v5〜）。</summary>
    public SpellCodexSaveData codex = new SpellCodexSaveData();

    public static GameSlotSaveData CreateNew(int slotIndex, RunDifficulty difficulty = RunDifficulty.Hard)
    {
        return new GameSlotSaveData
        {
            slotIndex = slotIndex,
            state = SlotSaveState.Active,
            schemaVersion = CurrentSchemaVersion,
            difficulty = difficulty,
            lastPlayedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            walletGold = 0f,
            clearPoints = 0,
            unlockedHotbarSlots = DefaultHotbarSlots,
            unlockedInventorySlots = DefaultInventorySlots,
            staminaMaxUpgradePurchases = 0,
            staminaRegenUpgradePurchases = 0,
            staminaUpgradePurchases = 0,
            run = new RunSaveData { active = true, phase = RunPhase.InDungeon, lastSceneName = "DungeonScene" },
        };
    }

    public bool HasActiveRun => run != null && run.active;

    public void TouchPlayed()
    {
        lastPlayedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>旧 combined 購入回数を max / regen 別カウンタへ移行する。</summary>
    public void MigrateLegacyStaminaPurchases()
    {
        if (staminaMaxUpgradePurchases > 0 || staminaRegenUpgradePurchases > 0)
            return;

        if (staminaUpgradePurchases <= 0)
            return;

        staminaMaxUpgradePurchases = staminaUpgradePurchases;
        staminaRegenUpgradePurchases = staminaUpgradePurchases;
    }
}

/// <summary>枝 1 本の保存。id は SpellEaterTree.BranchIds の文字列（出荷後に変えない）。</summary>
[Serializable]
public sealed class SpellEaterBranchSave
{
    public string id;
    public int level;      // 取った段の数（0〜大輪）
    public int offMask;    // bit (段-1) が立っている段はオフ
}

/// <summary>
/// スペルイーターの枝の保存（v5〜）。選んだ物だけ持つ。
/// 使っていないポイントは持たない: Points = earned + pointAdjust − 使った分（今の表から計算）。
/// </summary>
[Serializable]
public sealed class SpellEaterSaveData
{
    public int earned;        // 成長でもらったポイントの累計（= レベル）
    public int progress;      // 次のポイントまでの溜まり
    public int pointAdjust;   // 帳尻の補正（符号付き）。旧データの未使用ポイントを保つ・デバッグ用
    public List<SpellEaterBranchSave> branches = new List<SpellEaterBranchSave>();
    public List<string> resonances = new List<string>();      // 開けた共鳴の id
    public List<string> resonancesOff = new List<string>();   // 開けたがオフの共鳴の id
    public bool summitOwned;
    public bool summitOff;
}

/// <summary>魔法図鑑の保存（v5〜）。旧 PlayerPrefs の JSON と同じ 6 本のリスト・同じ名前（旧データをそのまま読める）。</summary>
[Serializable]
public sealed class SpellCodexSaveData
{
    public List<string> seen = new List<string>();
    public List<string> eatenIds = new List<string>();
    public List<int> eatenCounts = new List<int>();
    public List<string> autoFeed = new List<string>();
    public List<string> userSkill = new List<string>();
    public List<string> userName = new List<string>();
}

public enum SlotSaveState
{
    Empty = 0,
    Active = 1,
}

/// <summary>
/// 難易度。スロット作成時に一度だけ決め、以後変更しない。
/// 表示名と説明文は GameStrings の difficulty.* を見る（コード側に文言を持たない）。
///
/// <para>
/// 数値はセーブに書かれている。名前を変えるのは自由だが、
/// <b>= 0 / = 1 は変えないこと</b>。変えると既存セーブの難易度が入れ替わる。
/// </para>
/// </summary>
public enum RunDifficulty
{
    /// <summary>EASY。2026-10-14 に難易度を HARD へ一本化したので、旧セーブの読み込み互換のためだけに残す。</summary>
    Easy = 0,

    /// <summary>HARD（唯一の難易度）。死ねば装備中の物だけ残して、1 層から起き上がる。</summary>
    Hard = 1,
}

public static class RunDifficultyRules
{
    /// <summary>死亡でセーブを消してゲームオーバーにするか。</summary>
    public static bool IsPermadeath(this RunDifficulty difficulty) => difficulty == RunDifficulty.Hard;

    /// <summary>現在のアクティブスロットの難易度。スロットが無ければ厳しい方に倒す。</summary>
    public static RunDifficulty Current
    {
        get
        {
            GameSlotSaveData save = GameSessionState.Instance?.ActiveSave;
            return save != null ? save.difficulty : RunDifficulty.Hard;
        }
    }

    public static string NameStringKey(this RunDifficulty difficulty) =>
        difficulty == RunDifficulty.Hard ? "difficulty.hard.name" : "difficulty.easy.name";

    public static string DescriptionStringKey(this RunDifficulty difficulty) =>
        difficulty == RunDifficulty.Hard ? "difficulty.hard.desc" : "difficulty.easy.desc";
}

public enum RunPhase
{
    None = 0,
    AtGuildHub = 1,
    InDungeon = 2,
    AwaitingSettlement = 3,
}

[Serializable]
public class RunSaveData
{
    public bool active;
    public RunPhase phase = RunPhase.None;

    /// <summary>帰還 1 回 = 1 日（累積）。就寝で加算。</summary>
    public int contractDaysAccrued;

    /// <summary>清算済み日数（0, 3, 6 …）。</summary>
    public int contractDaysSettledThrough;

    /// <summary>ダンジョン帰還後、次の出撃前に就寝が必要。</summary>
    public bool needsSleepBeforeDepart;

    public float contractFeeAccrued;

    public int playerLevel = 1;
    public float playerExp;

    public InventorySnapshotSave dungeonCarry = new InventorySnapshotSave();
    public InventorySnapshotSave guildPendingStash = new InventorySnapshotSave();

    /// <summary>
    /// 初期携行品をまだプレイヤーへ渡していない。
    ///
    /// <para>
    /// 新規ゲームの時点では ItemBox がまだ存在しないので、携行品をセーブへ直接書いても
    /// 渡す前にシーン遷移の保存（空の ItemBox の書き戻し）で消える。実際に渡すのは
    /// ItemBox が揃ってからで、それまでこの旗が持ち越す。<see cref="NewGameStartingKit"/>。
    /// </para>
    /// </summary>
    public bool pendingStartingKit;

    /// <summary>
    /// 死んで「装備していた物だけ持って 1 層から」やり直した直後（2026-10-14）。
    /// 次の起床演出をゲート到着なしの「倒れた所から起き上がる」版にする（<see cref="DungeonWakeUpSequence"/>）。
    /// 演出が読んだら降ろす。
    /// </summary>
    public bool pendingDeathRespawnWake;
    public List<CompanionRunSnapshotSave> partyCompanions = new List<CompanionRunSnapshotSave>();

    /// <summary>レガシー単体仲間（読み込み時に partyCompanions へ移行）。</summary>
    public CompanionRunSnapshotSave companion = new CompanionRunSnapshotSave();

    /// <summary>掲示板の現在の募集一覧（3日ごとに再生成）。</summary>
    public List<CompanionBoardListingSave> boardListings = new List<CompanionBoardListingSave>();

    /// <summary>boardListings を生成した 3 日周期（contractDaysAccrued / 3）。</summary>
    public int boardListingsPeriodStamp = -1;

    /// <summary>ギルドショップ購入品の Run 中残在庫。</summary>
    public List<GuildShopStockSave> guildShopStock = new List<GuildShopStockSave>();

    public string lastSceneName = "DungeonScene";
    public string lastSpawnId = "";

    /// <summary>今回の出撃 Run 用シード（Profile 抽選）。マップ形状はセーブしない。</summary>
    public int dungeonMasterSeed;

    /// <summary>レガシー互換＋ショップ階層選択用。次に探索する depth（0始まり）。</summary>
    public int dungeonDepth;

    /// <summary>クリア済みの最高 depth（0始まり）。次に選べるのは highest+1 まで。</summary>
    public int dungeonHighestGeneratedDepth;

    /// <summary>レガシー互換用。未使用。</summary>
    public bool dungeonHasPlayerAnchor;

    public float dungeonPlayerX;
    public float dungeonPlayerY;
    public float dungeonPlayerZ;
    public float dungeonPlayerYaw;

    /// <summary>探索済みモジュール（depth:index）。</summary>
    public List<string> dungeonExploredModuleKeys = new List<string>();

    /// <summary>視聴済みゲーム案内ビート ID（スロット単位）。</summary>
    public List<string> gameplayGuideSeenBeatIds = new List<string>();

    /// <summary>
    /// この階層に足を踏み入れた瞬間の状態。EASY で死んだときの戻り先。
    /// 階層に入るたびに撮り直す（死亡後の再生成では撮り直さない）。
    /// </summary>
    public FloorEntrySnapshotSave floorEntry = new FloorEntrySnapshotSave();

    /// <summary>
    /// 中断セーブ用の「今の」スキル枠とドレインホール所持。
    /// <see cref="floorEntry"/> は巻き戻し先（入場時）なので別に持つ。
    /// 無いと、中断→再開でプレイヤーが作り直されたときに両方消える。
    /// </summary>
    public RunSkillStateSave skillState = new RunSkillStateSave();

    /// <summary>プレイヤーの HP を保存済みか。旧セーブは false ＝再開時は満タンのまま。</summary>
    public bool playerHealthCaptured;

    /// <summary>保存時点のプレイヤー HP（絶対値）。再開時に最大 HP で頭打ちにする。</summary>
    public float playerHealth;
}

/// <summary>
/// ラン中のスキル枠とドレインホール所持の現在値（中断→再開用）。
/// 旧セーブにはこのフィールドが無く、<see cref="captured"/> が false のまま読まれる＝何も戻さない。
/// </summary>
[Serializable]
public class RunSkillStateSave
{
    /// <summary>一度でもランタイムから撮ったか。false のときは復元しない。</summary>
    public bool captured;

    /// <summary>ドレインホールを拾い済みか。</summary>
    public bool drainHoleGranted;

    /// <summary>スキル枠 0〜3 の skillId（空文字＝空き）。</summary>
    public List<string> skillIds = new List<string>();

    /// <summary>各枠の残り使用回数。</summary>
    public List<int> skillStockCounts = new List<int>();

    /// <summary>各枠が無限使用かどうか。</summary>
    public List<bool> skillInfiniteFlags = new List<bool>();

    public int wheelSelectedIndex;
    public int wheelVisualStep;

    /// <summary>魔力（2026-10-16 魔力制）。層を上がっても持ち越す。死んだら 0。</summary>
    public float mana;

    /// <summary>ラン中の恵み（2026-11-18）。RunBoonId の番号順のスタック数。旧セーブには無く空＝全部 0。</summary>
    public List<int> runBoonStacks = new List<int>();

    /// <summary>恵みを出し終えた一番深い層。</summary>
    public int runBoonLastOfferedDepth;
}

/// <summary>
/// 「その階層を上がったときの状態」。EASY の死亡時にここまで巻き戻す。
///
/// <para>
/// 所持金は含めない。死んでも金だけは全部持ったまま、というのがこの難易度の作り。
/// </para>
/// </summary>
[Serializable]
public class FloorEntrySnapshotSave
{
    /// <summary>撮影済みか。false のときは巻き戻さない（旧セーブ・拠点など）。</summary>
    public bool captured;

    /// <summary>
    /// 実インベントリ（ItemBox）から撮ったか。
    ///
    /// <para>
    /// ニューゲーム時の控えは ItemBox がまだ存在しない時点で撮るため、セーブ側の
    /// 初期携行品リストがそのまま入る。それが実際にプレイヤーへ渡ったとは限らないので、
    /// この控えを巻き戻しに使うと「手に入れていない物」が湧く。ItemBox から
    /// 撮り直すまでは false のままにし、シーンロード後に一度だけ撮り直す。
    /// </para>
    /// </summary>
    public bool capturedFromRuntime;

    /// <summary>撮影時の depth。復帰先の depth と食い違っていたら使わない。</summary>
    public int depth = -1;

    /// <summary>階層に入った時点の携行品。</summary>
    public InventorySnapshotSave carry = new InventorySnapshotSave();

    /// <summary>スキル枠 0〜3 の skillId（空文字＝未習得）。</summary>
    public List<string> skillIds = new List<string>();

    /// <summary>各枠の残り使用回数。</summary>
    public List<int> skillStockCounts = new List<int>();

    /// <summary>各枠が無限使用かどうか。</summary>
    public List<bool> skillInfiniteFlags = new List<bool>();

    public int wheelSelectedIndex;
    public int wheelVisualStep;
}

[Serializable]
public class InventorySnapshotSave
{
    public List<InventoryEntrySave> entries = new List<InventoryEntrySave>();

    /// <summary>GL-7: ホットバー slot 0〜9（空文字=空）。</summary>
    public List<string> hotbarSlotIds = new List<string>();

    /// <summary>GL-7: バックパック slot 0〜29（空文字=空）。entries より優先。</summary>
    public List<string> inventorySlotIds = new List<string>();

    /// <summary>GL-7: 装備 0=武器 … 4=靴。</summary>
    public List<string> equippedItemIds = new List<string>();

    public int TotalItemCount
    {
        get
        {
            int n = 0;
            if (entries == null)
                return 0;
            for (int i = 0; i < entries.Count; i++)
            {
                InventoryEntrySave e = entries[i];
                if (e != null)
                    n += Math.Max(0, e.count);
            }

            return n;
        }
    }
}

[Serializable]
public class InventoryEntrySave
{
    public string itemId = "";
    public int count = 1;
}

[Serializable]
public class CompanionRunSnapshotSave
{
    public bool hired;
    public string companionProfileId = "";
    public string equippedWeaponItemId = "";
    public string displayName = "";
    public string boardEntryId = "";
    public int level = 1;
    public float currentExp;
    public List<string> skillIds = new List<string>();
}

[Serializable]
public class GuildShopStockSave
{
    public string entryKey = "";
    public int remaining;
}

[Serializable]
public class CompanionBoardListingSave
{
    public string entryId = "";
    public int rolledLevel = 1;
}

/// <summary>タイトル UI 用の軽量サマリー（GL-2）。</summary>
public readonly struct GameSlotSummary
{
    public GameSlotSummary(
        int slotIndex,
        bool exists,
        SlotSaveState state,
        int totalRunsCleared,
        float totalPlayTimeSeconds,
        float contractFeeAccrued,
        RunPhase phase,
        string lastSceneName,
        SaveLoadOutcome loadOutcome = SaveLoadOutcome.Empty,
        int dungeonHighestDepth = 0,
        RunDifficulty difficulty = RunDifficulty.Hard,
        SlotLifetimeStatsSave stats = null,
        int totalGameOvers = 0,
        int currentDepth = 0,
        long lastPlayedUtc = 0)
    {
        LastPlayedUtc = lastPlayedUtc;
        Difficulty = difficulty;
        Stats = stats;
        TotalGameOvers = totalGameOvers;
        CurrentDepth = currentDepth;
        DungeonHighestDepth = dungeonHighestDepth;
        SlotIndex = slotIndex;
        Exists = exists;
        State = state;
        TotalRunsCleared = totalRunsCleared;
        TotalPlayTimeSeconds = totalPlayTimeSeconds;
        ContractFeeAccrued = contractFeeAccrued;
        Phase = phase;
        LastSceneName = lastSceneName;
        LoadOutcome = loadOutcome;
    }

    public int SlotIndex { get; }

    /// <summary>通算の記録。空き・読めないスロットでは null。</summary>
    public SlotLifetimeStatsSave Stats { get; }

    /// <summary>死んだ回数（通算）。</summary>
    public int TotalGameOvers { get; }

    /// <summary>今いる（次に入る）層（0 始まり）。</summary>
    public int CurrentDepth { get; }

    /// <summary>最後に遊んだ日時（UTC 秒）。0 は不明。</summary>
    public long LastPlayedUtc { get; }

    /// <summary>このスロットが背負っている難易度。作成時に固定されている。</summary>
    public RunDifficulty Difficulty { get; }

    public bool Exists { get; }
    public SlotSaveState State { get; }
    public int TotalRunsCleared { get; }
    /// <summary>スロットの累積プレイ時間（秒）。タイトルの続きから表示に使う。</summary>
    public float TotalPlayTimeSeconds { get; }

    public float ContractFeeAccrued { get; }

    /// <summary>クリア済みの最高 depth（0 始まり）。表示は +1 して「第 N 層」。</summary>
    public int DungeonHighestDepth { get; }

    public RunPhase Phase { get; }
    public string LastSceneName { get; }

    /// <summary>読み込み結果。空きスロットと破損を UI で区別するために使う。</summary>
    public SaveLoadOutcome LoadOutcome { get; }

    public bool IsEmpty => !Exists || State == SlotSaveState.Empty;

    /// <summary>本体が読めなかった（破損 or 新しすぎるバージョン）。空きスロットとは別扱いにする。</summary>
    public bool HasLoadProblem =>
        LoadOutcome == SaveLoadOutcome.Corrupted || LoadOutcome == SaveLoadOutcome.FutureVersion;

    /// <summary>新しいバージョンのセーブ。上書きさせてはいけない。</summary>
    public bool IsFutureVersion => LoadOutcome == SaveLoadOutcome.FutureVersion;
}
