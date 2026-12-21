using UnityEditor;
using UnityEngine;

/// <summary>
/// バックパックの容量リング（BackpackCapacityRing / Track / Fill）を
/// Main Canvas プレハブへ実体として焼き込む。
///
/// 実行時生成のままだと、生成された瞬間のアイコン座標を写す作りのため、
/// 生成が早すぎた（レイアウト未確定・HUD の登場演出の最中）ときに位置が焼き付いてズレる。
/// プレハブに最初から入れておけば、その事故が起きようがない。
///
/// 焼き込みは実行時と同じ EnsureRing() を通すので、手で組むのと違って必ず同一になる。
/// リングの太さ（ringThickness）や大きさ（ringScale）を変えたら、もう一度実行すること。
/// </summary>
public static class BackpackCapacityRingBaker
{
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";

    [MenuItem("Tools/UI/Bake Backpack Capacity Ring Into Main Canvas")]
    static void BakeIntoMainCanvas()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(MainCanvasPrefabPath);
        if (root == null)
        {
            Debug.LogError("[BackpackCapacityRingBaker] プレハブを開けませんでした: " + MainCanvasPrefabPath);
            return;
        }

        bool baked = false;
        string ringPath = null;

        try
        {
            BackpackCapacityRingUI ring = root.GetComponentInChildren<BackpackCapacityRingUI>(true);
            if (ring == null)
            {
                Debug.LogError(
                    "[BackpackCapacityRingBaker] BackpackCapacityRingUI が Main Canvas に見つかりません。"
                    + " PlayerPanel/backpack に付いているか確認してください。");
                return;
            }

            ring.EditorBakeRing();

            Transform ringRoot = ring.transform.parent != null
                ? ring.transform.parent.Find("BackpackCapacityRing")
                : null;

            if (ringRoot == null)
            {
                Debug.LogError("[BackpackCapacityRingBaker] リングの生成に失敗しました。");
                return;
            }

            ringPath = GetHierarchyPath(ringRoot);
            PrefabUtility.SaveAsPrefabAsset(root, MainCanvasPrefabPath, out baked);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        if (!baked)
        {
            Debug.LogError("[BackpackCapacityRingBaker] プレハブの保存に失敗しました: " + MainCanvasPrefabPath);
            return;
        }

        Debug.Log(
            "[BackpackCapacityRingBaker] 容量リングを焼き込みました: " + ringPath
            + "\nスプライトは実行時に手続き生成するため、エディタ上では Image を切ってあります（正常）。");
    }

    static string GetHierarchyPath(Transform target)
    {
        string path = target.name;
        for (Transform t = target.parent; t != null; t = t.parent)
            path = t.name + "/" + path;

        return path;
    }
}
