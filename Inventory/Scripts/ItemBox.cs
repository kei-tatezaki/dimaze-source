using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// 装備・アイテム表示の土台。装備中IDは1つのリストで管理（0=武器, 1=頭, 2=胴, 3=脚, 4=靴, 5=左手, 6=控え武器）。
/// </summary>
public partial class ItemBox : MonoBehaviour
{
    public static ItemBox instance;

    /// <summary>装備スロット（武器・防具）の ID が変わったとき。</summary>
    public static event Action EquipmentChanged;

    /// <summary>インベントリの中身が変わったとき（拾得・移動など）。</summary>
    public static event Action InventoryChanged;

    // Body slots（GetEquippedBodyItemId のインデックスに使用）
    public const int BodySlotHead = 0;
    public const int BodySlotChest = 1;
    public const int BodySlotLegs = 2;
    public const int BodySlotBoots = 3;
    public const int EquipSlotLeftHand = 5;
    public const int EquipSlotShield = EquipSlotLeftHand;

    [Header("装備中アイテム ID")]
    [Tooltip("「今どのアイテムを装備しているか」の状態。0=武器, 1=頭, 2=胴, 3=脚, 4=靴, 5=左手, 6=控え武器。空=未装備。ランタイムで SetEquippedItemId しても可")]
    [SerializeField] private List<string> equippedItemIds = new List<string> { "", "", "", "", "", "", "" };

    [Header("所持アイテム（バックパック）")]
    [Tooltip("バックパック slot 0〜 に対応。空文字は空スロット")]
    [SerializeField] private List<string> inventoryItemIds = new List<string>
    {
        "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", ""
    };

    [Tooltip("Play のたびにインベントリ・装備を空にする（シーン拾いから始める）")]
    [SerializeField] private bool resetInventoryOnEveryPlay = true;

    [Tooltip("OFF かつ reset 無効時のみ: 開始時に装備中アイテムをインベントリへ移す")]
    [SerializeField] private bool moveEquippedItemsToInventoryOnStart = true;

    [Header("アイテムデータ")]
    [Tooltip("全アイテムのマスタ。Data のアセットをここに登録。アイコン・ボディプレハブは各データから参照")]
    [SerializeField] private List<ItemData> itemDataList = new();

    [Header("開始時付与")]
    [Tooltip("resetInventoryOnEveryPlay 後にインベントリへ1個ずつ追加")]
    [SerializeField] private List<ItemData> grantOnPlayStart = new();

    private readonly Dictionary<string, GameObject> _iconById = new();
    private readonly Dictionary<string, GameObject> _bodyById = new();
    private readonly Dictionary<string, ItemData> _dataById = new();
    bool _deferPlaySessionReset;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("[ItemBox] 複数インスタンスがあります。先に存在した方を使用します。", this);
            return;
        }

        instance = this;
        RebuildCaches();
        // シーンに保存されたリストが短い場合（控え武器枠の追加前など）は枠数まで伸ばす
        while (equippedItemIds.Count < EquipSlotCount) equippedItemIds.Add("");
        EnsureInventorySlotCapacity();

        if (resetInventoryOnEveryPlay)
            _deferPlaySessionReset = true;
        else
        {
            InitializeVehicleInventory();
            if (moveEquippedItemsToInventoryOnStart && !RunSaveRuntimeBridge.WantsInventoryRestoreFromSave())
                MoveEquippedToInventoryAndClear();
        }
    }

    void Start()
    {
        if (!_deferPlaySessionReset)
            return;

        _deferPlaySessionReset = false;
        if (!RunSaveRuntimeBridge.WantsInventoryRestoreFromSave())
            ResetForPlaySession();
    }

#if UNITY_EDITOR
    [InitializeOnEnterPlayMode]
    static void ResetItemBoxesWhenEnterPlayMode()
    {
        EditorApplication.delayCall += () =>
        {
            if (!EditorApplication.isPlaying)
                return;

            ItemBox[] boxes = FindObjectsByType<ItemBox>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < boxes.Length; i++)
            {
                ItemBox box = boxes[i];
                if (box != null && box.resetInventoryOnEveryPlay && !RunSaveRuntimeBridge.WantsInventoryRestoreFromSave())
                    box.ResetForPlaySession();
            }
        };
    }
#endif

    /// <summary>シーン内の ItemBox を解決する。Main Canvas 連携済みのインスタンスを優先する。</summary>
    public static ItemBox ResolveInstance()
    {
        ItemBox[] boxes = FindObjectsByType<ItemBox>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        ItemBox best = null;
        int bestScore = -1;
        for (int i = 0; i < boxes.Length; i++)
        {
            int score = ScoreInstance(boxes[i]);
            if (score <= bestScore)
                continue;

            bestScore = score;
            best = boxes[i];
        }

        instance = best;
        return instance;
    }

    static int ScoreInstance(ItemBox box)
    {
        if (box == null)
            return -1;

        int score = 0;
        ItemBoxUI ui = box.GetComponent<ItemBoxUI>();
        if (ui != null)
        {
            if (ui.inventoryPanel != null)
                score += 100;
            if (ui.backPackPanel != null)
                score += 50;
            if (ui.skillPanel != null)
                score += 25;
        }

        if (box.itemDataList != null && box.itemDataList.Count > 0)
            score += 10;

        return score;
    }

    /// <summary>実行のたびに呼ばれる。所持・装備を空にする。</summary>
    public void ResetForPlaySession()
    {
        if (equippedItemIds != null)
        {
            for (int i = 0; i < equippedItemIds.Count; i++)
                equippedItemIds[i] = "";
        }

        if (inventoryItemIds != null)
        {
            for (int i = 0; i < inventoryItemIds.Count; i++)
                inventoryItemIds[i] = "";
        }

        ClearHotbarForRunRestore();

        ClearVehicleRuntimeState();
        BikeVehicleController.ResetAllScenePlacedForPlaySession();

        ApplyGrantOnPlayStart();

        NotifyInventoryChanged();
        NotifyEquipmentChanged();
    }

    void ApplyGrantOnPlayStart()
    {
        if (grantOnPlayStart == null || grantOnPlayStart.Count == 0)
            return;

        for (int i = 0; i < grantOnPlayStart.Count; i++)
        {
            ItemData data = grantOnPlayStart[i];
            if (data == null || string.IsNullOrEmpty(data.itemId))
                continue;

            if (data.IsShield)
            {
                while (equippedItemIds.Count <= EquipSlotLeftHand)
                    equippedItemIds.Add("");
                equippedItemIds[EquipSlotLeftHand] = data.itemId;
                continue;
            }

            if (!TryAddItemToInventory(data.itemId))
                Debug.LogWarning($"[ItemBox] grantOnPlayStart: {data.itemId} を追加できませんでした。");
        }
    }

    /// <summary>空きスロットにアイテムを追加。満杯なら false。</summary>
    public bool CanAddItemToInventory(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        if (GetItemData(itemId) == null)
            return false;

        ItemData data = GetItemData(itemId);
        if (data != null && data.IsVehicle)
            return FindConsecutiveEmptySlots(Mathf.Max(1, data.inventorySlotSize)) >= 0;

        if (CanAddDroppedItemToHotbarFirst(itemId))
            return true;

        if (MagicStoneRules.IsMagicStone(data))
            return CanAddMagicStoneToInventory(itemId);

        if (data.maxStack > 1)
            return CanAddStackableToInventory(itemId, 1, data.maxStack);

        return FindFirstEmptyInventorySlotIndex() >= 0;
    }

    public bool TryAddItemToInventory(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        if (GetItemData(itemId) == null)
        {
            Debug.LogWarning($"[ItemBox] 未登録の itemId: {itemId}");
            return false;
        }

        if (!CanAddItemToInventory(itemId))
        {
            Debug.LogWarning("[ItemBox] インベントリが満杯です。");
            return false;
        }

        ItemData data = GetItemData(itemId);
        if (data != null && data.IsVehicle)
        {
            Debug.LogWarning("[ItemBox] 乗り物は TryAddVehicleToInventory を使ってください。");
            return false;
        }

        if (MagicStoneRules.IsMagicStone(data))
            return TryAddMagicStoneToInventory(itemId);

        if (TryAddDroppedItemToHotbarFirst(itemId))
        {
            TryAutoEquipPickupItem(itemId);
            return true;
        }

        if (data.maxStack > 1)
        {
            if (!TryAddStackableToInventory(itemId, 1, data.maxStack))
                return false;

            TryAutoEquipPickupItem(itemId);
            return true;
        }

        if (inventoryItemIds == null)
            return false;

        for (int i = 0; i < GetUsableInventorySlotLimit(); i++)
        {
            if (!string.IsNullOrEmpty(inventoryItemIds[i]))
                continue;

            inventoryItemIds[i] = itemId;
            NotifyInventoryChanged();
            TryAutoEquipPickupItem(itemId);
            return true;
        }

        Debug.LogWarning("[ItemBox] インベントリが満杯です。");
        return false;
    }

    public int FindInventorySlot(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || inventoryItemIds == null)
            return -1;

        for (int i = 0; i < inventoryItemIds.Count; i++)
        {
            if (GetInventoryItemId(i) == itemId)
                return i;
        }
        return -1;
    }

    void OnValidate()
    {
        RebuildCaches();
    }

    void RebuildCaches()
    {
        _iconById.Clear();
        _bodyById.Clear();
        _dataById.Clear();
        if (itemDataList == null) return;
        var all = new List<ItemData>(itemDataList);
        // 2026-10-18: 後から足したアイテム（魔力ポーションなど）は Resources/ItemDataExtra に置く。
        // ItemBox はブートシーンにあり、そのシーンの一覧を書き換えずに済むようにするため（一覧そのものは触らない）。
        if (Application.isPlaying)
            all.AddRange(Resources.LoadAll<ItemData>("ItemDataExtra"));
        foreach (var data in all)
        {
            if (data == null || string.IsNullOrEmpty(data.itemId)) continue;
            if (!_dataById.ContainsKey(data.itemId)) _dataById[data.itemId] = data;
            if (data.iconPrefab != null && !_iconById.ContainsKey(data.itemId))
                _iconById[data.itemId] = data.iconPrefab;
            GameObject equipVisual = data.EquipBodyPrefab;
            if (equipVisual != null && !_bodyById.ContainsKey(data.itemId))
                _bodyById[data.itemId] = equipVisual;
        }
    }

    public string GetEquippedWeaponItemId() => GetEquippedItemId(0);

    public static bool CanEquipToLeftHand(ItemData data) =>
        data != null && (data.IsWeapon || data.IsShield);

    public string GetEquippedLeftHandItemId() => GetEquippedItemId(EquipSlotLeftHand);

    public string GetEquippedShieldItemId()
    {
        string id = GetEquippedLeftHandItemId();
        if (string.IsNullOrEmpty(id))
            return "";

        ItemData data = GetItemData(id);
        return data != null && data.IsShield ? id : "";
    }

    public int InventorySlotCount => inventoryItemIds != null ? inventoryItemIds.Count : 0;

    /// <summary>実際に使えるバックパックの枠数。ギルドで買った枠 + 聖域の物置の効果（backpack_slots）。</summary>
    public int GetUnlockedInventorySlotCount() =>
        Mathf.Clamp(
            GetPurchasedInventorySlotCount() + SanctumEffects.GetInt("backpack_slots"),
            GameSlotSaveData.DefaultInventorySlots,
            GameSlotSaveData.MaxInventorySlots);

    /// <summary>ギルドで買った分だけの枠数（聖域の加算を含まない。購入の段階判定用）。</summary>
    public int GetPurchasedInventorySlotCount()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session != null && session.HasActiveSlot && session.ActiveSave != null)
        {
            return Mathf.Clamp(
                session.ActiveSave.unlockedInventorySlots,
                GameSlotSaveData.DefaultInventorySlots,
                GameSlotSaveData.MaxInventorySlots);
        }

        return GameSlotSaveData.DefaultInventorySlots;
    }

    public int GetUnlockedHotbarSlotCount()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session != null && session.HasActiveSlot && session.ActiveSave != null)
        {
            return Mathf.Clamp(
                session.ActiveSave.unlockedHotbarSlots,
                GameSlotSaveData.DefaultHotbarSlots,
                GameSlotSaveData.MaxHotbarSlots);
        }

        return GameSlotSaveData.DefaultHotbarSlots;
    }

    public bool IsInventorySlotUnlocked(int backpackSlotIndex) =>
        backpackSlotIndex >= 0 && backpackSlotIndex < GetUnlockedInventorySlotCount();

    public bool IsExpandedInventorySlot(int backpackSlotIndex) =>
        backpackSlotIndex >= GameSlotSaveData.DefaultInventorySlots
        && backpackSlotIndex < GetUnlockedInventorySlotCount();

    int GetUsableInventorySlotLimit()
    {
        if (inventoryItemIds == null)
            return 0;

        return Mathf.Min(inventoryItemIds.Count, GetUnlockedInventorySlotCount());
    }

    public void NotifyEquipmentChangedPublic() => NotifyEquipmentChanged();

    public void NotifyInventoryChangedPublic() => NotifyInventoryChanged();

    /// <summary>GL-7: RunSave 復元前に所持・装備を空にする。</summary>
    public void ClearAllCarryForRunRestore()
    {
        if (equippedItemIds != null)
        {
            for (int i = 0; i < equippedItemIds.Count; i++)
                equippedItemIds[i] = "";
        }

        if (inventoryItemIds != null)
        {
            for (int i = 0; i < inventoryItemIds.Count; i++)
                inventoryItemIds[i] = "";
        }

        ClearHotbarForRunRestore();

        ClearVehicleRuntimeState();
        BikeVehicleController.ResetAllScenePlacedForPlaySession();
    }

    public void InitializeVehicleInventoryAfterRunRestore() => InitializeVehicleInventory();

    public string GetInventoryItemId(int backpackSlotIndex) =>
        GetItemIdFromRaw(GetInventorySlotRaw(backpackSlotIndex));

    public void SetInventoryItemId(int slotIndex, string itemId)
    {
        if (slotIndex < 0 || inventoryItemIds == null) return;
        while (inventoryItemIds.Count <= slotIndex) inventoryItemIds.Add("");
        inventoryItemIds[slotIndex] = itemId ?? "";
    }

    public bool ClearInventorySlot(int slotIndex)
    {
        if (slotIndex < 0 || inventoryItemIds == null || slotIndex >= inventoryItemIds.Count)
            return false;

        string raw = GetInventorySlotRaw(slotIndex);
        if (string.IsNullOrEmpty(raw))
            return false;

        if (VehicleSlotCodec.TryParseInstanceId(raw, out string instanceId))
        {
            int primary = FindPrimarySlotForInstance(instanceId);
            if (primary < 0)
                return false;

            VehicleInstanceData instance = GetVehicleInstance(instanceId);
            ItemData data = instance != null ? GetItemData(instance.itemId) : null;
            int span = data != null ? Mathf.Max(1, data.inventorySlotSize) : 1;
            _vehicleInstances.Remove(instanceId);
            ClearVehicleSlots(primary, span);
            SyncVehicleInstanceEntriesFromRuntime();
            NotifyVehicleInstancesChanged();
            NotifyInventoryChanged();
            return true;
        }

        inventoryItemIds[slotIndex] = "";
        NotifyInventoryChanged();
        return true;
    }

    public bool MoveInventoryItem(int fromSlot, int toSlot) =>
        MoveBackpackItem(fromSlot, toSlot);

    public bool MoveBackpackItem(int fromSlot, int toSlot)
    {
        if (fromSlot < 0 || toSlot < 0 || fromSlot == toSlot) return false;
        if (inventoryItemIds == null) return false;
        if (!IsInventorySlotUnlocked(fromSlot) || !IsInventorySlotUnlocked(toSlot))
            return false;
        if (!CanMoveBackpackItem(fromSlot, toSlot))
            return false;
        while (inventoryItemIds.Count <= fromSlot) inventoryItemIds.Add("");
        while (inventoryItemIds.Count <= toSlot) inventoryItemIds.Add("");
        (inventoryItemIds[fromSlot], inventoryItemIds[toSlot]) = (inventoryItemIds[toSlot], inventoryItemIds[fromSlot]);
        NotifyInventoryChanged();
        return true;
    }

    public bool EquipWeaponFromInventory(int uiSlotIndex)
    {
        if (uiSlotIndex < 0) return false;
        // raw のまま装備枠へ移す。これで装備中もレア度が保持される。
        var raw = GetUiSlotRaw(uiSlotIndex);
        var id = GetItemIdFromRaw(raw);
        if (string.IsNullOrEmpty(id)) return false;
        var data = GetItemData(id);
        if (data == null || !data.IsWeapon) return false;

        var prevRaw = GetEquippedSlotRaw(0);
        while (equippedItemIds.Count <= 0) equippedItemIds.Add("");
        equippedItemIds[0] = raw;
        SetUiSlotRaw(uiSlotIndex, "");
        if (!string.IsNullOrEmpty(prevRaw))
        {
            // 控えが空いていれば、持っていた武器はバッグではなく控えへ回す（すぐ持ち替えられるように）。
            if (string.IsNullOrEmpty(GetEquippedSlotRaw(EquipSlotWeaponReserve)))
            {
                EnsureEquipCapacity(EquipSlotWeaponReserve);
                equippedItemIds[EquipSlotWeaponReserve] = prevRaw;
            }
            else
                AddRawToInventoryFirstEmpty(prevRaw);
        }
        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    public int FindUiSlotForItemId(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return -1;

        for (int i = 0; i < ItemBoxUiSlots.UiCount; i++)
        {
            if (!IsUiSlotUnlocked(i))
                continue;

            if (string.Equals(GetUiSlotItemId(i), itemId, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    /// <summary>武器枠が空なら、インベントリ内の該当武器を自動装備する。</summary>
    public bool TryAutoEquipWeaponIfEmpty(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !string.IsNullOrEmpty(GetEquippedWeaponItemId()))
            return false;

        ItemData data = GetItemData(itemId);
        if (data == null || !data.IsWeapon)
            return false;

        int uiSlot = FindUiSlotForItemId(itemId);
        return uiSlot >= 0 && EquipWeaponFromInventory(uiSlot);
    }

    /// <summary>左手枠が空なら、インベントリ内の該当盾/武器を自動装備する。</summary>
    public bool TryAutoEquipLeftHandIfEmpty(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !string.IsNullOrEmpty(GetEquippedLeftHandItemId()))
            return false;

        ItemData data = GetItemData(itemId);
        if (!CanEquipToLeftHand(data))
            return false;

        int uiSlot = FindUiSlotForItemId(itemId);
        return uiSlot >= 0 && EquipLeftHandFromInventory(uiSlot);
    }

    void TryAutoEquipPickupItem(string itemId)
    {
        ItemData data = GetItemData(itemId);
        if (data == null)
            return;

        if (data.IsWeapon)
        {
            // 手が空いていれば手へ、埋まっていれば控えが空いているときだけ控えへ。
            if (!TryAutoEquipWeaponIfEmpty(itemId))
                TryAutoEquipReserveWeaponIfEmpty(itemId);
        }
        else if (data.IsShield)
            TryAutoEquipLeftHandIfEmpty(itemId);
        // Soul の部位自動装備は廃止（データ資産 ItemData/SoulData は残す）
    }

    /// <summary>魂の部位自動装備は廃止。互換のため残すが常に false。</summary>
    public bool TryAutoEquipSoulIfEmpty(string itemId) => false;

    public bool CanEquipToBodySlot(string itemId, int bodySlotIndex)
    {
        if (string.IsNullOrEmpty(itemId)) return true;
        var data = GetItemData(itemId);
        if (data == null) return false;

        // 魂は部位装備不可（ドラッグ／装備 UI 停止）。通常防具のみ。
        if (data.itemCategory == ItemCategory.Soul)
            return false;

        ItemCategory expected = bodySlotIndex switch
        {
            BodySlotHead => ItemCategory.Head,
            BodySlotChest => ItemCategory.Chest,
            BodySlotLegs => ItemCategory.Legs,
            BodySlotBoots => ItemCategory.Boots,
            _ => ItemCategory.None,
        };
        return data.itemCategory == expected;
    }

    public bool SwapBodySlots(int sourceBodyIndex, int targetBodyIndex)
    {
        var sourceEquipIndex = sourceBodyIndex + 1;
        var targetEquipIndex = targetBodyIndex + 1;

        var sourceId = GetEquippedItemId(sourceEquipIndex);
        var targetId = GetEquippedItemId(targetEquipIndex);

        if (!CanEquipToBodySlot(sourceId, targetBodyIndex)) return false;
        if (!CanEquipToBodySlot(targetId, sourceBodyIndex)) return false;

        equippedItemIds[sourceEquipIndex] = targetId;
        equippedItemIds[targetEquipIndex] = sourceId;

        NotifyEquipmentChanged();
        return true;
    }

    public bool EquipBodyFromInventory(int uiSlotIndex, int bodySlotIndex)
    {
        if (uiSlotIndex < 0) return false;
        var id = GetUiSlotItemId(uiSlotIndex);
        if (string.IsNullOrEmpty(id)) return false;
        
        if (!CanEquipToBodySlot(id, bodySlotIndex)) return false;

        var equipIndex = bodySlotIndex + 1;
        var prev = GetEquippedItemId(equipIndex);
        equippedItemIds[equipIndex] = id;
        SetUiSlotRaw(uiSlotIndex, "");
        if (!string.IsNullOrEmpty(prev))
            AddToInventoryFirstEmpty(prev);
        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    public bool UnequipWeaponToInventory(int toInventorySlot)
    {
        var raw = GetEquippedSlotRaw(0);
        if (string.IsNullOrEmpty(raw)) return false;
        if (!PlaceRawIntoInventory(raw, toInventorySlot)) return false;
        equippedItemIds[0] = "";
        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    public bool EquipLeftHandFromInventory(int uiSlotIndex)
    {
        if (uiSlotIndex < 0)
            return false;

        string raw = GetUiSlotRaw(uiSlotIndex);
        string id = GetItemIdFromRaw(raw);
        if (string.IsNullOrEmpty(id))
            return false;

        ItemData data = GetItemData(id);
        if (!CanEquipToLeftHand(data))
            return false;

        string prevRaw = GetEquippedSlotRaw(EquipSlotLeftHand);
        while (equippedItemIds.Count <= EquipSlotLeftHand)
            equippedItemIds.Add("");
        equippedItemIds[EquipSlotLeftHand] = raw;
        SetUiSlotRaw(uiSlotIndex, "");
        if (!string.IsNullOrEmpty(prevRaw))
            AddRawToInventoryFirstEmpty(prevRaw);
        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    public bool EquipShieldFromInventory(int uiSlotIndex)
    {
        if (uiSlotIndex < 0)
            return false;

        string id = GetUiSlotItemId(uiSlotIndex);
        if (string.IsNullOrEmpty(id))
            return false;

        ItemData data = GetItemData(id);
        if (data == null || !data.IsShield)
            return false;

        return EquipLeftHandFromInventory(uiSlotIndex);
    }

    public bool UnequipLeftHandToInventory(int toInventorySlot)
    {
        string raw = GetEquippedSlotRaw(EquipSlotLeftHand);
        if (string.IsNullOrEmpty(raw))
            return false;
        if (!PlaceRawIntoInventory(raw, toInventorySlot))
            return false;
        equippedItemIds[EquipSlotLeftHand] = "";
        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    public bool UnequipShieldToInventory(int toInventorySlot) => UnequipLeftHandToInventory(toInventorySlot);

    public bool UnequipBodyToInventory(int bodySlotIndex, int toInventorySlot)
    {
        var equipIndex = bodySlotIndex + 1;
        var id = GetEquippedItemId(equipIndex);
        if (string.IsNullOrEmpty(id)) return false;
        if (!PlaceIntoInventory(id, toInventorySlot)) return false;
        equippedItemIds[equipIndex] = "";
        NotifyInventoryChanged();
        NotifyEquipmentChanged();
        return true;
    }

    public string GetEquippedBodyItemId(int bodySlotIndex)
    {
        if (bodySlotIndex < 0 || bodySlotIndex > 3) return "";
        return GetEquippedItemId(bodySlotIndex + 1); // 1=頭, 2=胴, 3=脚, 4=靴
    }

    /// <summary> 装備スロット 0=武器, 1=頭, 2=胴, 3=脚, 4=靴 </summary>
    public string GetEquippedItemId(int slotIndex)
    {
        if (slotIndex < 0 || equippedItemIds == null || slotIndex >= equippedItemIds.Count) return "";
        // レア度付き raw（wr:...）で保存されている場合があるので、必ず素の itemId へ戻す。
        return GetItemIdFromRaw(equippedItemIds[slotIndex] ?? "");
    }

    /// <summary> 装備を設定（ランタイム用）。slotIndex は 0=武器, 1=頭, 2=胴, 3=脚, 4=靴, 5=左手, 6=控え武器 </summary>
    public void SetEquippedItemId(int slotIndex, string itemId)
    {
        if (equippedItemIds == null || slotIndex < 0) return;
        while (equippedItemIds.Count <= slotIndex) equippedItemIds.Add("");
        equippedItemIds[slotIndex] = itemId ?? "";
    }

    public GameObject GetIconPrefab(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return _iconById.TryGetValue(id, out var p) ? p : null;
    }

    public GameObject GetBodyPrefab(int bodySlotIndex, string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return _bodyById.TryGetValue(id, out var p) ? p : null;
    }

    /// <summary>ItemBox に登録された ItemData を列挙（ギルドショップ等）。</summary>
    public void CollectRegisteredItemData(List<ItemData> dst)
    {
        if (dst == null || itemDataList == null)
            return;

        for (int i = 0; i < itemDataList.Count; i++)
        {
            ItemData data = itemDataList[i];
            if (data != null)
                dst.Add(data);
        }
    }

    void OnDestroy()
    {
        if (Application.isPlaying && instance == this)
            TryFlushDungeonInventoryToSave();
    }

    static void TryFlushDungeonInventoryToSave()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return;

        RunSaveData run = session.ActiveSave?.run;
        if (run == null || run.phase != RunPhase.InDungeon)
            return;

        session.FlushActiveSlot();
    }

    /// <summary>ItemBox に登録済みの ItemData 一覧（DropItem 解決などに利用）。</summary>
    public IReadOnlyList<ItemData> GetRegisteredItemDataList()
    {
        if (itemDataList == null)
            return System.Array.Empty<ItemData>();

        return itemDataList;
    }

    /// <summary>DropItem 等の itemData 参照を itemDataList に不足分だけ追加する。</summary>
    public bool EnsureItemDataRegistered(ItemData data)
    {
        if (data == null || string.IsNullOrEmpty(data.itemId))
            return false;

        EnsureCachesBuilt();
        if (_dataById.ContainsKey(data.itemId))
            return true;

        if (itemDataList == null)
            itemDataList = new List<ItemData>();

        itemDataList.Add(data);
        RebuildCaches();
        return true;
    }

    /// <summary> アイテムIDからデータアセットを取得（表示名・アイコンSprite等に利用） </summary>
    public ItemData GetItemData(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        EnsureCachesBuilt();
        if (_dataById.TryGetValue(id, out var d)) return d;
        // スロットの生の値（魔石 "ms:id:lv:n"・スタック）が来ても引けるようにする。
        // 来ないと、ホットバーに入った魔石のアイコンが出なかった。
        if (MagicStoneSlotCodec.TryParse(id, out string msId, out _, out _) && msId != id)
            return _dataById.TryGetValue(msId, out d) ? d : null;
        if (ItemStackCodec.TryParse(id, out string stackId, out _) && stackId != id)
            return _dataById.TryGetValue(stackId, out d) ? d : null;
        return null;
    }

    void EnsureCachesBuilt()
    {
        if (_dataById.Count == 0 && itemDataList != null && itemDataList.Count > 0)
            RebuildCaches();
    }

    /// <summary> アイテムIDからUI表示用Spriteを取得（3D モデルベイク優先、無ければ icon） </summary>
    public Sprite GetItemIconSprite(string id)
    {
        var data = GetItemData(id);
        if (data == null) return null;
        return data.ResolveRuntimeIconSprite(id);
    }

    void MoveEquippedToInventoryAndClear()
    {
        if (equippedItemIds == null || inventoryItemIds == null) return;
        for (int i = 0; i < equippedItemIds.Count; i++)
        {
            var id = equippedItemIds[i];
            if (string.IsNullOrEmpty(id)) continue;
            AddToInventoryFirstEmpty(id);
            equippedItemIds[i] = "";
        }
    }

    void AddToInventoryFirstEmpty(string id)
    {
        if (TryAddItemToInventory(id))
            return;
    }

    static void NotifyInventoryChanged() => InventoryChanged?.Invoke();

    bool PlaceIntoInventory(string id, int toSlot)
    {
        if (string.IsNullOrEmpty(id) || inventoryItemIds == null || toSlot < 0) return false;
        if (!IsInventorySlotUnlocked(toSlot)) return false;
        while (inventoryItemIds.Count <= toSlot) inventoryItemIds.Add("");
        if (!string.IsNullOrEmpty(inventoryItemIds[toSlot])) return false;
        inventoryItemIds[toSlot] = id;
        NotifyInventoryChanged();
        return true;
    }

    static void NotifyEquipmentChanged() => EquipmentChanged?.Invoke();
}
