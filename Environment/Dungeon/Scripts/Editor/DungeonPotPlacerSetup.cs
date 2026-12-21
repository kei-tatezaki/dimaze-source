using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// ダンジョン中のモジュールプレハブに <see cref="DungeonPotPlacer"/> を一括で仕込むエディタツール。
    /// Tools > Dungeon > Pot Placer Setup
    ///
    /// <see cref="DungeonRoomDressingSetup"/> の壺版。プレハブを 1 つずつ手で触らずに
    /// 「どこを歩いても壺がある」状態にするための入口。
    /// </summary>
    public class DungeonPotPlacerSetup : EditorWindow
    {
        const string PrefabRoot = "Assets/_Project/RogueAI/Environment/Dungeon/prefab";
        const string PotPrefabPath = "Assets/_Project/RogueAI/PotCrusherCore/Prefabs/Pot_Normal.prefab";

        [Tooltip("既に付いているプレーサーの設定も上書きするか")]
        bool overwriteExisting;

        bool includeRooms = true;
        bool includeCorridors = true;
        bool includeBoss;
        bool includeStart;

        GameObject potPrefab;
        GameObject rarePotPrefab;

        [Range(0f, 3f)] float densityScale = 1f;

        Vector2 scroll;
        string lastReport = "";

        [MenuItem("Tools/Dungeon/Pot Placer Setup")]
        static void Open() =>
            GetWindow<DungeonPotPlacerSetup>("Pot Placer").minSize = new Vector2(460, 420);

        void OnEnable()
        {
            if (potPrefab == null)
                potPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PotPrefabPath);
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("壺プレハブ", EditorStyles.boldLabel);
            potPrefab = (GameObject)EditorGUILayout.ObjectField(
                new GUIContent("通常の壺", "PotBreakable を持つプレハブ"),
                potPrefab, typeof(GameObject), false);
            rarePotPrefab = (GameObject)EditorGUILayout.ObjectField(
                new GUIContent("レア壺 (任意)",
                               "未設定なら通常プレハブの rewardIsRare を立てて代用する"),
                rarePotPrefab, typeof(GameObject), false);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("対象", EditorStyles.boldLabel);
            includeRooms = EditorGUILayout.Toggle("通常の部屋", includeRooms);
            includeCorridors = EditorGUILayout.Toggle("通路・廊下", includeCorridors);
            includeBoss = EditorGUILayout.Toggle("ボス部屋", includeBoss);
            includeStart = EditorGUILayout.Toggle("開始部屋", includeStart);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("密度", EditorStyles.boldLabel);
            densityScale = EditorGUILayout.Slider(
                new GUIContent("倍率", "1.0 で標準 (部屋 2〜5 個 / 廊下 1〜2 個)"),
                densityScale, 0f, 3f);

            EditorGUILayout.Space(10);
            overwriteExisting = EditorGUILayout.Toggle(
                new GUIContent("既存の設定も上書きする",
                               "OFF なら未設定のプレハブに足すだけで、手で調整した値は残す"),
                overwriteExisting);

            EditorGUILayout.Space(6);
            EditorGUILayout.HelpBox(
                PrefabRoot + " 以下の DungeonModule を持つプレハブに\n" +
                "DungeonPotPlacer を付け、種別に応じた既定値を入れます。\n" +
                "壺は NavMesh に焼かれません (壊した後に穴が残らないようにするため)。",
                MessageType.Info);

            using (new EditorGUI.DisabledScope(potPrefab == null && rarePotPrefab == null))
            {
                if (GUILayout.Button("全プレハブに適用", GUILayout.Height(28)))
                    ApplyToPrefabs();
            }

            if (GUILayout.Button("全プレハブから取り外す"))
                RemoveFromPrefabs();

            EditorGUILayout.Space(12);
            if (!string.IsNullOrEmpty(lastReport))
            {
                EditorGUILayout.LabelField("結果", EditorStyles.boldLabel);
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

                    var placer = contents.GetComponent<DungeonPotPlacer>();
                    bool isNew = placer == null;
                    if (isNew) placer = contents.AddComponent<DungeonPotPlacer>();

                    if (!isNew && !overwriteExisting)
                    {
                        skipped++;
                        log.AppendLine($"skip [{kind}] {Path.GetFileName(path)} (既に設定あり)");
                        continue;
                    }

                    ApplyDefaults(placer, kind);
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    touched++;
                    log.AppendLine($"{(isNew ? "add " : "set ")} [{kind}] {Path.GetFileName(path)}" +
                                   $"  {placer.minPots}〜{placer.maxPots}個");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            lastReport = $"適用 {touched} 件 / スキップ {skipped} 件 / 対象外 {outOfScope} 件\n\n" + log;
            Debug.Log("[PotPlacerSetup]\n" + lastReport);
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
                    var placer = contents.GetComponent<DungeonPotPlacer>();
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
            Debug.Log("[PotPlacerSetup]\n" + lastReport);
        }

        static List<string> FindModulePrefabs()
        {
            var result = new List<string>();
            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabRoot });

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null) continue;
                if (asset.GetComponent<DungeonModule>() == null) continue;
                result.Add(path);
            }
            return result;
        }

        /// <summary>PackCorridorL / T は kind が Room のまま保存されているので名前でも廊下扱いにする。</summary>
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

        void ApplyDefaults(DungeonPotPlacer p, ModuleKind kind)
        {
            p.potPrefabs = new List<GameObject>();
            if (potPrefab != null) p.potPrefabs.Add(potPrefab);
            p.rarePotPrefab = rarePotPrefab;

            p.placeOnStart = true;
            p.seedFromWorldPosition = true;
            p.snapToGroundByBounds = true;
            p.randomYaw = true;
            p.castShadows = false;
            p.bakeIntoNavMesh = false;
            p.footprintRadius = 0.55f;
            p.scaleRange = new Vector2(0.9f, 1.15f);
            p.attemptsPerPot = 24;

            int lo, hi;
            switch (kind)
            {
                case ModuleKind.Corridor:
                case ModuleKind.Junction:
                case ModuleKind.Stair:
                    // 廊下は通行が第一。必ず壁際、中央は空けない(そもそも狭い)
                    lo = 1; hi = 2;
                    p.potsPer100SqM = 6f;
                    p.hugWallChance = 1f;
                    p.wallInset = 0.6f;
                    p.doorClearRadius = 1.8f;
                    p.centerClearRadius = 0f;
                    p.minFloorSpan = 1.6f;
                    p.rareChance = 0.04f;
                    break;

                case ModuleKind.Boss:
                    // 広い。戦闘スペースは大きく空けて外周だけ
                    lo = 3; hi = 6;
                    p.potsPer100SqM = 2f;
                    p.hugWallChance = 0.9f;
                    p.wallInset = 0.9f;
                    p.doorClearRadius = 3f;
                    p.centerClearRadius = 12f;
                    p.minFloorSpan = 2f;
                    p.rareChance = 0.2f;
                    break;

                case ModuleKind.Start:
                    // チュートリアル代わり。目に入る位置に少しだけ
                    lo = 2; hi = 3;
                    p.potsPer100SqM = 3f;
                    p.hugWallChance = 0.6f;
                    p.wallInset = 0.8f;
                    p.doorClearRadius = 2.2f;
                    p.centerClearRadius = 4f;
                    p.minFloorSpan = 2f;
                    p.rareChance = 0f;
                    break;

                default:
                    lo = 2; hi = 5;
                    p.potsPer100SqM = 3.5f;
                    p.hugWallChance = 0.7f;
                    p.wallInset = 0.8f;
                    p.doorClearRadius = 2.2f;
                    p.centerClearRadius = 3.5f;
                    p.minFloorSpan = 2f;
                    p.rareChance = 0.08f;
                    break;
            }

            p.minPots = Mathf.Max(0, Mathf.RoundToInt(lo * densityScale));
            p.maxPots = Mathf.Max(p.minPots, Mathf.RoundToInt(hi * densityScale));
            p.potsPer100SqM *= densityScale;
        }
    }
}
