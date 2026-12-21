using UnityEngine;

/// <summary>
/// ItemBox の左手装備（武器・盾）とプレイヤー見た目・戦闘状態を同期する。
/// LeftHandPosition はエディタで配置したアンカーをそのまま使い、装備時に座標・回転を上書きしない。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-34)]
public class PlayerLeftHandEquipmentSync : MonoBehaviour
{
    [SerializeField] UnitStats unitStats;
    [SerializeField] PlayerCombatFocus combatFocus;
    [Tooltip("手置きの LeftHandPosition。未割当なら子から同名を探す（新規生成はしない）。")]
    [SerializeField] Transform leftHandAttachPoint;
    [SerializeField] Vector3 equippedLeftHandLocalPosition = Vector3.zero;
    [SerializeField] Vector3 equippedLeftHandLocalEuler;
    [Tooltip("LeftHandPosition 以外へ装備するときの localScale")]
    [SerializeField] Vector3 equippedLeftHandLocalScale = new Vector3(0.42f, 0.42f, 0.42f);

    GameObject _spawnedVisual;

    /// <summary>
    /// 前回反映した左手枠の raw 文字列（レア度・個体値込み）。
    /// 素の itemId で覚えると、同じ装備のレア度違いに持ち替えてもステータスが更新されない。
    /// </summary>
    string _lastSyncedSlotRaw = "\0";
    bool _warnedMissingAttachPoint;

    void Awake()
    {
        if (unitStats == null)
            unitStats = GetComponent<UnitStats>();
        if (combatFocus == null)
            combatFocus = GetComponent<PlayerCombatFocus>();

        ResolveLeftHandAttachPointReference();
    }

    void OnEnable()
    {
        ItemBox.EquipmentChanged += SyncLeftHandFromItemBox;
        SyncLeftHandFromItemBox();
    }

    void OnDisable()
    {
        ItemBox.EquipmentChanged -= SyncLeftHandFromItemBox;
    }

    void Start()
    {
        ResolveLeftHandAttachPointReference();
        _lastSyncedSlotRaw = "\0";
        SyncLeftHandFromItemBox();
    }

    public void SyncLeftHandFromItemBox()
    {
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        string itemId = box != null ? box.GetEquippedLeftHandItemId() : "";
        ItemData data = box != null ? box.GetItemData(itemId) : null;

        // レア度・個体値込みの raw で比較する（itemId だけだとレア度違いを取りこぼす）。
        string slotRaw = box != null ? box.GetEquippedSlotRaw(ItemBox.EquipSlotLeftHand) : "";
        if (slotRaw == _lastSyncedSlotRaw)
            return;

        _lastSyncedSlotRaw = slotRaw ?? "";
        ApplyLeftHandItem(data);
    }

    void ApplyLeftHandItem(ItemData item)
    {
        ClearSpawnedVisual();
        ApplyLeftHandStats(item);
        ApplyLeftHandCombatState(item);

        if (item == null || !ItemBox.CanEquipToLeftHand(item))
            return;

        ResolveLeftHandAttachPointReference();
        if (leftHandAttachPoint == null)
        {
            WarnMissingAttachPointOnce();
            return;
        }

        GameObject prefabRoot = WeaponEquipAnchor.ResolveEquipPrefabRoot(item.EquipBodyPrefab);
        if (prefabRoot == null)
            return;

        _spawnedVisual = WeaponEquipAnchor.SpawnHandEquippedVisual(
            prefabRoot,
            leftHandAttachPoint,
            item,
            useWeaponPositionAttachPoint: false,
            equippedLeftHandLocalPosition,
            ResolveEquippedLeftHandLocalEuler(item),
            equippedLeftHandLocalScale,
            null,
            useUniformHandAttachScale: true);
    }

    Vector3 ResolveEquippedLeftHandLocalEuler(ItemData item)
    {
        if (leftHandAttachPoint != null)
            return equippedLeftHandLocalEuler;

        if (item != null && item.weaponPointLocalEuler != Vector3.zero)
            return item.weaponPointLocalEuler;

        return equippedLeftHandLocalEuler;
    }

    void ApplyLeftHandStats(ItemData item)
    {
        if (unitStats == null)
            return;

        float defense = item != null && ItemBox.CanEquipToLeftHand(item)
            ? Mathf.Max(0f, item.weaponDefenseBonus)
            : 0f;
        unitStats.SetShieldEquipmentDefenseBonus(defense);
    }

    void ApplyLeftHandCombatState(ItemData item)
    {
        if (combatFocus == null)
            return;

        bool shieldEquipped = item != null && item.IsShield;
        combatFocus.SetShieldEquipped(shieldEquipped);
        combatFocus.SetShieldGuardAnimationsReady(false);
    }

    void ClearSpawnedVisual()
    {
        if (_spawnedVisual == null)
            return;

        if (Application.isPlaying)
            Destroy(_spawnedVisual);
        else
            DestroyImmediate(_spawnedVisual);
        _spawnedVisual = null;
    }

    void ResolveLeftHandAttachPointReference()
    {
        if (leftHandAttachPoint != null)
            return;

        Transform found = PlayerHandAttachUtility.FindAttachPointOnHand(
            transform,
            PlayerHandAttachUtility.LeftHandBoneName,
            PlayerHandAttachUtility.LeftHandPositionName);
        if (found != null)
            leftHandAttachPoint = found;
    }

    void WarnMissingAttachPointOnce()
    {
        if (_warnedMissingAttachPoint)
            return;

        _warnedMissingAttachPoint = true;
        Debug.LogWarning(
            "[PlayerLeftHandEquipmentSync] LeftHandPosition がありません。hand.L 配下へ手置きし、leftHandAttachPoint に割り当ててください。",
            this);
    }
}
