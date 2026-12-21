using UnityEngine;

/// <summary>
/// ダンジョン Run の出撃シードと階層進行。
/// マップ形状はセーブしない。depth / highestCleared はショップ階層選択用に保持する。
/// </summary>
public static class DungeonRunSaveBridge
{
    public static void InitializeForNewDepart(RunSaveData run)
    {
        if (run == null)
            return;

        run.dungeonMasterSeed = Random.Range(1, int.MaxValue);
        // 初回出撃は depth 0。ショップから戻る場合は SelectFloorForDepart で上書きする。
        if (run.dungeonDepth < 0)
            run.dungeonDepth = 0;
        if (run.dungeonHighestGeneratedDepth < 0)
            run.dungeonHighestGeneratedDepth = 0;
        ClearPlayerAnchor(run);
        if (run.dungeonExploredModuleKeys != null)
            run.dungeonExploredModuleKeys.Clear();
        else
            run.dungeonExploredModuleKeys = new System.Collections.Generic.List<string>();

        DungeonRunExplorationService.ResetForNewRun();
    }

    /// <summary>
    /// ギルド帰還などでマップ状態だけ消す。階層解放進捗は残す。
    /// </summary>
    public static void ClearCheckpoint(RunSaveData run)
    {
        if (run == null)
            return;

        run.dungeonMasterSeed = 0;
        ClearPlayerAnchor(run);
        if (run.dungeonExploredModuleKeys != null)
            run.dungeonExploredModuleKeys.Clear();
        else
            run.dungeonExploredModuleKeys = new System.Collections.Generic.List<string>();

        DungeonRunExplorationService.ResetForNewRun();
    }

    /// <summary>上りゲート通過時: クリアした depth を解放進捗に反映し、次候補を更新。</summary>
    public static void RecordFloorCleared(RunSaveData run, int clearedDepth)
    {
        if (run == null)
            return;

        clearedDepth = Mathf.Max(0, clearedDepth);
        if (clearedDepth > run.dungeonHighestGeneratedDepth)
            run.dungeonHighestGeneratedDepth = clearedDepth;

        // 次に進める候補（クリアした次の層）を既定選択に。
        // TGSデモでは層を 0→2→4 と飛ばすので +1 ではなくプラン上の次の層を書く。
        // ここを +1 のままにすると、層上昇演出（ShopToDungeonLayerAscentTransition）が
        // run.dungeonDepth を直接読むため「3層へ上がったのに 2層と表示される」ズレになる。
        run.dungeonDepth = TgsDemoMode.Enabled
            ? TgsDemoMode.NextDepth(clearedDepth)
            : clearedDepth + 1;
    }

    /// <summary>
    /// 同一ラン内で階層を移動したとき（上り階段など）。現在地を保存する。
    /// depth d に入れたということは d-1 はクリア済みなので、解放進捗もそこまで引き上げる。
    /// </summary>
    public static void RecordFloorEntered(RunSaveData run, int depth)
    {
        if (run == null)
            return;

        depth = Mathf.Max(0, depth);
        run.dungeonDepth = depth;

        int clearedByEntering = depth - 1;
        if (clearedByEntering > run.dungeonHighestGeneratedDepth)
            run.dungeonHighestGeneratedDepth = clearedByEntering;

        // EASY の戻り先。ここが「その階層を上がった瞬間」。
        //
        // 呼び出し元（DungeonRunController.PersistFloorEntered）は、この後に
        // FlushActiveSlot() でランタイム → セーブの書き戻しをする。つまり今この瞬間の
        // run.dungeonCarry は「1 回前の保存時点」の中身でしかない。実インベントリから
        // 撮らないと、下の層で死ぬたびに古い携行品へ巻き戻ることになる。
        FloorEntrySnapshotService.Capture(run, fromRuntimeItemBox: true);
    }

    /// <summary>ショップで選んだ階層を次のダンジョン入場 depth にする。</summary>
    public static bool TrySelectFloorForDepart(RunSaveData run, int depth, out string blockReason)
    {
        blockReason = null;
        if (run == null)
        {
            blockReason = GameStrings.Get("error.no_session");
            return false;
        }

        int maxSelectable = Mathf.Max(0, run.dungeonHighestGeneratedDepth + 1);
        if (depth < 0 || depth > maxSelectable)
        {
            blockReason = GameStrings.Get("shop.floor_select.locked");
            return false;
        }

        run.dungeonDepth = depth;
        return true;
    }

    /// <summary>
    /// デバッグ開始深度などで入場 depth を直接指定する。ショップの階層選択が
    /// ロックされないよう解放進捗（highestGenerated）も最低限そこまで引き上げる。
    /// </summary>
    public static void ForceDepartDepth(RunSaveData run, int depth)
    {
        if (run == null)
            return;

        depth = Mathf.Max(0, depth);
        run.dungeonDepth = depth;
        if (run.dungeonHighestGeneratedDepth < depth - 1)
            run.dungeonHighestGeneratedDepth = depth - 1;
    }

    public static int GetPendingDepartDepth(RunSaveData run)
    {
        if (run == null)
            return 0;
        return Mathf.Max(0, run.dungeonDepth);
    }

    public static int GetMaxSelectableDepth(RunSaveData run)
    {
        if (run == null)
            return 0;
        return Mathf.Max(0, run.dungeonHighestGeneratedDepth + 1);
    }

    /// <summary>出撃中 Run のマスターシード（Profile 抽選用）。未出撃なら 0。</summary>
    public static int TryGetRunMasterSeed()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return 0;

        RunSaveData run = session.ActiveSave.run;
        if (run == null || run.phase != RunPhase.InDungeon)
            return 0;

        return run.dungeonMasterSeed;
    }

    public static void UpdateRunMasterSeed(int newSeed)
    {
        if (newSeed == 0)
            return;

        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return;

        RunSaveData run = session.ActiveSave.run;
        if (run == null || run.phase != RunPhase.InDungeon)
            return;

        run.dungeonMasterSeed = newSeed;

        // 生成が成立した時点のシードを確定保存する。
        // ここで書かないと、生成リトライでシードがずれたまま落ちたとき別のマップに戻る。
        session.FlushActiveSlot();
    }

    static void ClearPlayerAnchor(RunSaveData run)
    {
        if (run == null)
            return;

        run.dungeonHasPlayerAnchor = false;
        run.dungeonPlayerX = 0f;
        run.dungeonPlayerY = 0f;
        run.dungeonPlayerZ = 0f;
        run.dungeonPlayerYaw = 0f;
    }
}
