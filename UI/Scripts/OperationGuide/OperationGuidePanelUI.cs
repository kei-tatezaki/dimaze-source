using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 操作ガイドパネル。<see cref="GameplayOperationCatalog"/> を優先し、
/// 未設定時はレガシーの <see cref="OperationGuideDefinition"/> にフォールバックする。
/// KB / パッド切替は <see cref="GameSettings.InteractionInputDevice"/> に追従する。
/// </summary>
[DisallowMultipleComponent]
public class OperationGuidePanelUI : MonoBehaviour
{
    [Header("データ")]
    [SerializeField] GameplayOperationCatalog operationCatalog;
    [SerializeField] OperationGuideDefinition guideDefinition;
    [SerializeField] InputGlyphTable glyphTable;

    [Header("Hierarchy 参照（手動配置）")]
    [Tooltip("空のとき rowContentRoot 直下から OperationGuideRowUI を自動収集する")]
    [SerializeField] RectTransform rowContentRoot;
    [SerializeField] OperationGuideRowUI[] rowSlots;

    [Header("見た目")]
    [SerializeField] Color labelColor = new Color(0.92f, 0.92f, 0.92f, 1f);
    [SerializeField] Color keyColor = new Color(0.95f, 0.95f, 0.95f, 1f);

    public bool IsConfigured => ResolveGlyphTable() != null && GetGuideEntryCount() > 0 && GetValidRowCount() > 0;

    void Awake()
    {
        ResolveCatalog();
        InputGlyphTable table = ResolveGlyphTable();
        if (table != null)
            InputGlyphVisuals.SetTable(table);

        ResolveRowContentRoot();
        TryAutoCollectRows();
        CompactRowSlots();
        ValidateRowBindings();
    }

    void OnEnable()
    {
        GameSettings.InteractionInputDeviceChanged += OnInteractionInputDeviceChanged;
        InputRebindRow.BindingsChanged += RefreshRows;
        GameSettings.LanguageChanged += OnLanguageChanged;
        DrainHoleGrantState.Changed += RefreshRows;
        RefreshRows();
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= OnInteractionInputDeviceChanged;
        InputRebindRow.BindingsChanged -= RefreshRows;
        GameSettings.LanguageChanged -= OnLanguageChanged;
        DrainHoleGrantState.Changed -= RefreshRows;
    }

    /// <summary>
    /// まだ手に入れていない操作（スペルイーター）の行は出さない（2026-11-16）。
    /// 拾う前から「Spell Eater 右クリック」が並ぶと、押しても何も起きない操作を教えることになる。false で前の動き。
    /// </summary>
    public static bool HideLockedRows = true;

    static bool IsLockedRow(string labelKey)
    {
        if (!HideLockedRows || string.IsNullOrEmpty(labelKey))
            return false;
        if (labelKey == "controls.drain_hole")
            return !DrainHoleGrantState.IsGranted;
        // 技（V）は、技を 1 つも持っていない間は出さない。
        if (labelKey == "guide.skill")
            return !s_hasAnySkill;
        return false;
    }

    static bool s_hasAnySkill = true;
    PlayerSkillRegistry _skillRegistry;
    float _nextLockPoll;

    void Update()
    {
        if (!HideLockedRows || Time.unscaledTime < _nextLockPoll)
            return;
        _nextLockPoll = Time.unscaledTime + 0.5f;
        if (_skillRegistry == null)
            _skillRegistry = PlayerSkillRegistry.FindPlayerInstance();
        bool has = true;
        if (_skillRegistry != null)
        {
            has = false;
            var learned = _skillRegistry.LearnedSkills;
            if (learned != null)
                for (int i = 0; i < learned.Count; i++)
                    if (learned[i] != null) { has = true; break; }
        }
        if (has != s_hasAnySkill)
        {
            s_hasAnySkill = has;
            RefreshRows();
        }
    }

    void OnLanguageChanged(GameLanguage _) => RefreshRows();

    void OnValidate() => CompactRowSlots();

    void OnInteractionInputDeviceChanged(GameSettings.InteractionInputDevice _) => RefreshRows();

    public void RefreshRows()
    {
        if (rowSlots == null)
            return;

        InputGlyphTable table = ResolveGlyphTable();
        if (table == null)
        {
            HideAllRows();
            return;
        }

        bool useGamepad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
        int entryCount = GetGuideEntryCount();
        if (entryCount <= 0)
        {
            HideAllRows();
            return;
        }

        EnsureRowCapacity(entryCount);

        GameplayOperationCatalog catalog = ResolveCatalog();
        GameplayOperationCatalog.Entry[] catalogEntries =
            catalog != null ? catalog.GetOperationGuideEntries() : null;

        for (int i = 0; i < rowSlots.Length; i++)
        {
            OperationGuideRowUI row = rowSlots[i];
            if (row == null)
                continue;

            bool active = i < entryCount;
            row.SetActiveRow(active);
            if (!active)
                continue;

            if (catalogEntries != null && i < catalogEntries.Length)
            {
                GameplayOperationCatalog.Entry entry = catalogEntries[i];
                if (IsLockedRow(entry.labelKey)) { row.SetActiveRow(false); continue; }
                string glyphKey = GameplayOperations.ResolveBoundGlyphKey(
                    entry.inputActionName, useGamepad, useGamepad ? entry.gamepadGlyphKey : entry.keyboardGlyphKey);
                row.Apply(ResolveCatalogLabel(entry), glyphKey, table, labelColor, keyColor, useGamepad);
                continue;
            }

            OperationGuideDefinition.Entry legacyEntry = guideDefinition.GetEntry(i);
            if (IsLockedRow(legacyEntry.labelKey)) { row.SetActiveRow(false); continue; }
            // 固定の glyphKey は割り当てを変えると嘘になる（攻撃を A→X に移したのに A のまま出ていた）。
            // アクション名があれば実際の割り当てから引く。
            string legacyGlyphKey = GameplayOperations.ResolveBoundGlyphKey(
                legacyEntry.inputActionName, useGamepad, useGamepad ? legacyEntry.gamepadGlyphKey : legacyEntry.keyboardGlyphKey);
            row.Apply(ResolveLegacyLabel(legacyEntry), legacyGlyphKey, table, labelColor, keyColor, useGamepad);
        }

        if (rowContentRoot != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(rowContentRoot);
    }

    GameplayOperationCatalog ResolveCatalog()
    {
        if (operationCatalog != null)
            return operationCatalog;

        return GameplayOperations.EnsureDefaultCatalog();
    }

    InputGlyphTable ResolveGlyphTable()
    {
        if (glyphTable != null)
            return glyphTable;

        return InputGlyphVisuals.EnsureDefaultTable();
    }

    int GetGuideEntryCount()
    {
        GameplayOperationCatalog catalog = ResolveCatalog();
        if (catalog != null)
        {
            GameplayOperationCatalog.Entry[] entries = catalog.GetOperationGuideEntries();
            if (entries != null && entries.Length > 0)
                return entries.Length;
        }

        return guideDefinition != null ? guideDefinition.EntryCount : 0;
    }

    void EnsureRowCapacity(int needed)
    {
        if (rowSlots == null || rowSlots.Length == 0 || rowSlots.Length >= needed)
            return;

        OperationGuideRowUI template = rowSlots[0];
        if (template == null)
            return;

        Transform parent = template.transform.parent;
        var expanded = new OperationGuideRowUI[needed];
        for (int i = 0; i < rowSlots.Length; i++)
            expanded[i] = rowSlots[i];

        for (int i = rowSlots.Length; i < needed; i++)
        {
            OperationGuideRowUI clone = Instantiate(template, parent);
            clone.name = $"{template.name}_{i}";
            expanded[i] = clone;
        }

        rowSlots = expanded;
    }

    static string ResolveCatalogLabel(in GameplayOperationCatalog.Entry entry)
    {
        if (!string.IsNullOrEmpty(entry.labelKey))
            return GameStrings.Get(entry.labelKey);

        return entry.inputActionName ?? string.Empty;
    }

    static string ResolveLegacyLabel(OperationGuideDefinition.Entry entry)
    {
        if (!string.IsNullOrEmpty(entry.labelKey))
            return GameStrings.Get(entry.labelKey);

        return entry.label ?? string.Empty;
    }

    void HideAllRows()
    {
        if (rowSlots == null)
            return;

        for (int i = 0; i < rowSlots.Length; i++)
        {
            if (rowSlots[i] != null)
                rowSlots[i].SetActiveRow(false);
        }
    }

    void CompactRowSlots()
    {
        if (rowSlots == null || rowSlots.Length == 0)
            return;

        int write = 0;
        for (int i = 0; i < rowSlots.Length; i++)
        {
            if (rowSlots[i] == null)
                continue;
            rowSlots[write++] = rowSlots[i];
        }

        if (write == rowSlots.Length)
            return;

        var compact = new OperationGuideRowUI[write];
        for (int i = 0; i < write; i++)
            compact[i] = rowSlots[i];
        rowSlots = compact;
    }

    int GetValidRowCount()
    {
        if (rowSlots == null)
            return 0;

        int count = 0;
        for (int i = 0; i < rowSlots.Length; i++)
        {
            if (rowSlots[i] != null)
                count++;
        }

        return count;
    }

    void ValidateRowBindings()
    {
        if (rowSlots == null)
            return;

        for (int i = 0; i < rowSlots.Length; i++)
        {
            OperationGuideRowUI row = rowSlots[i];
            if (row == null || row.HasValidBindings)
                continue;

            Debug.LogWarning(
                $"[OperationGuidePanelUI] Row Slots[{i}] ({row.name}) に Label または Key 表示が未設定です。",
                row);
        }
    }

    void ResolveRowContentRoot()
    {
        if (rowContentRoot != null)
            return;

        Transform content = transform.Find("Content");
        if (content != null)
            rowContentRoot = content as RectTransform;
    }

    void TryAutoCollectRows()
    {
        if (rowSlots != null && rowSlots.Length > 0)
            return;

        ResolveRowContentRoot();
        if (rowContentRoot == null)
            return;

        rowSlots = rowContentRoot.GetComponentsInChildren<OperationGuideRowUI>(false);
    }
}
