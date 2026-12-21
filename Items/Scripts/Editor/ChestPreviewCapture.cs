using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// レア度 5 段階の宝箱を並べてコマ撮りする。Play に入らず見た目だけ確かめるためのもの。
/// 出力は <c>Items/Preview~/Chest_Rarity_Row.png</c>（`~` 付きなので Unity は取り込まない）。
///
/// 開いているシーンの中に作るが、原点から遠く離した場所（y = -500）で撮るので
/// 背景に部屋や地面が写り込まない。撮り終わったら必ず消す。
///
/// メニュー: DIMAZE > Art > Capture Chest Rarity Row
/// </summary>
public static class ChestPreviewCapture
{
    const string PrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/P_GrassTreasureChest.prefab";
    const string OutPath = "Assets/_Project/RogueAI/Items/Preview~/Chest_Rarity_Row.png";

    [MenuItem("DIMAZE/Art/Capture Chest Rarity Row")]
    public static void Capture()
    {
        var rarities = new[]
        {
            ItemRarity.Common, ItemRarity.Uncommon, ItemRarity.Rare,
            ItemRarity.Epic, ItemRarity.Legendary,
        };

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Debug.LogError($"[ChestPreviewCapture] プレハブが無い: {PrefabPath}");
            return;
        }

        var root = new GameObject("__chest_preview");
        root.transform.position = new Vector3(0f, -500f, 0f);

        const float Spacing = 1.7f;
        for (int i = 0; i < rarities.Length; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetParent(root.transform, false);
            inst.transform.localPosition = new Vector3((i - 2) * Spacing, 0f, 0f);
            inst.transform.localRotation = Quaternion.Euler(0f, 20f, 0f);

            var visual = inst.GetComponent<ChestRarityVisual>();
            if (visual != null)
                visual.ApplyRarity(rarities[i]);
        }

        var lightGo = new GameObject("__preview_light");
        lightGo.transform.SetParent(root.transform, false);
        var li = lightGo.AddComponent<Light>();
        li.type = LightType.Directional;
        li.intensity = 1.15f;
        li.color = new Color(1f, 0.97f, 0.92f);
        lightGo.transform.rotation = Quaternion.Euler(40f, -35f, 0f);

        var camGo = new GameObject("__preview_cam");
        camGo.transform.SetParent(root.transform, false);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.13f, 0.14f, 0.16f);
        cam.fieldOfView = 22f;
        camGo.transform.position = root.transform.position + new Vector3(0f, 3.2f, -9.0f);
        camGo.transform.LookAt(root.transform.position + new Vector3(0f, 0.45f, 0f));

        const int W = 1600, H = 520;
        var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
        cam.targetTexture = rt;
        cam.Render();

        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0f, 0f, W, H), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        cam.targetTexture = null;

        Directory.CreateDirectory(Path.GetDirectoryName(OutPath));
        File.WriteAllBytes(OutPath, tex.EncodeToPNG());

        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(root);
        Object.DestroyImmediate(rt);

        Debug.Log($"[ChestPreviewCapture] 撮った → {OutPath}");
    }
}
