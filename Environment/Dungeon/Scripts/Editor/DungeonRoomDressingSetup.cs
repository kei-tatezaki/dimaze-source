using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// 部屋の作り込みを一括で仕込むエディタツール。
    ///   1) 装飾カタログ(石造り / 草原)をプロジェクトのアセットから組み立てる
    ///   2) 部屋・廊下プレハブに DungeonRoomDresser を付けてカタログを割り当てる
    ///
    /// プレハブを 1 つずつ手で触らずに全部屋のクオリティを上げるための入口。
    /// Tools > Dungeon > Room Dressing Setup
    /// </summary>
    public class DungeonRoomDressingSetup : EditorWindow
    {
        const string KitPrefabs = "Assets/_Project/RogueAI/Dungeonstagemodel/DungeonModularPack/Prefabs/";
        const string TripleDeco = "Assets/_Project/RogueAI/Dungeonstagemodel/Triple Dungeon Pack/Red Dungeon/prefabs/decorations/";
        const string TripleFx = "Assets/_Project/RogueAI/Dungeonstagemodel/Triple Dungeon Pack/Red Dungeon/prefabs/particles/";
        const string GrassPrefabs = "Assets/_Project/RogueAI/Environment/GrassRoom/Prefabs/";

        const string CatalogFolder = "Assets/_Project/RogueAI/Environment/Dungeon/Dressing";
        const string StoneCatalogPath = CatalogFolder + "/DungeonRoomDressing_Stone.asset";
        const string GrasslandCatalogPath = CatalogFolder + "/DungeonRoomDressing_Grassland.asset";

        const string PrefabRoot = "Assets/_Project/RogueAI/Environment/Dungeon/prefab";
        const string GrasslandPrefabRoot = PrefabRoot + "/Grassland";

        bool overwriteExistingCatalogs = true;
        bool overwriteDresserSettings;

        [Tooltip("OFF: 柱と松明だけ。ON: 樽・檻などの小物テーマも入れる")]
        bool includeProps;
        Vector2 scroll;
        string lastReport = "";

        [MenuItem("Tools/Dungeon/Room Dressing Setup")]
        static void Open() =>
            GetWindow<DungeonRoomDressingSetup>("Room Dressing").minSize = new Vector2(460, 460);

        void OnGUI()
        {
            EditorGUILayout.LabelField("1. 装飾カタログ", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "壁につける柱と松明をまとめたカタログを 2 つ作ります(石造り / 草原)。\n" +
                "中身は後から自由に差し替えられます。",
                MessageType.Info);
            overwriteExistingCatalogs = EditorGUILayout.Toggle("既存のカタログを上書きする", overwriteExistingCatalogs);
            includeProps = EditorGUILayout.Toggle(
                new GUIContent("小物テーマも入れる",
                               "OFF: 柱と松明だけ。ON: 樽・檻・瓦礫などの小物テーマを追加する"),
                includeProps);

            if (GUILayout.Button("カタログを作成 / 更新", GUILayout.Height(28)))
                BuildCatalogs();

            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField("2. プレハブへ適用", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Environment/Dungeon/prefab 以下の DungeonModule を持つプレハブに\n" +
                "DungeonRoomDresser を付け、種別(部屋 / 廊下 / ボス)に応じた既定値を入れます。\n" +
                "Grassland フォルダ配下は草原カタログ、それ以外は石造りカタログ。",
                MessageType.Info);
            overwriteDresserSettings = EditorGUILayout.Toggle(
                new GUIContent("既に付いているドレッサーの設定も上書きする",
                               "OFF なら未設定のプレハブに足すだけで、手で調整した値は残す"),
                overwriteDresserSettings);

            if (GUILayout.Button("全プレハブに適用", GUILayout.Height(28)))
                ApplyToPrefabs();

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
        //  カタログ
        // ==================================================================
        void BuildCatalogs()
        {
            Directory.CreateDirectory(CatalogFolder);
            var log = new System.Text.StringBuilder();

            log.AppendLine(BuildCatalog(StoneCatalogPath, grassland: false));
            log.AppendLine(BuildCatalog(GrasslandCatalogPath, grassland: true));

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            lastReport = log.ToString();
            Debug.Log("[RoomDressingSetup]\n" + lastReport);
        }

        string BuildCatalog(string path, bool grassland)
        {
            var existing = AssetDatabase.LoadAssetAtPath<DungeonRoomDressingCatalog>(path);
            if (existing != null && !overwriteExistingCatalogs)
                return $"skip (既存): {path}";

            DungeonRoomDressingCatalog catalog = existing;
            bool isNew = catalog == null;
            if (isNew) catalog = CreateInstance<DungeonRoomDressingCatalog>();

            catalog.pillarPrefabs = new List<GameObject>();
            catalog.torchPrefabs = new List<GameObject>();
            catalog.themes = new List<DungeonRoomDressingCatalog.Theme>();

            var missing = new List<string>();

            AddIfFound(catalog.pillarPrefabs, KitPrefabs + "Pillar_A.prefab", missing);
            AddIfFound(catalog.torchPrefabs, KitPrefabs + "Torch_A.prefab", missing);
            AddIfFound(catalog.torchPrefabs, KitPrefabs + "Torch_B.prefab", missing);
            catalog.torchFlamePrefab = Load(TripleFx + "fire particle.prefab", missing);

            if (includeProps)
            {
                catalog.themes.Add(BuildStorageTheme(missing));
                catalog.themes.Add(BuildPrisonTheme(missing));
                catalog.themes.Add(BuildRuinTheme(missing));
                catalog.themes.Add(new DungeonRoomDressingCatalog.Theme
                {
                    // 全部の部屋が散らかっていると疲れるので、何も置かない部屋を混ぜる
                    themeName = "がらん",
                    weight = 0.7f,
                });

                if (grassland)
                    catalog.themes.Add(BuildOvergrownTheme(missing));
            }

            if (isNew) AssetDatabase.CreateAsset(catalog, path);
            EditorUtility.SetDirty(catalog);

            string result = (isNew ? "created: " : "updated: ") + path +
                            $"  (テーマ{catalog.themes.Count}件)";
            if (missing.Count > 0)
                result += "\n    見つからなかったアセット: " + string.Join(", ", missing);
            return result;
        }

        // footprintRadius は実測の半径より少し大きめに。小さいと壁にめり込み、大きいと部屋の中央へ出てくる。
        // 標準の部屋が 16m 四方 / 壁 4m なので、幅 2m を超える物は minWallH で背の高い部屋に限定する。

        DungeonRoomDressingCatalog.Theme BuildStorageTheme(List<string> missing) =>
            new DungeonRoomDressingCatalog.Theme
            {
                themeName = "倉庫",
                weight = 1f,
                wallProps = new List<DungeonRoomDressingCatalog.Entry>
                {
                    Entry(TripleDeco + "barrel.prefab", missing, w: 1.6f, r: 0.65f, off: 0.15f, scale: new Vector2(0.9f, 1.15f)),
                    Entry(TripleDeco + "bowl.prefab", missing, w: 0.8f, r: 0.65f, off: 0.25f),
                    Entry(TripleDeco + "fencing__small.prefab", missing, w: 0.7f, r: 1.15f, off: 0.05f),
                    Entry(KitPrefabs + "Handrail_A.prefab", missing, w: 0.5f, r: 1.15f, off: 0.02f),
                },
                floorProps = new List<DungeonRoomDressingCatalog.Entry>
                {
                    Entry(TripleDeco + "barrel.prefab", missing, w: 1f, r: 0.85f, face: false, scale: new Vector2(0.9f, 1.15f)),
                    Entry(TripleDeco + "bowl.prefab", missing, w: 0.7f, r: 0.85f, face: false),
                },
            };

        DungeonRoomDressingCatalog.Theme BuildPrisonTheme(List<string> missing) =>
            new DungeonRoomDressingCatalog.Theme
            {
                themeName = "牢屋",
                weight = 0.8f,
                wallProps = new List<DungeonRoomDressingCatalog.Entry>
                {
                    Entry(TripleDeco + "cage_01.prefab", missing, w: 1f, r: 1f, off: 0.1f, minWallH: 3.2f),
                    Entry(TripleDeco + "fencing__small.prefab", missing, w: 1.2f, r: 1.15f, off: 0.05f),
                    Entry(TripleDeco + "barrel.prefab", missing, w: 0.5f, r: 0.65f, off: 0.15f),
                },
                floorProps = new List<DungeonRoomDressingCatalog.Entry>
                {
                    Entry(TripleDeco + "cage_02.prefab", missing, w: 1f, r: 1.7f, face: false, minWallH: 3f),
                },
            };

        DungeonRoomDressingCatalog.Theme BuildRuinTheme(List<string> missing) =>
            new DungeonRoomDressingCatalog.Theme
            {
                themeName = "廃墟",
                weight = 0.9f,
                wallProps = new List<DungeonRoomDressingCatalog.Entry>
                {
                    // Pillar_B は 2m の短い柱。壁際に置くと折れた柱に見える
                    Entry(KitPrefabs + "Pillar_B.prefab", missing, w: 1.4f, r: 0.55f, off: 0.1f),
                    Entry(TripleDeco + "fencing__corner.prefab", missing, w: 0.7f, r: 0.95f, off: 0.1f),
                    Entry(KitPrefabs + "Handrail_A.prefab", missing, w: 0.9f, r: 1.15f, off: 0.02f),
                    Entry(TripleDeco + "bowl.prefab", missing, w: 0.5f, r: 0.65f, off: 0.25f),
                    // 大きい瓦礫。天井の高い部屋(ボス部屋など)にだけ出す
                    Entry(TripleDeco + "obj_01 1.prefab", missing, w: 0.8f, r: 1.6f, off: 0.2f, minWallH: 5.5f),
                },
                floorProps = new List<DungeonRoomDressingCatalog.Entry>
                {
                    Entry(KitPrefabs + "Pillar_B.prefab", missing, w: 1f, r: 0.6f, face: false),
                    Entry(TripleDeco + "obj_01 1.prefab", missing, w: 0.5f, r: 1.6f, face: false, minWallH: 5.5f),
                },
            };

        /// <summary>草原レイヤー用。壁際に草を寄せて、石の部屋が自然に侵食されている感じを出す。</summary>
        DungeonRoomDressingCatalog.Theme BuildOvergrownTheme(List<string> missing)
        {
            var wall = new List<DungeonRoomDressingCatalog.Entry>();
            foreach (string n in new[] { "Grass_Tile_A", "Grass_Tile_B", "Grass_Tile_C" })
            {
                // 草は NavMesh に焼かれると床が塞がるので blocksNavigation = false が必須
                var e = Entry(GrassPrefabs + n + ".prefab", missing,
                              w: 1f, r: 0.55f, off: 0.05f, face: false, nav: false,
                              scale: new Vector2(0.8f, 1.2f));
                if (e != null) wall.Add(e);
            }
            wall.Add(Entry(TripleDeco + "barrel.prefab", missing, w: 0.3f, r: 0.7f, off: 0.2f));

            return new DungeonRoomDressingCatalog.Theme
            {
                themeName = "草に侵食",
                weight = 1f,
                wallProps = wall,
                floorProps = new List<DungeonRoomDressingCatalog.Entry>
                {
                    Entry(TripleDeco + "bowl.prefab", missing, w: 1f, r: 0.9f, face: false),
                },
            };
        }

        // ==================================================================
        //  プレハブへ適用
        // ==================================================================
        void ApplyToPrefabs()
        {
            var stone = AssetDatabase.LoadAssetAtPath<DungeonRoomDressingCatalog>(StoneCatalogPath);
            var grass = AssetDatabase.LoadAssetAtPath<DungeonRoomDressingCatalog>(GrasslandCatalogPath);

            if (stone == null && grass == null)
            {
                lastReport = "カタログがまだありません。先に「カタログを作成 / 更新」を押してください。";
                return;
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabRoot });
            var log = new System.Text.StringBuilder();
            int touched = 0, skipped = 0;

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null) continue;

                var module = asset.GetComponent<DungeonModule>();
                if (module == null) { continue; }

                bool isGrassland = path.StartsWith(GrasslandPrefabRoot);
                DungeonRoomDressingCatalog catalog = isGrassland ? (grass ?? stone) : (stone ?? grass);

                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var dresser = contents.GetComponent<DungeonRoomDresser>();
                    bool isNew = dresser == null;
                    if (isNew) dresser = contents.AddComponent<DungeonRoomDresser>();

                    if (isNew || overwriteDresserSettings)
                    {
                        // PackCorridorL / T は kind が Room のまま保存されているので名前でも廊下扱いにする
                        ModuleKind kind = contents.GetComponent<DungeonModule>().kind;
                        if (contents.name.StartsWith("PackCorridor")) kind = ModuleKind.Corridor;

                        ApplyDefaults(dresser, kind, catalog, includeProps);
                        PrefabUtility.SaveAsPrefabAsset(contents, path);
                        touched++;
                        log.AppendLine($"{(isNew ? "add " : "set ")} [{module.kind}] {Path.GetFileName(path)}" +
                                       $"  <- {catalog.name}");
                    }
                    else
                    {
                        skipped++;
                        log.AppendLine($"skip [{module.kind}] {Path.GetFileName(path)} (既に設定あり)");
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            lastReport = $"適用 {touched} 件 / スキップ {skipped} 件\n\n" + log;
            Debug.Log("[RoomDressingSetup]\n" + lastReport);
        }

        /// <summary>モジュール種別ごとの既定値。軽さ優先の値で入れる。</summary>
        static void ApplyDefaults(DungeonRoomDresser d, ModuleKind kind,
                                  DungeonRoomDressingCatalog catalog, bool withProps)
        {
            d.catalog = catalog;
            d.dressOnStart = true;
            d.propsCastShadows = false;
            d.pillarsCastShadows = true;
            d.stripPropLights = true;
            d.torchLightShadows = false;
            d.seedFromWorldPosition = true;

            // 既定値をコードで変えても、既に保存済みのプレハブには効かないので明示的に入れ直す
            d.pillarMergeDistance = 1.2f;
            d.existingPillarSkipRadius = 1.5f;
            d.matchPillarHeightToWall = true;
            d.doorwayMinClearWidth = 2f;
            d.torchHeight = 2.6f;
            d.torchWallOffset = 0.02f;
            d.torchLightRange = 10f;
            d.torchLightIntensity = 3.5f;
            d.torchLightFlicker = true;
            d.wallPropSpacing = 3.5f;
            d.wallPropChance = 0.55f;
            d.doorClearRadius = 3.5f;

            switch (kind)
            {
                case ModuleKind.Corridor:
                case ModuleKind.Junction:
                    // 廊下は通行が第一。柱は角だけ、小物は置かない
                    d.placeCornerPillars = true;
                    d.placeDoorJambPillars = false;
                    d.placeTorches = true;
                    d.torchSpacing = 5f;
                    d.maxTorches = 2;
                    d.maxTorchLights = 1;
                    d.placeProps = false;
                    d.maxWallProps = 0;
                    d.maxFloorProps = 0;
                    break;

                case ModuleKind.Boss:
                    // 広いので松明は多め、床の中央は大きく空ける
                    d.placeCornerPillars = true;
                    d.placeDoorJambPillars = true;
                    d.placeTorches = true;
                    d.torchSpacing = 8f;
                    d.maxTorches = 8;
                    d.maxTorchLights = 4;
                    d.placeProps = true;
                    d.maxWallProps = 8;
                    d.maxFloorProps = 0;
                    d.centerClearRadius = 12f;
                    break;

                case ModuleKind.Start:
                    // 最初の部屋は視界を確保したい。飾りは控えめ
                    d.placeCornerPillars = true;
                    d.placeDoorJambPillars = true;
                    d.placeTorches = true;
                    d.torchSpacing = 6f;
                    d.maxTorches = 4;
                    d.maxTorchLights = 2;
                    d.placeProps = true;
                    d.maxWallProps = 4;
                    d.maxFloorProps = 0;
                    d.centerClearRadius = 6f;
                    break;

                default:
                    d.placeCornerPillars = true;
                    d.placeDoorJambPillars = true;
                    d.placeTorches = true;
                    d.torchSpacing = 7f;
                    d.maxTorches = 5;
                    d.maxTorchLights = 2;
                    d.placeProps = true;
                    d.maxWallProps = 6;
                    d.maxFloorProps = 2;
                    d.centerClearRadius = 4.5f;
                    break;
            }

            // 小物を使わない設定なら、種別ごとの値を上書きして完全に切る
            if (!withProps)
            {
                d.placeProps = false;
                d.maxWallProps = 0;
                d.maxFloorProps = 0;
            }
        }

        // ==================================================================
        //  ヘルパー
        // ==================================================================
        static GameObject Load(string path, List<string> missing)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) missing.Add(Path.GetFileNameWithoutExtension(path));
            return go;
        }

        static void AddIfFound(List<GameObject> list, string path, List<string> missing)
        {
            GameObject go = Load(path, missing);
            if (go != null) list.Add(go);
        }

        static DungeonRoomDressingCatalog.Entry Entry(
            string path, List<string> missing,
            float w = 1f, float r = 0.8f, float off = 0.3f,
            bool face = true, bool nav = true, float minWallH = 0f,
            Vector2? scale = null)
        {
            GameObject prefab = Load(path, missing);
            if (prefab == null) return null;

            return new DungeonRoomDressingCatalog.Entry
            {
                prefab = prefab,
                weight = w,
                footprintRadius = r,
                wallOffset = off,
                faceRoomCenter = face,
                blocksNavigation = nav,
                requiredWallHeight = minWallH,
                scaleRange = scale ?? Vector2.one,
                snapToGroundByBounds = true,
                centerByBounds = true,
            };
        }
    }
}
