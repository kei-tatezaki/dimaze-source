using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 操作マスタ。InputAction・操作ガイド・キー設定 UI・glyph 表示を 1 か所で定義する。
/// </summary>
[CreateAssetMenu(fileName = "GameplayOperationCatalog", menuName = "RogueAI/UI/Gameplay Operation Catalog")]
public sealed class GameplayOperationCatalog : ScriptableObject
{
    [Serializable]
    public struct Entry
    {
        public GameplayOperationId operationId;
        [Tooltip("InputSystem_Actions Player マップのアクション名")]
        public string inputActionName;
        [Tooltip("GameStrings の keybind.* または guide.*")]
        public string labelKey;
        [Tooltip("InputGlyphTable の key（KB / マウス）")]
        public string keyboardGlyphKey;
        [Tooltip("InputGlyphTable の key（ゲームパッド）")]
        public string gamepadGlyphKey;
        [Tooltip("常時表示の操作ガイドパネルに出す")]
        public bool showInOperationGuide;
        [Tooltip("設定画面のキー変更 UI に出す")]
        public bool allowRebind;
        public int operationGuideSortOrder;
    }

    [SerializeField] Entry[] operations;

    Dictionary<GameplayOperationId, Entry> lookupById;
    Dictionary<string, Entry> lookupByActionName;

    public IReadOnlyList<Entry> Operations => operations ?? Array.Empty<Entry>();

    public bool TryGetEntry(GameplayOperationId operationId, out Entry entry)
    {
        EnsureLookupBuilt();
        return lookupById.TryGetValue(operationId, out entry);
    }

    public bool TryGetEntryByActionName(string actionName, out Entry entry)
    {
        entry = default;
        if (string.IsNullOrWhiteSpace(actionName))
            return false;

        EnsureLookupBuilt();
        return lookupByActionName.TryGetValue(actionName.Trim(), out entry);
    }

    public Entry[] GetOperationGuideEntries()
    {
        if (operations == null || operations.Length == 0)
            return Array.Empty<Entry>();

        var buffer = new List<Entry>(operations.Length);
        for (int i = 0; i < operations.Length; i++)
        {
            if (operations[i].showInOperationGuide)
                buffer.Add(operations[i]);
        }

        buffer.Sort(CompareGuideOrder);
        return buffer.ToArray();
    }

    public Entry[] GetRebindableEntries()
    {
        if (operations == null || operations.Length == 0)
            return Array.Empty<Entry>();

        var buffer = new List<Entry>(operations.Length);
        for (int i = 0; i < operations.Length; i++)
        {
            if (operations[i].allowRebind)
                buffer.Add(operations[i]);
        }

        buffer.Sort(CompareGuideOrder);
        return buffer.ToArray();
    }

    public InputAction ResolveInputAction(in Entry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.inputActionName))
            return null;

        InputActionMap playerMap = ProjectInputActions.PlayerMap;
        return playerMap?.FindAction(entry.inputActionName, throwIfNotFound: false);
    }

    public string ResolveGlyphKey(in Entry entry, bool gamepad) =>
        gamepad ? entry.gamepadGlyphKey : entry.keyboardGlyphKey;

    static int CompareGuideOrder(Entry a, Entry b) =>
        a.operationGuideSortOrder != b.operationGuideSortOrder
            ? a.operationGuideSortOrder.CompareTo(b.operationGuideSortOrder)
            : string.Compare(a.inputActionName, b.inputActionName, StringComparison.Ordinal);

    void EnsureLookupBuilt()
    {
        if (lookupById != null)
            return;

        lookupById = new Dictionary<GameplayOperationId, Entry>();
        lookupByActionName = new Dictionary<string, Entry>(StringComparer.Ordinal);
        if (operations == null)
            return;

        for (int i = 0; i < operations.Length; i++)
        {
            Entry entry = operations[i];
            lookupById[entry.operationId] = entry;

            if (!string.IsNullOrWhiteSpace(entry.inputActionName))
                lookupByActionName[entry.inputActionName.Trim()] = entry;
        }
    }

    void OnEnable()
    {
        lookupById = null;
        lookupByActionName = null;
    }
}

public enum GameplayOperationId
{
    Move = 0,
    Look = 1,
    Attack = 2,
    Focus = 3,
    Jump = 4,
    Interact = 5,
    Dodge = 6,
    Sprint = 7,
    Skill1 = 8,
    Skill2 = 9,
    Skill3 = 10,
    Skill4 = 11,
    /// <summary>敵方向への視点リセット（旧ロックオン）。</summary>
    LockOn = 12,
    // 13 は旧 LockOnSwitchTarget（左右切替）。廃止したが、
    // 既存アセットの値とズレないよう欠番のまま残す。
    OpenInventory = 14,
    OpenSystemMenu = 15,
    ToggleMap = 16,
    // 17 は旧 WeaponThrow（武器投げ）。廃止したが、
    // 既存アセットの値とズレないよう欠番のまま残す。
}

/// <summary>
/// <see cref="GameplayOperationCatalog"/> へのランタイムアクセス。
/// </summary>
public static class GameplayOperations
{
    const string DefaultCatalogResourcePath = "GameplayOperationCatalog_Default";

    static GameplayOperationCatalog catalogOverride;
    static GameplayOperationCatalog cachedDefaultCatalog;

    public static GameplayOperationCatalog ActiveCatalog =>
        catalogOverride != null ? catalogOverride : EnsureDefaultCatalog();

    public static void SetCatalog(GameplayOperationCatalog catalog) => catalogOverride = catalog;

    public static GameplayOperationCatalog EnsureDefaultCatalog()
    {
        if (catalogOverride != null)
            return catalogOverride;

        if (cachedDefaultCatalog != null)
            return cachedDefaultCatalog;

        cachedDefaultCatalog = Resources.Load<GameplayOperationCatalog>(DefaultCatalogResourcePath);
        return cachedDefaultCatalog;
    }

    public static bool TryGetEntry(GameplayOperationId operationId, out GameplayOperationCatalog.Entry entry)
    {
        entry = default;
        GameplayOperationCatalog catalog = ActiveCatalog;
        return catalog != null && catalog.TryGetEntry(operationId, out entry);
    }

    public static InputAction GetInputAction(GameplayOperationId operationId)
    {
        if (!TryGetEntry(operationId, out GameplayOperationCatalog.Entry entry))
            return null;

        GameplayOperationCatalog catalog = ActiveCatalog;
        return catalog != null ? catalog.ResolveInputAction(entry) : null;
    }

    public static string GetGlyphKey(GameplayOperationId operationId, bool gamepad)
    {
        if (!TryGetEntry(operationId, out GameplayOperationCatalog.Entry entry))
            return ResolveBoundGlyphKey(DefaultActionName(operationId), gamepad, string.Empty);

        string actionName = string.IsNullOrWhiteSpace(entry.inputActionName)
            ? DefaultActionName(operationId)
            : entry.inputActionName;
        return ResolveBoundGlyphKey(actionName, gamepad, gamepad ? entry.gamepadGlyphKey : entry.keyboardGlyphKey);
    }

    /// <summary>
    /// Player マップのアクションに今割り当たっているボタンのグリフキー。
    /// アクション名が空、または割り当てから引けなければ <paramref name="fallback"/>。
    /// </summary>
    public static string ResolveBoundGlyphKey(string actionName, bool gamepad, string fallback)
    {
        if (string.IsNullOrWhiteSpace(actionName))
            return fallback ?? string.Empty;

        string resolved = ActionGlyph.ResolveGlyphKey("Player/" + actionName.Trim(), gamepad, fallback);
        return resolved ?? string.Empty;
    }

    /// <summary>カタログが無いときに使う、操作 ID と InputSystem_Actions のアクション名の対応。</summary>
    static string DefaultActionName(GameplayOperationId operationId)
    {
        switch (operationId)
        {
            case GameplayOperationId.Attack: return "Attack";
            case GameplayOperationId.Interact: return "Interact";
            case GameplayOperationId.Dodge: return "Crouch";
            case GameplayOperationId.Sprint: return "Sprint";
            case GameplayOperationId.Skill1: return "Skill1";
            case GameplayOperationId.LockOn: return "LockOn";
            case GameplayOperationId.OpenInventory: return "OpenInventory";
            case GameplayOperationId.OpenSystemMenu: return "OpenSystemMenu";
            case GameplayOperationId.ToggleMap: return "ToggleMap";
            default: return string.Empty;
        }
    }

    public static string GetLabelKey(GameplayOperationId operationId)
    {
        return TryGetEntry(operationId, out GameplayOperationCatalog.Entry entry)
            ? entry.labelKey
            : string.Empty;
    }

    public static string GetGlyphKeyForCurrentDevice(GameplayOperationId operationId)
    {
        bool gamepad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
        return GetGlyphKey(operationId, gamepad);
    }
}
