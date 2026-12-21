using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の中に高低差を作る（2026-11-09 本人「ジャンプできるようになったしダンジョンを上下に伸ばしたい」→「部屋の中に高低差」）。
    ///
    /// 層ができた直後・NavMesh を焼く前に、部屋（ModuleKind.Room）ごとに確率で 1 つ置く。
    /// 焼く前に置くので、敵も坂を通って上り下りできる（上だけ安全地帯にならない）。
    ///
    /// 形は 3 つ:
    ///   バルコニー … 壁沿いの高い張り出し（床から 3.2m）。壁沿いの坂で上がる。上から落下攻撃（高い落下）を狙える
    ///   段 …………… 壁沿いの一段高い床（0.9m）。ジャンプで乗れる。敵用に端に坂
    ///   台 …………… 部屋の真ん中の台（0.9m）。両側に坂
    ///
    /// 上面の名前に "Floor" を含めて、NavMesh のマスク（床以外は歩けない）で歩ける床として扱わせる。
    /// 側面は "Wall" で歩けない。出入口・飾り・他の物の上には置かない（光線と箱で確かめる）。
    /// </summary>
    public static class DungeonRoomTerrain
    {
        public static bool Enabled = true;
        /// <summary>部屋ごとに何かを置く確率。
        /// 2026-11-11 本人「上下が激しすぎて移動・探索がめんどくさい。部屋はあまり上下をつけず戦闘しやすく、上下は宝箱のアスレだけ」→ 0.75 → 0.3</summary>
        public static float RoomChance = 0.3f;
        /// <summary>壁沿いの高い張り出し（3.2m・長い坂）を置くか。2026-11-11 から OFF（上下は宝箱のアスレ・杭の高台に任せる）。</summary>
        public static bool AllowBalcony = false;
        /// <summary>部屋の真ん中の台を置くか。2026-11-11 から OFF（真ん中は戦う場所。台があると囲まれた時に足を取られる）。</summary>
        public static bool AllowDais = false;
        /// <summary>壁沿いの一段高い床（0.9m・端に坂）を置くか。部屋の端なので戦いの邪魔になりにくく、ちょっとした逃げ場になるので残す。</summary>
        public static bool AllowTerrace = true;

        public const float BalconyHeight = 3.2f;
        const float BalconyDepth = 3.4f;
        const float BalconyWidth = 6.4f;
        const float BalconyRampLength = 6.6f;
        const float RampWidth = 2.4f;

        public const float StepHeight = 0.9f;
        const float TerraceDepth = 4.5f;
        const float TerraceWidth = 7f;
        const float StepRampLength = 3.2f;
        /// <summary>壁の真ん中（出入口とその柱）を避ける幅の半分。部屋の出入口は壁の中央に開口 4m＋柱 1m。</summary>
        const float DoorHalfSpan = 3.9f;

        const float DaisSize = 6f;

        const float SlabThickness = 0.4f;
        const int Mask = Physics.DefaultRaycastLayers;
        const QueryTriggerInteraction Qti = QueryTriggerInteraction.Ignore;

        enum Kind { Balcony, Terrace, Dais }

        public static void PlaceForLayer(IReadOnlyList<DungeonModule> modules)
        {
            if (!Enabled || modules == null)
                return;
            Physics.SyncTransforms();
            int placed = 0;
            var counts = new int[3];
            foreach (var m in modules)
            {
                if (m == null || m.kind != ModuleKind.Room || m.GetComponent<RoomTerrainMark>() != null || DungeonAthleticRooms.IsAthletic(m))   // アスレの部屋は段を置かない（道とぶつかる・2026-11-12）
                    continue;
                m.gameObject.AddComponent<RoomTerrainMark>();
                if (m.name.ToLowerInvariant().Contains("vault"))
                    continue;
                // 手作りの部屋（大広間など）は中の段を手で組んであるので、自動の高低差は足さない
                if (m.transform.Find("Handmade") != null)
                    continue;
                var rng = new System.Random(m.GetInstanceID() ^ (int)(m.transform.position.x * 13f) ^ (int)(m.transform.position.z * 7f));
                if (rng.NextDouble() > RoomChance)
                    continue;
                if (!TryFloor(m, out Bounds floor, out float floorY))
                    continue;
                // 形の候補を確率の順に試す（置けなければ次）
                var order = PickOrder(rng);
                foreach (var k in order)
                {
                    if (!Allowed(k)) continue;
                    bool ok = k == Kind.Balcony ? TryBalcony(m, floor, floorY, rng)
                            : k == Kind.Terrace ? TryTerrace(m, floor, floorY, rng)
                            : TryDais(m, floor, floorY);
                    if (ok) { placed++; counts[(int)k]++; break; }
                }
            }
            if (placed > 0)
                Debug.Log($"[RoomTerrain] 高低差を {placed} 部屋に置いた（バルコニー {counts[0]}・段 {counts[1]}・台 {counts[2]}）");
        }

        static bool Allowed(Kind k) => k == Kind.Balcony ? AllowBalcony : k == Kind.Dais ? AllowDais : AllowTerrace;

        static Kind[] PickOrder(System.Random rng)
        {
            double r = rng.NextDouble();
            if (r < 0.45) return new[] { Kind.Balcony, Kind.Terrace, Kind.Dais };
            if (r < 0.8) return new[] { Kind.Terrace, Kind.Balcony, Kind.Dais };
            return new[] { Kind.Dais, Kind.Terrace, Kind.Balcony };
        }

        static bool TryFloor(DungeonModule room, out Bounds b, out float floorY)
        {
            b = default;
            floorY = 0f;
            var floors = new List<Bounds>();
            room.CollectFloorFootprints(floors);
            if (floors.Count == 0)
                return false;
            b = floors[0];
            foreach (var f in floors) if (f.size.x * f.size.z > b.size.x * b.size.z) b = f;
            if (Mathf.Min(b.size.x, b.size.z) < 13f)
                return false;   // 小部屋・通路には置かない
            Vector3 c = new Vector3(b.center.x, b.max.y, b.center.z);
            if (!Physics.Raycast(c + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 4f, Mask, Qti))
                return false;
            floorY = hit.point.y;
            return true;
        }

        // ── 壁沿い（バルコニー・段）──────────────
        // 部屋の壁の真ん中は出入口（使わない口は壁で塞いである）とその柱なので、壁の端寄り（角の側）に置く

        /// <summary>部屋の中心から 4 方向の壁と、その壁で使える横の範囲（中心から角の柱の手前まで）を返す。</summary>
        static IEnumerable<(Vector3 basePt, Vector3 n, Vector3 side, float halfWall)> Walls(DungeonModule room, Bounds floor, float floorY, System.Random rng)
        {
            Vector3 center = new Vector3(floor.center.x, floorY, floor.center.z);
            Vector3 f = room.transform.forward; f.y = 0f; f.Normalize();
            Vector3 r = room.transform.right; r.y = 0f; r.Normalize();
            var dirs = new List<Vector3> { f, -f, r, -r };
            int start = rng.Next(4);
            for (int i = 0; i < 4; i++)
            {
                Vector3 dir = dirs[(start + i) % 4];
                if (!Physics.Raycast(center + Vector3.up * 1.2f, dir, out RaycastHit wall, 30f, Mask, Qti))
                    continue;
                if (wall.distance < 6f || Mathf.Abs(wall.normal.y) > 0.2f || wall.collider.GetComponentInParent<Health>() != null)
                    continue;
                Vector3 n = -dir;
                Vector3 side = Vector3.Cross(Vector3.up, n).normalized;
                Vector3 basePt = new Vector3(wall.point.x, floorY, wall.point.z);
                // 壁の横の長さの半分（床の広がりから。角の柱 1m を引く）
                float halfWall = Mathf.Abs(Vector3.Dot(floor.extents, new Vector3(Mathf.Abs(side.x), 0f, Mathf.Abs(side.z)))) - 1.0f;
                yield return (basePt, n, side, halfWall);
            }
        }

        /// <summary>壁が横幅 width・高さ maxH まで途切れずに続いているか（出入口・窓を避ける。柱の出っ張りは壁とみなす）。</summary>
        static bool WallContinuous(Vector3 basePt, Vector3 n, Vector3 side, float lateralOffset, float width, float maxH)
        {
            Vector3 into = -n;
            for (float l = -width * 0.5f; l <= width * 0.5f + 0.01f; l += 1.2f)
            {
                for (float h = 0.6f; h <= maxH; h += 1.2f)
                {
                    Vector3 from = basePt + n * 1.5f + side * (lateralOffset + l) + Vector3.up * h;
                    if (!Physics.Raycast(from, into, out RaycastHit w2, 2.2f, Mask, Qti))
                        return false;
                    if (w2.distance < 0.5f || w2.distance > 1.85f)
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 箱の中に邪魔な物が無いか。柱（壁の飾り柱）・床・敵・壺は数えない（壺は後で片付ける）。
        /// </summary>
        static bool RegionFree(Vector3 center, Vector3 halfExt, Quaternion rot)
        {
            foreach (var c in Physics.OverlapBox(center, halfExt, rot, Mask, Qti))
            {
                if (c == null) continue;
                string nm = c.name.ToLowerInvariant();
                if (nm.Contains("pillar") || nm.Contains("floor") || nm.Contains("solidbody") || nm.Contains("pot"))
                    continue;
                if (c.GetComponentInParent<Health>() != null || c.GetComponentInParent<PotCrusherCore.PotBreakable>() != null)
                    continue;
                return false;
            }
            return true;
        }

        /// <summary>壁の端寄りの置き場所（横の中心）。出入口の範囲と角の柱を避ける。入らなければ NaN。</summary>
        static float CornerLateral(float halfWall, float width, float sign)
        {
            float room = halfWall - DoorHalfSpan;
            if (room < width)
                return float.NaN;
            return sign * (halfWall - width * 0.5f);
        }

        static bool TryBalcony(DungeonModule room, Bounds floor, float floorY, System.Random rng)
        {
            foreach (var w in Walls(room, floor, floorY, rng))
            {
                float s0 = rng.NextDouble() < 0.5 ? -1f : 1f;
                for (int pass = 0; pass < 2; pass++)
                {
                    float sign = pass == 0 ? s0 : -s0;
                    float lat = CornerLateral(w.halfWall, BalconyWidth, sign);
                    if (float.IsNaN(lat))
                        continue;
                    if (!WallContinuous(w.basePt, w.n, w.side, lat, BalconyWidth - 0.4f, BalconyHeight + 2.4f))
                        continue;
                    Quaternion rot = Quaternion.LookRotation(w.n);
                    // バルコニーの下と上、坂の通り道が空いているか
                    Vector3 c = w.basePt + w.side * lat + w.n * (BalconyDepth * 0.5f + 0.3f) + Vector3.up * (BalconyHeight * 0.5f + 1.0f);
                    if (!RegionFree(c, new Vector3(BalconyWidth * 0.5f, BalconyHeight * 0.5f + 0.9f, BalconyDepth * 0.5f) * 0.95f, rot))
                        continue;
                    float rampX = lat + sign * (BalconyWidth * 0.5f - RampWidth * 0.5f - 0.2f);
                    Vector3 rc = w.basePt + w.side * rampX + w.n * (BalconyDepth + BalconyRampLength * 0.5f) + Vector3.up * 1.6f;
                    if (!RegionFree(rc, new Vector3(RampWidth * 0.5f, 1.4f, BalconyRampLength * 0.5f) * 0.95f, rot))
                        continue;
                    if (BlockedByDecor(room, w.basePt + w.side * lat + w.n * 2f + Vector3.up * 2.5f, new Vector3(BalconyWidth * 0.5f, 2.5f, 2f), rot))
                        continue;

                    var root = NewRoot(room, "Terrain_Balcony", w.basePt + w.side * lat, rot);
                    Material floorMat = FloorMaterial(room), wallMat = WallMaterial(room);
                    // 張り出し（上面が床）。前の 2 隅を柱で支える見た目
                    Block(root, "BalconyFloor", new Vector3(0f, BalconyHeight - SlabThickness * 0.5f, BalconyDepth * 0.5f),
                        new Vector3(BalconyWidth, SlabThickness, BalconyDepth), floorMat);
                    for (int k = -1; k <= 1; k += 2)
                        Block(root, "BalconyWall_Post", new Vector3(k * (BalconyWidth * 0.5f - 0.4f), (BalconyHeight - SlabThickness) * 0.5f, BalconyDepth - 0.4f),
                            new Vector3(0.65f, BalconyHeight - SlabThickness, 0.65f), wallMat);
                    // 坂: バルコニーの前の縁（角の側の端）から部屋の中へ下る。坂の下は段々の石で埋める
                    var ramp = RampForward(root, "BalconyRampFloor", rampX - lat, BalconyDepth, BalconyRampLength, BalconyHeight, RampWidth, floorMat, wallMat);
                    FillUnderRamp(ramp.transform, BalconyRampLength, BalconyHeight, RampWidth, wallMat);
                    Block(root, "BalconyWall_Lip", new Vector3(0f, BalconyHeight - SlabThickness - 0.06f, BalconyDepth - 0.1f),
                        new Vector3(BalconyWidth + 0.1f, 0.18f, 0.25f), wallMat, collider: false);
                    ClearProps(room, root, new Vector3(BalconyWidth, BalconyHeight, BalconyDepth + BalconyRampLength));
                    return true;
                }
            }
            return false;
        }

        static bool TryTerrace(DungeonModule room, Bounds floor, float floorY, System.Random rng)
        {
            foreach (var w in Walls(room, floor, floorY, rng))
            {
                float s0 = rng.NextDouble() < 0.5 ? -1f : 1f;
                for (int pass = 0; pass < 2; pass++)
                {
                    float sign = pass == 0 ? s0 : -s0;
                    float width = TerraceWidth;
                    float lat = CornerLateral(w.halfWall, width, sign);
                    if (float.IsNaN(lat))
                        continue;
                    if (!WallContinuous(w.basePt, w.n, w.side, lat, width - 0.4f, StepHeight + 2.0f))
                        continue;
                    Quaternion rot = Quaternion.LookRotation(w.n);
                    if (!RegionFree(w.basePt + w.side * lat + w.n * (TerraceDepth * 0.5f + 0.3f) + Vector3.up * (StepHeight * 0.5f + 1.0f),
                            new Vector3(width * 0.5f, StepHeight * 0.5f + 0.9f, TerraceDepth * 0.5f) * 0.95f, rot))
                        continue;
                    if (BlockedByDecor(room, w.basePt + w.side * lat + w.n * 2.5f + Vector3.up * 1.5f, new Vector3(width * 0.5f, 1.5f, 2.5f), rot))
                        continue;

                    var root = NewRoot(room, "Terrain_Terrace", w.basePt + w.side * lat, rot);
                    Material floorMat = FloorMaterial(room), wallMat = WallMaterial(room);
                    Block(root, "TerraceFloor", new Vector3(0f, StepHeight * 0.5f, TerraceDepth * 0.5f),
                        new Vector3(width, StepHeight, TerraceDepth), floorMat);
                    // 敵用の坂: 段の前の縁の、出入口から遠い側の端から前へ下る
                    float rampX = sign * (width * 0.5f - RampWidth * 0.5f - 0.3f);
                    var ramp = RampForward(root, "TerraceRampFloor", rampX, TerraceDepth, StepRampLength, StepHeight, RampWidth, floorMat, wallMat);
                    FillUnderRamp(ramp.transform, StepRampLength, StepHeight, RampWidth, wallMat);
                    // （縁石は置かない: 段の上面より上に出る「歩けない」物は、NavMesh で坂と段の継ぎ目を切ってしまう）
                    ClearProps(room, root, new Vector3(width, StepHeight, TerraceDepth + StepRampLength));
                    return true;
                }
            }
            return false;
        }

        static bool TryDais(DungeonModule room, Bounds floor, float floorY)
        {
            Vector3 center = new Vector3(floor.center.x, floorY, floor.center.z);
            Quaternion rot = Quaternion.LookRotation(Flat(room.transform.forward));
            float span = DaisSize + StepRampLength * 2f;
            if (!RegionFree(center + Vector3.up * (StepHeight * 0.5f + 1.0f), new Vector3(DaisSize * 0.5f, StepHeight * 0.5f + 0.9f, span * 0.5f) * 0.95f, rot))
                return false;
            if (BlockedByDecor(room, center + Vector3.up * 1.5f, new Vector3(DaisSize * 0.5f, 1.5f, span * 0.5f), rot))
                return false;
            var root = NewRoot(room, "Terrain_Dais", center, rot);
            Material floorMat = FloorMaterial(room), wallMat = WallMaterial(room);
            Block(root, "DaisFloor", new Vector3(0f, StepHeight * 0.5f, 0f), new Vector3(DaisSize, StepHeight, DaisSize), floorMat);
            // 前後に坂（左右は段差のまま。ジャンプで乗れる）
            var f = RampForward(root, "DaisRampFloor_F", 0f, DaisSize * 0.5f, StepRampLength, StepHeight, RampWidth + 0.8f, floorMat, wallMat);
            FillUnderRamp(f.transform, StepRampLength, StepHeight, RampWidth + 0.8f, wallMat);
            var back = RampForward(root, "DaisRampFloor_B", 0f, DaisSize * 0.5f, StepRampLength, StepHeight, RampWidth + 0.8f, floorMat, wallMat);
            FillUnderRamp(back.transform, StepRampLength, StepHeight, RampWidth + 0.8f, wallMat);
            back.transform.localPosition = Quaternion.Euler(0f, 180f, 0f) * back.transform.localPosition;
            back.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * back.transform.localRotation;
            ClearProps(room, root, new Vector3(DaisSize, StepHeight, span));
            return true;
        }

        /// <summary>
        /// 坂（RampForward の holder 基準: +z へ下る）の下を段々の石で埋める（人が潜り込めないように）。
        /// 石の上面は坂の面から 0.85m 以上離す。近いと NavMesh を焼くとき「歩けない」側に吸われて坂が通れなくなる
        /// （敵の登れる段差 0.75m 以内の重なりは、歩けない方が勝つ）。低い坂（段・台）は下の隙間が 0.9m 未満なので埋めない。
        /// </summary>
        static void FillUnderRamp(Transform holder, float length, float height, float width, Material wallMat)
        {
            const float gap = 0.85f;
            if (height <= gap + 0.4f)
                return;
            const int seg = 5;
            for (int i = 1; i <= seg; i++)
            {
                // この段は、坂の高さが hi になる所（zLow）から高い端（z=0）まで。上面は hi - gap
                float hi = height * i / seg;
                float top = hi - gap - SlabThickness;
                if (top <= 0.05f)
                    continue;
                float zLow = length * (1f - (float)i / seg);
                float zHigh = 0f;
                Block(holder, "RampWall_Fill" + i, new Vector3(0f, top * 0.5f, (zLow + zHigh) * 0.5f),
                    new Vector3(width - 0.1f, top, Mathf.Max(0.05f, zLow - zHigh)), wallMat);
            }
        }

        /// <summary>置いた段の中に埋まった壺・草木を片付ける（中から突き出さないように）。</summary>
        static void ClearProps(DungeonModule room, Transform root, Vector3 size)
        {
            // 草木は層の飾り（DungeonNatureDresser）があとから生やすので、しばらく見張って片付ける
            root.gameObject.AddComponent<RoomTerrainFoliageGuard>().Size = size;
            // root の前（+z）に size.z、横に size.x、高さ size.y の箱
            Vector3 c = root.TransformPoint(new Vector3(0f, size.y * 0.5f, size.z * 0.5f));
            Vector3 he = new Vector3(size.x * 0.5f, size.y * 0.5f + 0.1f, size.z * 0.5f);
            foreach (var col in Physics.OverlapBox(c, he, root.rotation, Mask, QueryTriggerInteraction.Collide))
            {
                var pot = col != null ? col.GetComponentInParent<PotCrusherCore.PotBreakable>() : null;
                if (pot != null)
                    Object.Destroy(pot.gameObject);
            }
            string[] foliage = { "tree", "plant", "bush", "grass", "fern", "flower", "weed", "n_" };
            foreach (var r in room.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || r.transform.IsChildOf(root)) continue;
                Vector3 lp = root.InverseTransformPoint(r.bounds.center);
                if (Mathf.Abs(lp.x) > he.x || lp.z < 0f || lp.z > size.z || lp.y > size.y + 0.3f)
                    continue;
                string nm = r.name.ToLowerInvariant();
                foreach (var w in foliage)
                    if (nm.StartsWith(w) || nm.Contains(w == "n_" ? "\u0000" : w))
                    {
                        r.gameObject.SetActive(false);
                        break;
                    }
            }
        }

        // ── 部品 ──────────────

        static Transform NewRoot(DungeonModule room, string name, Vector3 pos, Quaternion rot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(room.transform, true);
            go.transform.SetPositionAndRotation(pos, rot);
            return go.transform;
        }

        static GameObject Block(Transform root, string name, Vector3 localPos, Vector3 size, Material mat, bool collider = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(root, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            var r = go.GetComponent<Renderer>();
            if (mat != null)
            {
                r.sharedMaterial = mat;
                // 引き伸ばしでタイルがぼやけないよう、大きさに合わせて繰り返す（共有マテリアルは触らない）
                var mpb = new MaterialPropertyBlock();
                Vector2 tile = new Vector2(Mathf.Max(size.x, size.z) / 4f, Mathf.Max(size.y, Mathf.Min(size.x, size.z)) / 4f);
                if (mat.HasProperty("_BaseMap_ST")) mpb.SetVector("_BaseMap_ST", new Vector4(tile.x, tile.y, 0f, 0f));
                if (mat.HasProperty("_MainTex_ST")) mpb.SetVector("_MainTex_ST", new Vector4(tile.x, tile.y, 0f, 0f));
                r.SetPropertyBlock(mpb);
            }
            if (!collider)
                Object.Destroy(go.GetComponent<Collider>());
            return go;
        }

        /// <summary>段の前の縁（z = edgeZ）から前（+z）へ下る坂。</summary>
        static GameObject RampForward(Transform root, string name, float x, float edgeZ, float length, float height, float width, Material floorMat, Material wallMat)
        {
            float ang = Mathf.Atan2(height, length) * Mathf.Rad2Deg;
            float slant = Mathf.Sqrt(length * length + height * height);
            var holder = new GameObject(name + "_Root");
            holder.transform.SetParent(root, false);
            holder.transform.localPosition = new Vector3(x, 0f, edgeZ);
            var go = Block(holder.transform, name, Vector3.zero, new Vector3(width, SlabThickness, slant), floorMat);
            Quaternion q = Quaternion.Euler(ang, 0f, 0f);   // +z へ向かって下がる
            Vector3 normal = q * Vector3.up;
            go.transform.localRotation = q;
            go.transform.localPosition = new Vector3(0f, height * 0.5f, length * 0.5f) - normal * (SlabThickness * 0.5f);
            return holder;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }

        static Material FloorMaterial(DungeonModule room)
        {
            foreach (var r in room.GetComponentsInChildren<MeshRenderer>(true))
                if (r.enabled && DungeonModule.IsFloorRenderer(r) && r.sharedMaterial != null && !r.name.StartsWith("Balcony") && !r.name.StartsWith("Terrace") && !r.name.StartsWith("Dais"))
                    return r.sharedMaterial;
            return WallMaterial(room);
        }

        static Material s_fallback;
        static Material WallMaterial(DungeonModule room)
        {
            foreach (var r in room.GetComponentsInChildren<MeshRenderer>(true))
                if (r.enabled && r.name.ToLowerInvariant().Contains("wall") && r.sharedMaterial != null)
                    return r.sharedMaterial;
            if (s_fallback == null)
            {
                var sh = Shader.Find("Universal Render Pipeline/Lit");
                s_fallback = new Material(sh != null ? sh : Shader.Find("Standard")) { color = new Color(0.42f, 0.4f, 0.38f) };
            }
            return s_fallback;
        }

        static readonly string[] DecorWords =
        {
            "crack", "gash", "jamb", "portal", "gate", "stair",
            "statue", "window", "shrine", "altar", "chest", "banner", "fairy", "vault", "perch", "stake"
        };

        static bool BlockedByDecor(DungeonModule room, Vector3 center, Vector3 halfExt, Quaternion rot)
        {
            // 向きのある箱を、ワールド軸の箱で包んで大まかに判定する
            Vector3 ex = rot * new Vector3(halfExt.x, 0f, 0f), ez = rot * new Vector3(0f, 0f, halfExt.z);
            Vector3 aabb = new Vector3(Mathf.Abs(ex.x) + Mathf.Abs(ez.x), halfExt.y, Mathf.Abs(ex.z) + Mathf.Abs(ez.z));
            var region = new Bounds(center, aabb * 2f);
            foreach (var r in room.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || !r.enabled || !r.bounds.Intersects(region))
                    continue;
                for (Transform t = r.transform; t != null && t != room.transform; t = t.parent)
                {
                    string nm = t.name.ToLowerInvariant();
                    foreach (var w in DecorWords)
                        if (nm.Contains(w))
                            return true;
                    if (nm.Contains("door") && !nm.Contains("doorfill"))
                        return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// 高低差の上・坂の前に生えた草木を片付ける（層の飾りは高低差より後に生えるので、数秒見張る）。
    /// 木と茂みは段の周り 1.5m まで、草は段の中だけ。
    /// </summary>
    public sealed class RoomTerrainFoliageGuard : MonoBehaviour
    {
        public Vector3 Size;
        float _until;
        float _next;
        static readonly string[] Big = { "tree", "bush" };

        void OnEnable() { _until = Time.time + 6f; _next = 0f; }

        void Update()
        {
            if (Time.time > _until) { enabled = false; return; }
            if (Time.time < _next) return;
            _next = Time.time + 0.5f;
            var room = GetComponentInParent<DungeonModule>();
            if (room == null) return;
            foreach (var r in room.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || r.transform.IsChildOf(transform)) continue;
                bool nature = false;
                for (Transform t = r.transform; t != null && t != room.transform; t = t.parent)
                    if (t.name == "Nature" || t.name.StartsWith("N_")) { nature = true; break; }
                if (!nature) continue;
                string nm = r.name.ToLowerInvariant();
                bool big = false;
                foreach (var w in Big) if (nm.Contains(w)) { big = true; break; }
                float margin = big ? 1.5f : 0f;
                Vector3 lp = transform.InverseTransformPoint(r.bounds.center);
                if (Mathf.Abs(lp.x) > Size.x * 0.5f + margin || lp.z < -margin || lp.z > Size.z + margin)
                    continue;
                if (!big && lp.y > Size.y + 0.6f)
                    continue;
                r.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>高低差を置いた（置かないと決めた）部屋の印。二度置かない。</summary>
    public sealed class RoomTerrainMark : MonoBehaviour { }
}
