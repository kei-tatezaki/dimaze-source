using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤーがアイテムボックス等で振り分けるステータスポイント。最終値は <see cref="UnitStats"/> の Runtime Bonus に反映される。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-15)]
public class PlayerAllocatableStats : MonoBehaviour
{
    [Serializable]
    public class Allocation
    {
        public string statId;
        public int points;
    }

    public static PlayerAllocatableStats Instance { get; private set; }

    public static event Action<PlayerAllocatableStats> InstanceReady;
    public event Action StatsChanged;

    [SerializeField] PlayerStatCatalog catalog;
    [SerializeField] UnitStats unitStats;
    [SerializeField] SimplePlayerController locomotion;
    [SerializeField] Health health;
    [SerializeField] PlayerLocomotionStamina locomotionStamina;

    [Header("ポイント")]
    [SerializeField, Min(0)] int unspentStatPoints = 0;
    [SerializeField] bool grantOnePointPerLevelUp = true;

    [SerializeField] List<Allocation> allocations = new();

    public int UnspentStatPoints => unspentStatPoints;
    public PlayerStatCatalog Catalog => catalog;
    public UnitStats UnitStats => unitStats;

    void Awake()
    {
        if (!gameObject.CompareTag("Player"))
        {
            enabled = false;
            return;
        }

        if (Instance != null && Instance != this)
            Debug.LogWarning("[PlayerAllocatableStats] 複数インスタンスがあります。", this);
        else
        {
            Instance = this;
            InstanceReady?.Invoke(this);
        }

        if (unitStats == null)
            unitStats = GetComponent<UnitStats>();
        if (locomotion == null)
            locomotion = GetComponent<SimplePlayerController>();
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
        if (locomotionStamina == null)
            locomotionStamina = this.GetComponentOrNull<PlayerLocomotionStamina>()
                ?? GetComponentInChildren<PlayerLocomotionStamina>(true);

        RebuildUnitStatsBonuses();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void OnEnable()
    {
        // プレイヤーのレベル機能は廃止。
    }

    void OnDisable()
    {
        // プレイヤーのレベル機能は廃止。
    }


    public int GetAllocatedPoints(string statId)
    {
        if (string.IsNullOrEmpty(statId) || allocations == null)
            return 0;

        for (int i = 0; i < allocations.Count; i++)
        {
            Allocation a = allocations[i];
            if (a != null && string.Equals(a.statId, statId, StringComparison.OrdinalIgnoreCase))
                return Mathf.Max(0, a.points);
        }

        return 0;
    }

    public bool TryAllocate(string statId)
    {
        if (unspentStatPoints <= 0 || catalog == null)
            return false;

        PlayerStatCatalog.Entry def = catalog.Find(statId);
        if (def == null)
            return false;

        int current = GetAllocatedPoints(statId);
        if (def.maxAllocatedPoints > 0 && current >= def.maxAllocatedPoints)
            return false;

        SetAllocatedPoints(statId, current + 1);
        unspentStatPoints--;
        RebuildUnitStatsBonuses();
        NotifyChanged();
        return true;
    }

    public bool TryDeallocate(string statId)
    {
        int current = GetAllocatedPoints(statId);
        if (current <= 0)
            return false;

        SetAllocatedPoints(statId, current - 1);
        unspentStatPoints++;
        RebuildUnitStatsBonuses();
        NotifyChanged();
        return true;
    }

    public float GetCurrentStatValue(PlayerStatCatalog.Entry def)
    {
        if (def == null || unitStats == null)
            return 0f;

        return def.applyTarget switch
        {
            PlayerStatApplyTarget.Attack => unitStats.Attack,
            PlayerStatApplyTarget.MoveSpeed => unitStats.MoveSpeed,
            PlayerStatApplyTarget.Defense => unitStats.Defense,
            PlayerStatApplyTarget.MaxHp => unitStats.MaxHp,
            PlayerStatApplyTarget.Stamina => unitStats.MaxStamina,
            _ => 0f,
        };
    }

    void SetAllocatedPoints(string statId, int points)
    {
        points = Mathf.Max(0, points);
        if (allocations == null)
            allocations = new List<Allocation>();

        for (int i = 0; i < allocations.Count; i++)
        {
            Allocation a = allocations[i];
            if (a == null || !string.Equals(a.statId, statId, StringComparison.OrdinalIgnoreCase))
                continue;

            if (points <= 0)
                allocations.RemoveAt(i);
            else
                a.points = points;
            return;
        }

        if (points > 0)
            allocations.Add(new Allocation { statId = statId, points = points });
    }

    public void RebuildUnitStatsBonuses()
    {
        if (unitStats == null)
            return;

        unitStats.ResetRuntimeBonuses();

        if (catalog == null || allocations == null)
        {
            ApplyLocomotionAndHealth();
            PlayerEquipmentSync.RefreshAfterStatsRebuild();
            return;
        }

        for (int i = 0; i < allocations.Count; i++)
        {
            Allocation a = allocations[i];
            if (a == null || a.points <= 0)
                continue;

            PlayerStatCatalog.Entry def = catalog.Find(a.statId);
            if (def == null)
                continue;

            float bonus = def.bonusPerPoint * a.points;
            switch (def.applyTarget)
            {
                case PlayerStatApplyTarget.Attack:
                    // 割り振りの攻撃は一時バフと分けて渡す（固定攻撃力モードでは、これだけが成長として絞られる）。
                    unitStats.AddAllocatedAttackBonus(bonus);
                    break;
                case PlayerStatApplyTarget.MoveSpeed:
                    unitStats.AddMoveSpeedBonus(bonus);
                    break;
                case PlayerStatApplyTarget.Defense:
                    unitStats.AddDefenseBonus(bonus);
                    break;
                case PlayerStatApplyTarget.MaxHp:
                    unitStats.AddMaxHpBonus(bonus);
                    break;
                case PlayerStatApplyTarget.Stamina:
                    unitStats.AddMaxStaminaBonus(bonus);
                    if (def.secondaryBonusPerPoint > 0f)
                        unitStats.AddStaminaRegenBonus(def.secondaryBonusPerPoint * a.points);
                    break;
            }
        }

        ApplyLocomotionAndHealth();
        PlayerEquipmentSync.RefreshAfterStatsRebuild();
    }

    void ApplyLocomotionAndHealth()
    {
        if (locomotion != null && unitStats != null)
            locomotion.ApplyMoveSpeedFromUnitStats(unitStats.MoveSpeed);

        if (health != null)
            health.SyncMaxHealthFromCombatStatsPublic();

        // スタミナ割り振りは UnitStats のボーナスに乗るだけで、実ゲームプレイ側
        // (PlayerLocomotionStamina) には届いていなかった。ここで橋渡しする。
        if (locomotionStamina != null && unitStats != null)
            locomotionStamina.ApplyAllocatedStatBonuses(
                unitStats.MaxStaminaWithoutEquipment - unitStats.BaseMaxStaminaValue,
                unitStats.StaminaRegenBonus);
    }

    void NotifyChanged() => StatsChanged?.Invoke();

    /// <summary>
    /// チュートリアルなどで強制的に状態をセットする。
    /// </summary>
    public void ForceSetup(int statPoints, List<Allocation> forceAllocations)
    {
        unspentStatPoints = Mathf.Max(0, statPoints);

        if (allocations == null) allocations = new List<Allocation>();
        allocations.Clear();

        if (forceAllocations != null)
        {
            for (int i = 0; i < forceAllocations.Count; i++)
            {
                Allocation src = forceAllocations[i];
                if (src != null && !string.IsNullOrEmpty(src.statId) && src.points > 0)
                    allocations.Add(new Allocation { statId = src.statId, points = src.points });
            }
        }

        RebuildUnitStatsBonuses();
        NotifyChanged();
    }

    public static PlayerAllocatableStats FindPlayerInstance()
    {
        if (Instance != null)
            return Instance;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            PlayerAllocatableStats s = player.GetComponent<PlayerAllocatableStats>();
            if (s != null)
                return s;
        }

        return FindFirstObjectByType<PlayerAllocatableStats>();
    }
}
