using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// アイテムボックス内でプレイヤーのレベルと割り振りステータス（Power / Speed / Defense 等）を表示・操作する。
/// UI は手動配置し、Inspector の Stat Rows に参照を割り当てる。
/// 表示は「左＝装備なしの素ステ」「(＋n)＝装備ボーナス」（例: Power: 15(+12)）。
/// </summary>
[DisallowMultipleComponent]
public class ItemBoxPlayerStatsUI : MonoBehaviour
{
    [Serializable]
    public class StatRowBinding
    {
        [Tooltip("PlayerStatCatalog の statId（例: power, speed, defense）")]
        public string statId;
        public TMP_Text valueLabel;
        public Button plusButton;
        [Tooltip("未使用なら空。振り戻しはゲーム仕様上オフ推奨。")]
        public Button minusButton;
    }

    [Header("パネル")]
    [SerializeField] RectTransform statsPanelRoot;
    [SerializeField] TMP_Text headerLabel;

    [Header("ステータス行（手動割当）")]
    [SerializeField] StatRowBinding[] statRows = Array.Empty<StatRowBinding>();

    [Header("データ")]
    [SerializeField] PlayerStatCatalog catalogOverride;
    [Tooltip("プレイヤー未接続時・初回表示用。通常は StatsProfile_Player を割り当て。")]
    [SerializeField] UnitStatsProfile fallbackDisplayProfile;

    readonly List<RowView> _rows = new();
    bool _missingRefsWarned;
    string _allowedStatId = null;

    PlayerAllocatableStats _stats;


    struct RowView
    {
        public string statId;
        public TMP_Text valueLabel;
        public Button plusButton;
        public Button minusButton;
    }

    void Awake()
    {
        enabled = false;
        if (statsPanelRoot != null)
            statsPanelRoot.gameObject.SetActive(false);
        EnsureFallbackReferences();
    }

    void Start()
    {
        EnsureFallbackReferences();
        ResolveRefsFromHierarchy();
        BindPlayer();
        Refresh();
    }

    void OnEnable()
    {
        PlayerAllocatableStats.InstanceReady += OnStatsReady;
        ItemBox.EquipmentChanged += Refresh;
        if (_stats != null)
            _stats.StatsChanged += Refresh;

        ResolveRefsFromHierarchy();
        BindPlayer();
        Refresh();
        StartCoroutine(WaitForPlayerAndRefresh());
    }

    IEnumerator WaitForPlayerAndRefresh()
    {
        const int maxFrames = 120;
        for (int i = 0; i < maxFrames; i++)
        {
            if (_stats != null && _stats.UnitStats != null)
                break;

            BindPlayer();
            yield return null;
        }

        Refresh();
    }

    void OnDisable()
    {
        PlayerAllocatableStats.InstanceReady -= OnStatsReady;
        ItemBox.EquipmentChanged -= Refresh;
        UnsubscribeFromPlayerData();
    }

    void OnStatsReady(PlayerAllocatableStats ready)
    {
        BindPlayer(ready);
        Refresh();
    }

    public void BindPlayer(PlayerAllocatableStats stats = null)
    {
        _stats = stats != null ? stats : PlayerAllocatableStats.FindPlayerInstance();


        SubscribeToPlayerData();

        RebuildRowBindingsFromInspector();
        WireStatRowButtons();
    }

    void SubscribeToPlayerData()
    {
        if (_stats != null)
        {
            _stats.StatsChanged -= Refresh;
            _stats.StatsChanged += Refresh;
        }


    }

    void UnsubscribeFromPlayerData()
    {
        if (_stats != null)
            _stats.StatsChanged -= Refresh;
    }


    public void Refresh()
    {
        if (_stats == null)
            BindPlayer();

        if (headerLabel != null)
        {
            int pts = _stats != null ? _stats.UnspentStatPoints : 0;
            headerLabel.text = GameStrings.Format("stats.points", pts);
        }

        int displayLevel = 1;

        PlayerStatCatalog catalog = ResolveCatalog();
        if (catalog == null)
            return;

        for (int i = 0; i < _rows.Count; i++)
        {
            RowView row = _rows[i];
            if (row.valueLabel == null)
                continue;

            PlayerStatCatalog.Entry def = catalog.Find(row.statId);
            if (def == null)
            {
                row.valueLabel.text = row.statId;
                continue;
            }

            int allocated = _stats != null ? _stats.GetAllocatedPoints(row.statId) : 0;
            ResolveDisplayedValue(def, displayLevel, out float baseValue, out float equipmentBonus);
            row.valueLabel.text = FormatStatLine(def, baseValue, equipmentBonus);

            if (row.plusButton != null)
            {
                bool locked = _allowedStatId != null
                    && !string.Equals(row.statId, _allowedStatId, StringComparison.OrdinalIgnoreCase);
                if (locked)
                {
                    row.plusButton.gameObject.SetActive(false);
                }
                else
                {
                    row.plusButton.gameObject.SetActive(true);
                    bool canAllocate = _stats != null && _stats.UnspentStatPoints > 0
                        && (def.maxAllocatedPoints <= 0 || allocated < def.maxAllocatedPoints);
                    row.plusButton.interactable = canAllocate;
                }
            }

            if (row.minusButton != null)
            {
                row.minusButton.gameObject.SetActive(false);
                row.minusButton.interactable = false;
            }
        }
    }

    void ResolveDisplayedValue(PlayerStatCatalog.Entry def, int level, out float baseValue, out float equipmentBonus)
    {
        if (_stats != null && _stats.UnitStats != null)
        {
            UnitStats unitStats = _stats.UnitStats;
            baseValue = unitStats.GetStatWithoutEquipment(def.applyTarget);
            equipmentBonus = unitStats.GetEquipmentBonus(def.applyTarget);
            float weaponBonus = ResolveWeaponEquipmentBonus(def.applyTarget, unitStats);
            if (weaponBonus > equipmentBonus + 0.001f
                || (Mathf.Abs(equipmentBonus) < 0.001f && Mathf.Abs(weaponBonus) > 0.001f))
                equipmentBonus = weaponBonus;
            return;
        }

        if (fallbackDisplayProfile != null)
        {
            baseValue = UnitStats.GetProfileStat(fallbackDisplayProfile, def.applyTarget);
            equipmentBonus = 0f;
            return;
        }

        baseValue = 0f;
        equipmentBonus = 0f;
    }

    static float ResolveWeaponEquipmentBonus(PlayerStatApplyTarget target, UnitStats unitStats)
    {
        if (ItemBox.instance == null)
            return 0f;

        ItemData weapon = ItemBox.instance.GetItemData(ItemBox.instance.GetEquippedWeaponItemId());
        if (weapon == null || !weapon.IsWeapon)
            return 0f;

        WeaponStatSnapshot snapshot = ItemBox.instance.ResolveEquippedWeaponSnapshot();

        // 割り振りポイント分を除いた素の基礎値に対して装備効果を求める。
        // これにより「(+n)」は割り振りで増減せず、装備単体の上昇量だけになる。
        float baseWithoutAllocations = unitStats != null
            ? unitStats.GetBaseStatWithoutAllocations(target)
            : 0f;
        return snapshot.ResolveEquipmentBonus(target, baseWithoutAllocations);
    }

    PlayerStatCatalog ResolveCatalog()
    {
        if (catalogOverride != null)
            return catalogOverride;
        if (_stats != null && _stats.Catalog != null)
            return _stats.Catalog;
        return null;
    }

    /// <summary>Inspector 未割当時の表示用プロファイル／カタログを補完する（Editor Play 向け）。</summary>
    void EnsureFallbackReferences()
    {
#if UNITY_EDITOR
        if (fallbackDisplayProfile == null)
        {
            fallbackDisplayProfile = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitStatsProfile>(
                "Assets/_Project/RogueAI/Combat/Data/StatsProfile_Player.asset");
        }

        if (catalogOverride == null)
        {
            catalogOverride = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerStatCatalog>(
                "Assets/_Project/RogueAI/Combat/Data/PlayerStatCatalog_Default.asset");
        }
#endif
    }

    /// <summary>Header など、空欄だけ子名から補完（GameObject は作らない）。</summary>
    public void ResolveRefsFromHierarchy()
    {
        if (statsPanelRoot == null)
        {
            Transform existing = transform.Find("PlayerStatsPanel");
            if (existing != null)
                statsPanelRoot = existing.GetComponent<RectTransform>();
        }

        if (headerLabel == null && statsPanelRoot != null)
            headerLabel = FindChildComponent<TMP_Text>(statsPanelRoot, "StatsHeader");

        EnsureStaminaRowFromTemplate();
    }

    void RebuildRowBindingsFromInspector()
    {
        _rows.Clear();

        if (statRows != null)
        {
            for (int i = 0; i < statRows.Length; i++)
            {
                StatRowBinding binding = statRows[i];
                if (binding == null || string.IsNullOrWhiteSpace(binding.statId))
                    continue;

                _rows.Add(new RowView
                {
                    statId = NormalizeStatId(binding.statId),
                    valueLabel = binding.valueLabel,
                    plusButton = binding.plusButton,
                    minusButton = binding.minusButton,
                });
            }
        }

        TryDiscoverMissingRowsFromPanel();

        if (_rows.Count == 0)
            WarnMissingSetupOnce();
    }

    /// <summary>Inspector に speed/defense 行が無いとき、既存の Row_* から参照だけ補完する。</summary>
    void TryDiscoverMissingRowsFromPanel()
    {
        if (statsPanelRoot == null)
            return;

        TryDiscoverRow("power", "Row_Power", "Value_Power");
        TryDiscoverRow("speed", "Row_Speed", "Value_Speed");
        TryDiscoverRow("stamina", "Row_Stamina", "Value_Stamina");
    }

    void EnsureStaminaRowFromTemplate()
    {
        if (statsPanelRoot == null || statsPanelRoot.Find("Row_Stamina") != null)
            return;

        Transform template = statsPanelRoot.Find("Row_Speed");
        if (template == null)
            return;

        GameObject row = Instantiate(template.gameObject, statsPanelRoot);
        row.name = "Row_Stamina";

        RectTransform rowRect = row.GetComponent<RectTransform>();
        if (rowRect != null)
        {
            Vector2 pos = rowRect.anchoredPosition;
            rowRect.anchoredPosition = new Vector2(pos.x, pos.y - 130f);
        }

        Transform value = row.transform.Find("Value_Speed");
        if (value != null)
            value.name = "Value_Stamina";

        Transform plus = row.transform.Find("Btn_Plus_Speed");
        if (plus != null)
            plus.name = "Btn_Plus_Stamina";
    }

    void TryDiscoverRow(string statId, string rowName, string valueChildName)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            if (string.Equals(_rows[i].statId, statId, StringComparison.OrdinalIgnoreCase))
                return;
        }

        Transform row = statsPanelRoot.Find(rowName);
        if (row == null)
            return;

        TMP_Text label = FindChildComponent<TMP_Text>(row, valueChildName);
        Button plus = row.GetComponentInChildren<Button>(true);
        if (label == null)
            return;

        _rows.Add(new RowView
        {
            statId = statId,
            valueLabel = label,
            plusButton = plus,
            minusButton = null,
        });
    }

    void WireStatRowButtons()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            RowView row = _rows[i];
            string capturedId = row.statId;

            if (row.plusButton != null)
            {
                row.plusButton.onClick.RemoveAllListeners();
                row.plusButton.onClick.AddListener(() => OnPlusClicked(capturedId));
            }

            if (row.minusButton != null)
                row.minusButton.gameObject.SetActive(false);
        }
    }

    void OnPlusClicked(string statId)
    {
        if (_stats == null || string.IsNullOrEmpty(statId))
            return;
        _stats.TryAllocate(statId);
    }

    /// <summary>指定した statId のみ + ボタンを操作可能にし、それ以外をロックする。Refresh() 後も維持される。</summary>
    public void LockAllExcept(string allowedStatId)
    {
        _allowedStatId = allowedStatId;
        Refresh();
    }

    /// <summary>すべての + ボタンのロックを解除する。</summary>
    public void UnlockAll()
    {
        _allowedStatId = null;
        Refresh();
    }

    /// <summary>指定 statId の + ボタン Rect（チュートリアル案内のアンカー用）。</summary>
    public RectTransform GetPlusButtonRect(string statId)
    {
        if (string.IsNullOrWhiteSpace(statId))
            return null;

        if (_rows.Count == 0)
        {
            ResolveRefsFromHierarchy();
            RebuildRowBindingsFromInspector();
        }

        string normalized = NormalizeStatId(statId);
        for (int i = 0; i < _rows.Count; i++)
        {
            if (!string.Equals(_rows[i].statId, normalized, StringComparison.OrdinalIgnoreCase))
                continue;

            return _rows[i].plusButton != null
                ? _rows[i].plusButton.transform as RectTransform
                : null;
        }

        return null;
    }

    void WarnMissingSetupOnce()
    {
        if (_missingRefsWarned)
            return;
        _missingRefsWarned = true;
        Debug.LogWarning(
            "[ItemBoxPlayerStatsUI] Stat Rows が空です。Inspector で power / speed / defense / stamina の Value Label と Plus Button を割り当ててください。",
            this);
    }

    static string NormalizeStatId(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        return raw.Trim().ToLowerInvariant();
    }

    static string FormatStatLine(PlayerStatCatalog.Entry def, float baseValue, float equipmentBonus)
    {
        if (def != null && def.applyTarget == PlayerStatApplyTarget.Stamina)
        {
            string valueText = FormatStatValue(baseValue + equipmentBonus);
            return $"{ResolveStatName(def)}: {valueText}(+0)";
        }

        string totalText = FormatStatValue(baseValue + equipmentBonus);
        string equipmentText = FormatSignedStatValue(equipmentBonus);
        return $"{ResolveStatName(def)}: {totalText}({equipmentText})";
    }

    /// <summary>GameStrings の stat.{statId} → カタログの displayName の順。</summary>
    static string ResolveStatName(PlayerStatCatalog.Entry def)
    {
        if (def == null)
            return string.Empty;
        if (!string.IsNullOrEmpty(def.statId)
            && GameStrings.TryGet("stat." + def.statId.Trim().ToLowerInvariant(), out string localized))
            return localized;
        return def.displayName;
    }

    static string FormatStatValue(float value)
    {
        if (Mathf.Abs(value - Mathf.Round(value)) < 0.05f)
            return Mathf.RoundToInt(value).ToString();
        return value.ToString("0.#");
    }

    static string FormatSignedStatValue(float value)
    {
        string sign = value >= 0f ? "+" : "";
        return $"{sign}{FormatStatValue(value)}";
    }

    static T FindChildComponent<T>(Transform root, string childName) where T : Component
    {
        if (root == null)
            return null;

        Transform t = root.Find(childName);
        return t != null ? t.GetComponent<T>() : null;
    }
}
