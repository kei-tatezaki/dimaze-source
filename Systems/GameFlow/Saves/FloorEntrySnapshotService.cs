using UnityEngine;

/// <summary>
/// 「その階層を上がったときの状態」の撮影と巻き戻し。
///
/// <para>
/// EASY（<see cref="RunDifficulty.Easy"/>）で死んだとき、depth を下げる代わりに
/// ここへ戻す。階層に入った瞬間を撮っておかないと、死んでも道中で拾った物や
/// 奪ったスキルが残り、「死んでやり直す」が「死ぬだけ得」になってしまう。
/// </para>
///
/// <para>
/// 所持金は意図的に含めない。金だけは全部持ったまま、というのがこの難易度の作り。
/// </para>
/// </summary>
public static class FloorEntrySnapshotService
{
    /// <summary>階層に入った瞬間に呼ぶ。既存の撮影は上書きする。</summary>
    public static void Capture(RunSaveData run) => Capture(run, fromRuntimeItemBox: false);

    /// <summary>
    /// 階層に入った瞬間に呼ぶ。既存の撮影は上書きする。
    ///
    /// <para>
    /// <paramref name="fromRuntimeItemBox"/> が true のときは、控える前に実インベントリ
    /// （<see cref="ItemBox"/>）を <c>run.dungeonCarry</c> へ写す。ダンジョン内で階層を
    /// 移動したときの撮影は <c>FlushActiveSlot()</c> より前に走るため、これをやらないと
    /// 「1 回前の保存時点の携行品」を控えることになり、死んで巻き戻したときに
    /// 持っていないはずの物（ニューゲームの鉄の剣など）が湧く。
    /// </para>
    ///
    /// <para>
    /// 逆に出撃直後は ItemBox がまだ拠点の中身を映していることがあるので、
    /// 呼び出し側が「ItemBox が今の携行品を映している」と保証できる場面でだけ true にする。
    /// </para>
    /// </summary>
    public static void Capture(RunSaveData run, bool fromRuntimeItemBox)
    {
        if (run == null || run.phase != RunPhase.InDungeon)
            return;

        FloorEntrySnapshotSave snapshot = EnsureSnapshot(run);
        snapshot.depth = Mathf.Max(0, run.dungeonDepth);

        bool fromRuntime = fromRuntimeItemBox && SyncCarryFromItemBox(run);

        snapshot.carry = CloneCarry(run);

        CaptureSkills(snapshot);

        snapshot.captured = true;
        snapshot.capturedFromRuntime = fromRuntime;
        Debug.Log("[FloorEntry] 第 " + (snapshot.depth + 1) + " 層 の入場時状態を控えました。"
            + (fromRuntime ? "（実インベントリから）" : "（セーブから）"));
    }

    /// <summary>
    /// この層の控えがまだ実インベントリから撮られていなければ、撮り直す。
    ///
    /// <para>
    /// シーンロードで <c>RunSaveRuntimeBridge.TryApplyActiveSlotToRuntime()</c> が走った
    /// 直後に呼ぶ。ここが「セーブの中身が実際にプレイヤーの手に渡った」最初の地点で、
    /// これ以前に撮った控えは絵に描いた餅（渡っていない物が入っている）。
    /// </para>
    ///
    /// <para>
    /// 一度実インベントリから撮ったら二度と上書きしない。上書きすると、中断・再開する
    /// たびに巻き戻し地点が現在地へずれて、拾った物を死んで確定させられてしまう。
    /// </para>
    /// </summary>
    public static void EnsureCapturedFromRuntime(RunSaveData run)
    {
        if (run == null || run.phase != RunPhase.InDungeon)
            return;

        int depth = Mathf.Max(0, run.dungeonDepth);
        FloorEntrySnapshotSave snapshot = run.floorEntry;
        bool alreadyTrustworthy =
            snapshot != null && snapshot.captured && snapshot.capturedFromRuntime && snapshot.depth == depth;

        if (alreadyTrustworthy)
            return;

        Capture(run, fromRuntimeItemBox: true);
    }

    /// <summary>
    /// 実インベントリを <c>run.dungeonCarry</c> へ写す。
    ///
    /// ItemBox がまだセーブから復元されていない（空の）タイミングで撮ると、
    /// 巻き戻し先が「手ぶら」になってしまう。セーブ側に中身があって
    /// ランタイムが空のときは、事故と見なしてセーブ側を残す。
    /// </summary>
    /// <returns>実インベントリから写せたら true。</returns>
    static bool SyncCarryFromItemBox(RunSaveData run)
    {
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
            return false;

        // セーブの中身をまだ渡していない（空の）ItemBox から撮ると、携行品を空で上書きしてしまう。
        if (!RunSaveRuntimeBridge.IsItemBoxSyncedWithSave(box))
            return false;

        run.dungeonCarry = RunSaveRuntimeBridge.CaptureFromItemBox(box);
        return true;
    }

    /// <summary>
    /// 撮影済みの状態へ戻す。<paramref name="depth"/> が撮影時と食い違う場合は何もしない
    /// （階層をまたいだ巻き戻しは、この難易度の約束から外れる）。
    /// </summary>
    /// <returns>実際に巻き戻したら true。</returns>
    public static bool TryRestore(RunSaveData run, int depth)
    {
        if (run?.floorEntry == null || !run.floorEntry.captured)
            return false;

        FloorEntrySnapshotSave snapshot = run.floorEntry;
        if (snapshot.depth != depth)
        {
            Debug.LogWarning(
                "[FloorEntry] 控えた層 (" + (snapshot.depth + 1) + ") と復帰先 (" + (depth + 1)
                + ") が違うため巻き戻しを見送りました。");
            return false;
        }

        // セーブ側を先に戻す。この後の FlushActiveSlot がランタイムを拾い直しても、
        // 巻き戻した内容が上書きされないようにするため。
        run.dungeonCarry = CloneSnapshotCarry(snapshot);

        RestoreItemBox(run.dungeonCarry);
        RestoreSkills(snapshot);

        Debug.Log("[FloorEntry] 第 " + (depth + 1) + " 層 の入場時状態へ巻き戻しました。");
        return true;
    }

    // ------------------------------------------------------------- 携行品

    static InventorySnapshotSave CloneCarry(RunSaveData run)
    {
        var clone = new InventorySnapshotSave();
        InventorySnapshotSave source = run.dungeonCarry;
        if (source == null)
            return clone;

        if (source.hotbarSlotIds != null)
            clone.hotbarSlotIds.AddRange(source.hotbarSlotIds);
        if (source.inventorySlotIds != null)
            clone.inventorySlotIds.AddRange(source.inventorySlotIds);
        if (source.equippedItemIds != null)
            clone.equippedItemIds.AddRange(source.equippedItemIds);

        if (source.entries == null)
            return clone;

        for (int i = 0; i < source.entries.Count; i++)
        {
            InventoryEntrySave entry = source.entries[i];
            if (entry == null)
                continue;

            clone.entries.Add(new InventoryEntrySave { itemId = entry.itemId, count = entry.count });
        }

        return clone;
    }

    static InventorySnapshotSave CloneSnapshotCarry(FloorEntrySnapshotSave snapshot)
    {
        var run = new RunSaveData { dungeonCarry = snapshot.carry };
        return CloneCarry(run);
    }

    static void RestoreItemBox(InventorySnapshotSave carry)
    {
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
            return;

        RunSaveRuntimeBridge.ApplyToItemBox(box, carry);
    }

    // --------------------------------------------------------------- スキル

    static void CaptureSkills(FloorEntrySnapshotSave snapshot)
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
        {
            // プレイヤーがまだ居ない出撃直後など。スキルは巻き戻し対象から外す。
            snapshot.skillIds.Clear();
            snapshot.skillStockCounts.Clear();
            snapshot.skillInfiniteFlags.Clear();
            return;
        }

        registry.CaptureRuntimeSkillState(
            snapshot.skillIds,
            snapshot.skillStockCounts,
            snapshot.skillInfiniteFlags,
            out int wheelSelected,
            out int wheelStep);

        snapshot.wheelSelectedIndex = wheelSelected;
        snapshot.wheelVisualStep = wheelStep;
    }

    static void RestoreSkills(FloorEntrySnapshotSave snapshot)
    {
        if (snapshot.skillIds == null || snapshot.skillIds.Count == 0)
            return;

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
            return;

        registry.RestoreRuntimeSkillState(
            snapshot.skillIds,
            snapshot.skillStockCounts,
            snapshot.skillInfiniteFlags,
            snapshot.wheelSelectedIndex,
            snapshot.wheelVisualStep);
    }

    static FloorEntrySnapshotSave EnsureSnapshot(RunSaveData run)
    {
        if (run.floorEntry == null)
            run.floorEntry = new FloorEntrySnapshotSave();

        if (run.floorEntry.carry == null)
            run.floorEntry.carry = new InventorySnapshotSave();

        if (run.floorEntry.skillIds == null)
            run.floorEntry.skillIds = new System.Collections.Generic.List<string>();
        if (run.floorEntry.skillStockCounts == null)
            run.floorEntry.skillStockCounts = new System.Collections.Generic.List<int>();
        if (run.floorEntry.skillInfiniteFlags == null)
            run.floorEntry.skillInfiniteFlags = new System.Collections.Generic.List<bool>();

        return run.floorEntry;
    }
}
