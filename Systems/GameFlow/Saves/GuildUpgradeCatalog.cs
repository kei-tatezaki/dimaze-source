using System;
using UnityEngine;

[Serializable]
public sealed class GuildUpgradeCatalogEntry
{
    [Tooltip("一意 ID")]
    public string upgradeId = "pouch";

    [Tooltip("GameStrings キー。空なら upgradeId を表示")]
    public string displayNameKey = "upgrade.pouch";

    [Tooltip("詳細ページ Prefab（レガシー参照用。実行時生成はしない）")]
    public GuildUpgradePageBase pagePrefab;

    [Tooltip("ポーチページ用。SlotExpansionCatalog")]
    public SlotExpansionCatalog slotExpansionCatalog;

    [Tooltip("スタミナページ用。StaminaUpgradeCatalog")]
    public StaminaUpgradeCatalog staminaUpgradeCatalog;

    [Min(0)] public int sortOrder;
}

/// <summary>Upgrade ショップ内カテゴリ一覧。ボタンは Catalog から動的生成する。</summary>
[CreateAssetMenu(fileName = "GuildUpgradeCatalog", menuName = "RogueAI/Guild Upgrade Catalog")]
public sealed class GuildUpgradeCatalog : ScriptableObject
{
    public GuildUpgradeCatalogEntry[] entries = Array.Empty<GuildUpgradeCatalogEntry>();

    public int EntryCount => entries != null ? entries.Length : 0;

    public GuildUpgradeCatalogEntry GetEntry(int index)
    {
        if (entries == null || index < 0 || index >= entries.Length)
            return null;

        return entries[index];
    }
}
