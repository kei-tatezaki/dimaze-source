using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// 1 層ぶんの「実際に立てる床」をセル単位で持つ占有グリッド。
    ///
    /// ■ なぜ要るのか
    /// これまで敵スポーンもミニマップも「床 Renderer のワールド AABB」を部屋の形として扱っていた。
    /// AABB は必ず軸平行の直方体なので、
    ///   ・六角部屋 (Floor_Hex) / 洞窟 (Cave_Floor) / リング状のボス部屋 (Floor_Ring_*)
    ///   ・L 字部屋、傾斜通路、非 90 度で配置されたモジュール
    /// では「実際には床が無いのに AABB には含まれる」領域が大量に出る。
    /// その結果、
    ///   ・敵がその領域に湧いて、壁の中／マップの外に立つ
    ///   ・ミニマップが部屋の形とまったく違う四角の集合になる
    /// という 2 つの症状が同じ原因から出ていた。
    ///
    /// ■ 形の出どころ
    /// ベイク済み NavMesh（<see cref="NavMesh.CalculateTriangulation"/>）を XZ に落として
    /// ラスタライズする。NavMesh は <see cref="DungeonNavMeshBakeMask"/> によって
    /// 「床メッシュの上」だけに絞り込まれているので、これがそのまま
    /// 「歩ける床の正確な形」になる。AABB と違い、穴・凹み・斜辺がそのまま出る。
    ///
    /// ■ 使い方
    /// NavMesh ベイク直後（その層がアクティブなうち）に <see cref="Build"/> し、
    /// <see cref="DungeonFloorGridService"/> に登録する。以降、
    ///   ・敵スポーン: <see cref="TrySampleSpawnPosition"/> / <see cref="TryGetNearestWalkable"/>
    ///   ・ミニマップ: <see cref="IsWalkable(int,int)"/> / <see cref="ModuleAt(int,int)"/>
    /// が同じ 1 つの真実を参照する。
    /// </summary>
    public sealed class DungeonFloorGrid
    {
        const byte FlagWalkable = 1 << 0;
        const byte FlagConnector = 1 << 1;

        /// <summary>セル数の上限。超えるときはセルサイズを自動的に粗くする。</summary>
        const int DefaultMaxCells = 1_600_000;

        /// <summary>床の外周から数えたセル距離の上限（チャンファー変換の飽和値）。</summary>
        const byte MaxEdgeDistance = 60;

        public float CellSize { get; private set; }
        public float MinX { get; private set; }
        public float MinZ { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        /// <summary>歩けるセルが 1 つでもあるか。false ならこのグリッドは使わない。</summary>
        public bool HasWalkable { get; private set; }

        readonly byte[] _flags;
        readonly byte[] _edgeDistance;
        readonly short[] _module;
        readonly float[] _height;

        /// <summary>モジュール index → そのモジュールに属する歩行可能セルの index 一覧。</summary>
        readonly List<int>[] _cellsByModule;

        DungeonFloorGrid(float cellSize, float minX, float minZ, int width, int height, int moduleCount)
        {
            CellSize = cellSize;
            MinX = minX;
            MinZ = minZ;
            Width = width;
            Height = height;

            int total = width * height;
            _flags = new byte[total];
            _edgeDistance = new byte[total];
            _module = new short[total];
            _height = new float[total];
            for (int i = 0; i < total; i++)
                _module[i] = -1;

            _cellsByModule = new List<int>[Mathf.Max(1, moduleCount)];
        }

        // ──────────────────────────────────────────────────────────
        //  構築
        // ──────────────────────────────────────────────────────────

        /// <summary>
        /// 層の全モジュールから占有グリッドを作る。
        /// NavMesh ベイク済み・その層がアクティブな状態で呼ぶこと
        /// （<see cref="NavMesh.CalculateTriangulation"/> は現在ロード中の NavMesh しか返さない）。
        /// </summary>
        public static DungeonFloorGrid Build(
            IReadOnlyList<DungeonModule> modules,
            float cellSize = 0.4f,
            int maxCells = DefaultMaxCells)
        {
            if (modules == null || modules.Count == 0)
                return null;

            if (!TryComputeExtent(modules, out float minX, out float maxX, out float minZ, out float maxZ))
                return null;

            const float margin = 2f;
            minX -= margin;
            maxX += margin;
            minZ -= margin;
            maxZ += margin;

            float sizeX = Mathf.Max(maxX - minX, 1f);
            float sizeZ = Mathf.Max(maxZ - minZ, 1f);

            float cell = Mathf.Max(0.1f, cellSize);
            // 巨大な層でメモリを食い潰さないよう、セル数が上限を超えたら粗くする。
            while ((sizeX / cell + 1f) * (sizeZ / cell + 1f) > maxCells)
                cell *= 1.25f;

            int width = Mathf.Max(1, Mathf.CeilToInt(sizeX / cell));
            int height = Mathf.Max(1, Mathf.CeilToInt(sizeZ / cell));

            var grid = new DungeonFloorGrid(cell, minX, minZ, width, height, modules.Count);
            grid.RasterizeNavMesh();
            if (!grid.HasWalkable)
                return null;

            grid.ComputeEdgeDistance();
            grid.AssignModules(modules);
            return grid;
        }

        /// <summary>床 Renderer の AABB からグリッドの外接範囲を求める（形ではなく範囲だけに使う）。</summary>
        static bool TryComputeExtent(
            IReadOnlyList<DungeonModule> modules,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ)
        {
            minX = float.MaxValue;
            maxX = float.MinValue;
            minZ = float.MaxValue;
            maxZ = float.MinValue;
            bool any = false;

            var floors = new List<Bounds>(16);
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                if (module.CollectFloorFootprints(floors) > 0)
                {
                    for (int f = 0; f < floors.Count; f++)
                    {
                        Encapsulate(floors[f], ref minX, ref maxX, ref minZ, ref maxZ);
                        any = true;
                    }
                }
                else
                {
                    Encapsulate(module.WorldBounds(), ref minX, ref maxX, ref minZ, ref maxZ);
                    any = true;
                }
            }

            return any;
        }

        static void Encapsulate(Bounds b, ref float minX, ref float maxX, ref float minZ, ref float maxZ)
        {
            minX = Mathf.Min(minX, b.min.x);
            maxX = Mathf.Max(maxX, b.max.x);
            minZ = Mathf.Min(minZ, b.min.z);
            maxZ = Mathf.Max(maxZ, b.max.z);
        }

        /// <summary>
        /// NavMesh の三角形を XZ 平面へ投影してセルを塗る。
        /// これがミニマップの形と敵の立てる場所、両方の唯一の出どころ。
        /// </summary>
        void RasterizeNavMesh()
        {
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            Vector3[] verts = tri.vertices;
            int[] indices = tri.indices;
            if (verts == null || indices == null || indices.Length < 3)
                return;

            float maxX = MinX + Width * CellSize;
            float maxZ = MinZ + Height * CellSize;

            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                Vector3 a = verts[indices[t]];
                Vector3 b = verts[indices[t + 1]];
                Vector3 c = verts[indices[t + 2]];

                float triMinX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                float triMaxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                float triMinZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
                float triMaxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));

                // グリッド範囲外（＝別の層や別シーンの NavMesh）は捨てる。
                if (triMaxX < MinX || triMinX > maxX || triMaxZ < MinZ || triMinZ > maxZ)
                    continue;

                int x0 = Mathf.Clamp(Mathf.FloorToInt((triMinX - MinX) / CellSize), 0, Width - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt((triMaxX - MinX) / CellSize), 0, Width - 1);
                int z0 = Mathf.Clamp(Mathf.FloorToInt((triMinZ - MinZ) / CellSize), 0, Height - 1);
                int z1 = Mathf.Clamp(Mathf.CeilToInt((triMaxZ - MinZ) / CellSize), 0, Height - 1);

                // 面積が潰れた三角形（縮退）は塗ると太くなるだけなので飛ばす。
                float denom = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                if (Mathf.Abs(denom) < 1e-7f)
                    continue;

                float invDenom = 1f / denom;

                for (int z = z0; z <= z1; z++)
                {
                    float wz = MinZ + (z + 0.5f) * CellSize;
                    for (int x = x0; x <= x1; x++)
                    {
                        float wx = MinX + (x + 0.5f) * CellSize;

                        float u = ((b.z - c.z) * (wx - c.x) + (c.x - b.x) * (wz - c.z)) * invDenom;
                        if (u < -1e-4f || u > 1f + 1e-4f)
                            continue;

                        float v = ((c.z - a.z) * (wx - c.x) + (a.x - c.x) * (wz - c.z)) * invDenom;
                        if (v < -1e-4f)
                            continue;

                        float w = 1f - u - v;
                        if (w < -1e-4f)
                            continue;

                        int index = z * Width + x;
                        float y = u * a.y + v * b.y + w * c.y;

                        // 立体交差（下の階の通路が重なる）では上側を採用する。
                        if ((_flags[index] & FlagWalkable) != 0 && _height[index] >= y)
                            continue;

                        _flags[index] |= FlagWalkable;
                        _height[index] = y;
                        HasWalkable = true;
                    }
                }
            }
        }

        /// <summary>
        /// 各セルの「床の外周からのセル距離」を 2 パスのチャンファー変換で求める。
        /// 敵を壁際ぎりぎりに出さないための余白判定に使う。
        /// </summary>
        void ComputeEdgeDistance()
        {
            int total = Width * Height;
            for (int i = 0; i < total; i++)
                _edgeDistance[i] = (_flags[i] & FlagWalkable) != 0 ? MaxEdgeDistance : (byte)0;

            // 前方走査（左下→右上）
            for (int z = 0; z < Height; z++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = z * Width + x;
                    if (_edgeDistance[i] == 0)
                        continue;

                    int best = _edgeDistance[i];
                    best = Mathf.Min(best, Neighbor(x - 1, z) + 1);
                    best = Mathf.Min(best, Neighbor(x, z - 1) + 1);
                    best = Mathf.Min(best, Neighbor(x - 1, z - 1) + 1);
                    best = Mathf.Min(best, Neighbor(x + 1, z - 1) + 1);
                    _edgeDistance[i] = (byte)Mathf.Clamp(best, 0, MaxEdgeDistance);
                }
            }

            // 後方走査（右上→左下）
            for (int z = Height - 1; z >= 0; z--)
            {
                for (int x = Width - 1; x >= 0; x--)
                {
                    int i = z * Width + x;
                    if (_edgeDistance[i] == 0)
                        continue;

                    int best = _edgeDistance[i];
                    best = Mathf.Min(best, Neighbor(x + 1, z) + 1);
                    best = Mathf.Min(best, Neighbor(x, z + 1) + 1);
                    best = Mathf.Min(best, Neighbor(x + 1, z + 1) + 1);
                    best = Mathf.Min(best, Neighbor(x - 1, z + 1) + 1);
                    _edgeDistance[i] = (byte)Mathf.Clamp(best, 0, MaxEdgeDistance);
                }
            }
        }

        /// <summary>範囲外は「床の外」として距離 0 扱い。これで層の外周も壁として効く。</summary>
        int Neighbor(int x, int z)
        {
            if (x < 0 || z < 0 || x >= Width || z >= Height)
                return 0;

            return _edgeDistance[z * Width + x];
        }

        /// <summary>
        /// 各セルをどのモジュールのものとして扱うか決める。
        /// 床 AABB が重なっているときは「AABB の縁から最も内側に入っている」モジュールを勝たせる。
        /// AABB は形としては使わないが、所属の判定にはこれで十分で速い。
        /// </summary>
        void AssignModules(IReadOnlyList<DungeonModule> modules)
        {
            var scores = new float[Width * Height];
            for (int i = 0; i < scores.Length; i++)
                scores[i] = float.NegativeInfinity;

            var renderers = new List<Renderer>(64);
            var footprints = new List<(Bounds bounds, bool connector)>(16);

            for (int m = 0; m < modules.Count; m++)
            {
                DungeonModule module = modules[m];
                if (module == null)
                    continue;

                renderers.Clear();
                module.GetComponentsInChildren(true, renderers);
                CollectAssignFootprints(module, renderers, footprints);

                for (int r = 0; r < footprints.Count; r++)
                {
                    Bounds b = footprints[r].bounds;
                    bool connector = footprints[r].connector;

                    // AABB の縁ちょうどのセルを取りこぼさないよう少しだけ広げる。
                    const float pad = 0.3f;
                    int x0 = Mathf.Clamp(Mathf.FloorToInt((b.min.x - pad - MinX) / CellSize), 0, Width - 1);
                    int x1 = Mathf.Clamp(Mathf.CeilToInt((b.max.x + pad - MinX) / CellSize), 0, Width - 1);
                    int z0 = Mathf.Clamp(Mathf.FloorToInt((b.min.z - pad - MinZ) / CellSize), 0, Height - 1);
                    int z1 = Mathf.Clamp(Mathf.CeilToInt((b.max.z + pad - MinZ) / CellSize), 0, Height - 1);

                    for (int z = z0; z <= z1; z++)
                    {
                        float wz = MinZ + (z + 0.5f) * CellSize;
                        for (int x = x0; x <= x1; x++)
                        {
                            int index = z * Width + x;
                            if ((_flags[index] & FlagWalkable) == 0)
                                continue;

                            // 床の高さが AABB とかけ離れているセルは別の階のもの。奪わない。
                            float y = _height[index];
                            if (y < b.min.y - 3f || y > b.max.y + 3f)
                                continue;

                            float wx = MinX + (x + 0.5f) * CellSize;
                            float inset = Mathf.Min(
                                Mathf.Min(wx - b.min.x, b.max.x - wx),
                                Mathf.Min(wz - b.min.z, b.max.z - wz));

                            if (inset <= scores[index])
                                continue;

                            scores[index] = inset;
                            _module[index] = (short)m;
                            if (connector)
                                _flags[index] |= FlagConnector;
                            else
                                _flags[index] &= unchecked((byte)~FlagConnector);
                        }
                    }
                }
            }

            FloodFillUnassigned();

            for (int m = 0; m < _cellsByModule.Length; m++)
                _cellsByModule[m] = null;

            int total = Width * Height;
            for (int i = 0; i < total; i++)
            {
                if ((_flags[i] & FlagWalkable) == 0)
                    continue;

                short m = _module[i];
                if (m < 0 || m >= _cellsByModule.Length)
                    continue;

                (_cellsByModule[m] ??= new List<int>(256)).Add(i);
            }
        }

        /// <summary>
        /// セルの所属判定に使う AABB を集める。
        ///
        /// 通常は床メッシュ（名前に floor を含む）だけを使う。
        /// 固定ボス層の円形ボス部屋（BossRoom_Circular）は床・壁・トリムが 1 枚の Geometry に
        /// 焼き込まれていて床名のメッシュが無いので、そのままだと 1 セルも持てず、
        /// <see cref="FloodFillUnassigned"/> で隣の開始部屋に吸収されてしまう
        /// （＝ミニマップ上はボス部屋が開始部屋の一部として扱われ、探索状態も共有される）。
        /// 床名のメッシュが 1 枚も無いモジュールに限り、MeshRenderer 全体の AABB で代用する。
        /// 高さの近いセルしか奪わない条件は呼び出し側で共通にかかる。
        /// </summary>
        static void CollectAssignFootprints(
            DungeonModule module,
            List<Renderer> renderers,
            List<(Bounds bounds, bool connector)> outFootprints)
        {
            outFootprints.Clear();

            for (int r = 0; r < renderers.Count; r++)
            {
                Renderer renderer = renderers[r];
                if (renderer == null || !DungeonModule.IsFloorRenderer(renderer))
                    continue;

                Bounds b = renderer.bounds;
                if (b.size.x <= 0.01f || b.size.z <= 0.01f)
                    continue;

                outFootprints.Add((b, IsConnectorFloor(renderer, module.transform)));
            }

            if (outFootprints.Count > 0)
                return;

            // 床名のメッシュが無い手置き部屋。パーティクルは再生前だと原点に 0 サイズで居るので除外する。
            bool any = false;
            Bounds combined = default;
            for (int r = 0; r < renderers.Count; r++)
            {
                if (renderers[r] is not MeshRenderer meshRenderer)
                    continue;

                Bounds b = meshRenderer.bounds;
                if (b.size.x <= 0.01f || b.size.z <= 0.01f)
                    continue;

                if (!any)
                {
                    combined = b;
                    any = true;
                }
                else
                {
                    combined.Encapsulate(b);
                }
            }

            if (any)
                outFootprints.Add((combined, false));
        }

        /// <summary>
        /// どのモジュールの床 AABB にも入らなかった歩行可能セル（モジュール間の接続部など）を、
        /// 最も近い確定セルのモジュールへ多点同時 BFS で吸収する。
        /// これをやらないとミニマップに「所属不明の穴」が空き、部屋の輪郭が途切れて見える。
        /// </summary>
        void FloodFillUnassigned()
        {
            int total = Width * Height;
            var queue = new Queue<int>(1024);

            for (int i = 0; i < total; i++)
            {
                if ((_flags[i] & FlagWalkable) != 0 && _module[i] >= 0)
                    queue.Enqueue(i);
            }

            if (queue.Count == 0)
                return;

            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                short m = _module[index];
                int x = index % Width;
                int z = index / Width;

                TrySpread(x - 1, z, m, queue);
                TrySpread(x + 1, z, m, queue);
                TrySpread(x, z - 1, m, queue);
                TrySpread(x, z + 1, m, queue);
            }
        }

        void TrySpread(int x, int z, short module, Queue<int> queue)
        {
            if (x < 0 || z < 0 || x >= Width || z >= Height)
                return;

            int index = z * Width + x;
            if ((_flags[index] & FlagWalkable) == 0 || _module[index] >= 0)
                return;

            _module[index] = module;
            // 接続部として扱う。敵の抽選では既定で避ける対象になる。
            _flags[index] |= FlagConnector;
            queue.Enqueue(index);
        }

        static bool IsConnectorFloor(Renderer renderer, Transform moduleRoot)
        {
            for (Transform t = renderer.transform; t != null; t = t.parent)
            {
                string n = t.name;
                if (!string.IsNullOrEmpty(n)
                    && (n.IndexOf("tunnel", System.StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("connector", System.StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("socket", System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }

                if (t == moduleRoot)
                    break;
            }

            return false;
        }

        // ──────────────────────────────────────────────────────────
        //  参照
        // ──────────────────────────────────────────────────────────

        public bool InRange(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Height;

        public bool IsWalkable(int x, int z) =>
            InRange(x, z) && (_flags[z * Width + x] & FlagWalkable) != 0;

        public bool IsConnector(int x, int z) =>
            InRange(x, z) && (_flags[z * Width + x] & FlagConnector) != 0;

        /// <summary>そのセルが属するモジュール index。未確定は -1（モジュール間の接続部など）。</summary>
        public short ModuleAt(int x, int z) => InRange(x, z) ? _module[z * Width + x] : (short)-1;

        public float HeightAt(int x, int z) => InRange(x, z) ? _height[z * Width + x] : 0f;

        /// <summary>床の外周からのセル距離。0 は床の外。</summary>
        public byte EdgeDistanceAt(int x, int z) => InRange(x, z) ? _edgeDistance[z * Width + x] : (byte)0;

        public int CellX(float worldX) => Mathf.FloorToInt((worldX - MinX) / CellSize);

        public int CellZ(float worldZ) => Mathf.FloorToInt((worldZ - MinZ) / CellSize);

        public Vector3 CellCenter(int x, int z) =>
            new(MinX + (x + 0.5f) * CellSize, HeightAt(x, z), MinZ + (z + 0.5f) * CellSize);

        Vector3 CellCenter(int index) => CellCenter(index % Width, index / Width);

        public bool IsWalkableWorld(Vector3 worldPosition) =>
            IsWalkable(CellX(worldPosition.x), CellZ(worldPosition.z));

        public short ModuleIndexAtWorld(Vector3 worldPosition) =>
            ModuleAt(CellX(worldPosition.x), CellZ(worldPosition.z));

        /// <summary>そのモジュールに属する歩行可能セルの数。0 なら敵を置ける場所が無い。</summary>
        public int WalkableCellCount(int moduleIndex)
        {
            if (moduleIndex < 0 || moduleIndex >= _cellsByModule.Length)
                return 0;

            List<int> cells = _cellsByModule[moduleIndex];
            return cells?.Count ?? 0;
        }

        // ──────────────────────────────────────────────────────────
        //  スポーン用の問い合わせ
        // ──────────────────────────────────────────────────────────

        /// <summary>
        /// 指定モジュールの床の上から 1 点選ぶ。
        /// ここが返す座標は定義上かならず NavMesh の上・その部屋の中なので、
        /// 呼び出し側で広い半径の吸着をやり直す必要はない。
        /// </summary>
        /// <param name="moduleIndex">対象モジュール。</param>
        /// <param name="minWallClearance">壁からの最低距離(m)。確保できないときは自動的に緩める。</param>
        /// <param name="avoid">既存スポーン点。<paramref name="minSeparation"/> 以内は避ける。</param>
        /// <param name="minSeparation">敵同士の最低間隔(m)。</param>
        /// <param name="allowConnector">true で接続トンネル上のセルも許可する。</param>
        public bool TrySampleSpawnPosition(
            int moduleIndex,
            float minWallClearance,
            IReadOnlyList<Vector3> avoid,
            float minSeparation,
            out Vector3 result,
            bool allowConnector = false)
        {
            result = default;
            if (moduleIndex < 0 || moduleIndex >= _cellsByModule.Length)
                return false;

            List<int> cells = _cellsByModule[moduleIndex];
            if (cells == null || cells.Count == 0)
                return false;

            // 条件を段階的に緩める。壁からの余白 → 敵同士の間隔 → 接続部の許可、の順に諦める。
            for (int pass = 0; pass < 4; pass++)
            {
                float clearance = minWallClearance * (1f - pass * 0.3f);
                int requiredEdge = Mathf.Max(1, Mathf.CeilToInt(clearance / CellSize));
                float separation = pass < 2 ? minSeparation : 0f;
                bool connectorOk = allowConnector || pass >= 3;

                int attempts = Mathf.Min(64, cells.Count * 2);
                for (int a = 0; a < attempts; a++)
                {
                    int index = cells[Random.Range(0, cells.Count)];
                    if (_edgeDistance[index] < requiredEdge)
                        continue;

                    if (!connectorOk && (_flags[index] & FlagConnector) != 0)
                        continue;

                    Vector3 candidate = CellCenter(index);
                    if (separation > 0f && IsTooClose(avoid, candidate, separation))
                        continue;

                    result = candidate;
                    return true;
                }
            }

            return false;
        }

        static bool IsTooClose(IReadOnlyList<Vector3> avoid, Vector3 candidate, float minSeparation)
        {
            if (avoid == null)
                return false;

            float sqr = minSeparation * minSeparation;
            for (int i = 0; i < avoid.Count; i++)
            {
                Vector3 d = avoid[i] - candidate;
                d.y = 0f;
                if (d.sqrMagnitude < sqr)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 指定座標にいちばん近い歩行可能セルを返す。
        /// <paramref name="requiredModule"/> を指定すると、そのモジュールの床の上だけを探す
        /// （＝どれだけ探しても隣の部屋へは出ない）。
        /// </summary>
        public bool TryGetNearestWalkable(
            Vector3 desired,
            float maxRadiusMeters,
            int requiredModule,
            out Vector3 result)
        {
            result = desired;

            int cx = CellX(desired.x);
            int cz = CellZ(desired.z);
            int maxRing = Mathf.Max(1, Mathf.CeilToInt(maxRadiusMeters / CellSize));

            for (int ring = 0; ring <= maxRing; ring++)
            {
                bool found = false;
                float bestSqr = float.MaxValue;
                Vector3 best = desired;

                // リング上のセルだけを見る。近い順に外へ広がる。
                for (int dz = -ring; dz <= ring; dz++)
                {
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (ring > 0 && Mathf.Abs(dx) != ring && Mathf.Abs(dz) != ring)
                            continue;

                        int x = cx + dx;
                        int z = cz + dz;
                        if (!IsWalkable(x, z))
                            continue;

                        if (requiredModule >= 0 && ModuleAt(x, z) != requiredModule)
                            continue;

                        Vector3 c = CellCenter(x, z);
                        float sqr = (c.x - desired.x) * (c.x - desired.x) + (c.z - desired.z) * (c.z - desired.z);
                        if (sqr >= bestSqr)
                            continue;

                        bestSqr = sqr;
                        best = c;
                        found = true;
                    }
                }

                if (!found)
                    continue;

                result = best;
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// 層 depth → <see cref="DungeonFloorGrid"/> の置き場。
    /// 生成側（DungeonRunController）が登録し、敵スポーンとミニマップが読む。
    /// </summary>
    public static class DungeonFloorGridService
    {
        sealed class Entry
        {
            public DungeonFloorGrid Grid;
            public IReadOnlyList<DungeonModule> Modules;
        }

        static readonly Dictionary<int, Entry> Entries = new();

        // エディタで「ドメインの再読み込みなし」で再生し直すと、前の再生の層のグリッドが残っていた（2026-11-13 見回り）
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Entries.Clear();

        public static void Register(int depth, DungeonFloorGrid grid, IReadOnlyList<DungeonModule> modules)
        {
            if (grid == null)
            {
                Entries.Remove(depth);
                return;
            }

            Entries[depth] = new Entry { Grid = grid, Modules = modules };
        }

        public static DungeonFloorGrid Get(int depth) =>
            Entries.TryGetValue(depth, out Entry entry) ? entry.Grid : null;

        /// <summary>
        /// 2 点が同じモジュール（部屋）の上か（2026-10-22 ウィザードの転移先を同じ部屋に限る）。
        /// どの層のグリッドにも <paramref name="a"/> が載っていなければ判断できないので true（制限しない）。
        /// </summary>
        public static bool IsSameModuleOrUnknown(Vector3 a, Vector3 b)
        {
            foreach (var kv in Entries)
            {
                DungeonFloorGrid g = kv.Value.Grid;
                if (g == null) continue;
                int ax = g.CellX(a.x), az = g.CellZ(a.z);
                if (!g.InRange(ax, az)) continue;
                short ma = g.ModuleAt(ax, az);
                if (ma < 0) continue;
                if (Mathf.Abs(g.CellCenter(ax, az).y - a.y) > 3f) continue;   // 別の層のグリッド（高さ違い）
                int bx = g.CellX(b.x), bz = g.CellZ(b.z);
                if (!g.InRange(bx, bz)) return false;
                return g.ModuleAt(bx, bz) == ma;
            }
            return true;
        }

        /// <summary>
        /// グリッド構築時に渡したモジュール列における index を引く。
        /// グリッドのセルが持つモジュール index はこの列に対するもの。
        /// </summary>
        public static int GetModuleIndex(int depth, DungeonModule module)
        {
            if (module == null || !Entries.TryGetValue(depth, out Entry entry) || entry.Modules == null)
                return -1;

            for (int i = 0; i < entry.Modules.Count; i++)
            {
                if (ReferenceEquals(entry.Modules[i], module))
                    return i;
            }

            return -1;
        }

        public static void Clear(int depth) => Entries.Remove(depth);

        public static void ClearAll() => Entries.Clear();
    }
}
