using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 「はじめから」「スロット削除」で、スロットごとの進行ファイルが全部消える件のテスト（2026-11-18）。
/// 中心の GameSessionState.DeleteAllSlotProgress をファイル単位で確かめる。
/// StartNewGame 本体は GameSessionState の実体（MonoBehaviour）が要るので EditMode では回さない。
/// </summary>
[Category("Quick")]
public class NewGameResetTests
{
    const string BadgeKey = "DIMAZE.BackpackNewBadge.SeenItems";

    string _dir;
    bool _hadBadgeKey;
    string _savedBadgeValue;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dimaze_newgame_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        LocalFileSaveBackend.DirectoryOverrideForTests = _dir;
        SanctumProgressStore.ClearCache();

        _hadBadgeKey = PlayerPrefs.HasKey(BadgeKey);
        _savedBadgeValue = _hadBadgeKey ? PlayerPrefs.GetString(BadgeKey, "") : null;
    }

    [TearDown]
    public void TearDown()
    {
        SanctumProgressStore.ClearCache();
        LocalFileSaveBackend.DirectoryOverrideForTests = null;
        try { if (_dir != null && Directory.Exists(_dir)) Directory.Delete(_dir, true); }
        catch (Exception e) { Debug.LogWarning("[NewGameResetTests] 一時フォルダを消せない: " + e.Message); }

        if (_hadBadgeKey) PlayerPrefs.SetString(BadgeKey, _savedBadgeValue);
        else PlayerPrefs.DeleteKey(BadgeKey);
        PlayerPrefs.Save();
    }

    static string P(int slot, string suffix) =>
        LocalFileSaveBackend.Instance.GetSlotSidecarFilePath(slot, suffix);

    static void Touch(string path) => File.WriteAllText(path, "{}");

    static string[] ProgressFiles(int slot) => new[]
    {
        P(slot, "_sanctum_progress.json"),
        P(slot, "_sanctum_progress.json") + ".bak",
        P(slot, "_guide_progress.json"),
        P(slot, "_loading_tips_seen.json"),
        P(slot, PlayerSlotMetaProgressStore_Suffix()),
        P(slot, LearnedSuffix()),
    };

    // 各ストアの実ファイル名は GetFilePath から取る（接尾辞を二重に持たない）
    static string PlayerSlotMetaProgressStore_Suffix() =>
        Path.GetFileName(PlayerSlotMetaProgressStore.GetFilePath(0)).Substring("slot_0".Length);

    static string LearnedSuffix() =>
        Path.GetFileName(PlayerSlotLearnedSkillsStore.GetFilePath(0)).Substring("slot_0".Length);

    [Test]
    public void DeleteAllSlotProgress_RemovesEveryArtefactOfThatSlot()
    {
        // スロット接頭辞が想定と違っていたら、接尾辞の切り出しが崩れるので先に確かめる
        StringAssert.StartsWith("slot_0", Path.GetFileName(PlayerSlotMetaProgressStore.GetFilePath(0)));

        foreach (string f in ProgressFiles(0)) Touch(f);
        PlayerPrefs.SetString(BadgeKey, "iron_sword|potion");

        GameSessionState.DeleteAllSlotProgress(0);

        foreach (string f in ProgressFiles(0))
            Assert.IsFalse(File.Exists(f), "残っている: " + Path.GetFileName(f));
        Assert.IsFalse(PlayerPrefs.HasKey(BadgeKey));
    }

    [Test]
    public void DeleteAllSlotProgress_KeepsCorruptFilesAndOtherSlots()
    {
        string corrupt = P(0, "_sanctum_progress.json") + ".corrupt";
        Touch(corrupt);
        foreach (string f in ProgressFiles(0)) Touch(f);
        foreach (string f in ProgressFiles(2)) Touch(f);

        GameSessionState.DeleteAllSlotProgress(0);

        Assert.IsTrue(File.Exists(corrupt), ".corrupt は触らない");
        foreach (string f in ProgressFiles(2))
            Assert.IsTrue(File.Exists(f), "別スロットが消えた: " + Path.GetFileName(f));
    }

    [Test]
    public void DeleteAllSlotProgress_DoesNotThrowWhenNothingExists()
    {
        Assert.DoesNotThrow(() => GameSessionState.DeleteAllSlotProgress(0));
        Assert.DoesNotThrow(() => GameSessionState.DeleteAllSlotProgress(-1));
        Assert.DoesNotThrow(() => GameSessionState.DeleteAllSlotProgress(9999));
    }

    [Test]
    public void SanctumDeleteSlotFiles_DropsDirtyCacheWithoutWritingIt()
    {
        Assume.That(GameSessionState.Instance == null, "セッションが在ると 0 番スロット前提が崩れるため飛ばす");

        SanctumProgressStore.AddShards(7);
        Assert.IsTrue(SanctumProgressStore.IsDirty);

        SanctumProgressStore.DeleteSlotFiles(0);

        Assert.IsFalse(SanctumProgressStore.IsDirty);
        Assert.IsTrue(SanctumProgressStore.FlushIfDirty());
        Assert.IsFalse(File.Exists(P(0, "_sanctum_progress.json")), "消したスロットのファイルを書き戻した");
        Assert.AreEqual(0, SanctumProgressStore.Shards);
    }

    [Test]
    public void BackpackNewBadge_ResetClearsCountsAndPrefs()
    {
        BackpackNewBadge.AddSkill(2);
        BackpackNewBadge.AddItemIfNew("newgame_reset_test_item");
        Assert.Greater(BackpackNewBadge.Total, 0);

        BackpackNewBadge.ResetAllForNewGame();

        Assert.AreEqual(0, BackpackNewBadge.Total);
        Assert.IsFalse(PlayerPrefs.HasKey(BadgeKey));
    }
}
