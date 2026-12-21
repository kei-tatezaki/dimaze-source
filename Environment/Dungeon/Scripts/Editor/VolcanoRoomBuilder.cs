using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using DungeonGen;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// 火山部屋を組み立てる。設計: Docs/VolcanoRoom_Design.md
    ///
    /// **殻はつらら部屋の FBX をそのまま使う。**（設計書 §8-1）
    /// 洞窟・壁・天井・通路は `IcicleRoom.fbx` のメッシュを流用する。理由は2つ:
    ///   1. 鏡であることが入った瞬間に絵で分かる。同じ形で温度と危険の向きだけが逆。
    ///   2. つらら部屋で潰した接続バグ（開口の台形歪み・開口幅の量子化・床と壁の隙間）を
    ///      **作り直せば必ずもう一度踏む。** 検証済みのメッシュを触らないのが一番安い。
    ///
    /// 火山部屋にしか無いものだけを足す:
    ///   ・溶岩の見た目（`M_VolcanoRock` ＋ 床の溝は噴火口プレハブが持っている）
    ///   ・鍾乳石と岩の尖塔（**純粋な飾り。当たりも予兆も無い**）
    ///   ・噴火口 `MagmaVent`（床置き＋壁置き）
    ///
    /// 生成器に乗せるために必要なもの（Docs/DungeonRoom_AuthoringGuide.md §2）:
    ///   ・ルートに <see cref="DungeonModule"/>
    ///   ・出入口ごとに <see cref="DungeonSocket"/>（forward = +Z が外向き）
    ///   ・名前に "floor" を含む Renderer。**通路にも要る**（洞窟だけだと footprint が
    ///     32m 四方にしかならず、21.7m 伸びた通路の上に別の部屋が置かれる）
    /// </summary>
    public static class VolcanoRoomBuilder
    {
        const string RoomFbx   = "Assets/3D Assets/IcicleRoom.fbx";          // 殻を借りる
        const string DecorFbx  = "Assets/3D Assets/VolcanoRoomDecor.fbx";    // 鍾乳石・尖塔
        const string LavaMat   = "Assets/_Project/RogueAI/Dungeonstagemodel/LavaShaders/Lava/Lava.mat";
        const string VentPath  = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/VolcanoRoom/MagmaVent.prefab";
        const string PrefabDir = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/VolcanoRoom";
        const string OutPath   = PrefabDir + "/VolcanoRoom.prefab";

        // 通路の寸法。**IcicleRoomBuilder と同じ値であること。** 借りている殻に合わせる。
        const float TunnelStart = 15.7f;
        const float SegLen      = 2.0f;
        const int   SegCount    = 3;
        const float SocketR     = TunnelStart + SegLen * SegCount;   // 21.7
        const float TunnelWidth = 4.0f;

        const float CaveRadius  = 15.0f;   // 噴火口を置ける範囲（壁の内側に余裕を取る）

        /// <summary>
        /// 噴火口どうしの最小間隔。**ぶっ飛ばしの着地先が隣の噴火口にならない距離。**
        /// 火口の径 4 m ＋ ノックバックの飛距離を考えると、これ以下は詰めない
        /// （`MagmaVent_Design.md` 保留事項6）。
        /// </summary>
        const float MinVentSpacing = 12.0f;   // 火口の径 12 m。これ未満だと火口どうしが重なる

        /// <summary>
        /// 床の噴火口と**壁の**噴火口の最小間隔。床どうしより短くていい。
        /// 壁の危険は半幅 1.2 m の細いレーンで、火口のような 2 m の円ではないので、
        /// 近くに着地しても即死につながりにくい。
        /// ここを 8 m にすると壁際に床の噴火口を1つも置けなくなり、部屋が中央だけになる。
        /// </summary>
        const float MinWallVentSpacing = 9.0f;

        // **互いに割り切れない長い周期。**（2026-09-06: 3.1/3.9/5.3 → 13/15/18）
        // 短周期だと部屋のどこかが常に噴いていて、危険ではなく背景ノイズになる。
        static readonly float[] Periods = { 13f, 15f, 18f };

        /// <summary>火口が移動できる範囲の半径。壁の内側に収まる値。</summary>
        const float RoamRadius = 13.0f;   // 洞窟の内側いっぱいまで使う。狭いと移動が小さくて「同じとこ」感が残る

        [MenuItem("Tools/Dungeon/火山部屋を組み立てる")]
        public static void Build()
        {
            var lava  = AssetDatabase.LoadAssetAtPath<Material>(LavaMat);
            var rock  = LoadOrCreateVolcanoRock();
            var vent  = AssetDatabase.LoadAssetAtPath<GameObject>(VentPath);
            if (vent == null)
            {
                Debug.LogError("[VolcanoRoomBuilder] 噴火口プレハブが無い: " + VentPath +
                               "\nTools/Dungeon/噴火口を組み立てる を先に実行すること。");
                return;
            }

            Directory.CreateDirectory(PrefabDir);

            var root = new GameObject("VolcanoRoom");
            var module = root.AddComponent<DungeonModule>();
            module.kind = ModuleKind.Room;

            // ---------------- 洞窟の殻（つらら部屋から借りる） ----------------
            // 床・壁・天井を別オブジェクトに分けてあるのは、TopDown カメラのために
            // 天井を独立に消せる必要があるから。1メッシュにまとめると詰む。
            AddMeshChild(root.transform, RoomFbx, "Cave_Floor", rock, true);
            AddMeshChild(root.transform, RoomFbx, "Cave_Wall",  rock, true);

            var ceilRoot = new GameObject("Ceiling_FadeInTopDown");
            ceilRoot.transform.SetParent(root.transform, false);
            AddMeshChild(ceilRoot.transform, RoomFbx, "Cave_Ceiling", rock, false);

            // ※ TopDown 用のフェードは**鍾乳石を置き終えてから**付ける（下の方）。
            //    先に付けると、エディタの AddComponent がその場で Awake を走らせ、
            //    まだ子が揃っていない状態が焼き付く。

            // **つらら部屋の水面（Cave_Water）は使わない。**
            //
            // 最初はマグマ溜まりとして流用したが、実物は 18.9 × 14.2 m の湖になり、
            // 床のほぼ全面が赤く塗り潰された。これは指示と設計の両方に反する:
            //   ・床のマグマは「細い溝」（MagmaVent_Design.md §2-2）
            //   ・溝は危険ではなく**地図**。全面が赤いと「どこが噴くか」が読めない
            //
            // 床のマグマは**噴火口プレハブが持っている溝（10 m × 幅 1.2 m）だけ**にする。
            // 噴火口を 7 基置けば溝が 7 本走るので、参考画像の「床を這う川」はそれで出る。

            // ---------------- 通路 4方向 ----------------
            var tunnels = new GameObject("Tunnels");
            tunnels.transform.SetParent(root.transform, false);

            string[]  tags   = { "E", "N", "W", "S" };
            Vector3[] outs   = { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
            float[]   segYaw = { 0f, -90f, 180f, 90f };    // Tunnel_Segment は +X に伸びる
            float[]   sockYaw= { 90f, 0f, 270f, 180f };    // ソケットは +Z が外向き

            Mesh cube = PrimitiveMesh(PrimitiveType.Cube);

            for (int i = 0; i < 4; i++)
            {
                for (int k = 0; k < SegCount; k++)
                {
                    var seg = AddMeshChild(tunnels.transform, RoomFbx, "Tunnel_Segment", rock, true);
                    if (seg == null) continue;
                    seg.name = "Tunnel_" + tags[i] + "_" + k;
                    seg.transform.localPosition = outs[i] * (TunnelStart + SegLen * k);
                    seg.transform.localRotation = Quaternion.Euler(0f, segYaw[i], 0f);
                }

                // **通路の床マーカー。見えないが footprint には効く。**
                // これが無いと洞窟の 32m 四方しか footprint にならず、
                // 21.7m 伸びた通路の上に別の部屋が置かれる。
                float mid = TunnelStart + SegLen * SegCount * 0.5f;
                var marker = new GameObject("Floor_Tunnel_" + tags[i]);
                marker.transform.SetParent(tunnels.transform, false);
                marker.transform.localPosition = outs[i] * mid + Vector3.up * 0.05f;
                marker.transform.localRotation = Quaternion.Euler(0f, sockYaw[i], 0f);
                marker.transform.localScale = new Vector3(TunnelWidth, 0.1f, SegLen * SegCount);
                marker.AddComponent<MeshFilter>().sharedMesh = cube;
                var mr = marker.AddComponent<MeshRenderer>();
                mr.sharedMaterial = rock;
                mr.enabled = false;                       // 描画しない。bounds だけ使う

                var sock = new GameObject("Socket_" + tags[i]);
                sock.transform.SetParent(root.transform, false);
                sock.transform.localPosition = outs[i] * SocketR;
                sock.transform.localRotation = Quaternion.Euler(0f, sockYaw[i], 0f);
                sock.AddComponent<DungeonSocket>();
            }

            // ---------------- 飾り ----------------
            // **鍾乳石にゲーム機能を持たせない。**（指示）
            // つららと同じ機能を付けると、頭上と足元の両方に危険ができて
            // どちらを読むか決められなくなる。火山部屋の危険は「下と横」だけ。
            var rnd = new System.Random(20260905);
            var decor = new GameObject("Decor_FadeInTopDown");
            decor.transform.SetParent(ceilRoot.transform, false);
            PlaceStalactites(decor.transform, rock, rnd);

            var spires = new GameObject("Spires");
            spires.transform.SetParent(root.transform, false);
            PlaceSpires(spires.transform, rock, rnd);

            // **床の溝は飾り。** 噴火口が毎回別の場所から出るようになったので、
            // 溝は「ここが噴く」を約束できない。約束できないものを地図の顔で置くと嘘になる。
            // 参考画像の「床を這う溶岩の川」という見た目だけを残して、意味は降ろす。
            var grooves = new GameObject("Grooves");
            grooves.transform.SetParent(root.transform, false);
            PlaceGrooves(grooves.transform, lava, rnd);

            // **TopDown カメラ（高度 9.61 m）は天井の内側に入る。**
            // そのまま描くと画面が岩で埋まって部屋が一切見えない。
            // カメラが天井の下端より上に来たら、天井と鍾乳石をまとめて消す
            //（`IcicleRoom_Design.md` §7-6 の必須要件）。
            // 天井にコライダーを付けていないので、カメラの衝突回避は元から問題にならない。
            //
            // **鍾乳石を置き終えてから付ける。** エディタの AddComponent は
            // その場で Awake を走らせるので、先に付けると
            // 「天井だけが対象、鍾乳石 26 本は漏れる」状態が焼き付く（実際そうなった）。
            ceilRoot.AddComponent<DungeonCeilingTopDownFade>();

            // ---------------- 噴火口 ----------------
            var vents = new GameObject("Vents");
            vents.transform.SetParent(root.transform, false);
            // **壁を先に置く。** 床の配置がその位置を避けられるようにするため。
            // 逆順にすると、床を置き終わってから壁が割り込んで間隔の要件が壊れる（実際そうなった）。
            var wallPos = PlaceWallVents(vents.transform, vent);
            int wallVents  = wallPos.Count;
            int floorVents = PlaceFloorVents(vents.transform, vent, rnd, wallPos);

            // **消してから作り直さない。**
            // `DeleteAsset` → `SaveAsPrefabAsset` にすると新しいアセットになり、
            // **GUID が変わって既存の参照が全部 null になる。**
            // 実際そうなった: 層プロファイル5つに登録した直後に組み直したら、
            // roomPrefabs の枠が全部 null に戻っていた。
            // シーンに置いた分や手置きの層も同じように切れる。
            //
            // `SaveAsPrefabAsset` は同じパスなら上書きして GUID を保つ。
            var saved = PrefabUtility.SaveAsPrefabAsset(root, OutPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = saved;
            EditorGUIUtility.PingObject(saved);
            Debug.Log("[VolcanoRoomBuilder] 生成: " + OutPath +
                      "  床の噴火口=" + floorVents + " 壁の噴火口=" + wallVents);
        }

        // ================================================================ 噴火口
        /// <summary>
        /// 床の噴火口。**互いに MinVentSpacing 以上離す。**
        /// 近いと、吹き飛ばされた先が隣の噴火口になって理不尽になる。
        /// </summary>
        static int PlaceFloorVents(Transform parent, GameObject prefab, System.Random rnd,
                                   List<Vector3> wallPositions)
        {
            var placed = new List<Vector3>();
            int tries = 0;

            // **3 基だけ。**（2026-09-06: 12 → 3）
            // 数が多いと1つ1つが軽くなり、避けて通る家具になる。
            // ここで置くのは**初期位置でしかない**。以後は噴くたびに自分で移動する。
            while (placed.Count < 3 && tries < 4000)
            {
                tries++;
                float r = 3.0f + (float)rnd.NextDouble() * (RoamRadius - 3.0f);
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
                var p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);

                bool tooClose = false;
                for (int i = 0; i < placed.Count && !tooClose; i++)
                    if (FlatDistance(placed[i], p) < MinVentSpacing) tooClose = true;
                for (int i = 0; i < wallPositions.Count && !tooClose; i++)
                    if (FlatDistance(wallPositions[i], p) < MinWallVentSpacing) tooClose = true;
                if (tooClose) continue;

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                go.name = "Vent_Floor_" + placed.Count.ToString("00");
                go.transform.localPosition = p;
                go.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                Tune(go, placed.Count);
                TuneRoam(go);
                placed.Add(p);
            }
            return placed.Count;
        }

        /// <summary>
        /// 壁の噴火口。**部屋の中心へ向けて倒す。** 4方向の通路の間に置く。
        /// レーンが通路の出入口と重なると、入った瞬間に選択肢が無くなる。
        /// </summary>
        static List<Vector3> PlaceWallVents(Transform parent, GameObject prefab)
        {
            var placed = new List<Vector3>();
            // 通路は 0/90/180/270 度にあるので、その間（45 度ずらし）へ置く
            // **2 基だけ。**（4 → 2）床の噴火口が巨大になったので、
            // 壁まで4本あると読むものが多すぎて、また背景ノイズに戻る。
            float[] angles = { 45f, 225f };
            for (int i = 0; i < angles.Length; i++)
            {
                float rad = angles[i] * Mathf.Deg2Rad;
                var dirOut = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
                var p = dirOut * (CaveRadius + 0.4f) + Vector3.up * 1.4f;

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                go.name = "Vent_Wall_" + i.ToString("00");
                go.transform.localPosition = p;
                // **ローカル +Y を部屋の中心（-dirOut）へ向ける ＝ 内向きに撃つ。**
                //
                // `LookRotation(Vector3.up, -dirOut) * Euler(90,0,0)` と書いていたが、
                // これは結局ローカル +Y がワールド上を向く。**壁の噴火口が全部真上に撃っていた。**
                // 絵では噴火口が壁際に並んでいるので、それらしく見えてしまって気づかなかった。
                // `VolcanoRoomEnemyTest` が「床置きの噴火口」として Vent_Wall_01 を拾って発覚。
                //
                // やりたいのは「ローカル +Y をこの向きに合わせる」だけなので、素直にそう書く。
                go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, -dirOut);
                Tune(go, i + 7);   // 床側と位相をずらすため添字を送る
                placed.Add(p);
            }
            return placed;
        }

        /// <summary>水平距離。高さの差は無視する（ノックバックは水平に飛ぶ）。</summary>
        static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f; b.y = 0f;
            return Vector3.Distance(a, b);
        }

        /// <summary>
        /// 周期と位相を配る。
        /// **互いに割り切れない 3 種を順に配り、位相は添字でずらす。**
        /// 揃えると部屋が「噴いている／いない」の2状態に潰れてスカスカになる。
        /// </summary>
        /// <summary>
        /// 移動できる範囲を教える。**部屋の形を装置に知らせるのはここだけ。**
        /// 装置側が洞窟の半径を知っていると、別の形の部屋に置いた瞬間に壁を突き抜ける。
        /// </summary>
        static void TuneRoam(GameObject go)
        {
            var v = go.GetComponent<MagmaVent>();
            if (v == null) return;
            var so = new SerializedObject(v);
            so.FindProperty("relocateEachCycle").boolValue = true;
            so.FindProperty("roamCenter").vector3Value = Vector3.zero;   // 部屋の中心
            so.FindProperty("roamRadius").floatValue = RoamRadius;
            so.FindProperty("roamMinSpacing").floatValue = MinVentSpacing;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void Tune(GameObject go, int index)
        {
            var v = go.GetComponent<MagmaVent>();
            if (v == null) return;
            var so = new SerializedObject(v);
            so.FindProperty("periodSeconds").floatValue = Periods[index % Periods.Length];
            so.FindProperty("phaseOffset").floatValue = index * 0.77f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ 飾り
        static void PlaceStalactites(Transform parent, Material mat, System.Random rnd)
        {
            string[] variants = { "Stalactite_A", "Stalactite_B", "Stalactite_C" };
            for (int i = 0; i < 26; i++)
            {
                float r = 3f + (float)rnd.NextDouble() * (CaveRadius - 2f);
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
                // 天井は中央 12 m / 周縁 6.2 m。半径で線形に見て、少し内側に吊る
                float t = Mathf.Clamp01(r / CaveRadius);
                float ceilY = Mathf.Lerp(11.6f, 6.0f, t);

                var go = AddMeshChild(parent, DecorFbx, variants[rnd.Next(variants.Length)], mat, false);
                if (go == null) continue;
                go.name = "Stalactite_" + i.ToString("00");
                go.transform.localPosition = new Vector3(Mathf.Cos(a) * r, ceilY, Mathf.Sin(a) * r);
                go.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                float s = 0.8f + (float)rnd.NextDouble() * 0.9f;
                go.transform.localScale = new Vector3(s, s, s);
            }
        }

        /// <summary>床を這う溶岩の川。**当たり判定なし。ただの模様。**</summary>
        static void PlaceGrooves(Transform parent, Material mat, System.Random rnd)
        {
            for (int i = 0; i < 7; i++)
            {
                float r = (float)rnd.NextDouble() * (CaveRadius - 5f);
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
                var go = AddMeshChild(parent, "Assets/3D Assets/MagmaVent.fbx", "Fissure_Cold", mat, false);
                if (go == null) continue;
                go.name = "Groove_" + i.ToString("00");   // "floor" を含めない
                go.transform.localPosition = new Vector3(Mathf.Cos(a) * r, 0.02f, Mathf.Sin(a) * r);
                go.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
            }
        }

        static void PlaceSpires(Transform parent, Material mat, System.Random rnd)
        {
            string[] variants = { "Spire_A", "Spire_B" };
            for (int i = 0; i < 18; i++)
            {
                float r = 5f + (float)rnd.NextDouble() * (CaveRadius - 4f);
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
                var go = AddMeshChild(parent, DecorFbx, variants[rnd.Next(variants.Length)], mat, true);
                if (go == null) continue;
                go.name = "Spire_" + i.ToString("00");
                go.transform.localPosition = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                go.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                float s = 0.7f + (float)rnd.NextDouble() * 0.8f;
                go.transform.localScale = new Vector3(s, s, s);
            }
        }

        // ================================================================ 補助
        static Material LoadOrCreateVolcanoRock()
        {
            const string p = PrefabDir + "/M_VolcanoRock.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m != null) return m;

            // つらら部屋の岩は青寄りの暗色。火山は**暖色寄りの黒**にして、
            // 同じ形の洞窟でも「温度が逆」が色だけで伝わるようにする。
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", new Color(0.13f, 0.10f, 0.10f, 1f));
            m.SetFloat("_Smoothness", 0.10f);
            AssetDatabase.CreateAsset(m, p);
            return m;
        }

        static GameObject AddMeshChild(Transform parent, string fbx, string meshName,
                                       Material mat, bool addCollider)
        {
            Mesh mesh = FindMesh(fbx, meshName);
            if (mesh == null)
            {
                Debug.LogWarning("[VolcanoRoomBuilder] メッシュが無い: " + meshName + " in " + fbx);
                return null;
            }
            var go = new GameObject(meshName);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
            if (addCollider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go;
        }

        static Mesh FindMesh(string fbx, string name)
        {
            Object[] all = AssetDatabase.LoadAllAssetsAtPath(fbx);
            for (int i = 0; i < all.Length; i++)
            {
                var m = all[i] as Mesh;
                if (m != null && m.name == name) return m;
            }
            return null;
        }

        static Mesh PrimitiveMesh(PrimitiveType type)
        {
            var tmp = GameObject.CreatePrimitive(type);
            Mesh m = tmp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(tmp);
            return m;
        }
    }
}
