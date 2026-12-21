// 動画用の「初期のマップ生成」（2026-11-16）
// 今のダンジョン生成（ModularDungeonGenerator）と同じ種・同じ層の設定で間取りを作り、
// 部屋ごとに灰色の箱（床 = 平たい箱、壁 = 薄い箱、出入口 = 壁の切れ目）へ置き換える。
// 生成の中身は書き換えない。生成した結果（各部屋の床・壁の位置と大きさ）を読んで箱を置くだけ。
//
// ・エディタ専用（Editor フォルダ）。ゲーム本体・ビルドには入らない
// ・Play 中に使うと、ゲームの層と完全に同じ間取りになる（部屋のスクリプトが Play 中にだけ動き、
//   部屋の大きさの判定が変わるため。止まっている時は少しずれることがある）
// ・Play 中にプレイしている層と同じ種なら、その層（本物の敵つき）をそのまま「今の層」に使い、
//   敵の位置に Capsule を立てる
// ・止まっている時は専用シーン GreyboxMapVideo.unity（追加で開く）の中だけで作業する。既存のシーンは触らない
// ・使い方: メニュー DIMAZE/動画/初期のマップ生成（箱）
using System;
using System.Collections.Generic;
using System.IO;
using DungeonGen;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DimazeDev.GreyboxMapVideo
{
    public static class GreyboxMapVideo
    {
        public const string Folder = "Assets/_Project/RogueAI/Dev/GreyboxMapVideo";
        public const string ScenePath = Folder + "/GreyboxMapVideo.unity";
        public const string MaterialFolder = Folder + "/Materials";
        const string GameScenePath = "Assets/_Project/RogueAI/Scenes/Gameplay/DungeonScene.unity";
        const string PlayRigName = "GreyboxMapVideo(Play)";

        /// <summary>書き出し先: D:\DIMAZE_clean\Claude outputs\greybox_video\</summary>
        public static string OutputRoot =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "../../Claude outputs/greybox_video"));

        // ---- ゲームと同じ値（DungeonRunController の設定） ----
        const int DepthSeedStride = 104729;
        const int AttemptSeedStride = 7919;
        /// <summary>bootstrapSeedMaxAttempts（ゲームの値 12）。</summary>
        const int SeedAttempts = 12;
        /// <summary>runtimeGeneratorMaxRetries（ゲームの値 8）。</summary>
        const int GeneratorRetryLimit = 8;
        const int BossFloorInterval = 5;

        // ---- 置き場所 ----
        /// <summary>Play 中に種から作る本物の層の置き場（ゲームの層から離す）。</summary>
        static readonly Vector3 PlayRealOrigin = new Vector3(6000f, 0f, 0f);
        /// <summary>箱の層は本物の層からこれだけ離して置く（撮る時に写り込まない距離）。</summary>
        static readonly Vector3 GreyFarOffset = new Vector3(0f, 0f, 1600f);

        // ---- 見た目 ----
        public const float WallHeight = 3f;
        public static readonly Color Background = new Color(0.11f, 0.12f, 0.14f);
        static readonly Color GreyAmbient = new Color(0.42f, 0.43f, 0.46f);
        static readonly Color EnemyColor = new Color(0.78f, 0.47f, 0.43f);

        static readonly string[] WallPrefixes = { "Wall", "DoorFill", "Corner", "Pillar", "Jamb", "Retain" };
        /// <summary>斜めから撮る時に消す天井まわり。</summary>
        static readonly string[] CeilingPrefixes = { "Ceil", "Beam", "Roof", "Header" };

        public enum ViewMode { Greybox, Real, SideBySide }

        public class ModuleInfo
        {
            public int order;
            public ModuleKind kind;
            public string name;
            public Vector3 position;
            public DungeonModule real;
            public Transform greyRoot;
        }

        public class EnemyInfo
        {
            public Transform source;
            public string name;
            public Vector3 position;
            public int moduleOrder;
        }

        public class BuildResult
        {
            public bool ok;
            public bool inPlay;
            /// <summary>Play 中にプレイしている層そのものを使った（本物の敵つき）。</summary>
            public bool fromGame;
            public int runSeed;
            public int depth;
            public int layerSeed;
            public int seedAttempt;
            public string profile;
            public readonly List<ModuleInfo> modules = new List<ModuleInfo>();
            public readonly List<EnemyInfo> enemies = new List<EnemyInfo>();
            /// <summary>本物の層の基準点。箱の層の Greybox の位置がここに対応する。</summary>
            public Vector3 realOrigin;
            /// <summary>箱の層の範囲（Greybox からの相対）。</summary>
            public Bounds localBounds;
            public Transform greyRoot;
            public Transform realRoot;
            public string message;

            /// <summary>部屋ごとの範囲の隅（Greybox からの相対）。斜めのカメラを層の形にぴったり合わせる用。</summary>
            public readonly List<Vector3> localCorners = new List<Vector3>();

            public Bounds GreyBounds => Shift(localBounds, greyRoot != null ? greyRoot.position : realOrigin);
            public Bounds RealBounds => Shift(localBounds, realOrigin);
            /// <summary>互換用（箱の層の範囲）。</summary>
            public Bounds bounds => GreyBounds;
        }

        static Bounds Shift(Bounds b, Vector3 by) => new Bounds(b.center + by, b.size);

        public static BuildResult Last { get; private set; }

        // ================================================================
        //  置き場（止まっている時 = 専用シーン、Play 中 = その場に作る一時の物）
        // ================================================================
        class Rig
        {
            public ModularDungeonGenerator gen;
            public Transform real;
            public Transform grey;
            public Camera top;
            public Camera oblique;
            public Light sun;
        }

        public static bool IsSceneOpen
        {
            get
            {
                Scene s = SceneManager.GetSceneByPath(ScenePath);
                return s.IsValid() && s.isLoaded;
            }
        }

        static Rig GetRig()
        {
            if (Application.isPlaying)
                return GetPlayRig();

            Scene s = OpenScene();
            SceneManager.SetActiveScene(s);
            var rig = new Rig
            {
                gen = FindRootComponent<ModularDungeonGenerator>(s, "Generator"),
                real = FindRoot(s, "Real"),
                grey = FindRoot(s, "Greybox"),
                top = FindRootComponent<Camera>(s, "CamTop"),
                oblique = FindRootComponent<Camera>(s, "CamOblique"),
                sun = FindRootComponent<Light>(s, "Sun"),
            };
            if (rig.gen == null)
            {
                var go = new GameObject("Generator");
                MoveToScene(go, s);
                rig.gen = go.AddComponent<ModularDungeonGenerator>();
            }

            return rig;
        }

        static Rig GetPlayRig()
        {
            GameObject root = GameObject.Find(PlayRigName);
            if (root == null)
            {
                root = new GameObject(PlayRigName);
                var genGo = new GameObject("Generator");
                genGo.transform.SetParent(root.transform, false);
                genGo.AddComponent<ModularDungeonGenerator>();
                new GameObject("Real").transform.SetParent(root.transform, false);
                new GameObject("Greybox").transform.SetParent(root.transform, false);
                CreateSun().transform.SetParent(root.transform, false);
                CreateCamera("CamTop", true).transform.SetParent(root.transform, false);
                CreateCamera("CamOblique", false).transform.SetParent(root.transform, false);
            }

            Transform t = root.transform;
            return new Rig
            {
                gen = t.Find("Generator").GetComponent<ModularDungeonGenerator>(),
                real = t.Find("Real"),
                grey = t.Find("Greybox"),
                top = t.Find("CamTop").GetComponent<Camera>(),
                oblique = t.Find("CamOblique").GetComponent<Camera>(),
                sun = t.Find("Sun").GetComponent<Light>(),
            };
        }

        public static Scene OpenScene()
        {
            Scene s = SceneManager.GetSceneByPath(ScenePath);
            if (s.IsValid() && s.isLoaded)
                return s;

            if (File.Exists(ScenePath))
            {
                s = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            }
            else
            {
                EnsureFolder(Folder);
                s = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                BuildSceneSkeleton(s);
                EditorSceneManager.SaveScene(s, ScenePath);
            }

            return s;
        }

        /// <summary>止まっている時: 専用シーンを閉じる（生成物は保存しない）。Play 中: 一時の物を消す。</summary>
        public static void CloseScene()
        {
            if (Application.isPlaying)
            {
                GameObject root = GameObject.Find(PlayRigName);
                if (root != null)
                    Object.Destroy(root);
                Last = null;
                return;
            }

            Scene s = SceneManager.GetSceneByPath(ScenePath);
            if (!s.IsValid() || !s.isLoaded)
                return;

            if (SceneManager.GetActiveScene() == s)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene other = SceneManager.GetSceneAt(i);
                    if (other != s && other.isLoaded)
                    {
                        SceneManager.SetActiveScene(other);
                        break;
                    }
                }
            }

            EditorSceneManager.CloseScene(s, true);
            Last = null;
        }

        static void BuildSceneSkeleton(Scene s)
        {
            SceneManager.SetActiveScene(s);
            var genGo = new GameObject("Generator");
            MoveToScene(genGo, s);
            genGo.AddComponent<ModularDungeonGenerator>().generateOnStart = false;
            MoveToScene(new GameObject("Real"), s);
            MoveToScene(new GameObject("Greybox"), s);
            MoveToScene(CreateSun(), s);
            MoveToScene(CreateCamera("CamTop", true), s);
            MoveToScene(CreateCamera("CamOblique", false), s);
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = GreyAmbient;
            RenderSettings.skybox = null;
        }

        static GameObject CreateSun()
        {
            var sun = new GameObject("Sun");
            var light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.color = new Color(1f, 0.98f, 0.95f);
            light.shadows = LightShadows.Soft;
            light.enabled = false; // 箱を撮る時だけ点ける
            sun.transform.rotation = Quaternion.Euler(52f, -35f, 0f);
            return sun;
        }

        static GameObject CreateCamera(string name, bool ortho)
        {
            var go = new GameObject(name);
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Background;
            cam.orthographic = ortho;
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 1200f;
            cam.enabled = false; // 撮るときだけ Render する（ゲームの画面を奪わない）
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = true;
            return go;
        }

        static void MoveToScene(GameObject go, Scene s)
        {
            if (go != null && go.scene != s)
                SceneManager.MoveGameObjectToScene(go, s);
        }

        static T FindRootComponent<T>(Scene s, string name) where T : Component
        {
            foreach (GameObject root in s.GetRootGameObjects())
            {
                if (root.name == name)
                    return root.GetComponent<T>();
            }

            return null;
        }

        static Transform FindRoot(Scene s, string name)
        {
            foreach (GameObject root in s.GetRootGameObjects())
            {
                if (root.name == name)
                    return root.transform;
            }

            var go = new GameObject(name);
            MoveToScene(go, s);
            return go.transform;
        }

        // ================================================================
        //  ゲームの設定を写す
        // ================================================================
        static DungeonRunController FindGameRunController()
        {
            foreach (DungeonRunController rc in Object.FindObjectsByType<DungeonRunController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (rc != null && !IsOurs(rc.gameObject))
                    return rc;
            }

            return null;
        }

        static ModularDungeonGenerator FindGameGenerator()
        {
            foreach (ModularDungeonGenerator g in Object.FindObjectsByType<ModularDungeonGenerator>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (g != null && !IsOurs(g.gameObject))
                    return g;
            }

            return null;
        }

        static bool IsOurs(GameObject go) =>
            go.scene.path == ScenePath || go.transform.root.name == PlayRigName;

        /// <summary>ゲームの生成器の設定を、こちらの生成器へ丸写しする（止まっていて DungeonScene が開いていなければ一時的に開く）。</summary>
        static bool CopyGeneratorFromGame(ModularDungeonGenerator target)
        {
            ModularDungeonGenerator src = FindGameGenerator();
            if (src != null)
            {
                EditorUtility.CopySerialized(src, target);
                return true;
            }

            if (Application.isPlaying || !File.Exists(GameScenePath))
                return false;

            Scene active = SceneManager.GetActiveScene();
            Scene game = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);
            src = FindGameGenerator();
            if (src != null)
                EditorUtility.CopySerialized(src, target);
            EditorSceneManager.CloseScene(game, true);
            if (active.IsValid())
                SceneManager.SetActiveScene(active);
            return src != null;
        }

        static DungeonLayerProfileSet ResolveProfileSet()
        {
            DungeonRunController rc = FindGameRunController();
            if (rc != null)
            {
                var so = new SerializedObject(rc);
                SerializedProperty p = so.FindProperty("layerProfileSet");
                if (p != null && p.objectReferenceValue is DungeonLayerProfileSet set)
                    return set;
            }

            foreach (string guid in AssetDatabase.FindAssets("DungeonLayerProfileSet_Default t:DungeonLayerProfileSet"))
            {
                var set = AssetDatabase.LoadAssetAtPath<DungeonLayerProfileSet>(AssetDatabase.GUIDToAssetPath(guid));
                if (set != null)
                    return set;
            }

            return null;
        }

        /// <summary>DungeonRunController.ApplyProfileForDepth と同じ: その層の種類の「見せ場の部屋」を候補に足す。</summary>
        static DungeonLayerProfile PrepareProfileLikeGame(DungeonLayerProfile profile, int depth)
        {
            DungeonTheme theme = DungeonTheme.ForDepth(depth);
            if (profile != null && theme != null && theme.extraRoomPrefabs.Count > 0 && !DungeonBossFloorRule.IsBossDepth(depth))
            {
                profile = Object.Instantiate(profile);
                for (int w = 0; w < theme.extraRoomWeight; w++)
                {
                    foreach (GameObject extra in theme.extraRoomPrefabs)
                    {
                        if (extra != null)
                            profile.roomPrefabs.Add(extra);
                    }
                }
            }

            return profile;
        }

        /// <summary>Play 中: いまプレイしているランの種（取れなければ 0）。</summary>
        public static int CurrentRunSeed()
        {
            if (!Application.isPlaying)
                return 0;
            Type t = Type.GetType("DungeonRunSaveBridge, Assembly-CSharp");
            object v = t?.GetMethod("TryGetRunMasterSeed")?.Invoke(null, null);
            return v is int i ? i : 0;
        }

        /// <summary>
        /// Play 中: ゲームの今のランの種を runSeed に変えて、1 階を作り直す（F2 の作り直しと同じ流れ）。
        /// ゲームのコードは変えない。作り直しは数秒かかるので、終わってから「作る」を押す。
        /// </summary>
        public static string RegenerateGameWithSeed(int runSeed)
        {
            if (!Application.isPlaying)
                return "Play 中だけ使えます。";
            if (runSeed == 0)
                return "種 0 は使えません。";

            GameSessionState session = GameSessionState.Instance;
            if (session == null || !session.HasActiveSlot || session.ActiveSave.run == null || session.ActiveSave.run.phase != RunPhase.InDungeon)
                return "ダンジョンに出撃中ではありません（DungeonScene を Play してから使ってください）。";

            DungeonRunController rc = FindGameRunController();
            if (rc == null)
                return "DungeonRunController が見つかりません。";

            // F2 を押した回数で種がずれる仕組みがあるので 0 に戻す
            var salt = typeof(DungeonRunController).GetField("debugSeedSalt",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            salt?.SetValue(null, 0);
            session.ActiveSave.run.dungeonMasterSeed = runSeed;
            rc.ResetForShopDepartAndRegenerate();
            Last = null;
            return $"種 {runSeed} で今の層を作り直しています。数秒待ってから「作る」を押してください。";
        }

        /// <summary>Play 中で、ゲームが今この種・この層を作っているか（試行のずれも見る）。</summary>
        static ModularDungeonGenerator GameLayerFor(int runSeed, int depth, out int attempt)
        {
            attempt = -1;
            if (!Application.isPlaying)
                return null;
            ModularDungeonGenerator g = FindGameGenerator();
            if (g == null || g.PlacedModules == null || g.PlacedModules.Count == 0 || g.PlacedModules[0] == null)
                return null;
            for (int a = 0; a < SeedAttempts; a++)
            {
                if (g.seed == unchecked(runSeed + a * AttemptSeedStride + depth * DepthSeedStride))
                {
                    attempt = a;
                    return g;
                }
            }

            return null;
        }

        // ================================================================
        //  生成 → 箱へ
        // ================================================================
        /// <summary>
        /// ゲームと同じ流れで層を作る（ランの種 runSeed・層 depth）。
        /// 層の種 = runSeed + 試行 × 7919 + depth × 104729、生成器の試行上限 8、種の試行 12 回（ゲームと同じ）。
        /// Play 中で、今プレイしている層がこの種なら、その層をそのまま使う（本物の敵つき）。
        /// </summary>
        public static BuildResult Build(int runSeed, int depth)
        {
            var result = new BuildResult { runSeed = runSeed, depth = depth, inPlay = Application.isPlaying };
            // Play 中は一時停止して、敵が歩いて Capsule の位置からずれないようにする（▶ の一時停止を外せば続きから動く）
            if (Application.isPlaying)
                EditorApplication.isPaused = true;
            Rig rig = GetRig();
            rig.real.gameObject.SetActive(true);
            rig.grey.gameObject.SetActive(true);
            ClearChildren(rig.real);
            ClearChildren(rig.grey);

            DungeonBossFloorRule.Interval = BossFloorInterval;
            if (DungeonBossFloorRule.IsBossDepth(depth))
            {
                result.message = $"depth {depth} はボス層（生成器を通さない固定の床）なので、箱にできません。";
                return Finish(result);
            }

            if (FieldLayerRule.IsFieldDepth(depth))
                result.message = $"depth {depth} は野外の層の設定です。迷宮の層として作ります。";

            DungeonLayerProfileSet set = ResolveProfileSet();
            DungeonLayerProfile profile = set != null ? set.PickForDepth(depth, runSeed, null) : null;
            if (profile == null)
            {
                result.message = "層の設定（DungeonLayerProfileSet）が見つかりません。";
                return Finish(result);
            }

            result.profile = profile.name;
            IReadOnlyList<DungeonModule> placed;

            ModularDungeonGenerator game = GameLayerFor(runSeed, depth, out int gameAttempt);
            if (game != null)
            {
                // 今プレイしている層そのもの
                result.fromGame = true;
                result.ok = true;
                result.layerSeed = game.seed;
                result.seedAttempt = gameAttempt;
                placed = game.PlacedModules;
                result.realRoot = placed[0].transform.parent;
                result.realOrigin = placed[0].transform.position;
            }
            else
            {
                CopyGeneratorFromGame(rig.gen);
                rig.gen.generateOnStart = false;
                rig.gen.ApplyProfile(PrepareProfileLikeGame(profile, depth));
                rig.real.position = Application.isPlaying ? PlayRealOrigin : Vector3.zero;

                for (int attempt = 0; attempt < SeedAttempts; attempt++)
                {
                    rig.gen.randomizeSeed = false;
                    rig.gen.seed = unchecked(runSeed + attempt * AttemptSeedStride + depth * DepthSeedStride);
                    if (rig.gen.GenerateFirstLayer(rig.real, rig.real.position, 0, GeneratorRetryLimit))
                    {
                        result.ok = true;
                        result.layerSeed = rig.gen.seed;
                        result.seedAttempt = attempt;
                        break;
                    }
                }

                if (!result.ok)
                {
                    result.message = "生成に失敗しました（ゲームでは最後に完全ランダムの種で作り直す所。ここでは作りません）。";
                    return Finish(result);
                }

                placed = rig.gen.PlacedModules;
                result.realRoot = rig.real;
                result.realOrigin = placed[0].transform.position;
            }

            result.greyRoot = rig.grey;
            rig.grey.position = result.realOrigin + GreyFarOffset;

            int order = 0;
            foreach (DungeonModule m in placed)
            {
                if (m == null)
                    continue;

                var info = new ModuleInfo
                {
                    order = order++,
                    kind = m.kind,
                    name = m.name.Replace("(Clone)", string.Empty).Trim(),
                    position = m.transform.position,
                    real = m,
                };
                info.greyRoot = MakeGreyModule(m, info, rig.grey, result.realOrigin);
                result.modules.Add(info);
            }

            if (result.fromGame)
                AddEnemyCapsules(result);

            foreach (ModuleInfo m in result.modules)
            {
                Bounds mb = ComputeBounds(m.greyRoot);
                for (int k = 0; k < 8; k++)
                {
                    result.localCorners.Add(new Vector3(
                        (k & 1) == 0 ? mb.min.x : mb.max.x,
                        (k & 2) == 0 ? mb.min.y : mb.max.y,
                        (k & 4) == 0 ? mb.min.z : mb.max.z) - rig.grey.position);
                }
            }

            Bounds gb = ComputeBounds(rig.grey);
            result.localBounds = Shift(gb, -rig.grey.position);
            if (!Application.isPlaying)
            {
                MarkDontSave(rig.real);
                MarkDontSave(rig.grey);
            }

            return Finish(result);
        }

        static BuildResult Finish(BuildResult r)
        {
            Last = r;
            if (!string.IsNullOrEmpty(r.message))
                Debug.Log("[GreyboxMapVideo] " + r.message);
            if (r.ok)
                Debug.Log($"[GreyboxMapVideo] ランの種 {r.runSeed} / depth {r.depth} / 層の種 {r.layerSeed}（種の試行 {r.seedAttempt}）/ {r.profile} / 部屋 {r.modules.Count} / 敵 {r.enemies.Count}" +
                          (r.fromGame ? " / 今プレイ中の層" : r.inPlay ? " / Play 中に作った層" : " / 止まっている時に作った層（ゲームとずれることがある）"));
            return r;
        }

        static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(t.GetChild(i).gameObject);
        }

        static void MarkDontSave(Transform root)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != root)
                    t.gameObject.hideFlags |= HideFlags.DontSaveInEditor;
            }
        }

        static Transform MakeGreyModule(DungeonModule m, ModuleInfo info, Transform greyRoot, Vector3 realOrigin)
        {
            Vector3 shift = greyRoot.position - realOrigin;
            var root = new GameObject($"{info.order:00}_{info.kind}_{info.name}").transform;
            root.SetParent(greyRoot, false);
            root.position = m.transform.position + shift;

            Material floorMat = MaterialFor(info.kind.ToString(), FloorColor(info.kind), false);
            Material wallMat = MaterialFor(info.kind.ToString(), FloorColor(info.kind), true);

            foreach (MeshRenderer r in m.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy)
                    continue;

                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null)
                    continue;

                bool floor = DungeonModule.IsFloorRenderer(r);
                bool wall = !floor && StartsWithAny(r.gameObject.name, WallPrefixes);
                if (!floor && !wall)
                    continue;

                Bounds lb = mf.sharedMesh.bounds;
                Transform t = r.transform;
                Vector3 size = Vector3.Scale(lb.size, Abs(t.lossyScale));
                Vector3 center = t.TransformPoint(lb.center);
                Quaternion rot = t.rotation;
                Vector3 up = rot * Vector3.up;

                if (floor)
                {
                    // 床に重ねた薄い飾り（模様・道の印）は箱にしない
                    if (size.y < 0.15f && r.bounds.size.y < 0.15f)
                        continue;
                }
                else
                {
                    if (r.bounds.size.y < 1.5f)
                        continue;

                    // 壁は低くそろえる（上から・斜めから間取りが読める高さ）。下端はそのまま
                    if (size.y > WallHeight && !r.gameObject.name.StartsWith("Retain", StringComparison.Ordinal))
                    {
                        center -= up * ((size.y - WallHeight) * 0.5f);
                        size.y = WallHeight;
                    }
                }

                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(box.GetComponent<Collider>());
                box.name = floor ? "Floor" : "Wall";
                box.transform.SetParent(root, false);
                box.transform.SetPositionAndRotation(center + shift, rot);
                box.transform.localScale = new Vector3(Mathf.Max(0.02f, size.x), Mathf.Max(0.02f, size.y), Mathf.Max(0.02f, size.z));
                var br = box.GetComponent<MeshRenderer>();
                br.sharedMaterial = floor ? floorMat : wallMat;
                br.shadowCastingMode = floor ? ShadowCastingMode.Off : ShadowCastingMode.On;
            }

            return root;
        }

        /// <summary>今プレイ中の層の敵の位置に Capsule を立てる（その敵がいる部屋と一緒に生える）。</summary>
        static void AddEnemyCapsules(BuildResult r)
        {
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            Material mat = MaterialFor("Enemy", EnemyColor, false);
            foreach (EnemyCombatVitality e in Object.FindObjectsByType<EnemyCombatVitality>(FindObjectsSortMode.None))
            {
                if (e == null || !e.isActiveAndEnabled)
                    continue;

                Vector3 p = e.transform.position;
                ModuleInfo home = null;
                foreach (ModuleInfo m in r.modules)
                {
                    if (m.real != null && m.real.ContainsWorldPositionXZ(p))
                    {
                        home = m;
                        break;
                    }
                }

                if (home == null)
                    continue;

                float height = 1.8f;
                float radius = 0.45f;
                var cap = e.GetComponent<CapsuleCollider>();
                if (cap != null)
                {
                    Vector3 ls = Abs(e.transform.lossyScale);
                    height = Mathf.Clamp(cap.height * ls.y, 1.2f, 4f);
                    radius = Mathf.Clamp(cap.radius * Mathf.Max(ls.x, ls.z), 0.35f, 1.4f);
                }

                var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.name = "Enemy_" + e.name.Replace("(Clone)", string.Empty).Trim();
                go.transform.SetParent(home.greyRoot, true);
                float floorY = home.position.y;
                go.transform.position = new Vector3(p.x, floorY, p.z) + shift + Vector3.up * (height * 0.5f);
                go.transform.rotation = Quaternion.identity;
                go.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                r.enemies.Add(new EnemyInfo { source = e.transform, name = go.name, position = p, moduleOrder = home.order });
            }
        }

        static bool StartsWithAny(string n, string[] prefixes)
        {
            foreach (string p in prefixes)
            {
                if (n.StartsWith(p, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        public static Bounds ComputeBounds(Transform root)
        {
            bool any = false;
            var b = new Bounds(root.position, Vector3.one);
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!any)
                {
                    b = r.bounds;
                    any = true;
                }
                else
                {
                    b.Encapsulate(r.bounds);
                }
            }

            return b;
        }

        // ================================================================
        //  色（部屋の種類ごとにうっすら）
        // ================================================================
        static Color FloorColor(ModuleKind kind)
        {
            switch (kind)
            {
                case ModuleKind.Start: return new Color(0.60f, 0.67f, 0.78f);
                case ModuleKind.Stair: return new Color(0.60f, 0.74f, 0.62f);
                case ModuleKind.Vault: return new Color(0.80f, 0.73f, 0.54f);
                case ModuleKind.Boss: return new Color(0.80f, 0.60f, 0.58f);
                case ModuleKind.Corridor:
                case ModuleKind.Junction: return new Color(0.58f, 0.58f, 0.59f);
                default: return new Color(0.68f, 0.68f, 0.69f);
            }
        }

        static Material MaterialFor(string key, Color baseColor, bool wall)
        {
            EnsureFolder(MaterialFolder);
            string path = $"{MaterialFolder}/M_Grey_{key}_{(wall ? "Wall" : "Floor")}.mat";
            Color c = wall ? new Color(baseColor.r * 0.55f, baseColor.g * 0.55f, baseColor.b * 0.57f) : baseColor;

            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null)
            {
                if (mat.color != c)
                {
                    mat.SetColor("_BaseColor", c);
                    mat.color = c;
                    EditorUtility.SetDirty(mat);
                }

                return mat;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            mat = new Material(shader);
            mat.SetColor("_BaseColor", c);
            mat.color = c;
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", 0.08f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ================================================================
        //  見せ方
        // ================================================================
        /// <summary>
        /// 箱の層の置き場所を変える。Greybox / Real = 箱の層は離れた所（撮る時は別々に写す）、
        /// SideBySide = 箱の層を本物の層の左隣に並べる（シーンビューで見比べる用）。
        /// </summary>
        public static void SetView(ViewMode mode, BuildResult r = null)
        {
            r ??= Last;
            if (r == null || !r.ok || r.greyRoot == null)
                return;

            r.greyRoot.position = mode == ViewMode.SideBySide
                ? r.realOrigin - new Vector3(r.localBounds.size.x + 24f, 0f, 0f)
                : r.realOrigin + GreyFarOffset;
            ShowAllModules(r);
        }

        /// <summary>シーンビューで見る場所（mode に合わせて箱・本物・両方）。</summary>
        public static Bounds ViewBounds(ViewMode mode, BuildResult r)
        {
            if (mode == ViewMode.Real)
                return r.RealBounds;
            if (mode == ViewMode.Greybox)
                return r.GreyBounds;
            Bounds b = r.RealBounds;
            b.Encapsulate(r.GreyBounds);
            return b;
        }

        static void ShowAllModules(BuildResult r)
        {
            foreach (ModuleInfo m in r.modules)
            {
                if (m.greyRoot == null)
                    continue;
                m.greyRoot.gameObject.SetActive(true);
                m.greyRoot.localScale = Vector3.one;
            }
        }

        static Camera Cam(bool oblique)
        {
            Rig rig = Application.isPlaying ? GetPlayRig() : GetRig();
            return oblique ? rig.oblique : rig.top;
        }

        /// <summary>真上（正射影）のカメラを b が収まるように置く。</summary>
        public static Camera FrameTop(Bounds b, float aspect)
        {
            Camera cam = Cam(false);
            cam.orthographic = true;
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.transform.position = new Vector3(b.center.x, b.max.y + 200f, b.center.z);
            float half = Mathf.Max(b.extents.z, b.extents.x / aspect);
            cam.orthographicSize = half * 1.08f + 2f;
            cam.backgroundColor = Background;
            return cam;
        }

        /// <summary>
        /// 斜め上から見下ろすカメラ（透視）。yaw を省くと、斜め 4 方向（28° と、それを 90° ずつ回した向き＋鏡の向き）
        /// のうち層がいちばん大きく写る向きを選ぶ。
        /// </summary>
        public static Camera FrameOblique(Bounds b, float aspect, float pitch = 52f, float yaw = float.NaN, float margin = 0.04f, Vector3[] points = null)
        {
            if (float.IsNaN(yaw))
            {
                float best = float.MaxValue;
                float bestYaw = 28f;
                foreach (float y in new[] { 28f, 118f, 208f, 298f, 332f, 62f, 152f, 242f })
                {
                    FrameObliqueFixed(b, aspect, pitch, y, margin, points, out float d);
                    if (d < best - 0.01f)
                    {
                        best = d;
                        bestYaw = y;
                    }
                }

                yaw = bestYaw;
            }

            return FrameObliqueFixed(b, aspect, pitch, yaw, margin, points, out _);
        }

        static Camera FrameObliqueFixed(Bounds b, float aspect, float pitch, float yaw, float margin, Vector3[] points, out float dist)
        {
            Camera cam = Cam(true);
            cam.orthographic = false;
            cam.fieldOfView = 32f;
            cam.aspect = aspect;
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 fwd = rot * Vector3.forward;
            cam.transform.rotation = rot;

            // 層の 8 隅が画面にちょうど収まる距離を探す（外接円で決めると遠くなりすぎるため）
            Vector3[] corners = points ?? new Vector3[8];
            for (int k = 0; points == null && k < 8; k++)
            {
                corners[k] = new Vector3(
                    (k & 1) == 0 ? b.min.x : b.max.x,
                    (k & 2) == 0 ? b.min.y : b.max.y,
                    (k & 4) == 0 ? b.min.z : b.max.z);
            }

            Vector3 aim = b.center;
            dist = 50f;
            for (int pass = 0; pass < 3; pass++)
            {
                float lo = 1f, hi = 3000f;
                for (int it = 0; it < 40; it++)
                {
                    float mid = (lo + hi) * 0.5f;
                    cam.transform.position = aim - fwd * mid;
                    ViewportSpan(cam, corners, out Vector2 min, out Vector2 max);
                    bool fits = min.x >= margin && min.y >= margin && max.x <= 1f - margin && max.y <= 1f - margin;
                    if (fits) hi = mid; else lo = mid;
                }

                dist = hi;
                cam.transform.position = aim - fwd * dist;
                // 写った範囲が画面の真ん中に来るよう、狙う点をずらす
                ViewportSpan(cam, corners, out Vector2 vmin, out Vector2 vmax);
                Vector2 off = (vmin + vmax) * 0.5f - new Vector2(0.5f, 0.5f);
                float h = 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                aim += cam.transform.right * (off.x * h * aspect) + cam.transform.up * (off.y * h);
            }

            cam.transform.position = aim - fwd * dist;
            cam.backgroundColor = Background;
            return cam;
        }

        static void ViewportSpan(Camera cam, Vector3[] pts, out Vector2 min, out Vector2 max)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            foreach (Vector3 p in pts)
            {
                Vector3 v = cam.WorldToViewportPoint(p);
                if (v.z <= 0f)
                {
                    min = new Vector2(-1f, -1f);
                    max = new Vector2(2f, 2f);
                    return;
                }

                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
        }

        // ---- 撮る前後の準備 ----
        class CaptureState
        {
            public bool fog;
            public AmbientMode ambientMode;
            public Color ambientLight;
            public Material skybox;
            public readonly List<Renderer> hiddenRenderers = new List<Renderer>();
            public readonly List<Canvas> hiddenCanvases = new List<Canvas>();
            public Light sun;
            public bool hidBackdrop;
            public bool hidCeiling;
        }

        static CaptureState BeginCapture()
        {
            var st = new CaptureState
            {
                fog = RenderSettings.fog,
                ambientMode = RenderSettings.ambientMode,
                ambientLight = RenderSettings.ambientLight,
                skybox = RenderSettings.skybox,
                sun = (Application.isPlaying ? GetPlayRig() : GetRig()).sun,
            };
            RenderSettings.fog = false;
            return st;
        }

        /// <summary>箱を撮る: 無地の背景・平らな環境光・専用の日の光。</summary>
        static void LightForGrey(CaptureState st)
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = GreyAmbient;
            if (st.sun != null)
            {
                st.sun.enabled = true;
                st.sun.intensity = 1.1f;
            }
        }

        /// <summary>今の層を撮る: ゲームの光のまま（止まっている時は箱と同じ光）。天井と敵の頭上の表示を消す。</summary>
        static void LightForReal(CaptureState st, BuildResult r, bool hideCeiling)
        {
            RenderSettings.ambientMode = st.ambientMode;
            RenderSettings.ambientLight = st.ambientLight;
            if (st.sun != null)
            {
                // Play 中はゲームの光に、弱い日の光を足して読みやすくする
                st.sun.enabled = true;
                st.sun.intensity = r.inPlay ? 0.55f : 1.1f;
            }

            if (!r.inPlay)
            {
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = GreyAmbient;
            }

            if (hideCeiling && !st.hidCeiling)
            {
                st.hidCeiling = true;
                foreach (ModuleInfo m in r.modules)
                {
                    if (m.real == null)
                        continue;
                    foreach (Renderer rr in m.real.GetComponentsInChildren<Renderer>(false))
                    {
                        if (rr.enabled && StartsWithAny(rr.gameObject.name, CeilingPrefixes))
                        {
                            rr.enabled = false;
                            st.hiddenRenderers.Add(rr);
                        }
                    }
                }
            }

            if (!st.hidBackdrop)
            {
                // 層の外にある大きな背景（地下の飾りなど）は写さない
                st.hidBackdrop = true;
                foreach (Renderer rr in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                {
                    if (!rr.enabled || !rr.gameObject.activeInHierarchy)
                        continue;
                    if (r.realRoot != null && rr.transform.IsChildOf(r.realRoot))
                        continue;
                    Vector3 e = rr.bounds.extents;
                    if (e.x > 60f || e.z > 60f)
                    {
                        rr.enabled = false;
                        st.hiddenRenderers.Add(rr);
                    }
                }
            }

            if (st.hiddenCanvases.Count == 0 && r.realRoot != null)
            {
                foreach (Canvas c in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                {
                    if (c.enabled && c.renderMode == RenderMode.WorldSpace)
                    {
                        c.enabled = false;
                        st.hiddenCanvases.Add(c);
                    }
                }
            }
        }

        static void EndCapture(CaptureState st)
        {
            RenderSettings.fog = st.fog;
            RenderSettings.ambientMode = st.ambientMode;
            RenderSettings.ambientLight = st.ambientLight;
            RenderSettings.skybox = st.skybox;
            if (st.sun != null)
                st.sun.enabled = false;
            foreach (Renderer rr in st.hiddenRenderers)
                if (rr != null) rr.enabled = true;
            foreach (Canvas c in st.hiddenCanvases)
                if (c != null) c.enabled = true;
        }

        // ================================================================
        //  書き出し
        // ================================================================
        public static string RunFolder(BuildResult r) =>
            Path.Combine(OutputRoot, $"seed{r.runSeed}_d{r.depth}");

        public static Texture2D Render(Camera cam, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            Object.DestroyImmediate(rt);
            return tex;
        }

        static void SavePng(Texture2D tex, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
        }

        static Vector3[] Corners(BuildResult r, Vector3 origin)
        {
            if (r.localCorners.Count == 0)
                return null;
            var pts = new Vector3[r.localCorners.Count];
            for (int i = 0; i < pts.Length; i++)
                pts[i] = r.localCorners[i] + origin;
            return pts;
        }

        static Texture2D RenderGrey(BuildResult r, CaptureState st, bool oblique, int w, int h)
        {
            LightForGrey(st);
            float aspect = (float)w / h;
            Camera cam = oblique ? FrameOblique(r.GreyBounds, aspect, points: Corners(r, r.greyRoot.position)) : FrameTop(r.GreyBounds, aspect);
            return Render(cam, w, h);
        }

        static Texture2D RenderReal(BuildResult r, CaptureState st, bool oblique, int w, int h)
        {
            LightForReal(st, r, true);
            float aspect = (float)w / h;
            Camera cam = oblique ? FrameOblique(r.RealBounds, aspect, points: Corners(r, r.realOrigin)) : FrameTop(r.RealBounds, aspect);
            return Render(cam, w, h);
        }

        /// <summary>真上・斜め（天井なし）の写真: 箱・今の層、2 枚を左右に並べた比較。</summary>
        public static string ExportStills(int w = 1920, int h = 1080)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            string dir = RunFolder(r);
            SetView(ViewMode.Greybox, r);
            CaptureState st = BeginCapture();
            var made = new List<Texture2D>();
            try
            {
                Texture2D greyTop = RenderGrey(r, st, false, w, h);
                Texture2D greyObl = RenderGrey(r, st, true, w, h);
                Texture2D realTop = RenderReal(r, st, false, w, h);
                Texture2D realObl = RenderReal(r, st, true, w, h);
                made.AddRange(new[] { greyTop, greyObl, realTop, realObl });
                SavePng(greyTop, Path.Combine(dir, "top_greybox.png"));
                SavePng(greyObl, Path.Combine(dir, "oblique_greybox.png"));
                SavePng(realTop, Path.Combine(dir, "top_real.png"));
                SavePng(realObl, Path.Combine(dir, "oblique_real.png"));

                foreach (bool obl in new[] { false, true })
                {
                    var cmp = new Texture2D(w, h / 2, TextureFormat.RGB24, false);
                    Paste(cmp, Downscale(obl ? greyObl : greyTop, w / 2, h / 2), 0, 0);
                    Paste(cmp, Downscale(obl ? realObl : realTop, w / 2, h / 2), w / 2, 0);
                    cmp.Apply();
                    SavePng(cmp, Path.Combine(dir, obl ? "compare_oblique.png" : "compare_top.png"));
                    made.Add(cmp);
                }
            }
            finally
            {
                EndCapture(st);
                foreach (Texture2D t in made)
                    Object.DestroyImmediate(t);
            }

            return dir;
        }

        static Texture2D Downscale(Texture2D src, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return t;
        }

        static void Paste(Texture2D dst, Texture2D src, int x, int y)
        {
            dst.SetPixels(x, y, src.width, src.height, src.GetPixels());
            Object.DestroyImmediate(src);
        }

        // ================================================================
        //  寄り（敵がいちばん多い部屋のまわり）: 箱＋Capsule → 今の層＋本物の敵
        // ================================================================
        /// <summary>寄りで撮る範囲（本物の層の座標）。敵がいちばん多い部屋（いなければ中ほどの部屋）とその隣。</summary>
        public static Bounds CloseupBounds(BuildResult r)
        {
            var count = new Dictionary<int, int>();
            foreach (EnemyInfo e in r.enemies)
                count[e.moduleOrder] = count.TryGetValue(e.moduleOrder, out int c) ? c + 1 : 1;
            int best = r.modules.Count / 2;
            int bestCount = -1;
            foreach (var kv in count)
            {
                if (kv.Value > bestCount)
                {
                    best = kv.Key;
                    bestCount = kv.Value;
                }
            }

            DungeonModule m = r.modules[Mathf.Clamp(best, 0, r.modules.Count - 1)].real;
            Bounds b = m != null ? m.WorldBoundsForOverlap() : new Bounds(r.RealBounds.center, Vector3.one * 30f);
            b.Expand(new Vector3(6f, 0f, 6f));
            return b;
        }

        /// <summary>寄りの写真 2 枚と、箱 → 今の層に切り替わる連番（1 秒 → 0.8 秒で切り替え → 2 秒）。</summary>
        public static string ExportCloseup(int w = 1920, int h = 1080, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            ShowAllModules(r);
            Bounds realB = CloseupBounds(r);
            Bounds greyB = Shift(realB, r.greyRoot.position - r.realOrigin);
            float aspect = (float)w / h;
            string dir = Path.Combine(RunFolder(r), "closeup_to_real");
            if (Directory.Exists(dir))
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
            }

            Directory.CreateDirectory(dir);
            CaptureState st = BeginCapture();
            try
            {
                LightForGrey(st);
                Texture2D grey = Render(FrameOblique(greyB, aspect, 48f), w, h);
                LightForReal(st, r, true);
                Texture2D real = Render(FrameOblique(realB, aspect, 48f), w, h);
                SavePng(grey, Path.Combine(RunFolder(r), "closeup_greybox.png"));
                SavePng(real, Path.Combine(RunFolder(r), "closeup_real.png"));
                WriteCrossfade(dir, grey, real, Mathf.RoundToInt(1f * fps), Mathf.RoundToInt(FadeToReal * fps), Mathf.RoundToInt(RealHold * fps), 0);
                Object.DestroyImmediate(grey);
                Object.DestroyImmediate(real);
            }
            finally
            {
                EndCapture(st);
            }

            return dir;
        }

        /// <summary>a を hold 枚 → fade 枚で b へ → b を holdB 枚。書いた枚数を返す。</summary>
        static int WriteCrossfade(string dir, Texture2D a, Texture2D b, int holdA, int fade, int holdB, int start)
        {
            int frame = start;
            byte[] aPng = a.EncodeToPNG();
            for (int i = 0; i < holdA; i++)
                File.WriteAllBytes(Path.Combine(dir, $"f_{frame++:00000}.png"), aPng);

            Color32[] pa = a.GetPixels32();
            Color32[] pb = b.GetPixels32();
            var mix = new Color32[pa.Length];
            var tex = new Texture2D(a.width, a.height, TextureFormat.RGB24, false);
            fade = Mathf.Max(1, fade);
            for (int i = 1; i <= fade; i++)
            {
                float k = Mathf.SmoothStep(0f, 1f, i / (float)fade);
                for (int p = 0; p < pa.Length; p++)
                    mix[p] = Color32.Lerp(pa[p], pb[p], k);
                tex.SetPixels32(mix);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, $"f_{frame++:00000}.png"), tex.EncodeToPNG());
            }

            Object.DestroyImmediate(tex);
            byte[] bPng = b.EncodeToPNG();
            for (int i = 0; i < holdB; i++)
                File.WriteAllBytes(Path.Combine(dir, $"f_{frame++:00000}.png"), bPng);
            return frame - start;
        }

        // ================================================================
        //  部屋が 1 つずつ生えていく再生
        // ================================================================
        public const float GrowInterval = 0.2f;
        public const float GrowPop = 0.28f;
        public const float GrowLead = 0.4f;
        public const float GrowHold = 1.2f;
        public const float FadeToReal = 0.8f;
        public const float RealHold = 2.0f;

        public static float GrowDuration(BuildResult r) =>
            GrowLead + Mathf.Max(0, r.modules.Count - 1) * GrowInterval + GrowPop + GrowHold;

        /// <summary>時刻 t（秒）の姿にする。部屋は成長の順番どおり、床から立ち上がって少し弾む。</summary>
        public static void PoseGrow(BuildResult r, float t)
        {
            foreach (ModuleInfo m in r.modules)
            {
                if (m.greyRoot == null)
                    continue;
                float start = GrowLead + m.order * GrowInterval;
                float p = Mathf.Clamp01((t - start) / GrowPop);
                m.greyRoot.gameObject.SetActive(p > 0f);
                float y = EaseOutBack(p);
                // 真上からでも生えるのが見えるよう、横にも少し膨らませる
                float xz = Mathf.Lerp(0.82f, 1f, Mathf.Clamp01(EaseOutBack(p)));
                m.greyRoot.localScale = new Vector3(xz, Mathf.Max(0.001f, y), xz);
            }
        }

        static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }

        /// <summary>
        /// 生える再生を連番 PNG（1920x1080・30fps）で書き出す。oblique=false は真上。
        /// toReal=true なら、生え終わった後に同じ見え方のまま「今の層」（天井なし・敵つき）へ切り替える。
        /// </summary>
        public static string ExportGrowFrames(bool oblique, bool toReal = false, int w = 1920, int h = 1080, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            string dir = Path.Combine(RunFolder(r), (oblique ? "grow_oblique" : "grow_top") + (toReal ? "_to_real" : ""));
            if (Directory.Exists(dir))
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
            }

            Directory.CreateDirectory(dir);
            int frames = Mathf.CeilToInt(GrowDuration(r) * fps);
            int frame = 0;
            CaptureState st = BeginCapture();
            Texture2D lastGrey = null;
            try
            {
                for (int i = 0; i < frames; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("生える再生を書き出し中", $"{i + 1}/{frames}", (float)i / frames))
                        break;
                    PoseGrow(r, i / (float)fps);
                    Texture2D tex = RenderGrey(r, st, oblique, w, h);
                    File.WriteAllBytes(Path.Combine(dir, $"f_{frame++:00000}.png"), tex.EncodeToPNG());
                    if (lastGrey != null)
                        Object.DestroyImmediate(lastGrey);
                    lastGrey = tex;
                }

                if (toReal && lastGrey != null)
                {
                    ShowAllModules(r);
                    Texture2D real = RenderReal(r, st, oblique, w, h);
                    frame += WriteCrossfade(dir, lastGrey, real, 0, Mathf.RoundToInt(FadeToReal * fps), Mathf.RoundToInt(RealHold * fps), frame);
                    Object.DestroyImmediate(real);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                EndCapture(st);
                ShowAllModules(r);
                if (lastGrey != null)
                    Object.DestroyImmediate(lastGrey);
            }

            File.WriteAllText(Path.Combine(dir, "README.txt"),
                $"{fps}fps / {w}x{h} / 部屋 {r.modules.Count} / 敵 {r.enemies.Count} / 0.2 秒ずつ / {frame} 枚\n" +
                $"動画にする例: ffmpeg -framerate {fps} -i f_%05d.png -c:v libx264 -pix_fmt yuv420p -crf 16 grow.mp4\n");
            return dir;
        }

        // ================================================================
        //  道なりに進むカメラ: スタートの入口から斜めに見下ろし、階段までの道をたどる。
        //  カメラの少し先で部屋が生え、脇道の部屋は近くを通った時に生える。
        //  階段に着いたら引いて全体を見せ、境目が走って今の層へ切り替わる。
        // ================================================================
        public static float FlySpeed = 15f;        // m/秒（カメラが見ている点の速さ）
        public static float FlyLead = 30f;         // カメラが見ている点よりこれだけ先の部屋が生える
        public static float FlyPitch = 40f;
        public static float FlyDistance = 22f;     // 見ている点からカメラまで
        public static float FlyPullBack = 1.4f;    // 階段に着いてから全体へ引く時間
        public static float FlyHoldWhole = 0.6f;
        public static float FlyFov = 52f;
        /// <summary>カメラが見る点を、今いる所よりこれだけ先にする（進む先が画面の真ん中に来る）。</summary>
        public static float FlyLookAhead = 9f;
        /// <summary>向きを追いかける速さ（大きいほどすぐ曲がる）と、曲がり始めを先読みする距離。</summary>
        public static float FlyTurnRate = 4.5f;
        public static float FlyTurnLead = 14f;
        public static float WipeTime = 0.7f;

        class FlyPlan
        {
            public readonly List<Vector3> path = new List<Vector3>();   // 本物の層の座標（床の高さ 0）
            public readonly List<float> cum = new List<float>();
            public float length;
            public float[] appear;                                        // 部屋ごとの生え始め（秒）
            public float travel;                                          // 道をたどる時間
        }

        static FlyPlan PlanFly(BuildResult r)
        {
            var plan = new FlyPlan();
            int n = r.modules.Count;
            var rb = new Bounds[n];
            for (int i = 0; i < n; i++)
            {
                Bounds g = ComputeBounds(r.modules[i].greyRoot);
                rb[i] = Shift(g, r.realOrigin - r.greyRoot.position);
            }

            // となり合う部屋（床の範囲が触れている）
            var adj = new List<int>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>();
            for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                Bounds a = rb[i]; a.Expand(new Vector3(1.2f, 50f, 1.2f));
                if (a.Intersects(rb[j])) { adj[i].Add(j); adj[j].Add(i); }
            }

            // スタート → 階段の道（見つからなければ、いちばん遠い部屋まで）
            int goal = -1;
            for (int i = 0; i < n; i++) if (r.modules[i].kind == ModuleKind.Stair) goal = i;
            var prev = new int[n];
            var dist = new int[n];
            for (int i = 0; i < n; i++) { prev[i] = -1; dist[i] = -1; }
            var q = new Queue<int>();
            q.Enqueue(0); dist[0] = 0;
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                foreach (int nb in adj[c])
                {
                    if (dist[nb] >= 0) continue;
                    dist[nb] = dist[c] + 1; prev[nb] = c; q.Enqueue(nb);
                }
            }

            if (goal < 0 || dist[goal] < 0)
            {
                goal = 0;
                for (int i = 0; i < n; i++) if (dist[i] > dist[goal]) goal = i;
            }

            var chain = new List<int>();
            for (int c = goal; c >= 0; c = prev[c]) chain.Insert(0, c);

            // 道の点: 部屋の中心と、となりの部屋とのつなぎ目（重なりの中心）
            for (int k = 0; k < chain.Count; k++)
            {
                Vector3 c = rb[chain[k]].center; c.y = 0f;
                plan.path.Add(c);
                if (k + 1 < chain.Count)
                {
                    Bounds a = rb[chain[k]]; a.Expand(new Vector3(1.2f, 50f, 1.2f));
                    Bounds b = rb[chain[k + 1]];
                    Vector3 mn = Vector3.Max(a.min, b.min), mx = Vector3.Min(a.max, b.max);
                    Vector3 door = (mn + mx) * 0.5f; door.y = 0f;
                    plan.path.Add(door);
                }
            }

            if (plan.path.Count == 1)
                plan.path.Add(plan.path[0] + Vector3.forward * 10f);

            plan.cum.Add(0f);
            for (int k = 1; k < plan.path.Count; k++)
                plan.cum.Add(plan.cum[k - 1] + Vector3.Distance(plan.path[k - 1], plan.path[k]));
            plan.length = plan.cum[plan.cum.Count - 1];
            plan.travel = Mathf.Max(3f, plan.length / FlySpeed);

            // 部屋ごとの生え始め: 道のいちばん近い所に、見ている点が FlyLead 手前まで来た時
            plan.appear = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sNear = NearestS(plan, rb[i].center);
                // 部屋の手前の端がカメラの先に入る頃に生える（大きい部屋ほど早め）
                float reach = Mathf.Max(rb[i].extents.x, rb[i].extents.z) * 0.8f;
                float sTrigger = Mathf.Max(0f, sNear - FlyLead - reach - DistanceToPath(plan, rb[i].center) * 0.3f);
                plan.appear[i] = i == 0 ? -GrowPop : 0.25f + TimeForS(plan, sTrigger);
            }

            return plan;
        }

        static float NearestS(FlyPlan p, Vector3 x)
        {
            float best = float.MaxValue, bestS = 0f;
            x.y = 0f;
            for (int k = 1; k < p.path.Count; k++)
            {
                Vector3 a = p.path[k - 1], b = p.path[k];
                Vector3 ab = b - a;
                float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector3.Dot(x - a, ab) / ab.sqrMagnitude) : 0f;
                float d = (a + ab * t - x).sqrMagnitude;
                if (d < best) { best = d; bestS = p.cum[k - 1] + ab.magnitude * t; }
            }

            return bestS;
        }

        static float DistanceToPath(FlyPlan p, Vector3 x) =>
            Vector3.Distance(new Vector3(x.x, 0f, x.z), PointAt(p, NearestS(p, x)));

        /// <summary>道の上の距離 s の点（角は丸める）。</summary>
        static Vector3 PointAt(FlyPlan p, float s)
        {
            s = Mathf.Clamp(s, 0f, p.length);
            int k = 1;
            while (k < p.cum.Count - 1 && p.cum[k] < s) k++;
            float seg = p.cum[k] - p.cum[k - 1];
            float t = seg > 1e-4f ? (s - p.cum[k - 1]) / seg : 0f;
            Vector3 p0 = p.path[Mathf.Max(0, k - 2)], p1 = p.path[k - 1], p2 = p.path[k], p3 = p.path[Mathf.Min(p.path.Count - 1, k + 1)];
            // Catmull-Rom
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        /// <summary>道をたどる間の、時刻 → 見ている点の距離（出だしと終わりはゆっくり）。</summary>
        static float SAt(FlyPlan p, float t)
        {
            float u = Mathf.Clamp01(t / p.travel);
            float e = u * u * (3f - 2f * u);
            return Mathf.Lerp(u, e, 0.6f) * p.length;
        }

        static float TimeForS(FlyPlan p, float s)
        {
            float lo = 0f, hi = p.travel;
            for (int i = 0; i < 30; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (SAt(p, mid) < s) lo = mid; else hi = mid;
            }

            return hi;
        }

        /// <summary>道をたどるカメラの姿（本物の層の座標）。進む向きを少し先読みしてなめらかにする。</summary>
        /// <summary>true = カメラの向きは全体を見せる向きのまま固定し、道に沿って平行に動く（曲がり角で振り回さない）。</summary>
        public static bool FlyFixedYaw = false;
        static float s_flyYaw;

        static float[] s_yawTable;
        static float s_yawFps;

        /// <summary>道の向き（少し先を読む）。</summary>
        static float PathYaw(FlyPlan p, float s)
        {
            Vector3 ahead = PointAt(p, s + FlyTurnLead) - PointAt(p, Mathf.Max(0f, s - 3f));
            ahead.y = 0f;
            if (ahead.sqrMagnitude < 1e-3f) ahead = Vector3.forward;
            return Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
        }

        /// <summary>向きを 1 コマずつなめらかに追いかけた表を作る（曲がり角で振り回さない）。</summary>
        static void BuildYawTable(FlyPlan p, float travelEnd, int fps)
        {
            int n = Mathf.CeilToInt(travelEnd * fps) + 2;
            s_yawTable = new float[n];
            s_yawFps = fps;
            float yaw = PathYaw(p, 0f);
            float k = 1f - Mathf.Exp(-FlyTurnRate / fps);
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.Min(i / (float)fps, p.travel);
                yaw = Mathf.LerpAngle(yaw, PathYaw(p, SAt(p, t)), k);
                s_yawTable[i] = yaw;
            }
        }

        static void FlyPose(FlyPlan p, float t, out Vector3 pos, out Quaternion rot)
        {
            float tt = Mathf.Min(t, p.travel);
            float s = SAt(p, tt);
            float yaw = s_flyYaw;
            if (!FlyFixedYaw && s_yawTable != null)
                yaw = s_yawTable[Mathf.Clamp(Mathf.RoundToInt(t * s_yawFps), 0, s_yawTable.Length - 1)];

            rot = Quaternion.Euler(FlyPitch, yaw, 0f);
            Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            // 見る点 = 今いる所から、カメラの向きに少し先（道の点そのものだと角で横に流れるので、向きの方へ進める）
            Vector3 here = (PointAt(p, s - 4f) + PointAt(p, s) * 2f + PointAt(p, s + 4f)) * 0.25f;
            Vector3 look = here + fwd * FlyLookAhead;
            pos = look + Vector3.up * 0.5f - rot * Vector3.forward * FlyDistance;
        }

        /// <summary>
        /// 道の終わりの姿から全体の姿へ引く。見ている点・距離・角度を別々に混ぜる
        /// （位置と向きをそのまま混ぜると、途中で層が画面から外れて何も写らないコマが出る）。
        /// </summary>
        static void PullBackPose(FlyPlan p, float u, Vector3 wholePos, Quaternion wholeRot, out Vector3 pos, out Quaternion rot)
        {
            u = Mathf.Clamp01(u);
            u = u * u * (3f - 2f * u);
            FlyPose(p, p.travel, out Vector3 p0, out Quaternion r0);
            Vector3 look0 = p0 + r0 * Vector3.forward * FlyDistance;
            Vector3 fw = wholeRot * Vector3.forward;
            float distW = fw.y < -1e-3f ? wholePos.y / -fw.y : 100f;
            Vector3 lookW = wholePos + fw * distW;
            Vector3 e0 = r0.eulerAngles, e1 = wholeRot.eulerAngles;
            rot = Quaternion.Euler(Mathf.LerpAngle(e0.x, e1.x, u), Mathf.LerpAngle(e0.y, e1.y, u), 0f);
            float dist = Mathf.Lerp(FlyDistance, distW, u);
            pos = Vector3.Lerp(look0, lookW, u) - rot * Vector3.forward * dist;
        }

        static void PoseFly(BuildResult r, FlyPlan p, float t)
        {
            for (int i = 0; i < r.modules.Count; i++)
            {
                Transform g = r.modules[i].greyRoot;
                if (g == null) continue;
                float k = Mathf.Clamp01((t - p.appear[i]) / GrowPop);
                g.gameObject.SetActive(k > 0f);
                float y = EaseOutBack(k);
                float xz = Mathf.Lerp(0.82f, 1f, Mathf.Clamp01(y));
                g.localScale = new Vector3(xz, Mathf.Max(0.001f, y), xz);
            }
        }

        /// <summary>
        /// 道なりに進むカメラで書き出す（連番 30fps）。from/to で一部だけ書ける（長いので何回かに分けて呼べる）。
        /// 返り値: "書いた範囲 / 全部の枚数 / フォルダ"。
        /// </summary>
        public static string ExportFlythrough(bool toReal = true, int from = 0, int to = int.MaxValue, int w = 1920, int h = 1080, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            ShowAllModules(r);
            FlyPlan plan = PlanFly(r);
            float aspect = (float)w / h;
            Vector3 shift = r.greyRoot.position - r.realOrigin;

            // 引いた全体の姿（箱の層の座標で求めて、本物の層の座標へ戻す）
            Camera cam = FrameOblique(r.GreyBounds, aspect, points: Corners(r, r.greyRoot.position));
            Vector3 wholePos = cam.transform.position - shift;
            Quaternion wholeRot = cam.transform.rotation;
            s_flyYaw = wholeRot.eulerAngles.y;

            float lastAppear = 0f;
            foreach (float a in plan.appear) lastAppear = Mathf.Max(lastAppear, a);
            float travelEnd = Mathf.Max(plan.travel, lastAppear + GrowPop) + 0.2f;
            float pullEnd = travelEnd + FlyPullBack;
            float wholeEnd = pullEnd + FlyHoldWhole;
            int growFrames = Mathf.CeilToInt(wholeEnd * fps);
            BuildYawTable(plan, travelEnd, fps);
            int wipeFrames = toReal ? Mathf.RoundToInt(WipeTime * fps) : 0;
            int holdFrames = toReal ? Mathf.RoundToInt(RealHold * fps) : 0;
            int total = growFrames + wipeFrames + holdFrames;

            string dir = Path.Combine(RunFolder(r), toReal ? "fly_to_real" : "fly");
            Directory.CreateDirectory(dir);
            if (from == 0)
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
            }

            to = Mathf.Min(to, total);
            CaptureState st = BeginCapture();
            try
            {
                for (int i = from; i < to && i < growFrames; i++)
                {
                    float t = i / (float)fps;
                    Vector3 pos;
                    Quaternion rot;
                    if (t <= travelEnd)
                    {
                        FlyPose(plan, Mathf.Min(t, plan.travel), out pos, out rot);
                    }
                    else
                    {
                        PullBackPose(plan, (t - travelEnd) / FlyPullBack, wholePos, wholeRot, out pos, out rot);
                    }

                    PoseFly(r, plan, t);
                    LightForGrey(st);
                    float fu = t <= travelEnd ? 0f : Mathf.Clamp01((t - travelEnd) / FlyPullBack);
                    cam.fieldOfView = Mathf.Lerp(FlyFov, 32f, fu * fu * (3f - 2f * fu));
                    cam.transform.SetPositionAndRotation(pos + shift, rot);
                    Texture2D tex = Render(cam, w, h);
                    File.WriteAllBytes(Path.Combine(dir, $"f_{i:00000}.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }

                if (toReal && to > growFrames)
                {
                    ShowAllModules(r);
                    LightForGrey(st);
                    cam.fieldOfView = 32f;
                    cam.transform.SetPositionAndRotation(wholePos + shift, wholeRot);
                    Texture2D grey = Render(cam, w, h);
                    LightForReal(st, r, true);
                    cam.transform.SetPositionAndRotation(wholePos, wholeRot);
                    Texture2D real = Render(cam, w, h);
                    WriteWipe(dir, grey, real, growFrames, wipeFrames, holdFrames, from, to);
                    Object.DestroyImmediate(grey);
                    Object.DestroyImmediate(real);
                }
            }
            finally
            {
                EndCapture(st);
                ShowAllModules(r);
            }

            return $"{from}-{to} / {total} / {dir}";
        }

        /// <summary>境目が右から左へ走って a（箱）→ b（今の層）に変わる。境目に細い光の線。</summary>
        static void WriteWipe(string dir, Texture2D a, Texture2D b, int start, int wipeFrames, int holdFrames, int from, int to)
        {
            int w = a.width, h = a.height;
            Color32[] pa = a.GetPixels32();
            Color32[] pb = b.GetPixels32();
            var outPx = new Color32[pa.Length];
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var lineCol = new Color32(255, 244, 214, 255);
            const float slope = 0.32f;
            for (int i = 0; i < wipeFrames; i++)
            {
                int frame = start + i;
                if (frame < from || frame >= to) continue;
                float u = (i + 1) / (float)wipeFrames;
                u = u * u * (3f - 2f * u);
                float sx = Mathf.Lerp(w * 1.25f, -w * 0.25f, u);
                for (int y = 0; y < h; y++)
                {
                    // テクスチャの y は下から。上ほど右へ傾く線
                    float edge = sx + (y - h * 0.5f) * slope;
                    int e = Mathf.Clamp(Mathf.RoundToInt(edge), 0, w);
                    int row = y * w;
                    // 左（境目より左）= 箱、右 = 今の層 … 右から左へ走るので、走り抜けた右側が今の層
                    if (e > 0) Array.Copy(pa, row, outPx, row, e);
                    if (e < w) Array.Copy(pb, row + e, outPx, row + e, w - e);
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int x = e + dx;
                        if (x >= 0 && x < w) outPx[row + x] = lineCol;
                    }
                }

                tex.SetPixels32(outPx);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, $"f_{frame:00000}.png"), tex.EncodeToPNG());
            }

            Object.DestroyImmediate(tex);
            byte[] bPng = b.EncodeToPNG();
            for (int i = 0; i < holdFrames; i++)
            {
                int frame = start + wipeFrames + i;
                if (frame < from || frame >= to) continue;
                File.WriteAllBytes(Path.Combine(dir, $"f_{frame:00000}.png"), bPng);
            }
        }

        /// <summary>
        /// 今の層を、箱の層と同じカメラの道筋・同じ時機で書き出す（比較用。連番 30fps、天井なし）。
        /// 部屋の見た目（レンダラー・ライト）を一時的に消しておき、箱と同じ時機で床から立ち上げる。
        /// ゲームの物は消したり動かしたりしない（見えるかどうかと、部屋の縦の大きさだけ。撮り終わったら元に戻す）。
        /// 箱の側は ExportFlythrough(false) で同じ枚数になる。
        /// </summary>
        public static string ExportFlythroughReal(int from = 0, int to = int.MaxValue, int w = 1920, int h = 1080, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            ShowAllModules(r);
            FlyPlan plan = PlanFly(r);
            float aspect = (float)w / h;
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            Camera cam = FrameOblique(r.GreyBounds, aspect, points: Corners(r, r.greyRoot.position));
            Vector3 wholePos = cam.transform.position - shift;
            Quaternion wholeRot = cam.transform.rotation;
            s_flyYaw = wholeRot.eulerAngles.y;

            float lastAppear = 0f;
            foreach (float a in plan.appear) lastAppear = Mathf.Max(lastAppear, a);
            float travelEnd = Mathf.Max(plan.travel, lastAppear + GrowPop) + 0.2f;
            float pullEnd = travelEnd + FlyPullBack;
            float wholeEnd = pullEnd + FlyHoldWhole;
            int total = Mathf.CeilToInt(wholeEnd * fps);
            BuildYawTable(plan, travelEnd, fps);

            string dir = Path.Combine(RunFolder(r), "fly_real");
            Directory.CreateDirectory(dir);
            if (from == 0)
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
            }

            to = Mathf.Min(to, total);
            CaptureState st = BeginCapture();
            LightForReal(st, r, true);

            // 部屋ごと・敵ごとの見た目を覚えておく（天井は LightForReal が消した後の状態）
            int n = r.modules.Count;
            var rends = new List<Renderer>[n];
            var rendOn = new List<bool>[n];
            var lights = new List<Light>[n];
            var lightOn = new List<bool>[n];
            var scales = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                rends[i] = new List<Renderer>(); rendOn[i] = new List<bool>();
                lights[i] = new List<Light>(); lightOn[i] = new List<bool>();
                DungeonModule m = r.modules[i].real;
                if (m == null) continue;
                scales[i] = m.transform.localScale;
                foreach (Renderer rr in m.GetComponentsInChildren<Renderer>(true)) { rends[i].Add(rr); rendOn[i].Add(rr.enabled); }
                foreach (Light l in m.GetComponentsInChildren<Light>(true)) { lights[i].Add(l); lightOn[i].Add(l.enabled); }
            }

            var enemyRends = new List<KeyValuePair<Renderer, bool>>[r.enemies.Count];
            for (int e = 0; e < r.enemies.Count; e++)
            {
                enemyRends[e] = new List<KeyValuePair<Renderer, bool>>();
                if (r.enemies[e].source == null) continue;
                foreach (Renderer rr in r.enemies[e].source.GetComponentsInChildren<Renderer>(true))
                    enemyRends[e].Add(new KeyValuePair<Renderer, bool>(rr, rr.enabled));
            }

            try
            {
                for (int f = from; f < to; f++)
                {
                    float t = f / (float)fps;
                    for (int i = 0; i < n; i++)
                    {
                        DungeonModule m = r.modules[i].real;
                        if (m == null) continue;
                        float k = Mathf.Clamp01((t - plan.appear[i]) / GrowPop);
                        bool vis = k > 0f;
                        for (int j = 0; j < rends[i].Count; j++)
                            if (rends[i][j] != null) rends[i][j].enabled = vis && rendOn[i][j];
                        for (int j = 0; j < lights[i].Count; j++)
                            if (lights[i][j] != null) lights[i][j].enabled = vis && lightOn[i][j];
                        float y = Mathf.Max(0.001f, EaseOutBack(k));
                        m.transform.localScale = new Vector3(scales[i].x, scales[i].y * y, scales[i].z);
                    }

                    for (int e = 0; e < r.enemies.Count; e++)
                    {
                        float k = Mathf.Clamp01((t - plan.appear[r.enemies[e].moduleOrder]) / GrowPop);
                        foreach (var kv in enemyRends[e])
                            if (kv.Key != null) kv.Key.enabled = k >= 0.7f && kv.Value;
                    }

                    Vector3 pos;
                    Quaternion rot;
                    if (t <= travelEnd)
                    {
                        FlyPose(plan, Mathf.Min(t, plan.travel), out pos, out rot);
                    }
                    else
                    {
                        PullBackPose(plan, (t - travelEnd) / FlyPullBack, wholePos, wholeRot, out pos, out rot);
                    }

                    float fu = t <= travelEnd ? 0f : Mathf.Clamp01((t - travelEnd) / FlyPullBack);
                    cam.fieldOfView = Mathf.Lerp(FlyFov, 32f, fu * fu * (3f - 2f * fu));
                    LightForReal(st, r, true);
                    cam.transform.SetPositionAndRotation(pos, rot);
                    Texture2D tex = Render(cam, w, h);
                    File.WriteAllBytes(Path.Combine(dir, $"f_{f:00000}.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                // 元に戻す（自分で変えた物だけ）。そのあと天井などを EndCapture で戻す
                for (int i = 0; i < n; i++)
                {
                    DungeonModule m = r.modules[i].real;
                    if (m != null) m.transform.localScale = scales[i];
                    for (int j = 0; j < rends[i].Count; j++)
                        if (rends[i][j] != null) rends[i][j].enabled = rendOn[i][j];
                    for (int j = 0; j < lights[i].Count; j++)
                        if (lights[i][j] != null) lights[i][j].enabled = lightOn[i][j];
                }

                for (int e = 0; e < r.enemies.Count; e++)
                    foreach (var kv in enemyRends[e])
                        if (kv.Key != null) kv.Key.enabled = kv.Value;

                EndCapture(st);
                ShowAllModules(r);
            }

            return $"{from}-{to} / {total} / {dir}";
        }

        // ================================================================
        //  一部屋ずつ: 引きのカメラ（向きは全体の絵と同じまま・平行に動くだけ）がその部屋で止まり、
        //  床 → 壁 → 置き物 → 敵 の順に現れる。箱の層と今の層を同じカメラ・同じ時機で別々に書き出す。
        //  物は動かさない。見えるかどうかだけを切り替えて、撮り終わったら元に戻す。
        // ================================================================
        public static float RoomTimeScale = 0.6f;   // 2 部屋目からの速さ（1 部屋目は 1.0）
        public static float RoomMove = 0.4f;
        public static float RoomMargin = 9f;        // 部屋のまわりに見せる余白（m）

        class RoomShot { public Vector3 pos; public float tMove, tFloor, tWall, tProp, tEnemy, tEnd, s; }

        static List<RoomShot> PlanRooms(BuildResult r, float aspect, out Quaternion rot, out Vector3 wholePos, out float tPull, out float total)
        {
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            Camera cam = FrameOblique(r.GreyBounds, aspect, points: Corners(r, r.greyRoot.position));
            rot = cam.transform.rotation;
            wholePos = cam.transform.position - shift;
            Vector3 e = rot.eulerAngles;
            var shots = new List<RoomShot>();
            float t = 0f;
            for (int i = 0; i < r.modules.Count; i++)
            {
                Bounds b = Shift(ComputeBounds(r.modules[i].greyRoot), -shift);
                b.Expand(new Vector3(RoomMargin, 0f, RoomMargin));
                FrameObliqueFixed(b, aspect, e.x, e.y, 0.06f, null, out _);
                float s = i == 0 ? 1f : RoomTimeScale;
                var sh = new RoomShot { pos = cam.transform.position, s = s };
                sh.tMove = t; t += i == 0 ? 0.3f : RoomMove;
                sh.tFloor = t; t += 0.25f * s;
                sh.tWall = t; t += 0.45f * s;
                sh.tProp = t; t += 0.4f * s;
                sh.tEnemy = t; t += 0.3f * s;
                t += 0.35f * s;
                sh.tEnd = t;
                shots.Add(sh);
            }

            tPull = t;
            total = t + 1.0f + 0.9f;
            return shots;
        }

        static Vector3 RoomCamPos(List<RoomShot> shots, float t, float tPull, Vector3 wholePos)
        {
            if (t >= tPull)
            {
                float u = Mathf.Clamp01((t - tPull) / 1.0f);
                u = u * u * (3f - 2f * u);
                return Vector3.Lerp(shots[shots.Count - 1].pos, wholePos, u);
            }

            int i = 0;
            while (i + 1 < shots.Count && shots[i + 1].tMove <= t) i++;
            RoomShot sh = shots[i];
            if (i == 0 || t >= sh.tFloor) return sh.pos;
            float k = Mathf.Clamp01((t - sh.tMove) / (sh.tFloor - sh.tMove));
            k = k * k * (3f - 2f * k);
            return Vector3.Lerp(shots[i - 1].pos, sh.pos, k);
        }

        static int ShownCount(int n, float t, float start, float dur) =>
            Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01((t - start) / Mathf.Max(0.01f, dur)) * n), 0, n);

        static void SortAround(List<Renderer> list, Vector3 center, bool byAngle)
        {
            list.Sort((a, b) =>
            {
                Vector3 da = a.bounds.center - center, db = b.bounds.center - center;
                float ka = byAngle ? Mathf.Atan2(da.x, da.z) : da.sqrMagnitude;
                float kb = byAngle ? Mathf.Atan2(db.x, db.z) : db.sqrMagnitude;
                return ka.CompareTo(kb);
            });
        }

        /// <summary>
        /// 一部屋ずつの再生を書き出す（連番 30fps）。real=false は箱の層（rooms_grey）、true は今の層（rooms_real・天井なし）。
        /// 時機は rooms_events.txt に書く（音を合わせる用）。from/to で分けて呼べる。
        /// </summary>
        public static string ExportRoomByRoom(bool real, int from = 0, int to = int.MaxValue, int w = 1080, int h = 1215, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            ShowAllModules(r);
            float aspect = (float)w / h;
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            List<RoomShot> shots = PlanRooms(r, aspect, out Quaternion rot, out Vector3 wholePos, out float tPull, out float total);
            Camera cam = Cam(true);
            cam.fieldOfView = 32f;
            int frames = Mathf.CeilToInt(total * fps);
            to = Mathf.Min(to, frames);

            string dir = Path.Combine(RunFolder(r), real ? "rooms_real" : "rooms_grey");
            Directory.CreateDirectory(dir);
            if (from == 0)
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
                var sb = new System.Text.StringBuilder();
                sb.Append("fps ").Append(fps).Append(" frames ").Append(frames).Append(" pull ").Append(tPull.ToString("F3")).Append(" total ").Append(total.ToString("F3")).Append('\n');
                for (int i = 0; i < shots.Count; i++)
                {
                    RoomShot sh = shots[i];
                    int en = 0;
                    foreach (EnemyInfo e in r.enemies) if (e.moduleOrder == i) en++;
                    sb.Append(i).Append(' ').Append(r.modules[i].kind).Append(' ')
                      .Append(sh.tMove.ToString("F3")).Append(' ').Append(sh.tFloor.ToString("F3")).Append(' ').Append(sh.tWall.ToString("F3")).Append(' ')
                      .Append(sh.tProp.ToString("F3")).Append(' ').Append(sh.tEnemy.ToString("F3")).Append(' ').Append(sh.tEnd.ToString("F3")).Append(' ').Append(en).Append('\n');
                }

                File.WriteAllText(Path.Combine(RunFolder(r), "rooms_events.txt"), sb.ToString());
            }

            CaptureState st = BeginCapture();
            if (real) LightForReal(st, r, true); else LightForGrey(st);

            // 部屋ごとに 床・壁・置き物・敵 の組を作る（今、見えている物だけ）
            int n = r.modules.Count;
            var floors = new List<Renderer>[n];
            var walls = new List<Renderer>[n];
            var props = new List<Renderer>[n];
            var foes = new List<List<Renderer>>[n];
            var lights = new List<Light>[n];
            var all = new List<Renderer>();
            var allLights = new List<Light>();
            for (int i = 0; i < n; i++)
            {
                floors[i] = new List<Renderer>(); walls[i] = new List<Renderer>(); props[i] = new List<Renderer>();
                foes[i] = new List<List<Renderer>>(); lights[i] = new List<Light>();
                Vector3 center;
                if (!real)
                {
                    Transform g = r.modules[i].greyRoot;
                    center = ComputeBounds(g).center;
                    foreach (Transform c in g)
                    {
                        var rr = c.GetComponent<Renderer>();
                        if (rr == null) continue;
                        if (c.name == "Floor") floors[i].Add(rr);
                        else if (c.name == "Wall") walls[i].Add(rr);
                        else foes[i].Add(new List<Renderer> { rr });
                        all.Add(rr);
                    }
                }
                else
                {
                    DungeonModule m = r.modules[i].real;
                    if (m == null) continue;
                    center = Shift(ComputeBounds(r.modules[i].greyRoot), -shift).center;
                    foreach (Renderer rr in m.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!rr.enabled) continue;
                        if (DungeonModule.IsFloorRenderer(rr)) floors[i].Add(rr);
                        else if (StartsWithAny(rr.gameObject.name, WallPrefixes)) walls[i].Add(rr);
                        else props[i].Add(rr);
                        all.Add(rr);
                    }

                    foreach (Light l in m.GetComponentsInChildren<Light>(false))
                        if (l.enabled) { lights[i].Add(l); allLights.Add(l); }
                }

                SortAround(floors[i], center, false);
                SortAround(walls[i], center, true);
                SortAround(props[i], center, false);
            }

            if (real)
            {
                foreach (EnemyInfo e in r.enemies)
                {
                    if (e.source == null) continue;
                    var list = new List<Renderer>();
                    foreach (Renderer rr in e.source.GetComponentsInChildren<Renderer>(false))
                        if (rr.enabled) { list.Add(rr); all.Add(rr); }
                    foes[e.moduleOrder].Add(list);
                }
            }

            try
            {
                for (int f = from; f < to; f++)
                {
                    float t = f / (float)fps;
                    for (int i = 0; i < n; i++)
                    {
                        RoomShot sh = shots[i];
                        int c = ShownCount(floors[i].Count, t, sh.tFloor, 0.25f * sh.s);
                        for (int j = 0; j < floors[i].Count; j++) floors[i][j].enabled = j < c;
                        c = ShownCount(walls[i].Count, t, sh.tWall, 0.45f * sh.s);
                        for (int j = 0; j < walls[i].Count; j++) walls[i][j].enabled = j < c;
                        c = ShownCount(props[i].Count, t, sh.tProp, 0.4f * sh.s);
                        for (int j = 0; j < props[i].Count; j++) props[i][j].enabled = j < c;
                        foreach (Light l in lights[i]) l.enabled = t >= sh.tProp;
                        c = ShownCount(foes[i].Count, t, sh.tEnemy, 0.3f * sh.s);
                        for (int j = 0; j < foes[i].Count; j++)
                            foreach (Renderer rr in foes[i][j]) if (rr != null) rr.enabled = j < c;
                    }

                    Vector3 pos = RoomCamPos(shots, t, tPull, wholePos);
                    cam.fieldOfView = 32f;
                    cam.transform.SetPositionAndRotation(real ? pos : pos + shift, rot);
                    Texture2D tex = Render(cam, w, h);
                    File.WriteAllBytes(Path.Combine(dir, $"f_{f:00000}.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                foreach (Renderer rr in all) if (rr != null) rr.enabled = true;
                foreach (Light l in allLights) if (l != null) l.enabled = true;
                EndCapture(st);
                ShowAllModules(r);
            }

            return $"{from}-{to} / {frames} / {dir}";
        }

        // ================================================================
        //  一部屋ずつ・スライド版: 部屋ごとに「箱で 床 → 壁 → Capsule」→ 完成したら境目がスライドして
        //  今のモデルに変わる → 次の部屋へ。前の部屋は今のモデルのまま残る。
        //  箱の絵と今の層の絵を別々に撮って 1 枚に重ねる（物は動かさない。見えるかどうかだけ切り替える）。
        // ================================================================
        public static float SlideTimeScale = 0.6f;
        public static float SlideMargin = 1.5f;

        /// <summary>1 拍の長さ（秒）。床・壁・スライド・移動は 1 拍、敵は半拍ごとに 1 体。</summary>
        public static float SlideBeat = 0.36f;
        public static float ChestZoomDistance = 15f;

        class SlideShot
        {
            public Vector3 pos, zoomPos; public float tMove, tFloor, tWall, tCap, tWipe, tReal, tZoom, tEnd;
            public float[] capT; public int enemies; public bool leftToRight, hasZoom;
            public Vector3 Exit => hasZoom ? zoomPos : pos;
        }

        static List<SlideShot> PlanSlides(BuildResult r, float aspect, out Quaternion rot, out Vector3 wholePos, out float tPull, out float total)
        {
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            Camera cam = FrameOblique(r.GreyBounds, aspect, points: Corners(r, r.greyRoot.position));
            rot = cam.transform.rotation;
            wholePos = cam.transform.position - shift;
            Vector3 e = rot.eulerAngles;
            float B = SlideBeat;
            var shots = new List<SlideShot>();
            float t = 0f;
            for (int i = 0; i < r.modules.Count; i++)
            {
                Bounds b = Shift(ComputeBounds(r.modules[i].greyRoot), -shift);
                b.Expand(new Vector3(SlideMargin, 0f, SlideMargin));
                FrameObliqueFixed(b, aspect, e.x, e.y, 0.06f, null, out _);
                var sh = new SlideShot { pos = cam.transform.position, leftToRight = i % 2 == 0 };
                foreach (EnemyInfo en in r.enemies) if (en.moduleOrder == i) sh.enemies++;
                sh.tMove = t; if (i > 0) t += B;
                sh.tFloor = t; t += B;
                sh.tWall = t; t += B;
                sh.tCap = t;
                sh.capT = new float[sh.enemies];
                for (int j = 0; j < sh.enemies; j++) { sh.capT[j] = t; t += B * 0.5f; }
                if (sh.enemies % 2 == 1) t += B * 0.5f;      // 拍の頭にそろえる
                sh.tWipe = t; t += B;
                sh.tReal = t;

                // 宝箱がある部屋は、今のモデルに変わった後に宝箱へ寄る（2 拍）
                DungeonModule m = r.modules[i].real;
                if (m != null)
                {
                    bool any = false;
                    var cb = new Bounds();
                    foreach (Transform c in m.GetComponentsInChildren<Transform>(false))
                    {
                        if (c.name.IndexOf("Chest", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (Renderer rr in c.GetComponentsInChildren<Renderer>(false))
                        {
                            if (!any) { cb = rr.bounds; any = true; } else cb.Encapsulate(rr.bounds);
                        }
                    }

                    if (any)
                    {
                        sh.hasZoom = true;
                        sh.zoomPos = cb.center - rot * Vector3.forward * ChestZoomDistance;
                        sh.tZoom = t; t += B * 2f;
                    }
                }

                sh.tEnd = t;
                shots.Add(sh);
            }

            tPull = t;
            total = t + B * 2f + 0.9f;
            return shots;
        }

        static Vector3 SlideCamPos(List<SlideShot> shots, float t, float tPull, Vector3 wholePos)
        {
            float B = SlideBeat;
            int n = shots.Count;
            float u;
            if (t >= tPull)
            {
                u = Mathf.Clamp01((t - tPull) / (B * 2f)); u = u * u * (3f - 2f * u);
                return Vector3.Lerp(shots[n - 1].Exit, wholePos, u);
            }

            int k = 0;
            while (k + 1 < n && shots[k + 1].tMove <= t) k++;
            SlideShot sh = shots[k];
            if (k > 0 && t < sh.tFloor)
            {
                u = Mathf.Clamp01((t - sh.tMove) / (sh.tFloor - sh.tMove)); u = u * u * (3f - 2f * u);
                return Vector3.Lerp(shots[k - 1].Exit, sh.pos, u);
            }

            if (sh.hasZoom && t >= sh.tZoom)
            {
                u = Mathf.Clamp01((t - sh.tZoom) / (B * 0.8f)); u = u * u * (3f - 2f * u);
                return Vector3.Lerp(sh.pos, sh.zoomPos, u);
            }

            return sh.pos;
        }

        /// <summary>一部屋ずつ・スライド版を書き出す（連番 30fps・rooms_slide）。時機は slide_events.txt。from/to で分けて呼べる。</summary>
        public static string ExportRoomSlide(int from = 0, int to = int.MaxValue, int w = 1080, int h = 1215, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            ShowAllModules(r);
            float aspect = (float)w / h;
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            List<SlideShot> shots = PlanSlides(r, aspect, out Quaternion rot, out Vector3 wholePos, out float tPull, out float total);
            Camera cam = Cam(true);
            int frames = Mathf.CeilToInt(total * fps);
            to = Mathf.Min(to, frames);
            int n = r.modules.Count;

            string dir = Path.Combine(RunFolder(r), "rooms_slide");
            Directory.CreateDirectory(dir);
            if (from == 0)
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
                var sb = new System.Text.StringBuilder();
                sb.Append("fps ").Append(fps).Append(" frames ").Append(frames).Append(" pull ").Append(tPull.ToString("F3")).Append(" total ").Append(total.ToString("F3")).Append(" beat ").Append(SlideBeat.ToString("F3")).Append('\n');
                for (int i = 0; i < n; i++)
                {
                    SlideShot sh = shots[i];
                    sb.Append(i).Append(' ').Append(r.modules[i].kind).Append(' ')
                      .Append(sh.tMove.ToString("F3")).Append(' ').Append(sh.tFloor.ToString("F3")).Append(' ').Append(sh.tWall.ToString("F3")).Append(' ')
                      .Append(sh.tCap.ToString("F3")).Append(' ').Append(sh.tWipe.ToString("F3")).Append(' ').Append(sh.tReal.ToString("F3")).Append(' ')
                      .Append(sh.tEnd.ToString("F3")).Append(' ').Append(sh.enemies).Append(' ').Append(sh.hasZoom ? sh.tZoom.ToString("F3") : "-1");
                    foreach (float ct in sh.capT) sb.Append(' ').Append(ct.ToString("F3"));
                    sb.Append('\n');
                }

                File.WriteAllText(Path.Combine(RunFolder(r), "slide_events.txt"), sb.ToString());
            }

            CaptureState st = BeginCapture();
            LightForReal(st, r, true);

            var gFloors = new List<Renderer>[n]; var gWalls = new List<Renderer>[n]; var gCaps = new List<Renderer>[n];
            var real = new List<Renderer>[n]; var lights = new List<Light>[n];
            var all = new List<Renderer>(); var allLights = new List<Light>();
            for (int i = 0; i < n; i++)
            {
                gFloors[i] = new List<Renderer>(); gWalls[i] = new List<Renderer>(); gCaps[i] = new List<Renderer>();
                real[i] = new List<Renderer>(); lights[i] = new List<Light>();
                Transform g = r.modules[i].greyRoot;
                Vector3 center = ComputeBounds(g).center;
                foreach (Transform c in g)
                {
                    var rr = c.GetComponent<Renderer>();
                    if (rr == null) continue;
                    if (c.name == "Floor") gFloors[i].Add(rr); else if (c.name == "Wall") gWalls[i].Add(rr); else gCaps[i].Add(rr);
                    all.Add(rr);
                }

                SortAround(gFloors[i], center, false);
                SortAround(gWalls[i], center, true);
                DungeonModule m = r.modules[i].real;
                if (m == null) continue;
                foreach (Renderer rr in m.GetComponentsInChildren<Renderer>(false))
                    if (rr.enabled) { real[i].Add(rr); all.Add(rr); }
                foreach (Light l in m.GetComponentsInChildren<Light>(false))
                    if (l.enabled) { lights[i].Add(l); allLights.Add(l); }
            }

            foreach (EnemyInfo e in r.enemies)
            {
                if (e.source == null) continue;
                foreach (Renderer rr in e.source.GetComponentsInChildren<Renderer>(false))
                    if (rr.enabled) { real[e.moduleOrder].Add(rr); all.Add(rr); }
            }

            var outTex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var lineCol = new Color32(255, 244, 214, 255);
            Color32 bg = Background;
            try
            {
                for (int f = from; f < to; f++)
                {
                    float t = f / (float)fps;
                    Vector3 pos = SlideCamPos(shots, t, tPull, wholePos);

                    int wiping = -1;
                    for (int i = 0; i < n; i++) if (t >= shots[i].tWipe && t < shots[i].tReal) wiping = i;

                    // A: 今の層（もう変わり終わった部屋だけ）
                    for (int i = 0; i < n; i++)
                    {
                        bool on = t >= shots[i].tReal;
                        foreach (Renderer rr in real[i]) if (rr != null) rr.enabled = on;
                        foreach (Light l in lights[i]) if (l != null) l.enabled = on;
                    }

                    LightForReal(st, r, true);
                    cam.fieldOfView = 32f;
                    cam.transform.SetPositionAndRotation(pos, rot);
                    Texture2D ta = Render(cam, w, h);
                    Color32[] pa = ta.GetPixels32();
                    Object.DestroyImmediate(ta);

                    // B: 箱（まだ変わっていない、作っている途中の部屋だけ）
                    bool anyGrey = false;
                    for (int i = 0; i < n; i++)
                    {
                        SlideShot sh = shots[i];
                        bool phase = t >= sh.tFloor && t < sh.tReal;
                        anyGrey |= phase;
                        int c = phase ? ShownCount(gFloors[i].Count, t, sh.tFloor, SlideBeat * 0.7f) : 0;
                        for (int j = 0; j < gFloors[i].Count; j++) gFloors[i][j].enabled = j < c;
                        c = phase ? ShownCount(gWalls[i].Count, t, sh.tWall, SlideBeat * 0.8f) : 0;
                        for (int j = 0; j < gWalls[i].Count; j++) gWalls[i][j].enabled = j < c;
                        for (int j = 0; j < gCaps[i].Count; j++)
                            gCaps[i][j].enabled = phase && j < sh.capT.Length && t >= sh.capT[j];
                    }

                    if (anyGrey)
                    {
                        LightForGrey(st);
                        cam.transform.SetPositionAndRotation(pos + shift, rot);
                        Texture2D tb = Render(cam, w, h);
                        Color32[] pb = tb.GetPixels32();
                        Object.DestroyImmediate(tb);
                        for (int p = 0; p < pa.Length; p++)
                        {
                            Color32 c = pb[p];
                            int d = Mathf.Abs(c.r - bg.r) + Mathf.Abs(c.g - bg.g) + Mathf.Abs(c.b - bg.b);
                            if (d > 14) pa[p] = c;
                        }
                    }

                    // C: スライド中は「変わった後」の絵を撮って、境目の通り過ぎた側だけ差し替える
                    if (wiping >= 0)
                    {
                        SlideShot sh = shots[wiping];
                        foreach (Renderer rr in real[wiping]) if (rr != null) rr.enabled = true;
                        foreach (Light l in lights[wiping]) if (l != null) l.enabled = true;
                        LightForReal(st, r, true);
                        cam.transform.SetPositionAndRotation(pos, rot);
                        Texture2D tc = Render(cam, w, h);
                        Color32[] pc = tc.GetPixels32();
                        Object.DestroyImmediate(tc);
                        float u = Mathf.Clamp01((t - sh.tWipe) / (sh.tReal - sh.tWipe)); u = u * u * (3f - 2f * u);
                        float sx = sh.leftToRight ? Mathf.Lerp(-w * 0.15f, w * 1.15f, u) : Mathf.Lerp(w * 1.15f, -w * 0.15f, u);
                        for (int y = 0; y < h; y++)
                        {
                            int edge = Mathf.Clamp(Mathf.RoundToInt(sx + (y - h * 0.5f) * 0.18f), 0, w);
                            int row = y * w;
                            if (sh.leftToRight) { if (edge > 0) Array.Copy(pc, row, pa, row, edge); }
                            else if (edge < w) Array.Copy(pc, row + edge, pa, row + edge, w - edge);
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int x = edge + dx;
                                if (x > 0 && x < w - 1) pa[row + x] = lineCol;
                            }
                        }
                    }

                    outTex.SetPixels32(pa);
                    outTex.Apply();
                    File.WriteAllBytes(Path.Combine(dir, $"f_{f:00000}.png"), outTex.EncodeToPNG());
                }
            }
            finally
            {
                Object.DestroyImmediate(outTex);
                foreach (Renderer rr in all) if (rr != null) rr.enabled = true;
                foreach (Light l in allLights) if (l != null) l.enabled = true;
                EndCapture(st);
                ShowAllModules(r);
            }

            return $"{from}-{to} / {frames} / {dir}";
        }

        // ================================================================
        //  拍で切り替える版: 部屋ごとにいちばん見やすい向きを選び、拍の頭でカットする。
        //  床（1 拍）→ 壁（1 拍）→ 敵 1 体ごとにアップ（1 拍・アップの中で Capsule → 本物の敵にスライド）
        //  → 部屋全体がスライドして今のモデルに（1 拍）→ 見せる（1 拍）→ 宝箱のアップ（2 拍）→ 次の部屋。
        // ================================================================
        public static float CutBeat = 0.34f;
        public static float CutMargin = 1.5f;
        public static float EnemyCloseDistance = 6.5f;
        static readonly float[] YawCandidates = { 28f, 118f, 208f, 298f, 332f, 62f, 152f, 242f };

        class CutShot
        {
            public float t0, t1, w0 = -1f, w1 = -1f;
            public Vector3 pos; public Quaternion rot;
            public int room, cap = -1; public string kind; public bool l2r; public float push = 1.2f;
        }

        /// <summary>from から to が見通せるか（敵の当たり判定は無視）。</summary>
        static bool ClearLine(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            foreach (RaycastHit hit in Physics.RaycastAll(from, d / len, len - 0.6f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.GetComponentInParent<EnemyCombatVitality>() != null) continue;
                if (hit.collider.GetComponentInParent<CharacterController>() != null) continue;
                return false;
            }

            return true;
        }

        static bool FindBounds(DungeonModule m, string[] nameParts, out Bounds b)
        {
            b = new Bounds();
            bool any = false;
            if (m == null) return false;
            foreach (Transform c in m.GetComponentsInChildren<Transform>(false))
            {
                bool match = false;
                foreach (string part in nameParts)
                    if (c.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) { match = true; break; }
                if (!match) continue;
                foreach (Renderer rr in c.GetComponentsInChildren<Renderer>(false))
                {
                    if (!any) { b = rr.bounds; any = true; } else b.Encapsulate(rr.bounds);
                }
            }

            return any;
        }

        /// <summary>アップのカメラ: target が壁に隠れない向きを、preferYaw に近い順に探す。</summary>
        static void ClosePose(Vector3 target, float preferYaw, float pitch, float dist, out Vector3 pos, out Quaternion rot)
        {
            ClosePoseTry(target, preferYaw, pitch, dist, out pos, out rot);
        }

        /// <summary>両方向から見通しを確かめる（壁の中から撃った線は当たらないため）。</summary>
        static bool ClearBothWays(Vector3 from, Vector3 to)
        {
            if (!ClearLine(from, to)) return false;
            Vector3 d = from - to;
            float len = d.magnitude;
            foreach (RaycastHit hit in Physics.RaycastAll(to, d / len, len, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.GetComponentInParent<EnemyCombatVitality>() != null) continue;
                if (hit.collider.GetComponentInParent<CharacterController>() != null) continue;
                return false;
            }

            return true;
        }

        /// <summary>見通せる向きが見つかったら true。見つからない時は角度を急にして探し直す。</summary>
        static bool ClosePoseTry(Vector3 target, float preferYaw, float pitch, float dist, out Vector3 pos, out Quaternion rot)
        {
            float[] pitches = { pitch, 50f, 64f };
            foreach (float pt in pitches)
            {
                float bestYaw = preferYaw;
                float bestDelta = float.MaxValue;
                for (int k = 0; k < 16; k++)
                {
                    float yaw = k * 22.5f;
                    Quaternion q = Quaternion.Euler(pt, yaw, 0f);
                    Vector3 p = target - q * Vector3.forward * dist;
                    if (!ClearBothWays(p, target)) continue;
                    float delta = Mathf.Abs(Mathf.DeltaAngle(yaw, preferYaw));
                    if (delta < bestDelta) { bestDelta = delta; bestYaw = yaw; }
                }

                if (bestDelta < float.MaxValue)
                {
                    rot = Quaternion.Euler(pt, bestYaw, 0f);
                    pos = target - rot * Vector3.forward * dist;
                    return true;
                }
            }

            rot = Quaternion.Euler(64f, preferYaw, 0f);
            pos = target - rot * Vector3.forward * dist;
            return false;
        }

        static List<CutShot> PlanCuts(BuildResult r, float aspect, out float[] tFloor, out float[] tWall, out float[] tReal, out float[][] capT, out float total, System.Text.StringBuilder ev)
        {
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            int n = r.modules.Count;
            float B = CutBeat;
            Camera cam = Cam(true);
            var shots = new List<CutShot>();
            tFloor = new float[n]; tWall = new float[n]; tReal = new float[n]; capT = new float[n][];
            var rb = new Bounds[n];
            for (int i = 0; i < n; i++) rb[i] = Shift(ComputeBounds(r.modules[i].greyRoot), -shift);

            float t = 0f;
            for (int i = 0; i < n; i++)
            {
                DungeonModule m = r.modules[i].real;
                var foes = new List<Vector3>();
                foreach (EnemyInfo en in r.enemies) if (en.moduleOrder == i) foes.Add(new Vector3(en.position.x, 0.9f, en.position.z));
                bool hasChest = FindBounds(m, new[] { "Chest" }, out Bounds chest);
                Bounds gate = new Bounds();
                bool hasGate = r.modules[i].kind == ModuleKind.Stair && FindBounds(m, new[] { "GateDoor", "GateFrame" }, out gate);

                // 入口の向き（いちばん近い、先に置かれた部屋から見た向き）
                Vector3 dirIn = Vector3.zero;
                float bestD = float.MaxValue;
                for (int j = 0; j < i; j++)
                {
                    float d = Vector3.Distance(rb[j].ClosestPoint(rb[i].center), rb[i].center);
                    if (d < bestD) { bestD = d; dirIn = rb[i].center - rb[j].center; }
                }

                dirIn.y = 0f;
                if (dirIn.sqrMagnitude > 0.01f) dirIn.Normalize();

                // 見たい点
                var targets = new List<Vector3> { new Vector3(rb[i].center.x, 0.5f, rb[i].center.z) };
                targets.AddRange(foes);
                if (hasChest) targets.Add(chest.center);
                if (hasGate) { targets.Add(gate.center); targets.Add(gate.center); }

                Bounds fb = rb[i];
                fb.Expand(new Vector3(CutMargin, 0f, CutMargin));
                float bestScore = float.MinValue;
                Vector3 widePos = Vector3.zero;
                Quaternion wideRot = Quaternion.identity;
                foreach (float yaw in YawCandidates)
                {
                    FrameObliqueFixed(fb, aspect, 52f, yaw, 0.06f, null, out float dist);
                    Vector3 p = cam.transform.position;
                    Quaternion q = cam.transform.rotation;
                    int clear = 0;
                    foreach (Vector3 tg in targets) if (ClearLine(p, tg)) clear++;
                    Vector3 f = q * Vector3.forward; f.y = 0f; f.Normalize();
                    float score = clear * 10f / targets.Count - dist * 0.02f + Vector3.Dot(f, dirIn) * (hasGate ? 6f : 1.5f);
                    if (score > bestScore) { bestScore = score; widePos = p; wideRot = q; }
                }

                float wideYaw = wideRot.eulerAngles.y;
                tFloor[i] = t;
                shots.Add(new CutShot { t0 = t, t1 = t + B, pos = widePos, rot = wideRot, room = i, kind = "floor" });
                ev.Append("floor ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n'); t += B;
                tWall[i] = t;
                shots.Add(new CutShot { t0 = t, t1 = t + B, pos = widePos, rot = wideRot, room = i, kind = "wall" });
                ev.Append("wall ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n'); t += B;

                capT[i] = new float[foes.Count];
                for (int j = 0; j < foes.Count; j++)
                {
                    ClosePose(foes[j], wideYaw, 34f, EnemyCloseDistance, out Vector3 cp, out Quaternion cq);
                    capT[i][j] = t;
                    shots.Add(new CutShot { t0 = t, t1 = t + B, pos = cp, rot = cq, room = i, kind = "enemy", cap = j, w0 = t + B * 0.45f, w1 = t + B, l2r = j % 2 == 0, push = 0.5f });
                    ev.Append("cap ").Append(t.ToString("F3")).Append(' ').Append(i).Append(' ').Append(j).Append('\n');
                    ev.Append("enemywipe ").Append((t + B * 0.45f).ToString("F3")).Append(' ').Append((t + B).ToString("F3")).Append(' ').Append(i).Append('\n');
                    t += B;
                }

                shots.Add(new CutShot { t0 = t, t1 = t + B, pos = widePos, rot = wideRot, room = i, kind = "wipe", w0 = t + B * 0.1f, w1 = t + B, l2r = i % 2 == 0 });
                ev.Append("wipe ").Append((t + B * 0.1f).ToString("F3")).Append(' ').Append((t + B).ToString("F3")).Append(' ').Append(i).Append('\n'); t += B;
                tReal[i] = t;
                shots.Add(new CutShot { t0 = t, t1 = t + B, pos = widePos + wideRot * Vector3.forward * 1.2f, rot = wideRot, room = i, kind = "real" });
                ev.Append("real ").Append(t.ToString("F3")).Append(' ').Append(i).Append(' ').Append(r.modules[i].kind).Append('\n'); t += B;

                if (hasChest)
                {
                    ClosePose(new Vector3(chest.center.x, 0.9f, chest.center.z), wideYaw, 38f, 7.5f, out Vector3 cp, out Quaternion cq);
                    shots.Add(new CutShot { t0 = t, t1 = t + B * 2f, pos = cp, rot = cq, room = i, kind = "chest", push = 0.8f });
                    ev.Append("chest ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n'); t += B * 2f;
                }
            }

            cam = FrameOblique(r.RealBounds, aspect, points: Corners(r, r.realOrigin));
            float tEnd = t + B * 2f + 0.9f;
            shots.Add(new CutShot { t0 = t, t1 = tEnd, pos = cam.transform.position, rot = cam.transform.rotation, room = -1, kind = "whole", push = 4f });
            ev.Append("whole ").Append(t.ToString("F3")).Append('\n');
            total = tEnd;
            return shots;
        }

        /// <summary>拍で切り替える版を書き出す（連番 30fps・rooms_cut）。時機は cut_events.txt。from/to で分けて呼べる。</summary>
        public static string ExportBeatCut(int from = 0, int to = int.MaxValue, int w = 1080, int h = 1215, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            ShowAllModules(r);
            float aspect = (float)w / h;
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            int n = r.modules.Count;
            var ev = new System.Text.StringBuilder();
            List<CutShot> shots = PlanCuts(r, aspect, out float[] tFloor, out float[] tWall, out float[] tReal, out float[][] capT, out float total, ev);
            Camera cam = Cam(true);
            int frames = Mathf.CeilToInt(total * fps);
            to = Mathf.Min(to, frames);

            string dir = Path.Combine(RunFolder(r), "rooms_cut");
            Directory.CreateDirectory(dir);
            if (from == 0)
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
                File.WriteAllText(Path.Combine(RunFolder(r), "cut_events.txt"),
                    $"fps {fps} frames {frames} total {total:F3} beat {CutBeat:F3}\n" + ev);
            }

            CaptureState st = BeginCapture();
            LightForReal(st, r, true);
            var gFloors = new List<Renderer>[n]; var gWalls = new List<Renderer>[n]; var gCaps = new List<Renderer>[n];
            var real = new List<Renderer>[n]; var lights = new List<Light>[n];
            var all = new List<Renderer>(); var allLights = new List<Light>();
            for (int i = 0; i < n; i++)
            {
                gFloors[i] = new List<Renderer>(); gWalls[i] = new List<Renderer>(); gCaps[i] = new List<Renderer>();
                real[i] = new List<Renderer>(); lights[i] = new List<Light>();
                Transform g = r.modules[i].greyRoot;
                Vector3 center = ComputeBounds(g).center;
                foreach (Transform c in g)
                {
                    var rr = c.GetComponent<Renderer>();
                    if (rr == null) continue;
                    if (c.name == "Floor") gFloors[i].Add(rr); else if (c.name == "Wall") gWalls[i].Add(rr); else gCaps[i].Add(rr);
                    all.Add(rr);
                }

                SortAround(gFloors[i], center, false);
                SortAround(gWalls[i], center, true);
                DungeonModule m = r.modules[i].real;
                if (m == null) continue;
                foreach (Renderer rr in m.GetComponentsInChildren<Renderer>(false))
                    if (rr.enabled) { real[i].Add(rr); all.Add(rr); }
                foreach (Light l in m.GetComponentsInChildren<Light>(false))
                    if (l.enabled) { lights[i].Add(l); allLights.Add(l); }
            }

            foreach (EnemyInfo e in r.enemies)
            {
                if (e.source == null) continue;
                foreach (Renderer rr in e.source.GetComponentsInChildren<Renderer>(false))
                    if (rr.enabled) { real[e.moduleOrder].Add(rr); all.Add(rr); }
            }

            var outTex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var lineCol = new Color32(255, 244, 214, 255);
            Color32 bg = Background;
            try
            {
                for (int f = from; f < to; f++)
                {
                    float t = f / (float)fps;
                    CutShot sh = shots[shots.Count - 1];
                    foreach (CutShot c in shots) if (t >= c.t0 && t < c.t1) { sh = c; break; }
                    float su = Mathf.Clamp01((t - sh.t0) / (sh.t1 - sh.t0));
                    Vector3 pos = sh.pos + sh.rot * Vector3.forward * (sh.push * su);     // 止まらず、少しずつ寄る
                    Quaternion rot = sh.rot;
                    bool wiping = sh.w0 >= 0f && t >= sh.w0 && t < sh.w1;

                    for (int i = 0; i < n; i++)
                    {
                        bool on = t >= tReal[i];
                        foreach (Renderer rr in real[i]) if (rr != null) rr.enabled = on;
                        foreach (Light l in lights[i]) if (l != null) l.enabled = on;
                    }

                    LightForReal(st, r, true);
                    cam.fieldOfView = 32f;
                    cam.transform.SetPositionAndRotation(pos, rot);
                    Texture2D ta = Render(cam, w, h);
                    Color32[] pa = ta.GetPixels32();
                    Object.DestroyImmediate(ta);

                    bool anyGrey = false;
                    for (int i = 0; i < n; i++)
                    {
                        bool phase = t >= tFloor[i] && t < tReal[i];
                        anyGrey |= phase;
                        int c = phase ? ShownCount(gFloors[i].Count, t, tFloor[i], CutBeat * 0.75f) : 0;
                        for (int j = 0; j < gFloors[i].Count; j++) gFloors[i][j].enabled = j < c;
                        c = phase ? ShownCount(gWalls[i].Count, t, tWall[i], CutBeat * 0.85f) : 0;
                        for (int j = 0; j < gWalls[i].Count; j++) gWalls[i][j].enabled = j < c;
                        for (int j = 0; j < gCaps[i].Count; j++)
                            gCaps[i][j].enabled = phase && j < capT[i].Length && t >= capT[i][j];
                    }

                    if (anyGrey)
                    {
                        LightForGrey(st);
                        cam.transform.SetPositionAndRotation(pos + shift, rot);
                        Texture2D tb = Render(cam, w, h);
                        Color32[] pb = tb.GetPixels32();
                        Object.DestroyImmediate(tb);
                        for (int p = 0; p < pa.Length; p++)
                        {
                            Color32 c = pb[p];
                            int d = Mathf.Abs(c.r - bg.r) + Mathf.Abs(c.g - bg.g) + Mathf.Abs(c.b - bg.b);
                            if (d > 14) pa[p] = c;
                        }
                    }

                    if (wiping)
                    {
                        foreach (Renderer rr in real[sh.room]) if (rr != null) rr.enabled = true;
                        foreach (Light l in lights[sh.room]) if (l != null) l.enabled = true;
                        LightForReal(st, r, true);
                        cam.transform.SetPositionAndRotation(pos, rot);
                        Texture2D tc = Render(cam, w, h);
                        Color32[] pc = tc.GetPixels32();
                        Object.DestroyImmediate(tc);
                        float u = Mathf.Clamp01((t - sh.w0) / (sh.w1 - sh.w0)); u = u * u * (3f - 2f * u);
                        float sx = sh.l2r ? Mathf.Lerp(-w * 0.15f, w * 1.15f, u) : Mathf.Lerp(w * 1.15f, -w * 0.15f, u);
                        for (int y = 0; y < h; y++)
                        {
                            int edge = Mathf.Clamp(Mathf.RoundToInt(sx + (y - h * 0.5f) * 0.18f), 0, w);
                            int row = y * w;
                            if (sh.l2r) { if (edge > 0) Array.Copy(pc, row, pa, row, edge); }
                            else if (edge < w) Array.Copy(pc, row + edge, pa, row + edge, w - edge);
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int x = edge + dx;
                                if (x > 0 && x < w - 1) pa[row + x] = lineCol;
                            }
                        }
                    }

                    outTex.SetPixels32(pa);
                    outTex.Apply();
                    File.WriteAllBytes(Path.Combine(dir, $"f_{f:00000}.png"), outTex.EncodeToPNG());
                }
            }
            finally
            {
                Object.DestroyImmediate(outTex);
                foreach (Renderer rr in all) if (rr != null) rr.enabled = true;
                foreach (Light l in allLights) if (l != null) l.enabled = true;
                EndCapture(st);
                ShowAllModules(r);
            }

            return $"{from}-{to} / {frames} / {dir}";
        }

        // ================================================================
        //  なめらか版: カットせず、カメラがなめらかに動いてつなぐ。部屋ごとにいちばん見やすい向きで止まる。
        //  移動（1 拍）→ 床（1 拍）→ 壁（1 拍）→ 敵が 1 体ずつ（半拍ずつ・引きのまま）
        //  → 1 体へ寄る（1 拍）→ 寄った絵の中で部屋が今のモデルに変わる（1 拍）→ 引いて見せる（1 拍）→ 次の部屋。
        // ================================================================
        public static float FlowBeat = 0.42f;

        class CamKey { public float t; public Vector3 pos; public Quaternion rot; }

        static void FlowCam(List<CamKey> keys, float t, out Vector3 pos, out Quaternion rot)
        {
            int k = 0;
            while (k + 1 < keys.Count && keys[k + 1].t <= t) k++;
            if (k + 1 >= keys.Count) { pos = keys[k].pos; rot = keys[k].rot; return; }
            CamKey a = keys[k], b = keys[k + 1];
            float u = Mathf.Clamp01((t - a.t) / Mathf.Max(0.001f, b.t - a.t));
            float e = u * u * (3f - 2f * u);
            // 位置と向きを別々に混ぜると、途中で何もない所を向くコマが出る。
            // 「見ている地面の点・そこまでの距離・角度」を混ぜて、いつも部屋の方を向いたまま動かす。
            Vector3 fa = a.rot * Vector3.forward, fb = b.rot * Vector3.forward;
            float da = fa.y < -0.05f ? a.pos.y / -fa.y : 30f, db = fb.y < -0.05f ? b.pos.y / -fb.y : 30f;
            Vector3 la = a.pos + fa * da, lb = b.pos + fb * db;
            Vector3 ea = a.rot.eulerAngles, eb = b.rot.eulerAngles;
            // 遠くへ移る時は、途中で少し引く（間の部屋も見える）
            float travel = Vector3.Distance(la, lb);
            float lift = Mathf.Sin(e * Mathf.PI) * Mathf.Min(18f, travel * 0.25f);
            float dist = Mathf.Lerp(da, db, e) + lift;
            rot = Quaternion.Euler(Mathf.LerpAngle(ea.x, eb.x, e), Mathf.LerpAngle(ea.y, eb.y, e), 0f);
            pos = Vector3.Lerp(la, lb, e) - rot * Vector3.forward * dist;
        }

        /// <summary>なめらか版を書き出す（連番 30fps・rooms_flow）。時機は flow_events.txt。from/to で分けて呼べる。</summary>
        public static string ExportFlow(int from = 0, int to = int.MaxValue, int w = 1080, int h = 1215, int fps = 30)
        {
            BuildResult r = Last;
            if (r == null || !r.ok)
                return "先に「作る」を押してください。";

            SetView(ViewMode.Greybox, r);
            ShowAllModules(r);
            float aspect = (float)w / h;
            Vector3 shift = r.greyRoot.position - r.realOrigin;
            int n = r.modules.Count;
            float B = FlowBeat;
            Camera cam = Cam(true);

            // ---- 予定を作る
            var keys = new List<CamKey>();
            var ev = new System.Text.StringBuilder();
            var tFloor = new float[n]; var tWall = new float[n]; var tReal = new float[n];
            var w0 = new float[n]; var w1 = new float[n]; var capT = new float[n][];
            var dFloor = new float[n]; var dWall = new float[n];
            // ていねいに見せるのは、最初の部屋と「敵が 2 体以上いる最初の部屋」まで。そこから先は早送り
            int detail = -1;
            for (int i = 0; i < n && detail < 0; i++)
            {
                int c = 0;
                foreach (EnemyInfo en in r.enemies) if (en.moduleOrder == i) c++;
                if (c >= 2) detail = i;
            }

            if (detail < 0) detail = Mathf.Min(1, n - 1);
            var rb = new Bounds[n];
            for (int i = 0; i < n; i++) rb[i] = Shift(ComputeBounds(r.modules[i].greyRoot), -shift);
            float t = 0f;
            for (int i = 0; i < n; i++)
            {
                DungeonModule m = r.modules[i].real;
                var foes = new List<Vector3>(); var foeNames = new List<string>();
                foreach (EnemyInfo en in r.enemies)
                    if (en.moduleOrder == i) { foes.Add(new Vector3(en.position.x, 0.9f, en.position.z)); foeNames.Add(en.name); }
                bool hasChest = FindBounds(m, new[] { "Chest" }, out Bounds chest);
                Bounds gate = new Bounds();
                bool hasGate = r.modules[i].kind == ModuleKind.Stair && FindBounds(m, new[] { "GateDoor", "GateFrame" }, out gate);

                Vector3 dirIn = Vector3.zero; float bestD = float.MaxValue;
                for (int j = 0; j < i; j++)
                {
                    float d = Vector3.Distance(rb[j].ClosestPoint(rb[i].center), rb[i].center);
                    if (d < bestD) { bestD = d; dirIn = rb[i].center - rb[j].center; }
                }

                dirIn.y = 0f; if (dirIn.sqrMagnitude > 0.01f) dirIn.Normalize();
                var targets = new List<Vector3> { new Vector3(rb[i].center.x, 0.5f, rb[i].center.z) };
                targets.AddRange(foes);
                if (hasChest) targets.Add(chest.center);
                if (hasGate) { targets.Add(gate.center); targets.Add(gate.center); }
                Bounds fb = rb[i]; fb.Expand(new Vector3(CutMargin, 0f, CutMargin));
                float bestScore = float.MinValue; Vector3 widePos = Vector3.zero; Quaternion wideRot = Quaternion.identity;
                float prevYaw = keys.Count > 0 ? keys[keys.Count - 1].rot.eulerAngles.y : 28f;
                foreach (float yaw in YawCandidates)
                {
                    FrameObliqueFixed(fb, aspect, 52f, yaw, 0.06f, null, out float dist);
                    Vector3 p = cam.transform.position; Quaternion q = cam.transform.rotation;
                    int clear = 0;
                    foreach (Vector3 tg in targets) if (ClearLine(p, tg)) clear++;
                    Vector3 f = q * Vector3.forward; f.y = 0f; f.Normalize();
                    // 前の向きから大きく回りすぎない向きを少し優先する
                    float turn = Mathf.Abs(Mathf.DeltaAngle(yaw, prevYaw)) / 180f;
                    float score = clear * 10f / targets.Count - dist * 0.02f + Vector3.Dot(f, dirIn) * (hasGate ? 6f : 1.5f) - turn * 2f;
                    if (score > bestScore) { bestScore = score; widePos = p; wideRot = q; }
                }

                dFloor[i] = B * 0.75f; dWall[i] = B * 0.85f;
                if (i > detail)
                {
                    // 早送り: 動きながら 1 拍で 床 → 壁 → 敵、次の 1 拍で今のモデルに
                    keys.Add(new CamKey { t = t, pos = keys[keys.Count - 1].pos, rot = keys[keys.Count - 1].rot });
                    tFloor[i] = t; dFloor[i] = B * 0.35f; tWall[i] = t + B * 0.35f; dWall[i] = B * 0.4f;
                    ev.Append("floor ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n');
                    ev.Append("wall ").Append((t + B * 0.35f).ToString("F3")).Append(' ').Append(i).Append('\n');
                    capT[i] = new float[foes.Count];
                    for (int j = 0; j < foes.Count; j++) capT[i][j] = t + B * 0.75f;
                    if (foes.Count > 0) ev.Append("cap ").Append((t + B * 0.75f).ToString("F3")).Append(' ').Append(i).Append(" 0\n");
                    t += B;
                    keys.Add(new CamKey { t = t, pos = widePos, rot = wideRot });
                    w0[i] = t + B * 0.05f; w1[i] = t + B * 0.9f; tReal[i] = w1[i];
                    ev.Append("wipe ").Append(w0[i].ToString("F3")).Append(' ').Append(w1[i].ToString("F3")).Append(' ').Append(i).Append(" fast\n");
                    ev.Append("real ").Append(w1[i].ToString("F3")).Append(' ').Append(i).Append(' ').Append(r.modules[i].kind).Append('\n');
                    t += B;
                    keys.Add(new CamKey { t = t, pos = widePos + wideRot * Vector3.forward * 1f, rot = wideRot });
                }
                else
                {
                // 移動
                if (i == 0)
                {
                    keys.Add(new CamKey { t = 0f, pos = widePos, rot = wideRot });
                    tFloor[i] = t; ev.Append("floor ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n'); t += B;
                }
                else
                {
                    // 移動しながら床が広がる（移動先が空っぽに見えないように）
                    keys.Add(new CamKey { t = t, pos = keys[keys.Count - 1].pos, rot = keys[keys.Count - 1].rot });
                    ev.Append("move ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n');
                    tFloor[i] = t + B * 0.15f; dFloor[i] = B * 0.85f;
                    ev.Append("floor ").Append((t + B * 0.15f).ToString("F3")).Append(' ').Append(i).Append('\n');
                    t += B;
                    keys.Add(new CamKey { t = t, pos = widePos, rot = wideRot });
                }

                tWall[i] = t; ev.Append("wall ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n'); t += B;
                capT[i] = new float[foes.Count];
                for (int j = 0; j < foes.Count; j++)
                {
                    capT[i][j] = t;
                    ev.Append("cap ").Append(t.ToString("F3")).Append(' ').Append(i).Append(' ').Append(j).Append('\n');
                    t += B * 0.5f;
                }

                if (foes.Count % 2 == 1) t += B * 0.5f;

                if (foes.Count > 0 && i == detail)
                {
                    // 寄る相手: 寝て丸まっているゴロツキより、ウィザードなどを優先
                    int pick = 0;
                    for (int j = 0; j < foes.Count; j++)
                        if (foeNames[j].IndexOf("Wizard", StringComparison.OrdinalIgnoreCase) >= 0 || foeNames[j].IndexOf("Beholder", StringComparison.OrdinalIgnoreCase) >= 0) { pick = j; break; }
                    Vector3 cp; Quaternion cq;
                    if (!ClosePoseTry(foes[pick], wideRot.eulerAngles.y, 36f, 8.5f, out cp, out cq))
                    {
                        // 壁に隠れる相手なら、見通せる別の敵に寄る
                        for (int j = 0; j < foes.Count; j++)
                        {
                            Vector3 cp2; Quaternion cq2;
                            if (j != pick && ClosePoseTry(foes[j], wideRot.eulerAngles.y, 36f, 8.5f, out cp2, out cq2)) { cp = cp2; cq = cq2; pick = j; break; }
                        }
                    }

                    Debug.Log("[GreyboxMapVideo] zoom pick=" + pick + " " + foeNames[pick] + " pitch=" + cq.eulerAngles.x.ToString("F0") + " yaw=" + cq.eulerAngles.y.ToString("F0"));
                    keys.Add(new CamKey { t = t, pos = widePos, rot = wideRot });
                    ev.Append("zoom ").Append(t.ToString("F3")).Append(' ').Append(i).Append('\n');
                    t += B;
                    keys.Add(new CamKey { t = t, pos = cp, rot = cq });
                    w0[i] = t + B * 0.15f; w1[i] = t + B; tReal[i] = w1[i];
                    ev.Append("wipe ").Append(w0[i].ToString("F3")).Append(' ').Append(w1[i].ToString("F3")).Append(' ').Append(i).Append(" close\n");
                    t += B;
                    keys.Add(new CamKey { t = t, pos = cp + cq * Vector3.forward * 0.6f, rot = cq });
                    ev.Append("real ").Append(t.ToString("F3")).Append(' ').Append(i).Append(' ').Append(r.modules[i].kind).Append('\n');
                    t += B;
                    keys.Add(new CamKey { t = t, pos = widePos + wideRot * Vector3.forward * 1.5f, rot = wideRot });
                }
                else
                {
                    w0[i] = t + B * 0.1f; w1[i] = t + B; tReal[i] = w1[i];
                    keys.Add(new CamKey { t = t, pos = widePos, rot = wideRot });
                    ev.Append("wipe ").Append(w0[i].ToString("F3")).Append(' ').Append(w1[i].ToString("F3")).Append(' ').Append(i).Append(" wide\n");
                    t += B;
                    ev.Append("real ").Append(t.ToString("F3")).Append(' ').Append(i).Append(' ').Append(r.modules[i].kind).Append('\n');
                    t += B * 0.5f;
                    keys.Add(new CamKey { t = t, pos = widePos + wideRot * Vector3.forward * 1.5f, rot = wideRot });
                }
                }

                if (hasChest)
                {
                    ClosePose(new Vector3(chest.center.x, 0.9f, chest.center.z), wideRot.eulerAngles.y, 38f, 7.5f, out Vector3 cp, out Quaternion cq);
                    ev.Append("chest ").Append((t + B).ToString("F3")).Append(' ').Append(i).Append('\n');
                    t += B;
                    keys.Add(new CamKey { t = t, pos = cp, rot = cq });
                    t += B * 1.5f;
                    keys.Add(new CamKey { t = t, pos = cp + cq * Vector3.forward * 0.8f, rot = cq });
                }
            }

            cam = FrameOblique(r.RealBounds, aspect, points: Corners(r, r.realOrigin));
            Vector3 wholePos = cam.transform.position; Quaternion wholeRot = cam.transform.rotation;
            ev.Append("whole ").Append((t + B * 2f).ToString("F3")).Append('\n');
            t += B * 2f;
            keys.Add(new CamKey { t = t, pos = wholePos, rot = wholeRot });
            t += B * 2f + 0.6f;
            keys.Add(new CamKey { t = t, pos = wholePos + wholeRot * Vector3.forward * 5f, rot = wholeRot });
            float total = t;

            int frames = Mathf.CeilToInt(total * fps);
            to = Mathf.Min(to, frames);
            string dir = Path.Combine(RunFolder(r), "rooms_flow");
            Directory.CreateDirectory(dir);
            if (from == 0)
            {
                foreach (string f in Directory.GetFiles(dir, "f_*.png"))
                    File.Delete(f);
                File.WriteAllText(Path.Combine(RunFolder(r), "flow_events.txt"),
                    $"fps {fps} frames {frames} total {total:F3} beat {B:F3}\n" + ev);
            }

            // ---- 撮る
            CaptureState st = BeginCapture();
            LightForReal(st, r, true);
            var gFloors = new List<Renderer>[n]; var gWalls = new List<Renderer>[n]; var gCaps = new List<Renderer>[n];
            var real = new List<Renderer>[n]; var lights = new List<Light>[n];
            var all = new List<Renderer>(); var allLights = new List<Light>();
            for (int i = 0; i < n; i++)
            {
                gFloors[i] = new List<Renderer>(); gWalls[i] = new List<Renderer>(); gCaps[i] = new List<Renderer>();
                real[i] = new List<Renderer>(); lights[i] = new List<Light>();
                Transform g = r.modules[i].greyRoot;
                Vector3 center = ComputeBounds(g).center;
                foreach (Transform c in g)
                {
                    var rr = c.GetComponent<Renderer>();
                    if (rr == null) continue;
                    if (c.name == "Floor") gFloors[i].Add(rr); else if (c.name == "Wall") gWalls[i].Add(rr); else gCaps[i].Add(rr);
                    all.Add(rr);
                }

                SortAround(gFloors[i], center, false);
                SortAround(gWalls[i], center, true);
                DungeonModule m = r.modules[i].real;
                if (m == null) continue;
                foreach (Renderer rr in m.GetComponentsInChildren<Renderer>(false))
                    if (rr.enabled) { real[i].Add(rr); all.Add(rr); }
                foreach (Light l in m.GetComponentsInChildren<Light>(false))
                    if (l.enabled) { lights[i].Add(l); allLights.Add(l); }
            }

            foreach (EnemyInfo e in r.enemies)
            {
                if (e.source == null) continue;
                foreach (Renderer rr in e.source.GetComponentsInChildren<Renderer>(false))
                    if (rr.enabled) { real[e.moduleOrder].Add(rr); all.Add(rr); }
            }

            var outTex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var lineCol = new Color32(255, 244, 214, 255);
            Color32 bg = Background;
            try
            {
                for (int f = from; f < to; f++)
                {
                    float tt = f / (float)fps;
                    FlowCam(keys, tt, out Vector3 pos, out Quaternion rot);
                    int wiping = -1;
                    for (int i = 0; i < n; i++) if (tt >= w0[i] && tt < w1[i]) wiping = i;

                    for (int i = 0; i < n; i++)
                    {
                        bool on = tt >= tReal[i];
                        foreach (Renderer rr in real[i]) if (rr != null) rr.enabled = on;
                        foreach (Light l in lights[i]) if (l != null) l.enabled = on;
                    }

                    LightForReal(st, r, true);
                    cam.fieldOfView = 32f;
                    cam.transform.SetPositionAndRotation(pos, rot);
                    Texture2D ta = Render(cam, w, h);
                    Color32[] pa = ta.GetPixels32();
                    Object.DestroyImmediate(ta);

                    bool anyGrey = false;
                    for (int i = 0; i < n; i++)
                    {
                        bool phase = tt >= tFloor[i] && tt < tReal[i];
                        anyGrey |= phase;
                        int c = phase ? ShownCount(gFloors[i].Count, tt, tFloor[i], dFloor[i]) : 0;
                        for (int j = 0; j < gFloors[i].Count; j++) gFloors[i][j].enabled = j < c;
                        c = phase ? ShownCount(gWalls[i].Count, tt, tWall[i], dWall[i]) : 0;
                        for (int j = 0; j < gWalls[i].Count; j++) gWalls[i][j].enabled = j < c;
                        for (int j = 0; j < gCaps[i].Count; j++)
                            gCaps[i][j].enabled = phase && j < capT[i].Length && tt >= capT[i][j];
                    }

                    if (anyGrey)
                    {
                        LightForGrey(st);
                        cam.transform.SetPositionAndRotation(pos + shift, rot);
                        Texture2D tb = Render(cam, w, h);
                        Color32[] pb = tb.GetPixels32();
                        Object.DestroyImmediate(tb);
                        for (int p = 0; p < pa.Length; p++)
                        {
                            Color32 c = pb[p];
                            int d = Mathf.Abs(c.r - bg.r) + Mathf.Abs(c.g - bg.g) + Mathf.Abs(c.b - bg.b);
                            if (d > 14) pa[p] = c;
                        }
                    }

                    if (wiping >= 0)
                    {
                        foreach (Renderer rr in real[wiping]) if (rr != null) rr.enabled = true;
                        foreach (Light l in lights[wiping]) if (l != null) l.enabled = true;
                        LightForReal(st, r, true);
                        cam.transform.SetPositionAndRotation(pos, rot);
                        Texture2D tc = Render(cam, w, h);
                        Color32[] pc = tc.GetPixels32();
                        Object.DestroyImmediate(tc);
                        bool l2r = wiping % 2 == 0;
                        float u = Mathf.Clamp01((tt - w0[wiping]) / (w1[wiping] - w0[wiping])); u = u * u * (3f - 2f * u);
                        float sx = l2r ? Mathf.Lerp(-w * 0.15f, w * 1.15f, u) : Mathf.Lerp(w * 1.15f, -w * 0.15f, u);
                        for (int y = 0; y < h; y++)
                        {
                            int edge = Mathf.Clamp(Mathf.RoundToInt(sx + (y - h * 0.5f) * 0.18f), 0, w);
                            int row = y * w;
                            if (l2r) { if (edge > 0) Array.Copy(pc, row, pa, row, edge); }
                            else if (edge < w) Array.Copy(pc, row + edge, pa, row + edge, w - edge);
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int x = edge + dx;
                                if (x > 0 && x < w - 1) pa[row + x] = lineCol;
                            }
                        }
                    }

                    outTex.SetPixels32(pa);
                    outTex.Apply();
                    File.WriteAllBytes(Path.Combine(dir, $"f_{f:00000}.png"), outTex.EncodeToPNG());
                }
            }
            finally
            {
                Object.DestroyImmediate(outTex);
                foreach (Renderer rr in all) if (rr != null) rr.enabled = true;
                foreach (Light l in allLights) if (l != null) l.enabled = true;
                EndCapture(st);
                ShowAllModules(r);
            }

            return $"{from}-{to} / {frames} / {dir}";
        }
    }
}
