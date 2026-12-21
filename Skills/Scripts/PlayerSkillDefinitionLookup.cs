using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// skillId から PlayerSkillDefinition を解決する（セーブ復元用）。
///
/// <para>
/// 探す順番: Resources の <see cref="PlayerSkillDefinitionCatalog"/>（全スキル）→ いまメモリにある定義。
/// 見つからなかったときは一度だけ作り直してから諦める（途中で読み込まれた定義を拾うため）。
/// </para>
/// </summary>
public static class PlayerSkillDefinitionLookup
{
    static Dictionary<string, PlayerSkillDefinition> bySkillId;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCache() => bySkillId = null;

    public static PlayerSkillDefinition FindBySkillId(string skillId)
    {
        if (string.IsNullOrEmpty(skillId))
            return null;

        EnsureCache();
        if (bySkillId.TryGetValue(skillId, out PlayerSkillDefinition definition) && definition != null)
            return definition;

        // キャッシュを作った後に読み込まれた定義があるかもしれないので、一度だけ作り直す。
        bySkillId = null;
        EnsureCache();
        if (bySkillId.TryGetValue(skillId, out definition) && definition != null)
            return definition;

        Debug.LogWarning("[SkillLookup] skillId '" + skillId + "' のスキル定義が見つかりません。"
            + " PlayerSkillDefinitionCatalog に入っているか確認してください（メニュー DIMAZE/スキル/スキル一覧を更新）。");
        return null;
    }

    static void EnsureCache()
    {
        if (bySkillId != null)
            return;

        bySkillId = new Dictionary<string, PlayerSkillDefinition>();

        PlayerSkillDefinitionCatalog catalog = Resources.Load<PlayerSkillDefinitionCatalog>(PlayerSkillDefinitionCatalog.ResourcePath);
        if (catalog != null && catalog.skills != null)
        {
            for (int i = 0; i < catalog.skills.Count; i++)
                Add(catalog.skills[i]);
        }

        PlayerSkillDefinition[] loaded = Resources.FindObjectsOfTypeAll<PlayerSkillDefinition>();
        for (int i = 0; i < loaded.Length; i++)
            Add(loaded[i]);
    }

    static void Add(PlayerSkillDefinition skill)
    {
        if (skill == null || !skill.HasValidId || bySkillId.ContainsKey(skill.skillId))
            return;

        bySkillId.Add(skill.skillId, skill);
    }
}
