using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// スペルイーターの枝・図鑑をスロットのセーブ（v5）へ移した件のテスト（2026-11-18）。
///
/// <para>
/// 開発者のエディタの中で走るので、本物のセーブ先・PlayerPrefs・ツリー/図鑑のメモリ状態は必ず元に戻す
/// （SetUp で控えて TearDown で戻す。セーブ先は一時フォルダへ差し替える）。
/// </para>
/// <para>
/// 出荷版を切るたびに、その版の実セーブをここに fixture として足すこと（schemaVersion 4 はこの下の V4Json）。
/// </para>
/// </summary>
[Category("Quick")]
public class EaterSaveTests
{
    string _dir;
    SpellEaterSaveData _treeBackup;
    SpellCodexSaveData _codexBackup;
    bool _respecBackup;
    bool _hadEaterKey, _hadCodexKey;
    string _eaterKeyValue, _codexKeyValue;

    [SetUp]
    public void SetUp()
    {
        // ツリー・図鑑・PlayerPrefs の 2 つの旧キーを控える
        _treeBackup = SpellEaterTree.Export();
        _codexBackup = SpellCodex.Export();
        _respecBackup = SpellEaterTree.RespecHappened;
        _hadEaterKey = PlayerPrefs.HasKey(SpellEaterTree.LegacyPrefsKey);
        _eaterKeyValue = PlayerPrefs.GetString(SpellEaterTree.LegacyPrefsKey, "");
        _hadCodexKey = PlayerPrefs.HasKey(SpellCodex.LegacyPrefsKey);
        _codexKeyValue = PlayerPrefs.GetString(SpellCodex.LegacyPrefsKey, "");

        // 旧キーは無い状態から始める（各テストが必要なら自分で置く）
        PlayerPrefs.DeleteKey(SpellEaterTree.LegacyPrefsKey);
        PlayerPrefs.DeleteKey(SpellCodex.LegacyPrefsKey);
        SpellEaterTree.ResetToEmpty();
        SpellCodex.ResetToEmpty();
        SpellEaterTree.RespecHappened = false;

        _dir = Path.Combine(Path.GetTempPath(), "dimaze_eater_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        LocalFileSaveBackend.DirectoryOverrideForTests = _dir;
    }

    [TearDown]
    public void TearDown()
    {
        LocalFileSaveBackend.DirectoryOverrideForTests = null;
        try { if (_dir != null && Directory.Exists(_dir)) Directory.Delete(_dir, true); }
        catch (Exception e) { Debug.LogWarning("[EaterSaveTests] 一時フォルダを消せない: " + e.Message); }

        if (_hadEaterKey) PlayerPrefs.SetString(SpellEaterTree.LegacyPrefsKey, _eaterKeyValue); else PlayerPrefs.DeleteKey(SpellEaterTree.LegacyPrefsKey);
        if (_hadCodexKey) PlayerPrefs.SetString(SpellCodex.LegacyPrefsKey, _codexKeyValue); else PlayerPrefs.DeleteKey(SpellCodex.LegacyPrefsKey);

        SpellEaterTree.Import(_treeBackup);
        SpellCodex.Import(_codexBackup);
        SpellEaterTree.RespecHappened = _respecBackup;
    }

    // ── 道具 ──
    static SpellEaterSaveData Data(int earned, int progress, int adjust, params (string id, int level, int off)[] branches)
    {
        var d = new SpellEaterSaveData { earned = earned, progress = progress, pointAdjust = adjust };
        foreach (var b in branches) d.branches.Add(new SpellEaterBranchSave { id = b.id, level = b.level, offMask = b.off });
        return d;
    }

    static GameSlotSaveData Load(string json)
    {
        File.WriteAllText(Path.Combine(_dirOf(), "slot_0.json"), json);
        bool ok = LocalFileSaveBackend.Instance.TryLoadSlot(0, out GameSlotSaveData data);
        Assert.IsTrue(ok, "読めるはず");
        Assert.AreEqual(SaveLoadOutcome.Success, LocalFileSaveBackend.Instance.LastLoadOutcome);
        return data;
    }

    static string _dirOf() => LocalFileSaveBackend.Instance.SaveDirectoryPath;

    // 実際に出荷した v4 のセーブの形（GameSlotSaveData / RunSaveData の項目どおり。eater / codex は無い）
    static readonly string V4Json = @"{
 'slotIndex': 0, 'state': 1, 'schemaVersion': 4, 'difficulty': 1,
 'totalRunsCleared': 2, 'totalGameOvers': 5, 'lastPlayedUtc': 1763400000, 'totalPlayTimeSeconds': 5421.5,
 'clearPoints': 12, 'unlockedHotbarSlots': 5, 'unlockedInventorySlots': 12,
 'staminaMaxUpgradePurchases': 2, 'staminaRegenUpgradePurchases': 1, 'staminaUpgradePurchases': 0,
 'walletGold': 1234.5,
 'persistentLearnedSkillIds': [],
 'run': {
  'active': true, 'phase': 1, 'contractDaysAccrued': 4, 'contractDaysSettledThrough': 3, 'needsSleepBeforeDepart': false,
  'contractFeeAccrued': 40.0, 'playerLevel': 1, 'playerExp': 0.0,
  'dungeonCarry': {
   'entries': [ { 'itemId': 'iron_sword', 'count': 1 }, { 'itemId': 'potion_small', 'count': 3 } ],
   'hotbarSlotIds': [ 'iron_sword', '', '', '', '' ],
   'inventorySlotIds': [ 'potion_small', '', '', '', '', '', '', '', '', '', '', '' ],
   'equippedItemIds': [ 'iron_sword', '', '', '', '' ]
  },
  'guildPendingStash': { 'entries': [], 'hotbarSlotIds': [], 'inventorySlotIds': [], 'equippedItemIds': [] },
  'pendingStartingKit': false, 'pendingDeathRespawnWake': false,
  'partyCompanions': [],
  'companion': { 'hired': false, 'companionProfileId': '', 'equippedWeaponItemId': '', 'displayName': '', 'boardEntryId': '', 'level': 1, 'currentExp': 0.0, 'skillIds': [] },
  'boardListings': [], 'boardListingsPeriodStamp': -1, 'guildShopStock': [],
  'lastSceneName': 'ShopScene', 'lastSpawnId': '', 'dungeonMasterSeed': 12345,
  'dungeonDepth': 3, 'dungeonHighestGeneratedDepth': 4, 'dungeonHasPlayerAnchor': false,
  'dungeonPlayerX': 1.5, 'dungeonPlayerY': 0.0, 'dungeonPlayerZ': -2.5, 'dungeonPlayerYaw': 90.0,
  'dungeonExploredModuleKeys': [ '3:0', '3:1' ],
  'gameplayGuideSeenBeatIds': [ 'eater_points' ],
  'floorEntry': { 'captured': true, 'capturedFromRuntime': true, 'depth': 3,
   'carry': { 'entries': [], 'hotbarSlotIds': [], 'inventorySlotIds': [], 'equippedItemIds': [] },
   'skillIds': [ 'skill_fire_bolt', '', '', '' ], 'skillStockCounts': [ 3, 0, 0, 0 ], 'skillInfiniteFlags': [ false, false, false, false ],
   'wheelSelectedIndex': 0, 'wheelVisualStep': 0 },
  'skillState': { 'captured': true, 'drainHoleGranted': true,
   'skillIds': [ 'skill_fire_bolt', '', '', '' ], 'skillStockCounts': [ 3, 0, 0, 0 ], 'skillInfiniteFlags': [ false, false, false, false ],
   'wheelSelectedIndex': 0, 'wheelVisualStep': 0, 'mana': 12.5, 'runBoonStacks': [], 'runBoonLastOfferedDepth': 0 },
  'playerHealthCaptured': true, 'playerHealth': 80.0
 },
 'stats': { 'firstPlayedUtc': 1763000000, 'deepestDepth': 4, 'enemiesDefeated': 77, 'bossesDefeated': 1, 'towerClears': 0,
  'drainAbsorbs': 30, 'goldEarned': 900.0, 'currentLifeSeconds': 600.0, 'longestLifeSeconds': 1800.0, 'lastDeathCause': '', 'lastDeathDepth': -1 }
}".Replace('\'', '"');

    // ── 1. v4 のセーブが読める ──
    [Test]
    public void v4のセーブが読めて_枝と図鑑が空で補われ_ほかの項目は残る()
    {
        GameSlotSaveData d = Load(V4Json);
        Assert.IsNotNull(d.eater);
        Assert.IsNotNull(d.codex);
        Assert.IsNotNull(d.eater.branches);
        Assert.IsNotNull(d.codex.eatenIds);
        Assert.AreEqual(0, d.eater.earned);
        Assert.AreEqual(0, d.codex.eatenIds.Count);
        Assert.AreEqual(1234.5f, d.walletGold, 0.001f);
        Assert.AreEqual(3, d.run.dungeonDepth);
        Assert.AreEqual(4, d.run.dungeonHighestGeneratedDepth);
        Assert.AreEqual("skill_fire_bolt", d.run.skillState.skillIds[0]);
        Assert.AreEqual("iron_sword", d.run.dungeonCarry.equippedItemIds[0]);
        Assert.AreEqual(5, d.totalGameOvers);
        Assert.AreEqual(12, d.unlockedInventorySlots);
    }

    [Test]
    public void v4のセーブは旧PlayerPrefsから枝と図鑑を取り込む_何度読んでも同じでPlayerPrefsは変わらない()
    {
        const string csv = "1,0,0,0,2,5,1,0,0,0,0,0,0,0,0,0";
        const string codexJson = "{\"seen\":[\"a\"],\"eatenIds\":[\"a\",\"b\"],\"eatenCounts\":[2,1],\"autoFeed\":[],\"userSkill\":[],\"userName\":[]}";
        PlayerPrefs.SetString(SpellEaterTree.LegacyPrefsKey, csv);
        PlayerPrefs.SetString(SpellCodex.LegacyPrefsKey, codexJson);

        GameSlotSaveData first = Load(V4Json);
        string firstEater = JsonUtility.ToJson(first.eater);
        string firstCodex = JsonUtility.ToJson(first.codex);
        Assert.AreEqual(JsonUtility.ToJson(SpellEaterTree.ParseLegacyCsv(csv)), firstEater);
        Assert.AreEqual(5, first.eater.earned);
        Assert.AreEqual(1, first.eater.branches.Count);
        Assert.AreEqual("reach", first.eater.branches[0].id);
        Assert.AreEqual(2, first.codex.eatenIds.Count);
        Assert.AreEqual(2, first.codex.eatenCounts[0]);

        GameSlotSaveData second = Load(V4Json);   // 読むだけの経路でも結果は同じ
        Assert.AreEqual(firstEater, JsonUtility.ToJson(second.eater));
        Assert.AreEqual(firstCodex, JsonUtility.ToJson(second.codex));

        Assert.IsTrue(PlayerPrefs.HasKey(SpellEaterTree.LegacyPrefsKey));
        Assert.IsTrue(PlayerPrefs.HasKey(SpellCodex.LegacyPrefsKey));
        Assert.AreEqual(csv, PlayerPrefs.GetString(SpellEaterTree.LegacyPrefsKey, ""));
        Assert.AreEqual(codexJson, PlayerPrefs.GetString(SpellCodex.LegacyPrefsKey, ""));

        // 取り込んだ枝を入れると、旧データの使っていないポイント（2）がそのまま出る
        SpellEaterTree.Import(first.eater);
        Assert.AreEqual(2, SpellEaterTree.Points);
        Assert.AreEqual(5, SpellEaterTree.EaterLevel);
        Assert.AreEqual(1, SpellEaterTree.Level(SpellEaterTree.Branch.Reach));
    }

    [Test]
    public void v4_保存_再読み込み_変えた旧PlayerPrefsは取り込み直されない()
    {
        const string csv = "1,0,0,0,2,5,1,0,0,0,0,0,0,0,0,0";
        PlayerPrefs.SetString(SpellEaterTree.LegacyPrefsKey, csv);

        GameSlotSaveData first = Load(V4Json);
        string firstEater = JsonUtility.ToJson(first.eater);
        Assert.IsTrue(LocalFileSaveBackend.Instance.TrySaveSlot(first), "保存できるはず");

        // 旧キーを別の値に変えても、v5 で保存し直したセーブからは取り込まれない
        PlayerPrefs.SetString(SpellEaterTree.LegacyPrefsKey, "0,0,0,0,9,99,0,0,0,0,0,0,0,0,0,0");
        Assert.IsTrue(LocalFileSaveBackend.Instance.TryLoadSlot(0, out GameSlotSaveData second), "読めるはず");
        Assert.AreEqual(SaveLoadOutcome.Success, LocalFileSaveBackend.Instance.LastLoadOutcome);
        Assert.AreEqual(GameSlotSaveData.CurrentSchemaVersion, second.schemaVersion);
        Assert.AreEqual(firstEater, JsonUtility.ToJson(second.eater));
    }

    [Test]
    public void v5のセーブは旧PlayerPrefsで上書きしない()
    {
        PlayerPrefs.SetString(SpellEaterTree.LegacyPrefsKey, "0,0,0,0,9,99,0,0,0,0,0,0,0,0,0,0");
        var saved = new GameSlotSaveData { slotIndex = 0, state = SlotSaveState.Active, schemaVersion = 5 };
        saved.eater = Data(7, 1, 0, ("buds", 1, 0));
        File.WriteAllText(Path.Combine(_dirOf(), "slot_0.json"), JsonUtility.ToJson(saved));

        Assert.IsTrue(LocalFileSaveBackend.Instance.TryLoadSlot(0, out GameSlotSaveData d));
        Assert.AreEqual(7, d.eater.earned);
        Assert.AreEqual("buds", d.eater.branches[0].id);
    }

    // ── 2・3. 旧 CSV ──
    [Test]
    public void 旧CSV_ポイント3_レベル10()
    {
        SpellEaterTree.Import(SpellEaterTree.ParseLegacyCsv("0,0,0,0,3,10,0,0,0,0,0,0,0,0,0,0"));
        Assert.AreEqual(3, SpellEaterTree.Points);
        Assert.AreEqual(10, SpellEaterTree.EaterLevel);
    }

    [Test]
    public void 旧CSV_使った枝があっても段と使っていないポイントが同じ()
    {
        SpellEaterTree.Import(SpellEaterTree.ParseLegacyCsv("2,1,0,0,1,4,0,0,0,0,0,0,0,0,0,0"));
        Assert.AreEqual(2, SpellEaterTree.Level(SpellEaterTree.Branch.Reach));
        Assert.AreEqual(1, SpellEaterTree.Level(SpellEaterTree.Branch.Suction));
        Assert.AreEqual(1, SpellEaterTree.Points);
        Assert.AreEqual(4, SpellEaterTree.EaterLevel);
    }

    [Test]
    public void 旧CSV_nullと短い入力は空()
    {
        Assert.AreEqual(0, SpellEaterTree.ParseLegacyCsv(null).earned);
        Assert.AreEqual(0, SpellEaterTree.ParseLegacyCsv("").branches.Count);
        Assert.AreEqual(0, SpellEaterTree.ParseLegacyCsv("1,2,3").branches.Count);
    }

    [Test]
    public void 旧CSV_胃袋と共鳴と頂上も読める()
    {
        // 吸い込み・つぼみの大輪（各 5）＋共鳴「suction_buds」（bit3 = 8・3）、胃袋 1 段、頂上は無し。レベル 10・使っていない 0
        SpellEaterTree.Import(SpellEaterTree.ParseLegacyCsv("0,4,4,0,0,10,0,0,0,0,0,1,0,8,0,0"));
        Assert.AreEqual(4, SpellEaterTree.Level(SpellEaterTree.Branch.Suction));
        Assert.AreEqual(4, SpellEaterTree.Level(SpellEaterTree.Branch.Buds));
        Assert.AreEqual(1, SpellEaterTree.Level(SpellEaterTree.Branch.Stomach));
        Assert.IsTrue(SpellEaterTree.ResonanceOwned(SpellEaterTree.Resonance.SuctionBuds));
        Assert.AreEqual(0, SpellEaterTree.Points);
        Assert.IsFalse(SpellEaterTree.RespecHappened);
    }

    // ── 4. 往復 ──
    [Test]
    public void 書き出して_JSONにして_読み戻して_入れ直しても同じ()
    {
        var src = Data(25, 2, 0, ("reach", 3, 2), ("suction", 4, 8), ("buds", 1, 0));
        src.resonances.Add("reach_suction"); src.resonances.Add("suction_buds");
        src.resonancesOff.Add("reach_suction");
        src.summitOwned = true; src.summitOff = true;

        SpellEaterTree.Import(src);
        string json1 = JsonUtility.ToJson(SpellEaterTree.Export());

        SpellEaterTree.ResetToEmpty();
        SpellEaterTree.Import(JsonUtility.FromJson<SpellEaterSaveData>(json1));
        string json2 = JsonUtility.ToJson(SpellEaterTree.Export());
        Assert.AreEqual(json1, json2);

        Assert.AreEqual(3, SpellEaterTree.Level(SpellEaterTree.Branch.Reach));
        Assert.IsTrue(SpellEaterTree.IsOn(SpellEaterTree.Branch.Reach, 1));
        Assert.IsFalse(SpellEaterTree.IsOn(SpellEaterTree.Branch.Reach, 2));
        Assert.IsTrue(SpellEaterTree.IsOn(SpellEaterTree.Branch.Reach, 3));
        Assert.AreEqual(4, SpellEaterTree.Level(SpellEaterTree.Branch.Suction));
        Assert.IsFalse(SpellEaterTree.IsOn(SpellEaterTree.Branch.Suction, 4));
        Assert.AreEqual(1, SpellEaterTree.Level(SpellEaterTree.Branch.Buds));
        Assert.IsTrue(SpellEaterTree.ResonanceOwned(SpellEaterTree.Resonance.ReachSuction));
        Assert.IsTrue(SpellEaterTree.ResonanceSwitchedOff(SpellEaterTree.Resonance.ReachSuction));
        Assert.IsTrue(SpellEaterTree.ResonanceOwned(SpellEaterTree.Resonance.SuctionBuds));
        Assert.IsFalse(SpellEaterTree.ResonanceSwitchedOff(SpellEaterTree.Resonance.SuctionBuds));
        Assert.IsTrue(SpellEaterTree.SummitOwned);
        Assert.IsTrue(SpellEaterTree.SummitSwitchedOff);
        Assert.AreEqual(25, SpellEaterTree.EaterLevel);
        Assert.AreEqual(2, SpellEaterTree.Progress);
        Assert.AreEqual(5, SpellEaterTree.Points);   // 25 − (3 + 5 + 1) − 共鳴 2×3 − 頂上 5
        Assert.IsFalse(SpellEaterTree.RespecHappened);
    }

    [Test]
    public void 書き出しに使っていないポイントは入らない_ポイントを使っても補正は動かない()
    {
        SpellEaterTree.Import(Data(10, 0, 0));
        Assert.IsTrue(SpellEaterTree.TryRaise(SpellEaterTree.Branch.Reach));
        Assert.AreEqual(9, SpellEaterTree.Points);
        SpellEaterSaveData e = SpellEaterTree.Export();
        Assert.AreEqual(10, e.earned);
        Assert.AreEqual(0, e.pointAdjust);
        Assert.AreEqual(1, e.branches.Count);
    }

    // ── 5. 読み込みの整え ──
    [Test]
    public void 知らないidは無視_無い枝は0段_段は上限まで_オフは取った段だけ()
    {
        var d = Data(20, 0, 0, ("reach", 9, 0xFF), ("bogus", 2, 1), (null, 1, 0));
        d.resonances.Add("res_that_never_existed");
        SpellEaterTree.Import(d);

        Assert.AreEqual(SpellEaterTree.CapstoneLevel, SpellEaterTree.Level(SpellEaterTree.Branch.Reach));
        Assert.AreEqual(0, SpellEaterTree.Level(SpellEaterTree.Branch.Suction));
        Assert.AreEqual(0, SpellEaterTree.Level(SpellEaterTree.Branch.Buds));
        Assert.AreEqual(0, SpellEaterTree.ResonanceOwnedCount);
        SpellEaterSaveData e = SpellEaterTree.Export();
        Assert.AreEqual(1, e.branches.Count);
        Assert.AreEqual(15, e.branches[0].offMask);   // 0xFF → 段 1〜4 の 4 ビットだけ

        // 取っていない段のオフは捨てる（reach 1 段・オフは 2 段目と 3 段目）
        SpellEaterTree.Import(Data(20, 0, 0, ("reach", 1, 6)));
        Assert.AreEqual(0, SpellEaterTree.Export().branches[0].offMask);
        Assert.IsTrue(SpellEaterTree.IsOn(SpellEaterTree.Branch.Reach, 1));
    }

    [Test]
    public void 輪の溜まりは次のポイントの手前まで_負のレベルは0()
    {
        SpellEaterTree.Import(Data(20, 999, 0));
        Assert.AreEqual(SpellEaterTree.NeedForPoint(20) - 1, SpellEaterTree.Progress);
        SpellEaterTree.Import(Data(-5, -3, 0));
        Assert.AreEqual(0, SpellEaterTree.EaterLevel);
        Assert.AreEqual(0, SpellEaterTree.Progress);
    }

    [Test]
    public void nullを入れると空になる()
    {
        SpellEaterTree.Import(Data(5, 1, 0, ("reach", 2, 0)));
        SpellEaterTree.Import(null);
        Assert.AreEqual(0, SpellEaterTree.EaterLevel);
        Assert.AreEqual(0, SpellEaterTree.Level(SpellEaterTree.Branch.Reach));
        var empty = new SpellEaterSaveData { branches = null, resonances = null, resonancesOff = null };
        Assert.DoesNotThrow(() => SpellEaterTree.Import(empty));
    }

    // ── 6. 使いすぎ → 返す ──
    [Test]
    public void 使った分がもらった分を超えていたら枝を全部返す()
    {
        SpellEaterTree.RespecHappened = false;
        SpellEaterTree.Import(Data(1, 0, 0, ("reach", 3, 0)));
        Assert.AreEqual(0, SpellEaterTree.Level(SpellEaterTree.Branch.Reach));
        Assert.AreEqual(1, SpellEaterTree.Points);
        Assert.AreEqual(1, SpellEaterTree.EaterLevel);
        Assert.IsTrue(SpellEaterTree.RespecHappened);
    }

    [Test]
    public void 補正が負で返しても足りないときはポイント0にそろえる()
    {
        SpellEaterTree.RespecHappened = false;
        SpellEaterTree.Import(Data(2, 0, -9));
        Assert.AreEqual(0, SpellEaterTree.Points);
        Assert.AreEqual(2, SpellEaterTree.EaterLevel);
        Assert.IsTrue(SpellEaterTree.RespecHappened);
    }

    // ── 7. イベント ──
    [Test]
    public void ImportとResetToEmptyはChangedを鳴らしPointGainedは鳴らさない_鳴っている間はIsReloading()
    {
        int changed = 0, gained = 0;
        bool reloadingInside = false;
        Action onChanged = () => { changed++; reloadingInside = SpellEaterTree.IsReloading; };
        Action onGained = () => gained++;
        SpellEaterTree.Changed += onChanged;
        SpellEaterTree.PointGained += onGained;
        try
        {
            Assert.IsFalse(SpellEaterTree.IsReloading);

            SpellEaterTree.Import(Data(12, 1, 0, ("reach", 1, 0)));
            Assert.AreEqual(1, changed);
            Assert.AreEqual(0, gained);
            Assert.IsTrue(reloadingInside);
            Assert.IsFalse(SpellEaterTree.IsReloading);

            reloadingInside = false;
            SpellEaterTree.ResetToEmpty();
            Assert.AreEqual(2, changed);
            Assert.AreEqual(0, gained);
            Assert.IsTrue(reloadingInside);
            Assert.IsFalse(SpellEaterTree.IsReloading);
        }
        finally
        {
            SpellEaterTree.Changed -= onChanged;
            SpellEaterTree.PointGained -= onGained;
        }
    }

    [Test]
    public void 図鑑のImportとResetToEmptyはChangedだけ鳴らす()
    {
        int changed = 0, first = 0, eaten = 0;
        bool reloadingInside = false;
        Action onChanged = () => { changed++; reloadingInside = SpellCodex.IsReloading; };
        Action<string> onFirst = _ => first++;
        Action<string> onEaten = _ => eaten++;
        SpellCodex.Changed += onChanged;
        SpellCodex.FirstEaten += onFirst;
        SpellCodex.Eaten += onEaten;
        try
        {
            var d = new SpellCodexSaveData();
            d.eatenIds.Add("a"); d.eatenCounts.Add(3);
            SpellCodex.Import(d);
            SpellCodex.ResetToEmpty();
            Assert.AreEqual(2, changed);
            Assert.AreEqual(0, first);
            Assert.AreEqual(0, eaten);
            Assert.IsTrue(reloadingInside);
            Assert.IsFalse(SpellCodex.IsReloading);
        }
        finally
        {
            SpellCodex.Changed -= onChanged;
            SpellCodex.FirstEaten -= onFirst;
            SpellCodex.Eaten -= onEaten;
        }
    }

    // ── 8. 名前の表 ──
    [Test]
    public void セーブ用の名前の表は枝と共鳴の数と同じで_空でなく_重ならない()
    {
        Assert.AreEqual(SpellEaterTree.BranchCount, SpellEaterTree.BranchIds.Length);
        Assert.AreEqual(SpellEaterTree.ResonanceCount, SpellEaterTree.ResonanceIds.Length);
        Assert.AreEqual(Enum.GetValues(typeof(SpellEaterTree.Branch)).Length, SpellEaterTree.BranchIds.Length);
        Assert.AreEqual(Enum.GetValues(typeof(SpellEaterTree.Resonance)).Length, SpellEaterTree.ResonanceIds.Length);
        var seen = new HashSet<string>();
        foreach (string id in SpellEaterTree.BranchIds) { Assert.IsFalse(string.IsNullOrWhiteSpace(id)); Assert.IsTrue(seen.Add(id), "重複 " + id); }
        foreach (string id in SpellEaterTree.ResonanceIds) { Assert.IsFalse(string.IsNullOrWhiteSpace(id)); Assert.IsTrue(seen.Add(id), "重複 " + id); }
    }

    [Test]
    public void 名前の表は出荷した並びのまま()
    {
        // 出荷後に変えてはいけない（変えるとセーブの枝が別の枝になる）。この表が変わったらテストも意図して直すこと
        CollectionAssert.AreEqual(new[] { "reach", "suction", "buds", "regrow", "stomach" }, SpellEaterTree.BranchIds);
        CollectionAssert.AreEqual(new[] { "eye_taste", "taste_reach", "reach_suction", "suction_buds", "reach_regrow", "regrow_stomach" }, SpellEaterTree.ResonanceIds);
        Assert.AreEqual("reach", SpellEaterTree.BranchIds[(int)SpellEaterTree.Branch.Reach]);
        Assert.AreEqual("regrow", SpellEaterTree.BranchIds[(int)SpellEaterTree.Branch.Mouth]);
        Assert.AreEqual("stomach", SpellEaterTree.BranchIds[(int)SpellEaterTree.Branch.Stomach]);
    }

    // ── 9. 図鑑 ──
    [Test]
    public void 図鑑_対のリストの長さが合わなくても整えて_投げない_同じidは足す_知らないidは残す()
    {
        var d = new SpellCodexSaveData();
        d.eatenIds.AddRange(new[] { "a", "b", "a" });
        d.eatenCounts.AddRange(new[] { 1, 2, 3, 9 });   // 1 つ多い
        d.userSkill.AddRange(new[] { "a", "b" });
        d.userName.Add("goblin");                        // 1 つ足りない
        d.seen.AddRange(new[] { "a", "a", "removed_in_a_future_version" });
        SpellCodex.Import(d);

        Assert.AreEqual(4, SpellCodex.EatenCount("a"));
        Assert.AreEqual(2, SpellCodex.EatenCount("b"));
        Assert.AreEqual(0, SpellCodex.EatenCount("nothing"));
        Assert.AreEqual(2, SpellCodex.EatenKinds);
        Assert.IsTrue(SpellCodex.IsSeen("removed_in_a_future_version"));

        SpellCodexSaveData e = SpellCodex.Export();
        Assert.AreEqual(2, e.eatenIds.Count);
        Assert.AreEqual(e.eatenIds.Count, e.eatenCounts.Count);
        Assert.AreEqual(1, e.userSkill.Count);
        Assert.AreEqual(e.userSkill.Count, e.userName.Count);
        CollectionAssert.Contains(e.seen, "removed_in_a_future_version");

        // 逆（id の方が長い）でも投げない。回数の無い id は捨てず 1 回として残す（警告 1 回）
        var d2 = new SpellCodexSaveData();
        d2.eatenIds.AddRange(new[] { "a", "b", "c" });
        d2.eatenCounts.Add(5);
        UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"\[SpellCodex\].*eatenCounts"));
        Assert.DoesNotThrow(() => SpellCodex.Import(d2));
        Assert.AreEqual(5, SpellCodex.EatenCount("a"));
        Assert.AreEqual(1, SpellCodex.EatenCount("b"));
        Assert.AreEqual(1, SpellCodex.EatenCount("c"));
        Assert.AreEqual(3, SpellCodex.EatenKinds);
    }

    [Test]
    public void 図鑑_eatenCountsがnullでもidは残り回数は1()
    {
        var d = new SpellCodexSaveData { eatenCounts = null };
        d.eatenIds.AddRange(new[] { "a", "b" });
        UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"\[SpellCodex\].*eatenCounts"));
        Assert.DoesNotThrow(() => SpellCodex.Import(d));
        Assert.AreEqual(1, SpellCodex.EatenCount("a"));
        Assert.AreEqual(1, SpellCodex.EatenCount("b"));
        Assert.AreEqual(2, SpellCodex.EatenKinds);
    }

    [Test]
    public void 図鑑_書き出して_JSONにして_入れ直しても同じ()
    {
        var d = new SpellCodexSaveData();
        d.seen.AddRange(new[] { "a", "b" });
        d.eatenIds.AddRange(new[] { "a", "b" });
        d.eatenCounts.AddRange(new[] { 2, 7 });
        d.autoFeed.Add("b");
        d.userSkill.Add("a"); d.userName.Add("key:enemy.gorotsuki.name");
        SpellCodex.Import(d);
        string json1 = JsonUtility.ToJson(SpellCodex.Export());

        SpellCodex.ResetToEmpty();
        Assert.AreEqual(0, SpellCodex.EatenKinds);
        SpellCodex.Import(JsonUtility.FromJson<SpellCodexSaveData>(json1));
        Assert.AreEqual(json1, JsonUtility.ToJson(SpellCodex.Export()));
        Assert.AreEqual(7, SpellCodex.EatenCount("b"));
        Assert.IsTrue(SpellCodex.IsAutoFeed("b"));
    }

    [Test]
    public void 図鑑_旧JSONの読みは純粋で_壊れていたら空()
    {
        Assert.AreEqual(0, SpellCodex.ParseLegacyJson(null).eatenIds.Count);
        Assert.AreEqual(0, SpellCodex.ParseLegacyJson("{ not json").eatenIds.Count);
        var d = SpellCodex.ParseLegacyJson("{\"eatenIds\":[\"x\"],\"eatenCounts\":[4]}");
        Assert.AreEqual(1, d.eatenIds.Count);
        Assert.IsNotNull(d.userName);
        Assert.AreEqual(0, SpellCodex.EatenKinds);   // 読むだけで中身は変わらない
    }

    // ── 10. ポイントの式 ──
    [Test]
    public void ポイントはもらった分と補正から使った分を引いたもの_値段は今の定数から()
    {
        var d = Data(30, 0, -3, ("reach", 2, 0), ("suction", 4, 0), ("stomach", 1, 0));
        d.resonances.Add("reach_suction");
        SpellEaterTree.Import(d);

        int spent = 0;
        for (int lv = 1; lv <= 2; lv++) spent += SpellEaterTree.CostOf(lv);
        for (int lv = 1; lv <= 4; lv++) spent += SpellEaterTree.CostOf(lv);
        spent += SpellEaterTree.CostOf(1);
        spent += SpellEaterTree.ResonanceCost;
        Assert.AreEqual(30 - 3 - spent, SpellEaterTree.Points);

        d.summitOwned = true;
        SpellEaterTree.Import(d);
        Assert.AreEqual(30 - 3 - spent - SpellEaterTree.SummitCost, SpellEaterTree.Points);
    }

    [Test]
    public void DebugGivePointsはレベルとポイントを両方増やす()
    {
        SpellEaterTree.Import(Data(3, 0, 0));
        SpellEaterTree.DebugGivePoints(2);
        Assert.AreEqual(5, SpellEaterTree.EaterLevel);
        Assert.AreEqual(5, SpellEaterTree.Points);
    }

    // ── デバッグの控えと戻し（通しチェックが使う）──
    [Test]
    public void DebugSnapshotとDebugRestoreはJSONでも旧CSVでも戻せる()
    {
        SpellEaterTree.Import(Data(12, 1, 0, ("buds", 2, 1)));
        string snap = SpellEaterTree.DebugSnapshot();
        StringAssert.StartsWith("{", snap);

        SpellEaterTree.DebugReset();
        Assert.AreEqual(0, SpellEaterTree.EaterLevel);
        SpellEaterTree.DebugRestore(snap);
        Assert.AreEqual(12, SpellEaterTree.EaterLevel);
        Assert.AreEqual(2, SpellEaterTree.Level(SpellEaterTree.Branch.Buds));

        SpellEaterTree.DebugRestore("0,0,0,0,3,10,0,0,0,0,0,0,0,0,0,0");
        Assert.AreEqual(3, SpellEaterTree.Points);
        Assert.AreEqual(10, SpellEaterTree.EaterLevel);

        // どれも PlayerPrefs には触れない
        Assert.IsFalse(PlayerPrefs.HasKey(SpellEaterTree.LegacyPrefsKey));
    }
}
