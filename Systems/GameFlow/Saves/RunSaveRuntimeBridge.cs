using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GL-7: RunSave ↔ ItemBox / プレイヤーレベルの同期。
/// </summary>
public static class RunSaveRuntimeBridge
{
    // 0=武器, 1〜4=防具, 5=左手, 6=控え武器。旧セーブは 6 件しか無いが、足りない枠は空として読む。
    const int EquippedSlotCount = ItemBox.EquipSlotCount;

    /// <summary>ItemBox.Awake で毎回リセットしない（Continue 用）。</summary>
    public static bool WantsInventoryRestoreFromSave()
    {
        GameSessionState session = GameSessionState.Instance;
        return session != null && session.HasActiveSlot;
    }

    public static bool WantsSkillRestoreFromSave() => WantsInventoryRestoreFromSave();

    /// <summary>Boot / プレイヤー生成後にセーブ → ランタイムへ反映。</summary>
    public static void TryApplyActiveSlotToRuntime()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return;

        ApplyRunToRuntime(session.ActiveSave);
    }

    /// <summary>Flush 直前にランタイム → セーブへ書き戻し。</summary>
    public static void CaptureActiveRunFromRuntime(GameSlotSaveData save)
    {
        if (save == null)
            return;

        CapturePlayerLearnedSkills(save);

        if (save.run == null || !save.HasActiveRun)
            return;

        CaptureRunSkillState(save.run);
        CapturePlayerHealth(save.run);

        // セーブの中身をまだ渡していない ItemBox からは撮らない（2026-09-16）。
        //
        // 再開でダンジョンを作るとき、プレイヤーと ItemBox が出来て中身を戻す「前」に
        // シード確定（DungeonRunSaveBridge.UpdateRunMasterSeed）などで FlushActiveSlot が走る。
        // そこで空の ItemBox を撮ると、読み込んだばかりの携行品が空で上書きされ、
        // 直後の反映で「持ち物が全部消えた」になっていた（自分の報告・再現済み）。
        ItemBox box = ItemBox.ResolveInstance();
        if (box != null && IsItemBoxSyncedWithSave(box))
        {
            InventorySnapshotSave captured = CaptureFromItemBox(box);
            if (save.run.phase == RunPhase.AtGuildHub)
            {
                save.run.guildPendingStash = captured;
                save.run.dungeonCarry = new InventorySnapshotSave();
            }
            else if (save.run.phase == RunPhase.InDungeon)
            {
                save.run.dungeonCarry = captured;
            }
        }
    }

    /// <summary>帰還: ダンジョン携行品をギルド保管へ合流し、ItemBox には保管分を表示する。</summary>
    public static void MoveCarryToGuildStash(RunSaveData run)
    {
        if (run == null)
            return;

        if (run.guildPendingStash == null)
            run.guildPendingStash = new InventorySnapshotSave();

        ItemBox box = ItemBox.ResolveInstance();
        if (box != null)
        {
            InventorySnapshotSave carry = CaptureFromItemBox(box);
            ApplyToItemBox(box, run.guildPendingStash);
            AppendCarrySnapshotToItemBox(box, carry);
            run.guildPendingStash = CaptureFromItemBox(box);
        }

        run.dungeonCarry = new InventorySnapshotSave();
    }

    /// <summary>ギルドから出撃: 表示中のインベントリを dungeonCarry へ移し、ItemBox にも反映する。</summary>
    public static void PrepareDepartToDungeon(RunSaveData run)
    {
        if (run == null)
            return;

        ItemBox box = ItemBox.ResolveInstance();
        InventorySnapshotSave carry = CaptureDepartInventory(run, box);
        run.dungeonCarry = carry;
        run.guildPendingStash = new InventorySnapshotSave();

        if (box != null)
            ApplyToItemBox(box, carry);
    }

    static InventorySnapshotSave CaptureDepartInventory(RunSaveData run, ItemBox box)
    {
        if (box != null)
        {
            InventorySnapshotSave fromBox = CaptureFromItemBox(box);
            if (SnapshotHasCarry(fromBox))
                return fromBox;
        }

        if (run != null && SnapshotHasCarry(run.guildPendingStash))
            return CloneSnapshot(run.guildPendingStash);

        return new InventorySnapshotSave();
    }

    static bool SnapshotHasCarry(InventorySnapshotSave snapshot)
    {
        if (snapshot == null)
            return false;

        if (snapshot.hotbarSlotIds != null)
        {
            for (int i = 0; i < snapshot.hotbarSlotIds.Count; i++)
            {
                string raw = snapshot.hotbarSlotIds[i];
                if (!string.IsNullOrEmpty(raw) && !VehicleSlotCodec.IsContinuationSlot(raw))
                    return true;
            }
        }

        if (snapshot.inventorySlotIds != null)
        {
            for (int i = 0; i < snapshot.inventorySlotIds.Count; i++)
            {
                string raw = snapshot.inventorySlotIds[i];
                if (!string.IsNullOrEmpty(raw) && !VehicleSlotCodec.IsContinuationSlot(raw))
                    return true;
            }
        }

        if (snapshot.equippedItemIds != null)
        {
            for (int i = 0; i < snapshot.equippedItemIds.Count; i++)
            {
                if (!string.IsNullOrEmpty(snapshot.equippedItemIds[i]))
                    return true;
            }
        }

        if (snapshot.entries == null)
            return false;

        for (int i = 0; i < snapshot.entries.Count; i++)
        {
            InventoryEntrySave entry = snapshot.entries[i];
            if (entry != null && !string.IsNullOrEmpty(entry.itemId) && entry.count > 0)
                return true;
        }

        return false;
    }

    static InventorySnapshotSave CloneSnapshot(InventorySnapshotSave source)
    {
        if (source == null)
            return new InventorySnapshotSave();

        var clone = new InventorySnapshotSave();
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

            clone.entries.Add(new InventoryEntrySave
            {
                itemId = entry.itemId,
                count = entry.count,
            });
        }

        return clone;
    }

    static void ApplyRunToRuntime(GameSlotSaveData save)
    {
        if (save?.run == null)
            return;

        ItemBox box = ItemBox.ResolveInstance();
        if (box != null)
        {
            InventorySnapshotSave snapshot = save.run.phase == RunPhase.AtGuildHub
                ? save.run.guildPendingStash
                : save.run.dungeonCarry;
            ApplyToItemBox(box, snapshot);
            s_inventoryAppliedBoxId = box.GetInstanceID();

            // 初期携行品は ApplyToItemBox の後に渡す。
            // 先に渡すと ClearAllCarryForRunRestore で消える。
            if (NewGameStartingKit.TryGrant(save.run, box))
                GameSessionState.Instance?.FlushActiveSlot();
        }

        ApplyPlayerStaminaUpgrades(save);
        ApplyPlayerLearnedSkills(save);
        ApplyRunSkillState(save);
        ApplyPlayerHealth(save);

    }


    static void AppendCarrySnapshotToItemBox(ItemBox box, InventorySnapshotSave carry)
    {
        if (box == null || carry == null)
            return;

        ApplyLegacyEntriesToItemBox(box, carry.entries);

        if (carry.hotbarSlotIds != null)
        {
            for (int i = 0; i < carry.hotbarSlotIds.Count; i++)
            {
                string raw = carry.hotbarSlotIds[i];
                if (string.IsNullOrEmpty(raw) || VehicleSlotCodec.IsContinuationSlot(raw))
                    continue;

                TryPlaceRawInFirstEmptyHotbar(box, raw);
            }
        }

        if (carry.inventorySlotIds != null)
        {
            for (int i = 0; i < carry.inventorySlotIds.Count; i++)
            {
                string raw = carry.inventorySlotIds[i];
                if (string.IsNullOrEmpty(raw) || VehicleSlotCodec.IsContinuationSlot(raw))
                    continue;

                if (!TryPlaceRawInventorySlot(box, raw))
                    TryPlaceRawAsFallbackItem(box, raw);
            }
        }

        if (carry.equippedItemIds != null)
        {
            for (int i = 0; i < carry.equippedItemIds.Count && i < EquippedSlotCount; i++)
            {
                string itemId = carry.equippedItemIds[i];
                if (string.IsNullOrEmpty(itemId))
                    continue;

                if (string.IsNullOrEmpty(box.GetEquippedItemId(i)))
                    box.SetEquippedItemId(i, itemId);
                else
                    TryPlaceRawAsFallbackItem(box, itemId);
            }
        }

        box.InitializeVehicleInventoryAfterRunRestore();
        box.NotifyInventoryChangedPublic();
        box.NotifyEquipmentChangedPublic();
    }

    static bool TryPlaceRawInventorySlot(ItemBox box, string raw)
    {
        int empty = FindFirstEmptyInventorySlot(box);
        if (empty < 0)
            return false;

        box.SetInventoryItemId(empty, raw);
        return true;
    }

    static bool TryPlaceRawInFirstEmptyHotbar(ItemBox box, string raw)
    {
        if (box == null || string.IsNullOrEmpty(raw))
            return false;

        string itemId = raw;
        if (VehicleSlotCodec.TryParseInstanceId(raw, out string instanceId))
        {
            VehicleInstanceData instance = box.GetVehicleInstance(instanceId);
            if (instance == null || string.IsNullOrEmpty(instance.itemId))
                return false;
            itemId = instance.itemId;
        }

        if (!ItemHotbarRules.CanPlaceInHotbar(itemId, box))
            return TryPlaceRawInventorySlot(box, raw);

        for (int i = 0; i < ItemHotbarRules.SlotCount; i++)
        {
            if (!string.IsNullOrEmpty(box.GetHotbarSlotRaw(i)))
                continue;

            box.SetHotbarSlotRaw(i, raw);
            return true;
        }

        return TryPlaceRawInventorySlot(box, raw);
    }

    static void TryPlaceRawAsFallbackItem(ItemBox box, string raw)
    {
        if (VehicleSlotCodec.TryParseInstanceId(raw, out _))
        {
            TryPlaceRawInventorySlot(box, raw);
            return;
        }

        box.TryAddItemToInventory(raw);
    }

    static int FindFirstEmptyInventorySlot(ItemBox box)
    {
        if (box == null)
            return -1;

        int count = box.InventorySlotCount;
        for (int i = 0; i < count; i++)
        {
            if (string.IsNullOrEmpty(box.GetInventorySlotRaw(i)))
                return i;
        }

        return -1;
    }

    public static InventorySnapshotSave CaptureFromItemBox(ItemBox box)
    {
        var snapshot = new InventorySnapshotSave();
        if (box == null)
            return snapshot;

        for (int i = 0; i < box.HotbarSlotCount; i++)
            snapshot.hotbarSlotIds.Add(box.GetHotbarSlotRaw(i) ?? "");

        for (int i = 0; i < box.InventorySlotCount; i++)
            snapshot.inventorySlotIds.Add(box.GetInventorySlotRaw(i) ?? "");

        // GetEquippedItemId は素の itemId を返すので、ここで使うとレア度・個体値が保存されない。
        // 必ず raw（wr:itemId:rarity:roll）のまま書き出す。
        for (int i = 0; i < EquippedSlotCount; i++)
            snapshot.equippedItemIds.Add(box.GetEquippedSlotRaw(i) ?? "");

        return snapshot;
    }

    public static void ApplyToItemBox(ItemBox box, InventorySnapshotSave snapshot)
    {
        if (box == null)
            return;

        box.ClearAllCarryForRunRestore();

        if (snapshot == null)
        {
            RefreshItemBoxUi();
            return;
        }

        if (HasSplitSlotSnapshot(snapshot))
            ApplySplitSlotSnapshot(box, snapshot);
        else if (snapshot.inventorySlotIds != null && snapshot.inventorySlotIds.Count > 0)
            ApplyLegacyUnifiedSlotSnapshot(box, snapshot.inventorySlotIds);
        else
            ApplyLegacyEntriesToItemBox(box, snapshot.entries);

        if (snapshot.equippedItemIds != null)
        {
            for (int i = 0; i < snapshot.equippedItemIds.Count && i < EquippedSlotCount; i++)
                box.SetEquippedItemId(i, snapshot.equippedItemIds[i] ?? "");
        }

        box.EnsureInventorySlotCapacity();
        box.InitializeVehicleInventoryAfterRunRestore();
        // 自動整列は廃止：セーブした配置をそのまま復元する（並べ替えない）。
        box.NotifyInventoryChangedPublic();
        box.NotifyEquipmentChangedPublic();
        RefreshItemBoxUi();
    }

    static bool HasSplitSlotSnapshot(InventorySnapshotSave snapshot) =>
        snapshot.hotbarSlotIds != null && snapshot.hotbarSlotIds.Count > 0;

    static void ApplySplitSlotSnapshot(ItemBox box, InventorySnapshotSave snapshot)
    {
        for (int i = 0; i < snapshot.hotbarSlotIds.Count && i < ItemHotbarRules.SlotCount; i++)
            box.SetHotbarSlotRaw(i, snapshot.hotbarSlotIds[i] ?? "");

        if (snapshot.inventorySlotIds != null)
        {
            for (int i = 0; i < snapshot.inventorySlotIds.Count && i < GameSlotSaveData.MaxInventorySlots; i++)
                box.SetInventoryItemId(i, snapshot.inventorySlotIds[i] ?? "");
        }
    }

    static void ApplyLegacyUnifiedSlotSnapshot(ItemBox box, List<string> unified)
    {
        if (unified == null || unified.Count == 0)
            return;

        if (unified.Count >= ItemBoxUiSlots.UiCount)
        {
            for (int i = 0; i < ItemHotbarRules.SlotCount; i++)
                box.SetHotbarSlotRaw(i, unified[i] ?? "");

            for (int i = 0; i < GameSlotSaveData.MaxInventorySlots; i++)
            {
                int src = ItemBoxUiSlots.HotbarCount + i;
                box.SetInventoryItemId(i, src < unified.Count ? unified[src] ?? "" : "");
            }

            return;
        }

        if (unified.Count > ItemHotbarRules.SlotCount)
        {
            for (int i = 0; i < ItemHotbarRules.SlotCount; i++)
                box.SetHotbarSlotRaw(i, unified[i] ?? "");

            for (int i = 0; i < GameSlotSaveData.MaxInventorySlots; i++)
            {
                int src = ItemHotbarRules.SlotCount + i;
                box.SetInventoryItemId(i, src < unified.Count ? unified[src] ?? "" : "");
            }

            return;
        }

        for (int i = 0; i < unified.Count && i < GameSlotSaveData.MaxInventorySlots; i++)
            box.SetInventoryItemId(i, unified[i] ?? "");
    }

    static void ApplyLegacyEntriesToItemBox(ItemBox box, List<InventoryEntrySave> entries)
    {
        if (entries == null)
            return;

        for (int i = 0; i < entries.Count; i++)
        {
            InventoryEntrySave entry = entries[i];
            if (entry == null || string.IsNullOrEmpty(entry.itemId))
                continue;

            int count = Mathf.Max(1, entry.count);
            for (int n = 0; n < count; n++)
            {
                if (!box.TryAddItemToInventory(entry.itemId))
                    break;
            }
        }
    }

    static void MergeSnapshotIntoStash(InventorySnapshotSave stash, InventorySnapshotSave carry)
    {
        if (stash == null || carry == null)
            return;

        if (stash.entries == null)
            stash.entries = new List<InventoryEntrySave>();

        AddRawSlotsToStash(stash, carry.hotbarSlotIds);
        AddRawSlotsToStash(stash, carry.inventorySlotIds);
        AddRawSlotsToStash(stash, carry.equippedItemIds);
        ApplyLegacyEntriesToStash(stash, carry.entries);
    }

    static void AddRawSlotsToStash(InventorySnapshotSave stash, List<string> slotIds)
    {
        if (slotIds == null)
            return;

        for (int i = 0; i < slotIds.Count; i++)
        {
            string raw = slotIds[i];
            if (string.IsNullOrEmpty(raw) || VehicleSlotCodec.IsContinuationSlot(raw))
                continue;

            string itemId = raw;
            if (VehicleSlotCodec.TryParseInstanceId(raw, out string instanceId))
            {
                ItemBox box = ItemBox.ResolveInstance();
                VehicleInstanceData instance = box != null ? box.GetVehicleInstance(instanceId) : null;
                if (instance == null || string.IsNullOrEmpty(instance.itemId))
                    continue;
                itemId = instance.itemId;
            }

            AddStashEntry(stash, itemId, 1);
        }
    }

    static void ApplyLegacyEntriesToStash(InventorySnapshotSave stash, List<InventoryEntrySave> entries)
    {
        if (entries == null)
            return;

        for (int i = 0; i < entries.Count; i++)
        {
            InventoryEntrySave entry = entries[i];
            if (entry == null || string.IsNullOrEmpty(entry.itemId))
                continue;

            AddStashEntry(stash, entry.itemId, Mathf.Max(1, entry.count));
        }
    }

    static void AddStashEntry(InventorySnapshotSave stash, string itemId, int count)
    {
        if (stash.entries == null)
            stash.entries = new List<InventoryEntrySave>();

        for (int i = 0; i < stash.entries.Count; i++)
        {
            InventoryEntrySave existing = stash.entries[i];
            if (existing == null || existing.itemId != itemId)
                continue;

            existing.count += count;
            return;
        }

        stash.entries.Add(new InventoryEntrySave
        {
            itemId = itemId,
            count = count,
        });
    }

    /// <summary>死亡ペナルティ: ランタイムの所持・装備・ホットバーを空にする。</summary>
    public static void ClearRuntimeCarry()
    {
        ClearItemBox(ItemBox.ResolveInstance());
    }

    static void ClearItemBox(ItemBox box)
    {
        if (box == null)
            return;

        box.ClearAllCarryForRunRestore();
        box.NotifyInventoryChangedPublic();
        box.NotifyEquipmentChangedPublic();
        RefreshItemBoxUi();
    }

    static void CapturePlayerLearnedSkills(GameSlotSaveData save)
    {
        if (save == null)
            return;

        // 撃破永久習得廃止: セーブ／sidecar にスキル ID を残さない。
        if (save.persistentLearnedSkillIds == null)
            save.persistentLearnedSkillIds = new List<string>();
        else
            save.persistentLearnedSkillIds.Clear();

        if (LocalFileSaveBackend.IsValidSlotIndex(save.slotIndex))
            PlayerSlotLearnedSkillsStore.Delete(save.slotIndex);
    }

    static void ApplyPlayerLearnedSkills(GameSlotSaveData save)
    {
        if (save == null)
            return;

        // 撃破永久習得廃止: 旧セーブ／sidecar に残ったスキル ID を掃除する。
        if (save.persistentLearnedSkillIds == null)
            save.persistentLearnedSkillIds = new List<string>();
        else
            save.persistentLearnedSkillIds.Clear();

        if (LocalFileSaveBackend.IsValidSlotIndex(save.slotIndex))
            PlayerSlotLearnedSkillsStore.Delete(save.slotIndex);

        // ここで registry.RestoreLearnedSkills(null) を呼んではいけない。
        // 中身は ResetAllSkills() なので、旧永続スキルどころか
        // ワンタイムストック（ランタイムのみ保持）まで巻き添えで全消しになる。
        //
        // ApplyRunToRuntime は SceneFlowCoordinator / PersistentSceneLoadFlow の
        // シーンロード完了時に毎回通るため、ここで消すと
        // 「上りゲート → ShopScene → 出撃 → 次の層」で必ずストックが失われる。
        // Player は DontDestroyOnLoad で生き残り PlayerSkillRegistry も同じ実体が
        // 使い回されるので、何もしなければストックはそのまま引き継がれる。
        //
        // ストックを空にしてよいのは以下だけ:
        //   - 死亡時: PlayerSkillRegistry.ResetSkillsOnDeath()
        //   - プレイヤー実体の作り直し: PlayerSkillRegistry.Awake()
        // 再現条件の注意: TryApplyActiveSlotToRuntime は HasActiveSlot が false だと
        // 即 return するので、スロット無しのエディタ直 Play では再現しない（ビルド専用に見える）。
    }

    // ------------------------------------------------ 中断セーブ: スキル枠・ドレインホール

    /// <summary>
    /// セーブの内容を反映済みのプレイヤー実体（PlayerSkillRegistry の InstanceID）。0 = まだ無い。
    ///
    /// <para>
    /// Player は DontDestroyOnLoad なので、同じ実体のあいだはランタイムのほうがセーブより新しい。
    /// 反映は「実体が変わった最初の一回」だけにする。シーンロードのたびに戻すと
    /// オートセーブ間隔ぶん古いストックで上書きしてしまう。
    /// </para>
    /// <para>
    /// 逆に、作り直した直後（まだ反映していない空の実体）を撮ると、
    /// セーブ側のスキルを空で上書きして消す。<see cref="CaptureRunSkillState"/> はそれを避ける。
    /// </para>
    /// </summary>
    static int s_skillStateAppliedRegistryId;

    /// <summary>セーブの携行品を渡し終えた ItemBox の InstanceID。0 = まだ。これと違う ItemBox からは撮らない。</summary>
    static int s_inventoryAppliedBoxId;

    /// <summary>セーブの HP を渡し終えたプレイヤー Health の InstanceID。0 = まだ。</summary>
    static int s_healthAppliedId;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSkillStateStatics()
    {
        ResetRuntimeSyncForLoadedSave();
    }

    /// <summary>
    /// セーブを読み直した・新しく作ったときに呼ぶ。「どの実体にセーブを渡したか」を忘れて、
    /// 次にシーンでプレイヤーへ渡すまで、ランタイムからセーブへ書き戻さないようにする。
    /// </summary>
    public static void ResetRuntimeSyncForLoadedSave()
    {
        s_skillStateAppliedRegistryId = 0;
        s_inventoryAppliedBoxId = 0;
        s_healthAppliedId = 0;
    }

    /// <summary>この ItemBox にはセーブの携行品を渡し済みか（撮ってよいか）。</summary>
    public static bool IsItemBoxSyncedWithSave(ItemBox box) =>
        box != null && s_inventoryAppliedBoxId != 0 && box.GetInstanceID() == s_inventoryAppliedBoxId;

    // ------------------------------------------------ HP

    static Health FindPlayerHealth()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return null;

        return player.GetComponentOrNull<Health>() ?? player.GetComponentInChildren<Health>(true);
    }

    /// <summary>
    /// セーブの HP をプレイヤーへ戻す。プレイヤー実体が変わった最初の一回だけ（スキル枠と同じ理由）。
    /// 最大 HP は装備・強化で変わるので、今の最大 HP で頭打ちにする。
    /// </summary>
    static void ApplyPlayerHealth(GameSlotSaveData save)
    {
        Health health = FindPlayerHealth();
        if (health == null)
            return;

        int id = health.GetInstanceID();
        if (id == s_healthAppliedId)
            return;

        s_healthAppliedId = id;

        RunSaveData run = save?.run;
        if (run == null || !run.playerHealthCaptured || health.IsDead)
            return;

        health.SyncMaxHealthFromCombatStatsPublic();
        float ratio = health.HealthRatio01;
        float max = ratio > 0.0001f ? health.CurrentHealth / ratio : 0f;
        if (max <= 0f)
            return;

        float restored = Mathf.Clamp(run.playerHealth, 1f, max);
        health.SetVitality(restored, max);
        Debug.Log("[RunSave] HP を戻しました。" + restored.ToString("F0") + " / " + max.ToString("F0"));
    }

    static void CapturePlayerHealth(RunSaveData run)
    {
        Health health = FindPlayerHealth();
        if (health == null)
            return;

        // まだセーブを渡していない（作り直した直後で満タンの）実体からは撮らない。
        if (health.GetInstanceID() != s_healthAppliedId)
            return;

        // 死んだ瞬間の 0 は書かない（EASY の「やり直す」はファイルを読み直すので、ここで残す意味が無い）。
        if (health.IsDead || health.CurrentHealth <= 0f)
            return;

        run.playerHealth = health.CurrentHealth;
        run.playerHealthCaptured = true;
    }

    /// <summary>PlayerSkillRegistry.Start から呼ぶ。シーンロード側の反映より先にプレイヤーが出来た場合の入口。</summary>
    public static void TryRestoreRunSkillStateToPlayer()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return;

        ApplyRunSkillState(session.ActiveSave);
    }

    static void ApplyRunSkillState(GameSlotSaveData save)
    {
        if (save == null || save.run == null || !save.HasActiveRun)
            return;

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
            return;

        int id = registry.GetInstanceID();
        if (id == s_skillStateAppliedRegistryId)
            return;

        s_skillStateAppliedRegistryId = id;

        RunSkillStateSave state = save.run.skillState;
        if (state == null || !state.captured)
            return;

        if (state.skillIds != null && state.skillIds.Count > 0)
        {
            registry.RestoreRuntimeSkillState(
                state.skillIds,
                state.skillStockCounts,
                state.skillInfiniteFlags,
                state.wheelSelectedIndex,
                state.wheelVisualStep);
        }

        if (state.drainHoleGranted)
            DrainHoleGrantState.RestoreFromSave();

        // 恵みは魔力より前に戻す（「満ちる胃」で上限が上がってから魔力を入れる）
        RunBoons.RestoreFrom(state.runBoonStacks, state.runBoonLastOfferedDepth);
        PlayerMana.Set(state.mana, PlayerMana.Reason.Restore);

        Debug.Log("[RunSave] 中断セーブからスキル枠とドレインホール所持を戻しました。drainHole="
            + state.drainHoleGranted);
    }

    static void CaptureRunSkillState(RunSaveData run)
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
            return; // タイトル等でプレイヤーが居ない。前回の値を残す。

        if (run.skillState == null)
            run.skillState = new RunSkillStateSave();

        RunSkillStateSave state = run.skillState;
        int id = registry.GetInstanceID();
        if (id != s_skillStateAppliedRegistryId)
        {
            // まだセーブを反映していない実体。中身のあるセーブを空で潰さない。
            if (state.captured)
                return;

            s_skillStateAppliedRegistryId = id;
        }

        registry.CaptureRuntimeSkillState(
            state.skillIds,
            state.skillStockCounts,
            state.skillInfiniteFlags,
            out int wheelSelected,
            out int wheelStep);

        state.wheelSelectedIndex = wheelSelected;
        state.wheelVisualStep = wheelStep;
        state.drainHoleGranted = DrainHoleGrantState.IsGranted;
        state.mana = PlayerMana.Current;
        if (state.runBoonStacks == null)
            state.runBoonStacks = new List<int>();
        RunBoons.CaptureTo(state.runBoonStacks);
        state.runBoonLastOfferedDepth = RunBoons.LastOfferedDepth;
        state.captured = true;
    }

    static void ApplyPlayerStaminaUpgrades(GameSlotSaveData save)
    {
        if (save == null)
            return;

        save.MigrateLegacyStaminaPurchases();
        StaminaUpgradeRuntime.ApplyPurchases(
            save.staminaMaxUpgradePurchases,
            save.staminaRegenUpgradePurchases,
            StaminaUpgradeRuntime.ResolveCatalog());
    }

    static void RefreshItemBoxUi()
    {
        if (ItemBoxUI.instance != null)
            ItemBoxUI.instance.RefreshAllSlotsUI();
    }
}
