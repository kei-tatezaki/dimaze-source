using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 石球トラップ一式（球・壁の筒・床のボタン）と、それを置いたテスト部屋のプレハブを作る。
    ///
    /// 寸法を変えたいときは定数を直して `Tools/Dungeon/Build Ball Trap Prefabs` を実行し直す。
    /// 見た目は仮（プリミティブ）なので、正式なモデルができたら差し替える前提。
    /// </summary>
    public static class TrapPrefabBuilder
    {
        const string OutFolder = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Traps";
        const string MatFolder = OutFolder + "/Materials";
        const string BallMeshFbx = "Assets/3D Assets/StoneBallRoom.fbx";
        const string BallMaterialPath = "Assets/Rock Builder/Assets/Materials/RB_MAT_Boulder.mat";
        const string BrokenPrefabPath = "Assets/_Project/RogueAI/Environment/Dungeon/Models/_Retired/StoneBallRoom/StoneBall_Broken.prefab";
        const string PlainRoomPath = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Grassland/PlainRoom_A.prefab";
        const string SfxFolder = "Assets/_Project/RogueAI/Audio/Sound/Trap";
        const string TestRoomPath = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Grassland/PlainVariants/PlainRoom_BallTrap.prefab";

        /// <summary>球の大きさ（石球部屋の球 = 1）。</summary>
        const float BallScale = 1f;
        /// <summary>ボタンの半径。プレイヤーの体の直径 0.9m の 2 倍 → 直径 1.8m。</summary>
        const float PlateRadius = 0.9f;
        /// <summary>筒の内側の余裕と肉厚、壁からの出っ張り。</summary>
        const float TubeClearance = 0.2f;
        const float TubeThickness = 0.35f;
        const float TubeDepth = 1.0f;

        [MenuItem("Tools/Dungeon/Build Ball Trap Prefabs")]
        public static void BuildMenu()
        {
            var r = BuildAll();
            Debug.Log("[TrapPrefabBuilder] 作成: " + string.Join(", ", r));
        }

        public static List<string> BuildAll()
        {
            EnsureFolder(OutFolder);
            EnsureFolder(MatFolder);

            Material dark = GetOrCreateMaterial("Trap_Dark", new Color(0.03f, 0.03f, 0.035f), Color.black);
            Material glow = GetOrCreateMaterial("Trap_Glow", new Color(1f, 0.45f, 0.1f), new Color(4f, 1.6f, 0.3f));
            Material stone = AssetDatabase.LoadAssetAtPath<Material>(BallMaterialPath);

            // 組み立て用の一時オブジェクトで、開いているシーンを汚さないよう一時シーンで作る
            var prevActive = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var temp = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(temp);

            var result = new List<string>();
            try
            {
                GameObject ball = BuildBall(stone);
                result.Add(AssetDatabase.GetAssetPath(ball));
                GameObject launcher = BuildLauncher(ball, stone, dark, glow);
                result.Add(AssetDatabase.GetAssetPath(launcher));
                GameObject plate = BuildPlate(stone, dark);
                result.Add(AssetDatabase.GetAssetPath(plate));
                string room = BuildTestRoom(launcher, plate);
                if (room != null) result.Add(room);
            }
            finally
            {
                if (prevActive.IsValid()) UnityEngine.SceneManagement.SceneManager.SetActiveScene(prevActive);
                UnityEditor.SceneManagement.EditorSceneManager.CloseScene(temp, true);
            }

            AssetDatabase.SaveAssets();
            return result;
        }

        static float BallRadius => 1.6f * BallScale;

        // ------------------------------------------------------------------ 球

        static GameObject BuildBall(Material stone)
        {
            var root = new GameObject("Trap_RollingStoneBall");
            try
            {
                Mesh mesh = null;
                foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(BallMeshFbx))
                    if (o is Mesh m && m.name == "StoneBall") mesh = m;

                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = root.AddComponent<MeshRenderer>();
                mr.sharedMaterial = stone;
                root.transform.localScale = Vector3.one * BallScale;

                root.AddComponent<WorldThreatMarker>();

                // 死因の表示名（「石球にやられた」）
                var displayName = root.AddComponent<CombatDisplayName>();
                var dn = new SerializedObject(displayName);
                dn.FindProperty("fallbackName").stringValue = "石球";
                dn.ApplyModifiedPropertiesWithoutUndo();
                var ball = root.AddComponent<TrapRollingBall>();

                var so = new SerializedObject(ball);
                so.FindProperty("radius").floatValue = BallRadius;
                so.FindProperty("brokenPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(BrokenPrefabPath);
                so.FindProperty("wallMask").intValue = WallMask();

                // 転がる音（低めのピッチで繰り返す。巨石らしい重さを出すため）
                var rumbleGo = new GameObject("RumbleLoop");
                rumbleGo.transform.SetParent(root.transform, false);
                var rumble = rumbleGo.AddComponent<AudioSource>();
                rumble.clip = Sfx("Trap_Ball_RollLoop");
                rumble.loop = true;
                rumble.playOnAwake = false;
                rumble.pitch = 0.6f;
                rumble.volume = 0.9f;
                rumble.dopplerLevel = 0f;
                SetFalloff(rumble, 3f, 30f);
                so.FindProperty("rumbleLoop").objectReferenceValue = rumble;
                so.FindProperty("crashClip").objectReferenceValue = Sfx("Trap_Ball_Crash");
                so.FindProperty("enemyHitClip").objectReferenceValue = Sfx("Trap_Ball_HitEnemy");
                so.ApplyModifiedPropertiesWithoutUndo();

                return PrefabUtility.SaveAsPrefabAsset(root, OutFolder + "/Trap_RollingStoneBall.prefab");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>壁判定から外すレイヤー（人・落ちている物・演出用）。</summary>
        static int WallMask()
        {
            int mask = ~0;
            foreach (string n in new[] { "Human", "DroppedItem", "PlayerPreview", "LayerAscentFX", "GroundCheckSensor",
                                         "groundRayLength", "UI", "Ignore Raycast", "TransparentFX", "Water" })
            {
                int l = LayerMask.NameToLayer(n);
                if (l >= 0) mask &= ~(1 << l);
            }
            return mask;
        }

        // ------------------------------------------------------------------ 筒

        /// <summary>
        /// 根元（原点）を部屋の壁の内側の面に置き、+Z が部屋の内側を向く。
        /// 筒の中心の高さ ＝ 球の半径（球が床を転がる高さ）。
        /// </summary>
        static GameObject BuildLauncher(GameObject ballPrefab, Material stone, Material dark, Material glow)
        {
            var root = new GameObject("Trap_WallBallLauncher");
            try
            {
                float r = BallRadius;
                float ri = r + TubeClearance;
                float rm = ri + TubeThickness * 0.5f;

                // 筒の輪（箱を並べる）。床より下に完全に埋まる区画は作らない。
                var tube = new GameObject("Tube").transform;
                tube.SetParent(root.transform, false);
                const int segments = 18;
                float segWidth = 2f * Mathf.PI * rm / segments * 1.08f;
                for (int i = 0; i < segments; i++)
                {
                    float a = i * Mathf.PI * 2f / segments;
                    Vector3 c = new Vector3(Mathf.Cos(a) * rm, r + Mathf.Sin(a) * rm, (TubeDepth - 0.25f) * 0.5f);
                    if (c.y + TubeThickness * 0.5f < 0f) continue;

                    GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    seg.name = "TubeSeg_" + i;
                    seg.transform.SetParent(tube, false);
                    seg.transform.localPosition = c;
                    seg.transform.localRotation = Quaternion.Euler(0f, 0f, a * Mathf.Rad2Deg + 90f);
                    seg.transform.localScale = new Vector3(segWidth, TubeThickness, TubeDepth + 0.25f);
                    seg.GetComponent<MeshRenderer>().sharedMaterial = stone;
                }

                // 奥の暗い穴
                GameObject hole = Disc("Hole", root.transform, ri, 0.02f, r, dark);
                Object.DestroyImmediate(hole.GetComponent<Collider>());

                // 予告の光（普段は非表示）
                GameObject indicator = Disc("TelegraphGlow", root.transform, ri * 0.85f, 0.06f, r, glow);
                Object.DestroyImmediate(indicator.GetComponent<Collider>());
                var lightGo = new GameObject("GlowLight");
                lightGo.transform.SetParent(indicator.transform, false);
                lightGo.transform.position = root.transform.TransformPoint(new Vector3(0f, r, 1.2f));
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, 0.5f, 0.15f);
                light.range = 8f;
                light.intensity = 6f;
                light.shadows = LightShadows.None;
                indicator.SetActive(false);

                // 球の出口（球の中心がちょうど壁の面の少し前）
                var muzzle = new GameObject("Muzzle").transform;
                muzzle.SetParent(root.transform, false);
                muzzle.localPosition = new Vector3(0f, r, 0.1f);

                var audio = root.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 1f;
                SetFalloff(audio, 2f, 35f);

                var launcher = root.AddComponent<TrapBallLauncher>();
                var so = new SerializedObject(launcher);
                so.FindProperty("ballPrefab").objectReferenceValue = ballPrefab.GetComponent<TrapRollingBall>();
                so.FindProperty("muzzle").objectReferenceValue = muzzle;
                so.FindProperty("telegraphIndicator").objectReferenceValue = indicator;
                so.FindProperty("telegraphClip").objectReferenceValue = Sfx("Trap_Launcher_Telegraph");
                so.FindProperty("fireClip").objectReferenceValue = Sfx("Trap_Launcher_Fire");
                so.FindProperty("audioSource").objectReferenceValue = audio;
                so.ApplyModifiedPropertiesWithoutUndo();

                return PrefabUtility.SaveAsPrefabAsset(root, OutFolder + "/Trap_WallBallLauncher.prefab");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>+Z を向いた円板（Cylinder を X 軸で 90° 倒したもの）。</summary>
        static GameObject Disc(string name, Transform parent, float radius, float z, float centerY, Material mat)
        {
            GameObject d = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            d.name = name;
            d.transform.SetParent(parent, false);
            d.transform.localPosition = new Vector3(0f, centerY, z);
            d.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            d.transform.localScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            d.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return d;
        }

        // ------------------------------------------------------------------ ボタン

        /// <summary>
        /// ボタン。構成:
        ///   GlowRim     … 板の周りに見える光る縁（沈まない）
        ///   PlateVisual … 押すと沈む部分
        ///     PlateTop   … 石の板
        ///     RuneRing   … 表面の光る輪
        ///     RuneCenter … 輪の内側の石（輪に見せるため）
        ///   GlowLight   … 足元を照らす小さな明かり
        /// 光の色と強さは TrapPressurePlate が状態（押せる/押した/押せない）に応じて動かす。
        /// </summary>
        static GameObject BuildPlate(Material stone, Material dark)
        {
            Material glow = GetOrCreateMaterial("Trap_PlateGlow", new Color(0.06f, 0.04f, 0.03f), new Color(1f, 0.35f, 0.05f) * 1.6f);

            var root = new GameObject("Trap_PressurePlate");
            try
            {
                GameObject rim = FlatDisc("GlowRim", root.transform, PlateRadius * 2f + 0.4f, 0.012f, 0.006f, glow);

                var visual = new GameObject("PlateVisual").transform;
                visual.SetParent(root.transform, false);

                // 板の表面は床から 8cm。沈んでも（TrapPressurePlate.pressDepth = 5.5cm）縁の上端（1.8cm）より上に残る
                FlatDisc("PlateTop", visual, PlateRadius * 2f, 0.05f, 0.03f, stone);
                GameObject rune = FlatDisc("RuneRing", visual, PlateRadius * 2f * 0.72f, 0.0825f, 0.003f, glow);
                FlatDisc("RuneCenter", visual, PlateRadius * 2f * 0.55f, 0.0865f, 0.003f, stone);

                var lightGo = new GameObject("GlowLight");
                lightGo.transform.SetParent(root.transform, false);
                lightGo.transform.localPosition = new Vector3(0f, 0.5f, 0f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 3.5f;
                light.intensity = 0f;
                light.shadows = LightShadows.None;
                light.color = new Color(1f, 0.5f, 0.12f);

                var audio = root.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 1f;
                SetFalloff(audio, 2f, 20f);

                var plate = root.AddComponent<TrapPressurePlate>();
                var so = new SerializedObject(plate);
                so.FindProperty("radius").floatValue = PlateRadius;
                so.FindProperty("plateVisual").objectReferenceValue = visual;
                so.FindProperty("clickClip").objectReferenceValue = Sfx("Trap_Plate_Click");
                so.FindProperty("audioSource").objectReferenceValue = audio;
                so.FindProperty("glowLight").objectReferenceValue = light;
                var glows = so.FindProperty("glowRenderers");
                glows.arraySize = 2;
                glows.GetArrayElementAtIndex(0).objectReferenceValue = rim.GetComponent<Renderer>();
                glows.GetArrayElementAtIndex(1).objectReferenceValue = rune.GetComponent<Renderer>();
                so.ApplyModifiedPropertiesWithoutUndo();

                return PrefabUtility.SaveAsPrefabAsset(root, OutFolder + "/Trap_PressurePlate.prefab");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>床に置く平たい円板（当たり判定なし）。y は中心の高さ、thickness は半分の厚み（Cylinder の Y スケール）。</summary>
        static GameObject FlatDisc(string name, Transform parent, float diameter, float y, float halfThickness, Material mat)
        {
            GameObject d = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            d.name = name;
            d.transform.SetParent(parent, false);
            d.transform.localPosition = new Vector3(0f, y, 0f);
            d.transform.localScale = new Vector3(diameter, halfThickness, diameter);
            d.GetComponent<MeshRenderer>().sharedMaterial = mat;
            Object.DestroyImmediate(d.GetComponent<Collider>());
            return d;
        }

        // ------------------------------------------------------------------ テスト部屋

        /// <summary>
        /// PlainRoom_A の西の壁（出入口と重ならない z = -7）に筒を付け、
        /// 球の通り道の途中（筒から 10m）にボタンを置く。球は東の壁まで転がって砕ける。
        /// </summary>
        static string BuildTestRoom(GameObject launcherPrefab, GameObject platePrefab)
        {
            EnsureFolder(Path.GetDirectoryName(TestRoomPath).Replace('\\', '/'));
            GameObject root = PrefabUtility.LoadPrefabContents(PlainRoomPath);
            try
            {
                root.name = "PlainRoom_BallTrap";
                const float laneZ = -7f;
                const float wallInnerX = -11.55f;

                // 筒と重なる壁の松明を外す
                var remove = new List<GameObject>();
                foreach (Transform t in root.transform)
                    if (t.name.StartsWith("Torch_W") && Mathf.Abs(t.localPosition.z - laneZ) < BallRadius + TubeClearance + TubeThickness + 0.5f)
                        remove.Add(t.gameObject);
                foreach (var g in remove) Object.DestroyImmediate(g);

                var traps = new GameObject("Traps").transform;
                traps.SetParent(root.transform, false);

                var launcher = (GameObject)PrefabUtility.InstantiatePrefab(launcherPrefab, traps);
                launcher.transform.localPosition = new Vector3(wallInnerX, 0f, laneZ);
                launcher.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

                var plate = (GameObject)PrefabUtility.InstantiatePrefab(platePrefab, traps);
                plate.transform.localPosition = new Vector3(wallInnerX + 10f, 0f, laneZ);

                var plateComp = plate.GetComponent<TrapPressurePlate>();
                var so = new SerializedObject(plateComp);
                var list = so.FindProperty("launchers");
                list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = launcher.GetComponent<TrapBallLauncher>();
                so.ApplyModifiedPropertiesWithoutUndo();

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, TestRoomPath);
                return saved != null ? TestRoomPath : null;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // ------------------------------------------------------------------ 共通

        static Material GetOrCreateMaterial(string name, Color baseColor, Color emission)
        {
            string path = MatFolder + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_Color", baseColor);
            if (emission.maxColorComponent > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static AudioClip Sfx(string name)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(SfxFolder + "/" + name + ".wav");
            if (clip == null) Debug.LogWarning("[TrapPrefabBuilder] 効果音が見つかりません: " + name);
            return clip;
        }

        /// <summary>ダンジョンの他の環境音（つらら等）と同じ、直線で減衰する 3D 音にする。</summary>
        static void SetFalloff(AudioSource a, float min, float max)
        {
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = min;
            a.maxDistance = max;
        }


        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}
