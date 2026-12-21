using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class SoulEquipmentManager : MonoBehaviour
{
    [Tooltip("テスト装備用のキー")]
    [SerializeField] Key testKey = Key.N;
    
    [Tooltip("テスト装備したいソウルデータ（ScriptableObject）")]
    [SerializeField] SoulData testSoulData;

    class EquippedPartInfo
    {
        public GameObject instance;
        public SoulEquipmentPart partData;
        public Transform targetBone;
        public int slotIndex;
    }
    
    // 0: Head, 1: Chest, 2: Arms, 3: Waist
    List<EquippedPartInfo>[] currentEquipmentsBySlot = new List<EquippedPartInfo>[4]
    {
        new List<EquippedPartInfo>(),
        new List<EquippedPartInfo>(),
        new List<EquippedPartInfo>(),
        new List<EquippedPartInfo>()
    };
    SoulData[] equippedSouls = new SoulData[4];

    Animator animator;
    bool _handlingEquipment;

    void Awake()
    {
        animator = GetComponentInChildren<Animator>();
    }

    void OnEnable()
    {
        ItemBox.EquipmentChanged += OnEquipmentChanged;
    }

    void OnDisable()
    {
        ItemBox.EquipmentChanged -= OnEquipmentChanged;
    }

    void Start()
    {
        OnEquipmentChanged(); // 初期化時に同期
    }

    void OnEquipmentChanged()
    {
        if (_handlingEquipment || ItemBox.instance == null)
            return;

        _handlingEquipment = true;
        try
        {
            bool strippedAnySoul = false;
            for (int i = 0; i < 4; i++)
            {
                // ItemBoxの装備枠は0=武器、1=頭、2=胴、3=脚、4=靴
                // Soul枠は0=頭、1=胴、2=腕、3=腰
                int equipIndex = i + 1;
                var itemId = ItemBox.instance.GetEquippedItemId(equipIndex);

                if (string.IsNullOrEmpty(itemId))
                {
                    if (equippedSouls[i] != null) UnequipSlot(i);
                    continue;
                }

                var itemData = ItemBox.instance.GetItemData(itemId);
                // 魂の部位装備は廃止。枠に残っていれば見た目を外し、インベントリへ戻す。
                if (itemData != null && itemData.itemCategory == ItemCategory.Soul)
                {
                    if (equippedSouls[i] != null) UnequipSlot(i);
                    int emptySlot = ItemBox.instance.FindFirstEmptyInventorySlotIndex();
                    if (emptySlot >= 0 && ItemBox.instance.UnequipBodyToInventory(i, emptySlot))
                        strippedAnySoul = true;
                    else
                    {
                        ItemBox.instance.SetEquippedItemId(equipIndex, "");
                        strippedAnySoul = true;
                    }
                    continue;
                }

                if (equippedSouls[i] != null) UnequipSlot(i);
            }

            if (strippedAnySoul)
            {
                ItemBox.instance.NotifyInventoryChangedPublic();
                ItemBox.instance.NotifyEquipmentChangedPublic();
                ItemBoxUI.instance?.RefreshAllSlotsUI();
            }
        }
        finally
        {
            _handlingEquipment = false;
        }
    }

    void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // テスト用の一括装備/解除キー（製品ビルドでは読まない）
        if (Keyboard.current != null && Keyboard.current[testKey].wasPressedThisFrame)
        {
            ToggleTestEquipment();
        }
#endif
    }

    void ToggleTestEquipment()
    {
        bool hasAny = false;
        for (int i = 0; i < 4; i++)
        {
            if (equippedSouls[i] != null || currentEquipmentsBySlot[i].Count > 0)
                hasAny = true;
        }

        if (hasAny)
        {
            // 全て外す
            for (int i = 0; i < 4; i++)
            {
                UnequipSlot(i);
            }
            Debug.Log("[SoulEquipment] 全てのソウル装備を外しました");
            return;
        }

        if (testSoulData == null)
        {
            Debug.LogWarning("[SoulEquipment] テスト用のSoulDataがセットされていません！");
            return;
        }

        if (animator == null)
        {
            Debug.LogWarning("[SoulEquipment] Animatorが見つからないため、ボーンを取得できません。");
            return;
        }

        EquipSoulToSlot(0, testSoulData);
        EquipSoulToSlot(1, testSoulData);
        EquipSoulToSlot(2, testSoulData);
        EquipSoulToSlot(3, testSoulData);

        Debug.Log($"[SoulEquipment] {testSoulData.soulName} の全部位をテスト装備しました！");
    }

    public void EquipSoulToSlot(int slotIndex, SoulData soul)
    {
        UnequipSlot(slotIndex);
        if (soul == null) return;
        
        equippedSouls[slotIndex] = soul;
        SoulEquipSocket[] sockets = GetComponentsInChildren<SoulEquipSocket>();

        switch (slotIndex)
        {
            case 0:
                TryEquipParts(soul.headParts, sockets, "Head", slotIndex);
                break;
            case 1:
                TryEquipParts(soul.chestParts, sockets, "Chest", slotIndex);
                break;
            case 2:
                TryEquipParts(soul.armParts, sockets, "Arm", slotIndex);
                break;
            case 3:
                TryEquipParts(soul.waistParts, sockets, "Waist", slotIndex);
                break;
        }
    }

    public void UnequipSlot(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= 4) return;
        
        foreach (var eq in currentEquipmentsBySlot[slotIndex])
        {
            if (eq != null && eq.instance != null) Destroy(eq.instance);
        }
        currentEquipmentsBySlot[slotIndex].Clear();
        equippedSouls[slotIndex] = null;
    }

    public SoulData GetEquippedSoul(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= 4) return null;
        return equippedSouls[slotIndex];
    }

    Transform GetSocket(SoulEquipSocket[] sockets, SoulEquipSlot slotType)
    {
        foreach (var s in sockets)
        {
            if (s.slot == slotType) return s.transform;
        }
        return null;
    }

    void TryEquipParts(SoulEquipmentPart[] parts, SoulEquipSocket[] allSockets, string slotName, int slotIndex)
    {
        if (parts == null || parts.Length == 0) return;

        foreach (var part in parts)
        {
            if (part == null || !part.isEnabled || part.visualPrefab == null) continue;

            Transform socketTransform = GetSocket(allSockets, part.targetSocket);
            if (socketTransform == null)
            {
                Debug.LogWarning($"[SoulEquipment] {slotName}枠のパーツを生成しようとしましたが、指定されたソケット({part.targetSocket})がプレイヤー内に見つかりません。");
                continue;
            }

            TryEquipPart(part, socketTransform, slotIndex);
        }
    }

    void TryEquipPart(SoulEquipmentPart part, Transform targetBone, int slotIndex)
    {
        if (part == null || !part.isEnabled || part.visualPrefab == null || targetBone == null)
            return;

        GameObject instance = Instantiate(part.visualPrefab, targetBone);

        // WeaponEquipAnchor と同じように、親ボーンの不均一なスケールを打ち消す
        instance.transform.localPosition = part.localPositionOffset;
        instance.transform.localRotation = Quaternion.Euler(part.localRotationOffset);
        instance.transform.localScale = part.visualScale;

        currentEquipmentsBySlot[slotIndex].Add(new EquippedPartInfo 
        { 
            instance = instance, 
            partData = part, 
            targetBone = targetBone,
            slotIndex = slotIndex
        });
    }

#if UNITY_EDITOR
    [ContextMenu("★ 今の見た目(Transform)をデータに上書き保存 ★")]
    void SaveCurrentTransformsToData()
    {
        bool hasAny = false;
        for (int i = 0; i < 4; i++)
        {
            if (equippedSouls[i] != null || currentEquipmentsBySlot[i].Count > 0)
                hasAny = true;
        }

        if (testSoulData == null || !hasAny)
        {
            Debug.LogWarning("[SoulEquipment] 保存するデータがないか、装備テストが行われていません。");
            return;
        }

        for (int i = 0; i < 4; i++)
        {
            foreach (var eq in currentEquipmentsBySlot[i])
            {
                if (eq.instance == null || eq.partData == null || eq.targetBone == null) continue;

                // 位置と回転を上書き
                eq.partData.localPositionOffset = eq.instance.transform.localPosition;
                eq.partData.localRotationOffset = UnityEditor.TransformUtils.GetInspectorRotation(eq.instance.transform);
                eq.partData.visualScale = eq.instance.transform.localScale;
            }
        }

        // アセットに変更を通知して保存対象にする
        UnityEditor.EditorUtility.SetDirty(testSoulData);
        Debug.Log($"[SoulEquipment] {testSoulData.soulName} の位置・回転・スケールを上書き保存しました！");
    }
#endif
}
