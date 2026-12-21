using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 四角い部屋プレハブに柱を焼き込む（実行時には何も足さない＝事故が起きにくい）。
    ///
    /// ■ 置き方
    ///   - 四隅: 角の継ぎ目を隠す太い柱（1.6m 角・高さ 8m、壁の面に半分埋める）
    ///   - 各辺: 角から 8m（壁 4 枚）ごと。出入口の中心から 4m 未満には置かない
    ///   - 松明: 壁の柱には松明を付ける。柱が 2 本以上ある辺は、元の壁の松明を全部隠して柱だけにする。
    ///           柱が 1 本以下の辺は、柱から 3m 未満の松明だけ隠す（暗くなりすぎないように）
    ///
    /// ■ 外し方
    ///   まとめ役 <see cref="RoomPillarSet"/> を消し、隠した松明を表示に戻す（<see cref="Remove"/>）。
    ///
    /// ■ 寸法の取り方
    ///   見えない床マーカー（Floor_PlainRoom*）の localScale = 内寸。壁の面は内寸の縁から 0.2m 内側。
    ///   出入口は Socket_* の位置から辺と辺に沿った座標を出す。
    /// </summary>
    public static class RoomPillarBaker
    {
        const string PillarPrefabPath = "Assets/_Project/RogueAI/Dungeonstagemodel/DungeonModularPack/Prefabs/Pillar_A.prefab";
        const string RoomFolder = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Grassland";
        const string VariantFolder = RoomFolder + "/PlainVariants";

        const float PillarWidth = 1.6f;
        const float PillarHeight = 8f;
        const float WallFaceInset = 0.2f;
        const float Spacing = 8f;
        const float MinFromCorner = 4f;
        const float DoorClear = 4f;
        /// <summary>開口 8m の出入口（柱込み 10m）の真ん中から柱を離す距離（2026-11-09）。</summary>
        const float WideDoorClear = 6f;
        const float TorchClearFromPillar = 3f;
        const float TorchHeight = 2.2f;
        /// <summary>松明の原点は壁掛けの板の裏。面にぴったり付ける（0.3 だと柱から浮いて見えた・2026-10-17）。</summary>
        const float TorchOut = 0.02f;
        /// <summary>角の柱の縁からこの距離までの壁の松明は、角の柱の側面へ移す（壁に浮いて見えないように・2026-10-17）。</summary>
        const float CornerTorchReach = 3.5f;

        struct WallSide
        {
            public string name;
            public Vector3 outward;
            public Vector3 along;
            public float half;
            public float dist;
        }

        /// <summary>柱を入れる部屋プレハブ（PlainRoom_A と PlainVariants の全部）。</summary>
        public static List<string> TargetRoomPaths()
        {
            var list = new List<string> { RoomFolder + "/PlainRoom_A.prefab" };
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { VariantFolder }))
                list.Add(AssetDatabase.GUIDToAssetPath(guid));
            return list;
        }

        [MenuItem("Tools/Dungeon/部屋の柱/柱を入れる（全部の四角い部屋）")]
        static void BakeAllMenu()
        {
            int rooms = 0, pillars = 0;
            foreach (string path in TargetRoomPaths())
            {
                int n = BakePrefab(path);
                if (n > 0) { rooms++; pillars += n; }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[RoomPillarBaker] {rooms} 部屋に柱を入れました（柱 {pillars} 本）。");
        }

        [MenuItem("Tools/Dungeon/部屋の柱/柱を外す（全部の四角い部屋）")]
        static void RemoveAllMenu()
        {
            int rooms = 0;
            foreach (string path in TargetRoomPaths())
            {
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    if (Remove(root))
                    {
                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        rooms++;
                    }
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[RoomPillarBaker] {rooms} 部屋から柱を外しました。");
        }

        /// <summary>プレハブを開いて柱を入れ直し、保存する。戻り値は柱の本数（0 = 入れられなかった）。</summary>
        public static int BakePrefab(string path)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                int n = Bake(root);
                if (n > 0)
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                return n;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>隠した松明を戻して柱を消す。柱が無ければ false。</summary>
        public static bool Remove(GameObject room)
        {
            Transform group = room.transform.Find(RoomPillarSet.RootName);
            if (group == null)
                return false;
            var set = group.GetComponent<RoomPillarSet>();
            if (set != null)
                foreach (GameObject torch in set.hiddenTorches)
                    if (torch != null) torch.SetActive(true);
            Object.DestroyImmediate(group.gameObject);
            return true;
        }

        /// <summary>部屋（読み込んだプレハブの中身）に柱を入れる。前の柱は外してから入れ直す。戻り値は柱の本数。</summary>
        public static int Bake(GameObject room)
        {
            Remove(room);

            Transform marker = FindFloorMarker(room.transform);
            if (marker == null)
            {
                Debug.LogWarning($"[RoomPillarBaker] {room.name}: 床マーカー（Floor_PlainRoom*）が無いので柱を入れません。");
                return 0;
            }

            var pillarPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PillarPrefabPath);
            if (pillarPrefab == null)
            {
                Debug.LogError($"[RoomPillarBaker] 柱のプレハブが見つかりません: {PillarPrefabPath}");
                return 0;
            }

            Bounds pb = MeshBounds(pillarPrefab);
            Vector3 pillarScale = new Vector3(PillarWidth / pb.size.x, PillarHeight / pb.size.y, PillarWidth / pb.size.z);

            Vector3 center = marker.localPosition;
            center.y = 0f;
            float hx = marker.localScale.x * 0.5f;
            float hz = marker.localScale.z * 0.5f;
            WallSide[] sides =
            {
                new WallSide { name = "N", outward = Vector3.forward, along = Vector3.right, half = hx, dist = hz },
                new WallSide { name = "S", outward = Vector3.back, along = Vector3.right, half = hx, dist = hz },
                new WallSide { name = "E", outward = Vector3.right, along = Vector3.forward, half = hz, dist = hx },
                new WallSide { name = "W", outward = Vector3.left, along = Vector3.forward, half = hz, dist = hx },
            };

            // 出入口（辺ごとの辺に沿った座標）
            var doors = new List<float>[4];
            for (int s = 0; s < 4; s++) doors[s] = new List<float>();
            // 折れ曲がりトンネルの部屋（2026-11-09）はソケットが出入口の正面にないので、出入口の印（DungeonDoorway）を使う
            bool hasMouths = room.GetComponentsInChildren<DungeonDoorway>(true).Length > 0;
            float doorClear = hasMouths ? WideDoorClear : DoorClear;
            foreach (Transform child in room.transform)
            {
                if (hasMouths ? child.GetComponent<DungeonDoorway>() == null : !child.name.StartsWith("Socket")) continue;
                Vector3 p = child.localPosition - center;
                int best = -1; float bestOut = 0f;
                if (hasMouths)
                {
                    // 出入口の印は壁の線の上にある。いちばん近い辺
                    float bestGap = 2f;
                    for (int s = 0; s < 4; s++)
                    {
                        float gap = Mathf.Abs(Vector3.Dot(p, sides[s].outward) - sides[s].dist);
                        if (gap < bestGap) { bestGap = gap; best = s; }
                    }
                }
                else
                for (int s = 0; s < 4; s++)
                {
                    float o = Vector3.Dot(p, sides[s].outward) - sides[s].dist;
                    if (o > bestOut) { bestOut = o; best = s; }
                }
                if (best >= 0) doors[best].Add(Vector3.Dot(p, sides[best].along));
            }

            // 元の壁の松明（通路の松明は除く）
            var torches = new List<Transform>[4];
            for (int s = 0; s < 4; s++) torches[s] = new List<Transform>();
            Transform torchTemplate = null;
            float torchYawOffset = 0f;
            foreach (Transform child in room.transform)
            {
                if (!child.name.StartsWith("Torch") || child.name.Contains("Corr") || !child.gameObject.activeSelf) continue;
                Vector3 p = child.localPosition - center;
                int best = -1; float bestGap = 1.5f;
                for (int s = 0; s < 4; s++)
                {
                    float gap = Mathf.Abs(Vector3.Dot(p, sides[s].outward) - sides[s].dist);
                    if (gap < bestGap) { bestGap = gap; best = s; }
                }
                if (best < 0) continue;
                torches[best].Add(child);
                if (torchTemplate == null)
                {
                    torchTemplate = child;
                    torchYawOffset = child.localEulerAngles.y - YawOf(-sides[best].outward);
                }
            }

            var group = new GameObject(RoomPillarSet.RootName);
            group.transform.SetParent(room.transform, false);
            var set = group.AddComponent<RoomPillarSet>();
            int count = 0;

            // 四隅
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                {
                    Vector3 pos = center + new Vector3(sx * (hx - WallFaceInset), 0f, sz * (hz - WallFaceInset));
                    PlacePillar(pillarPrefab, group.transform, $"Pillar_Corner_{count}", pos, pillarScale, pb);
                    count++;
                }

            // 各辺
            for (int s = 0; s < 4; s++)
            {
                WallSide side = sides[s];
                var placed = new List<float>();
                for (float u = side.half - Spacing; u > -side.half + MinFromCorner - 0.01f; u -= Spacing)
                {
                    bool nearDoor = false;
                    foreach (float d in doors[s])
                        if (Mathf.Abs(u - d) < doorClear - 0.01f) { nearDoor = true; break; }
                    if (nearDoor) continue;
                    placed.Add(u);
                }

                for (int i = 0; i < placed.Count; i++)
                {
                    Vector3 basePos = center + side.outward * (side.dist - WallFaceInset) + side.along * placed[i];
                    PlacePillar(pillarPrefab, group.transform, $"Pillar_{side.name}_{i}", basePos, pillarScale, pb);
                    count++;

                    if (torchTemplate != null)
                    {
                        GameObject torch = Object.Instantiate(torchTemplate.gameObject, group.transform);
                        torch.name = $"Torch_Pillar_{side.name}_{i}";
                        torch.SetActive(true);
                        torch.transform.localPosition = basePos - side.outward * (PillarWidth * 0.5f + TorchOut) + Vector3.up * TorchHeight;
                        torch.transform.localRotation = Quaternion.Euler(0f, YawOf(-side.outward) + torchYawOffset, 0f);
                    }
                }

                foreach (Transform torch in torches[s])
                {
                    float tu = Vector3.Dot(torch.localPosition - center, side.along);
                    bool hide = placed.Count >= 2;
                    foreach (float pu in placed)
                        if (Mathf.Abs(tu - pu) < TorchClearFromPillar) hide = true;
                    if (!hide)
                    {
                        // 角の柱のすぐ横で壁に浮いている松明は、角の柱の側面（部屋の中へ向く面）へ付け替える。
                        float sign = Mathf.Sign(tu);
                        float cornerEdge = side.half - WallFaceInset - PillarWidth * 0.5f;
                        if (Mathf.Abs(tu) < cornerEdge - CornerTorchReach)
                            continue;
                        GameObject moved = Object.Instantiate(torch.gameObject, group.transform);
                        moved.name = $"Torch_CornerPillar_{side.name}_{(sign > 0f ? "P" : "M")}";
                        moved.SetActive(true);
                        Vector3 facing = -side.along * sign;
                        moved.transform.localPosition = center
                            + side.outward * (side.dist - WallFaceInset - PillarWidth * 0.25f)
                            + side.along * (sign * cornerEdge)
                            + facing * TorchOut
                            + Vector3.up * (torch.localPosition.y - center.y);
                        moved.transform.localRotation = Quaternion.Euler(0f, YawOf(facing) + torchYawOffset, 0f);
                    }
                    torch.gameObject.SetActive(false);
                    set.hiddenTorches.Add(torch.gameObject);
                }
            }

            return count;
        }

        static void PlacePillar(GameObject prefab, Transform parent, string name, Vector3 pos, Vector3 scale, Bounds meshBounds)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name;
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = scale;

            // 元の柱プレハブには当たり判定が無い。壁と同じく箱で塞ぐ（NavMesh は描画メッシュから自動で抜ける）。
            var box = go.AddComponent<BoxCollider>();
            box.center = meshBounds.center;
            box.size = meshBounds.size;
        }

        static Transform FindFloorMarker(Transform room)
        {
            foreach (Transform child in room)
                if (child.name.StartsWith("Floor_PlainRoom") && child.localScale.x > 8f && child.localScale.z > 8f)
                    return child;
            return null;
        }

        /// <summary>プレハブ（原点・無回転）の描画メッシュの外形。</summary>
        static Bounds MeshBounds(GameObject prefab)
        {
            var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
            bool any = false;
            Bounds b = new Bounds(Vector3.zero, Vector3.one);
            foreach (MeshFilter f in filters)
            {
                if (f.sharedMesh == null) continue;
                Bounds mb = f.sharedMesh.bounds;
                Matrix4x4 m = prefab.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
                Vector3 min = mb.min, max = mb.max;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z);
                    Vector3 w = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; }
                    else b.Encapsulate(w);
                }
            }
            return b;
        }

        static float YawOf(Vector3 dir) => Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
    }
}
