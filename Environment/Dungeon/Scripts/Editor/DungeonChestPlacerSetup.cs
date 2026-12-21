using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// モジュールプレハブに <see cref="DungeonChestPlacer"/> を一括で仕込む。
    /// Tools > Dungeon > Chest Placer Setup
    ///
    /// <see cref="DungeonPotPlacerSetup"/> の宝箱版。壺と違って「1 モジュールに最大 1 個・低確率」
    /// なので、既定値は部屋の種別ごとに確率だけを変えている。
    /// </summary>
    public class DungeonChestPlacerSetup : EditorWindow
    {
        const string PrefabRoot = "Assets/_Project/RogueAI/Environment/Dungeon/prefab";
        const string ChestPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/P_GrassTreasureChest.prefab";

        GameObject chestPrefab;

        bool includeRooms = true;
        bool includeCorridors;
        bool includeBoss;
        bool includeStart;

        [Tooltip("既に付いているプレーサーの設定も上書きするか")]
        bool overwriteExisting;

        [Range(0f, 3f)] float chanceScale = 1f;

        Vector2 scroll;
        string lastReport = "";

        [MenuItem("Tools/Dungeon/Chest Placer Setup")]
        static void Open() =>
            GetWindow<DungeonChestPlacerSetup>("Chest Placer").minSize = new Vector2(460, 380);

        void OnEnable()
        {
            if (chestPrefab == null)
                chestPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ChestPrefabPath);
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("宝箱プレハブ", EditorStyles.boldLabel);
            chestPrefab = (GameObject)EditorGUILayout.ObjectField(
                new GUIContent("宝箱", "WorldTreasureChest を持つプレハブ"),
                chestPrefab, typeof(GameObject), false);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("対象", EditorStyles.boldLabel);
            includeRooms = EditorGUILayout.Toggle("通常の部屋", includeRooms);
            includeCorridors = EditorGUILayout.Toggle("通路・廊下", includeCorridors);
            includeBoss = EditorGUILayout.Toggle("ボス部屋", includeBoss);
            includeStart = EditorGUILayout.Toggle("開始部屋", includeStart);

            EditorGUILayout.Space(10);
            chanceScale = EditorGUILayout.Slider(
                new GUIContent("確率の倍率", "1.0 で標準（通常の部屋 18%）"),
                chanceScale, 0f, 3f);

            overwriteExisting = EditorGUILayout.Toggle(
                new GUIContent("既存の設定も上書きする"), overwriteExisting);

            EditorGUILayout.Space(6);
            EditorGUILayout.HelpBox(
                "宝箱は 1 モジュールに最大 1 個です。\n" +
                "レア度は層の深さから抽選され、見た目（鉄 / 銀 / 金）と\n" +
                "中から出る武器の最低レア度が同時に決まります。",
                MessageType.Info);

            using (new EditorGUI.DisabledScope(chestPrefab == null))
            {
                if (GUILayout.Button("全プレハブに適用", GUILayout.Height(28)))
                    ApplyToPrefabs();
            }

            if (GUILayout.Button("全プレハブから取り外す"))
                RemoveFromPrefabs();

            EditorGUILayout.Space(12);
            if (!string.IsNullOrEmpty(lastReport))
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                EditorGUILayout.TextArea(lastReport, GUILayout.ExpandHeight(true));
                EditorGUILayout.EndScrollView();
            }
        }

        // ==================================================================
        void ApplyToPrefabs()
        {
            var log = new System.Text.StringBuilder();
            int touched = 0, skipped = 0, outOfScope = 0;

            foreach (string path in FindModulePrefabs())
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    ModuleKind kind = ResolveKind(contents);
                    if (!IsInScope(kind)) { outOfScope++; continue; }

                    var placer = contents.GetComponent<DungeonChestPlacer>();
                    bool isNew = placer == null;
                    if (isNew) placer = contents.AddComponent<DungeonChestPlacer>();

                    if (!isNew && !overwriteExisting)
                    {
                        skipped++;
                        continue;
                    }

                    ApplyDefaults(placer, kind);
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    touched++;
                    log.AppendLine($"{(isNew ? "add " : "set ")} [{kind}] {Path.GetFileName(path)}" +
                                   $"  {placer.chestChance:P0}");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            lastReport = $"適用 {touched} 件 / スキップ {skipped} 件 / 対象外 {outOfScope} 件\n\n" + log;
            Debug.Log("[ChestPlacerSetup]\n" + lastReport);
        }

        void RemoveFromPrefabs()
        {
            var log = new System.Text.StringBuilder();
            int removed = 0;

            foreach (string path in FindModulePrefabs())
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var placer = contents.GetComponent<DungeonChestPlacer>();
                    if (placer == null) continue;

                    DestroyImmediate(placer, true);
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    removed++;
                    log.AppendLine("remove " + Path.GetFileName(path));
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            lastReport = $"取り外し {removed} 件\n\n" + log;
            Debug.Log("[ChestPlacerSetup]\n" + lastReport);
        }

        static List<string> FindModulePrefabs()
        {
            var result = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { PrefabRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null) continue;
                if (asset.GetComponent<DungeonModule>() == null) continue;
                result.Add(path);
            }
            return result;
        }

        static ModuleKind ResolveKind(GameObject contents)
        {
            ModuleKind kind = contents.GetComponent<DungeonModule>().kind;
            if (contents.name.StartsWith("PackCorridor")) kind = ModuleKind.Corridor;
            return kind;
        }

        bool IsInScope(ModuleKind kind)
        {
            switch (kind)
            {
                case ModuleKind.Corridor:
                case ModuleKind.Junction:
                case ModuleKind.Stair:
                    return includeCorridors;
                case ModuleKind.Boss: return includeBoss;
                case ModuleKind.Start: return includeStart;
                default: return includeRooms;
            }
        }

        void ApplyDefaults(DungeonChestPlacer p, ModuleKind kind)
        {
            p.chestPrefab = chestPrefab;
            p.maxChests = 1;
            p.placeOnStart = true;
            p.seedFromWorldPosition = true;
            p.snapToGroundByBounds = true;
            p.faceRoomCenter = true;
            p.castShadows = true;
            p.bakeIntoNavMesh = false;
            p.rollRarityByDepth = true;
            p.rarityDepthBonus = 0;

            float chance;
            switch (kind)
            {
                case ModuleKind.Corridor:
                case ModuleKind.Junction:
                case ModuleKind.Stair:
                    // 廊下は基本置かない。置くとしても端の行き止まり感が欲しい
                    chance = 0.05f;
                    p.wallInset = 1.0f;
                    p.doorClearRadius = 3.5f;
                    p.centerClearRadius = 0f;
                    p.minFloorSpan = 2.6f;
                    break;

                case ModuleKind.Boss:
                    // ボス部屋は戦闘が主役。宝箱は隅に 1 つ、少し良いものが出る
                    chance = 0.5f;
                    p.wallInset = 1.4f;
                    p.doorClearRadius = 4f;
                    p.centerClearRadius = 13f;
                    p.minFloorSpan = 3f;
                    p.rarityDepthBonus = 3;
                    break;

                case ModuleKind.Start:
                    chance = 0f;
                    p.wallInset = 1.2f;
                    p.doorClearRadius = 3f;
                    p.centerClearRadius = 4f;
                    p.minFloorSpan = 2.6f;
                    break;

                default:
                    chance = 0.18f;
                    p.wallInset = 1.1f;
                    p.doorClearRadius = 3f;
                    p.centerClearRadius = 4f;
                    p.minFloorSpan = 2.4f;
                    break;
            }

            p.chestChance = Mathf.Clamp01(chance * chanceScale);
        }
    }
}
