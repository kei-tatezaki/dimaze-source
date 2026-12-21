using NUnit.Framework;

/// <summary>
/// 進行ファイルが読めなかった時に上書き・削除しない判定（2026-11-18）。
/// </summary>
[Category("Quick")]
public class SaveRobustnessTests
{
    [Test]
    public void 拠点の進行は在るのに読めない時だけ保存を止める()
    {
        // 初回（ファイル無し）は保存してよい
        Assert.IsFalse(SanctumProgressStore.ShouldBlockSave(false, false, false));
        // 本体が読めた / .bak で復旧できた
        Assert.IsFalse(SanctumProgressStore.ShouldBlockSave(true, true, false));
        Assert.IsFalse(SanctumProgressStore.ShouldBlockSave(true, false, true));
        Assert.IsFalse(SanctumProgressStore.ShouldBlockSave(true, true, true));
        // 在るのにどちらも読めない
        Assert.IsTrue(SanctumProgressStore.ShouldBlockSave(true, false, false));
    }

    [Test]
    public void メタ進行のsidecarは読めた時だけマージして消す()
    {
        Assert.IsTrue(PlayerSlotMetaProgressStore.ShouldMergeAndDelete(PlayerSlotMetaProgressStore.ReadStatus.Ok));
        Assert.IsFalse(PlayerSlotMetaProgressStore.ShouldMergeAndDelete(PlayerSlotMetaProgressStore.ReadStatus.Missing));
        Assert.IsFalse(PlayerSlotMetaProgressStore.ShouldMergeAndDelete(PlayerSlotMetaProgressStore.ReadStatus.Unreadable));
    }
}
