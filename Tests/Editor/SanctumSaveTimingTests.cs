using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 拠点（聖域）の進行を、再開地点の保存と同じ瞬間にだけ書く件のテスト（2026-11-18）。
/// セーブ先は一時フォルダへ差し替える。EditMode にはセッションが無いので、ストアは 0 番スロットを使う。
/// </summary>
[Category("Quick")]
public class SanctumSaveTimingTests
{
    const string Suffix = "_sanctum_progress.json";
    string _dir;

    [SetUp]
    public void SetUp()
    {
        Assume.That(GameSessionState.Instance == null, "セッションが在ると 0 番スロット前提が崩れるため飛ばす");
        _dir = Path.Combine(Path.GetTempPath(), "dimaze_sanctum_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        LocalFileSaveBackend.DirectoryOverrideForTests = _dir;
        SanctumProgressStore.ClearCache();
    }

    [TearDown]
    public void TearDown()
    {
        SanctumProgressStore.ClearCache();
        LocalFileSaveBackend.DirectoryOverrideForTests = null;
        try { if (_dir != null && Directory.Exists(_dir)) Directory.Delete(_dir, true); }
        catch (Exception e) { Debug.LogWarning("[SanctumSaveTimingTests] 一時フォルダを消せない: " + e.Message); }
    }

    static string FilePath => LocalFileSaveBackend.Instance.GetSlotSidecarFilePath(0, Suffix);

    [Test]
    public void MutationsOnlyMarkDirtyAndDoNotWriteFile()
    {
        SanctumProgressStore.AddShards(5);
        Assert.IsTrue(SanctumProgressStore.IsDirty);
        Assert.IsFalse(File.Exists(FilePath));

        SanctumProgressStore.FlushIfDirty();
        SanctumProgressStore.AddMaterial("wood", 3);
        Assert.IsTrue(SanctumProgressStore.IsDirty);

        SanctumProgressStore.FlushIfDirty();
        SanctumProgressStore.SetLevel("station_a", 2);
        Assert.IsTrue(SanctumProgressStore.IsDirty);
    }

    [Test]
    public void FlushWritesFileAndClearsDirty()
    {
        SanctumProgressStore.AddShards(5);
        Assert.IsFalse(File.Exists(FilePath));

        Assert.IsTrue(SanctumProgressStore.FlushIfDirty());
        Assert.IsTrue(File.Exists(FilePath));
        Assert.IsFalse(SanctumProgressStore.IsDirty);

        DateTime t = File.GetLastWriteTimeUtc(FilePath);
        Assert.IsTrue(SanctumProgressStore.FlushIfDirty());   // 2 回目は何もしない
        Assert.AreEqual(t, File.GetLastWriteTimeUtc(FilePath));
    }

    [Test]
    public void ClearCacheDropsUnflushedChangesWithoutFile()
    {
        SanctumProgressStore.AddShards(5);
        SanctumProgressStore.AddMaterial("wood", 3);
        SanctumProgressStore.SetLevel("station_a", 1);

        SanctumProgressStore.ClearCache();

        Assert.IsFalse(SanctumProgressStore.IsDirty);
        Assert.AreEqual(0, SanctumProgressStore.Shards);
        Assert.AreEqual(0, SanctumProgressStore.GetMaterial("wood"));
        Assert.AreEqual(0, SanctumProgressStore.GetLevel("station_a"));
        Assert.IsTrue(SanctumProgressStore.FlushIfDirty());
        Assert.IsFalse(File.Exists(FilePath));
    }

    [Test]
    public void ClearCacheRestoresValuesFromFile()
    {
        SanctumProgressStore.AddShards(5);
        SanctumProgressStore.FlushIfDirty();

        SanctumProgressStore.AddShards(7);   // 未保存
        Assert.AreEqual(12, SanctumProgressStore.Shards);
        SanctumProgressStore.ClearCache();

        Assert.AreEqual(5, SanctumProgressStore.Shards);
        Assert.IsFalse(SanctumProgressStore.IsDirty);
    }

    [Test]
    public void FlushThenClearCacheReloadsFromFile()
    {
        SanctumProgressStore.AddShards(4);
        SanctumProgressStore.AddMaterial("wood", 2);
        SanctumProgressStore.SetLevel("station_a", 3);
        Assert.IsTrue(SanctumProgressStore.FlushIfDirty());

        SanctumProgressStore.ClearCache();

        Assert.AreEqual(4, SanctumProgressStore.Shards);
        Assert.AreEqual(2, SanctumProgressStore.GetMaterial("wood"));
        Assert.AreEqual(3, SanctumProgressStore.GetLevel("station_a"));
    }

    [Test]
    public void SaveHubCheckpointWithoutSessionFlushesDirectly()
    {
        Assert.IsNull(GameSessionState.Instance, "EditMode ではセッションが無い前提");
        SanctumProgressStore.AddShards(3);
        Assert.IsFalse(File.Exists(FilePath));

        SanctumProgressStore.SaveHubCheckpoint("テスト");

        Assert.IsTrue(File.Exists(FilePath));
        Assert.IsFalse(SanctumProgressStore.IsDirty);
    }
}
