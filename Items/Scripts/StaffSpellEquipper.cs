using UnityEngine;

/// <summary>
/// 装備している杖（ItemData.staffSpellPrefab）から呪文モジュールを生やす。
///
/// 設計の要点:
///   - 呪文は敵プレハブではなく「杖アイテム」に属する。杖を持ち替えれば呪文も変わる。
///   - 吸収の強奪対応（attackId → PlayerSkillDefinition）も杖が持ち込む。
///     これで「その杖を持ったウィザードの呪文を吸収すると、その杖の呪文を奪える」が
///     データ側だけで完結する。
///   - WizardCombatAI より先に走る必要がある（あちらは Awake で呪文モジュールを収集するため）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-60)]
public sealed class StaffSpellEquipper : MonoBehaviour
{
    [Header("参照（空なら自動取得）")]
    [Tooltip("装備中の杖を取得する先。空なら同じ GameObject から探す。")]
    [SerializeField] EnemyEquipmentSync equipmentSync;
    [Tooltip("強奪テーブル。空なら同じ GameObject から探す。")]
    [SerializeField] EnemySkillRewardOnDeath skillReward;

    [Header("直接指定（EnemyEquipmentSync を使わない場合）")]
    [Tooltip("装備システムを通さずに杖を固定したいときに設定する。")]
    [SerializeField] ItemData staffOverride;

    [Header("生成先")]
    [Tooltip("呪文モジュールを生やす親。空なら自身。")]
    [SerializeField] Transform spellModuleParent;

    GameObject _spawnedModule;
    string _registeredAttackId;

    /// <summary>いま効いている杖。staffOverride が優先。</summary>
    public ItemData EquippedStaff
    {
        get
        {
            if (staffOverride != null)
                return staffOverride;

            EnsureReferences();
            return equipmentSync != null ? equipmentSync.EquippedWeapon : null;
        }
    }

    /// <summary>
    /// 参照を遅延解決する。Awake の実行順に依存させないため、
    /// プロパティからも ApplyStaffSpell からも通す。
    /// </summary>
    void EnsureReferences()
    {
        if (equipmentSync == null)
            equipmentSync = this.GetComponentOrNull<EnemyEquipmentSync>() ?? GetComponentInChildren<EnemyEquipmentSync>(true);
        if (skillReward == null)
            skillReward = this.GetComponentOrNull<EnemySkillRewardOnDeath>() ?? GetComponentInChildren<EnemySkillRewardOnDeath>(true);
    }

    void Awake() => ApplyStaffSpell();

    /// <summary>杖を持ち替えたときに外から呼ぶ。</summary>
    public void ApplyStaffSpell()
    {
        EnsureReferences();
        ClearSpawnedModule();

        ItemData staff = EquippedStaff;
        if (staff == null || !staff.IsSpellStaff)
            return;

        Transform parent = spellModuleParent != null ? spellModuleParent : transform;
        _spawnedModule = Instantiate(staff.staffSpellPrefab, parent);
        _spawnedModule.name = staff.staffSpellPrefab.name;
        _spawnedModule.transform.localPosition = Vector3.zero;
        _spawnedModule.transform.localRotation = Quaternion.identity;

        WizardAttackBase spell = _spawnedModule.GetComponentOrNull<WizardAttackBase>()
            ?? _spawnedModule.GetComponentInChildren<WizardAttackBase>(true);

        if (spell == null)
        {
            Debug.LogWarning(
                "[StaffSpellEquipper] " + staff.itemId + " の staffSpellPrefab に WizardAttackBase がありません。",
                this);
            return;
        }

        // 吸収の強奪対応を、この杖の呪文として登録する。
        if (skillReward != null && staff.staffStealSkill != null)
        {
            skillReward.RegisterStealSkill(spell.AttackId, staff.staffStealSkill);
            _registeredAttackId = spell.AttackId;
        }
    }

    void ClearSpawnedModule()
    {
        if (skillReward != null && !string.IsNullOrEmpty(_registeredAttackId))
        {
            skillReward.UnregisterStealSkill(_registeredAttackId);
            _registeredAttackId = null;
        }

        if (_spawnedModule == null)
            return;

        if (Application.isPlaying)
            Destroy(_spawnedModule);
        else
            DestroyImmediate(_spawnedModule);

        _spawnedModule = null;
    }

    void OnDestroy() => ClearSpawnedModule();
}
