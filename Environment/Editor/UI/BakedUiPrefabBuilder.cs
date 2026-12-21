#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 実行時に組み立てていた画面（<see cref="IBakedUi"/> を持つクラス）をプレハブに焼く。
/// 出力先: Assets/_Project/RogueAI/UI/Resources/RuntimeUi/型名.prefab
///
///   Bake Missing … まだ無いプレハブだけ作る（手で直したプレハブは触らない）
///   Rebuild All  … 全部作り直す（手で直した位置や色は消える）
/// 2026-10-13
/// </summary>
public static class BakedUiPrefabBuilder
{
    const string MenuRoot = "RogueAI/UI/Runtime UI Prefabs/";

    [MenuItem(MenuRoot + "Bake Missing")]
    static void BakeMissingMenu()
    {
        EditorUtility.DisplayDialog("Runtime UI Prefabs", BakeMissing(), "OK");
    }

    [MenuItem(MenuRoot + "Rebuild All (手で直したぶんは消える)")]
    static void RebuildAllMenu()
    {
        if (!EditorUtility.DisplayDialog("Runtime UI Prefabs", "全部作り直します。プレハブで手直しした位置や色は消えます。", "作り直す", "やめる"))
            return;
        EditorUtility.DisplayDialog("Runtime UI Prefabs", RebuildAll(), "OK");
    }

    public static IEnumerable<Type> BakedTypes()
    {
        foreach (Type t in TypeCache.GetTypesDerivedFrom<IBakedUi>())
            if (!t.IsAbstract && typeof(Component).IsAssignableFrom(t))
                yield return t;
    }

    public static string PrefabPathOf(Type t) => BakedUiPrefab.AssetDir + t.Name + ".prefab";

    public static string BakeMissing()
    {
        var sb = new StringBuilder();
        foreach (Type t in BakedTypes())
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPathOf(t)) != null)
            {
                sb.AppendLine("そのまま: " + t.Name);
                continue;
            }
            sb.AppendLine(Bake(t));
        }
        return sb.ToString();
    }

    public static string RebuildAll()
    {
        var sb = new StringBuilder();
        foreach (Type t in BakedTypes())
            sb.AppendLine(Bake(t));
        return sb.ToString();
    }

    /// <summary>型名で 1 つだけ作り直す（例: "QuitConfirmDialog"）。</summary>
    public static string RebuildOne(string typeName)
    {
        foreach (Type t in BakedTypes())
            if (t.Name == typeName)
                return Bake(t);
        return "見つからない: " + typeName;
    }

    static string Bake(Type t)
    {
        System.IO.Directory.CreateDirectory(BakedUiPrefab.AssetDir);
        var go = new GameObject(t.Name);
        try
        {
            go.layer = 5; // UI
            var comp = (IBakedUi)go.AddComponent(t);
            comp.BakeLayout();
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, PrefabPathOf(t));
            return saved != null ? "作った: " + t.Name : "失敗: " + t.Name;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return "失敗: " + t.Name + " (" + e.Message + ")";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
#endif
