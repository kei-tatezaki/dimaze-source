using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// <see cref="PlayerSkillDefinitionCatalog"/> をプロジェクト内の全スキル定義で埋める。
/// ビルドの前に自動で走るので、スキルを増やしても一覧の更新忘れでセーブから消えることはない。
/// </summary>
sealed class PlayerSkillDefinitionCatalogSync : IPreprocessBuildWithReport
{
    const string CatalogAssetPath = "Assets/_Project/RogueAI/Skills/Resources/PlayerSkillDefinitionCatalog.asset";

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report) => Sync(log: true);

    [MenuItem("DIMAZE/スキル/スキル一覧を更新")]
    static void SyncFromMenu() => Sync(log: true);

    public static void Sync(bool log)
    {
        PlayerSkillDefinitionCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinitionCatalog>(CatalogAssetPath);
        if (catalog == null)
        {
            string dir = System.IO.Path.GetDirectoryName(CatalogAssetPath).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(dir))
                AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(dir).Replace('\\', '/'), System.IO.Path.GetFileName(dir));

            catalog = ScriptableObject.CreateInstance<PlayerSkillDefinitionCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogAssetPath);
        }

        var found = new List<PlayerSkillDefinition>();
        foreach (string guid in AssetDatabase.FindAssets("t:PlayerSkillDefinition"))
        {
            var skill = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            if (skill != null && skill.HasValidId)
                found.Add(skill);
        }

        found.Sort((a, b) => string.CompareOrdinal(AssetDatabase.GetAssetPath(a), AssetDatabase.GetAssetPath(b)));

        bool changed = catalog.skills == null || catalog.skills.Count != found.Count;
        if (!changed)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (catalog.skills[i] != found[i])
                {
                    changed = true;
                    break;
                }
            }
        }

        if (changed)
        {
            catalog.skills = found;
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
        }

        if (log)
            Debug.Log("[SkillCatalog] スキル一覧 " + found.Count + " 件" + (changed ? "（更新しました）" : "（変更なし）"));
    }
}
