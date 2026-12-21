using System.Collections.Generic;
using DungeonGen;
using UnityEngine;

/// <summary>
/// 配置済み <see cref="DungeonModule"/> からトップダウン minimap 用 Texture2D を生成する。
/// </summary>
public static class DungeonMinimapTextureBuilder
{
    public struct MapMarker
    {
        public Vector3 worldPosition;
        public Color color;
        public float radiusMeters;
    }

    public sealed class MapSnapshot
    {
        public Texture2D Texture;
        public float MinX;
        public float MinZ;
        public float SizeX;
        public float SizeZ;

        public Vector2 WorldToNormalized(Vector3 worldPos)
        {
            float u = SizeX > 1e-4f ? (worldPos.x - MinX) / SizeX : 0.5f;
            float v = SizeZ > 1e-4f ? (worldPos.z - MinZ) / SizeZ : 0.5f;
            return new Vector2(Mathf.Clamp01(u), Mathf.Clamp01(v));
        }

        public Vector2 WorldToNormalizedUnclamped(Vector3 worldPos)
        {
            float u = SizeX > 1e-4f ? (worldPos.x - MinX) / SizeX : 0.5f;
            float v = SizeZ > 1e-4f ? (worldPos.z - MinZ) / SizeZ : 0.5f;
            return new Vector2(u, v);
        }

        /// <summary>
        /// ミニマップに映す UV 矩形を求める。
        ///
        /// <paramref name="viewportAspect"/>（表示枠の 横/縦）を渡すこと。
        /// これを 1 と決め打ちすると、正方形でない枠に正方形の UV を貼ることになり、
        /// 地図が枠の縦横比ぶんだけ引き伸ばされる（実測で横に約 1.16 倍歪んでいた）。
        /// 枠の縦横比に合わせて UV 側を横長／縦長にすることで、
        /// 1m あたりのピクセル数が縦横で等しくなる。
        /// </summary>
        public Rect ComputeViewportRect(
            Vector3 focusWorldPos,
            float viewRadiusMeters,
            float viewportAspect,
            float minViewFraction = 0.05f)
        {
            Vector2 center = WorldToNormalizedUnclamped(focusWorldPos);
            float minFraction = Mathf.Clamp(minViewFraction, 0.01f, 1f);
            float aspect = viewportAspect > 1e-4f ? viewportAspect : 1f;

            // 縦を基準に決めて、横は枠の縦横比とワールド範囲の比から導く。
            float viewH = (viewRadiusMeters * 2f) / Mathf.Max(SizeZ, 1e-4f);
            float viewW = viewH * aspect * (Mathf.Max(SizeZ, 1e-4f) / Mathf.Max(SizeX, 1e-4f));

            // どちらかが 1 を超えたら、比を保ったまま収まるところまで縮める。
            float over = Mathf.Max(viewW, viewH);
            if (over > 1f)
            {
                viewW /= over;
                viewH /= over;
            }

            float under = Mathf.Min(viewW, viewH);
            if (under < minFraction)
            {
                float scale = minFraction / Mathf.Max(under, 1e-6f);
                viewW = Mathf.Min(1f, viewW * scale);
                viewH = Mathf.Min(1f, viewH * scale);
            }

            float u0 = Mathf.Clamp(center.x - viewW * 0.5f, 0f, Mathf.Max(0f, 1f - viewW));
            float v0 = Mathf.Clamp(center.y - viewH * 0.5f, 0f, Mathf.Max(0f, 1f - viewH));
            return new Rect(u0, v0, viewW, viewH);
        }
    }

    // 配色は UiTheme（真鍮と墨）に合わせた暖色の灰。かつての紺は HUD の中で地図だけ浮いていた。
    static readonly Color BackgroundColor = new(0.055f, 0.045f, 0.036f, 1f);
    static readonly Color UnexploredEdgeColor = new(0.16f, 0.13f, 0.10f, 1f);
    static readonly Color UnexploredSilhouetteColor = new(0.29f, 0.25f, 0.19f, 1f);

    /// <summary>探索済みの部屋の輪郭色。床色より暗くして 1 本の線として読ませる。</summary>
    static readonly Color RoomOutlineColor = new(0.10f, 0.08f, 0.06f, 1f);

    /// <summary>
    /// 部屋と部屋をつなぐ通路の床色。部屋よりはっきり明るくして「線」として読ませる。
    /// 部屋と同じ色で塗ると、地図の縮尺では通路が部屋の縁の一部にしか見えない。
    /// </summary>
    static readonly Color ConnectorFloorColor = new(0.66f, 0.57f, 0.42f, 1f);

    /// <summary>
    /// 通路を左右にどれだけ太らせるか(m)。
    /// 通路の実寸は 4m 前後しかなく、この層（実測 47m x 142m）を 256px に落とすと 6px 強にしかならない。
    /// そこへ外周 1px の輪郭が両側から入ると芯が 4px まで痩せ、縮小表示で線が切れて見える。
    /// 下駄を履かせたうえで通路には輪郭を描かないことで、部屋から部屋へ 1 本の線として通す。
    /// </summary>
    const float ConnectorWidenMeters = 0.7f;

    /// <summary>
    /// 壁際の小物が開けた欠けを埋める半径(m)。
    ///
    /// 床に立っているだけの小物（かがり火・レバーの台座・扉）は床メッシュではないので
    /// NotWalkable になり、その足元の NavMesh が抜ける。さらに NavMesh は agentRadius(0.5m)
    /// ぶん内側に削られるため、φ0.9m のかがり火が φ1.9m の穴として地図に出る。
    /// 地図に欲しいのは部屋の形と通路だけなので、この程度の欠けはモルフォロジーの
    /// クロージング（膨張 → 収縮）で閉じてしまう。
    /// 通路（幅 4m）や出入口はこの半径では塞がらない。
    /// </summary>
    const float PropNotchCloseMeters = 1.1f;

    /// <summary>通り抜けられる出入口。</summary>
    static readonly Color OpenDoorColor = new(0.92f, 0.87f, 0.77f, 1f);

    /// <summary>鍵付きの扉。</summary>
    static readonly Color LockedDoorColor = new(0.94f, 0.78f, 0.31f, 1f);

    /// <summary>封鎖された行き止まり。</summary>
    static readonly Color SealedDoorColor = new(0.50f, 0.25f, 0.20f, 1f);

    public static MapSnapshot Build(
        IReadOnlyList<DungeonModule> modules,
        int textureSize,
        IReadOnlyList<MapMarker> markers = null,
        int depth = 0,
        ICollection<string> exploredModuleKeys = null,
        DungeonFloorGrid floorGrid = null)
    {
        if (modules == null || modules.Count == 0 || textureSize < 8)
            return null;

        if (!TryComputeWorldBounds(modules, out float minX, out float maxX, out float minZ, out float maxZ))
            return null;

        const float margin = 6f;
        minX -= margin;
        maxX += margin;
        minZ -= margin;
        maxZ += margin;

        // ■ 正方形テクスチャに X と Z を別々に正規化してはいけない
        // 以前は sizeX と sizeZ をそれぞれ 0..1 に潰して正方形テクスチャへ描いていた。
        // この層は実測 47m x 142m なので、地図は縦方向に 3 倍潰れて描かれており、
        // 正方形の部屋が細長い長方形になっていた。
        // テクスチャの縦横比をワールドの縦横比に合わせることで、
        // 1m あたりのピクセル数が縦横で等しくなる（＝形が保たれる）。
        float sizeX = Mathf.Max(maxX - minX, 1f);
        float sizeZ = Mathf.Max(maxZ - minZ, 1f);

        int texWidth, texHeight;
        if (sizeX >= sizeZ)
        {
            texWidth = textureSize;
            texHeight = Mathf.Clamp(Mathf.RoundToInt(textureSize * (sizeZ / sizeX)), 8, textureSize);
        }
        else
        {
            texHeight = textureSize;
            texWidth = Mathf.Clamp(Mathf.RoundToInt(textureSize * (sizeX / sizeZ)), 8, textureSize);
        }

        var texture = new Texture2D(texWidth, texHeight, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "DungeonMinimap",
        };

        Color32[] pixels = new Color32[texWidth * texHeight];
        Color32 bg = BackgroundColor;
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = bg;

        if (UseFloorMeshes && DrawFromFloorMeshes(
                pixels, texWidth, texHeight, modules, depth, exploredModuleKeys, minX, minZ, sizeX, sizeZ))
        {
            // 床のメッシュから描けた（2026-11-11 本命）
        }
        else if (floorGrid != null)
        {
            DrawFromFloorGrid(
                pixels, texWidth, texHeight, floorGrid, modules, depth, exploredModuleKeys,
                minX, minZ, sizeX, sizeZ);
        }
        else
        {
            DrawFromModuleBounds(
                pixels, texWidth, texHeight, modules, depth, exploredModuleKeys, minX, minZ, sizeX, sizeZ);
        }

        DrawDoorways(pixels, texWidth, texHeight, modules, depth, exploredModuleKeys, minX, minZ, sizeX, sizeZ,
            drawOpenDoors: !UseFloorMeshes);

        texture.SetPixels32(pixels);

        if (markers != null)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                MapMarker marker = markers[i];
                if (exploredModuleKeys != null && !IsMarkerExplored(modules, depth, exploredModuleKeys, marker))
                    continue;

                DrawMarker(texture, marker, minX, minZ, sizeX, sizeZ);
            }
        }

        DrawBorder(texture, UnexploredEdgeColor);
        texture.Apply(false, false);

        return new MapSnapshot
        {
            Texture = texture,
            MinX = minX,
            MinZ = minZ,
            SizeX = sizeX,
            SizeZ = sizeZ,
        };
    }

    // ──────────────────────────────────────────────────────────
    //  床のメッシュからの描画（2026-11-11 本命）
    // ──────────────────────────────────────────────────────────

    /// <summary>
    /// ON: 地図を「床のメッシュ」から描く（2026-11-11 本人「ミニマップは基本マップをそのまま描画するんじゃなくて、床を描画する様にしよう。
    /// 繋ぎ目とかなしでね。今マップ上の小物とかがミニマップで黒く写ってて低クオリティに見える。ミニマップのマップの見た目は形を見せるだけにしたいな」）。
    ///
    /// 前の本命（ベイク済み NavMesh の床グリッド）は、床に置いた小物・柱・壁ぎわの飾りのたびに NavMesh が抜け、
    /// さらにエージェント半径ぶん削られるので、地図に黒いかじり跡が残った。部屋と部屋の間には仕切りの線も描き戻していた。
    /// ここでは各部屋の床の Renderer（<see cref="DungeonModule.IsFloorRenderer"/>）の上向きの三角形をそのまま塗る。
    /// 小物は床ではないので写らない。部屋・通路の境目にも線を引かない（外周だけ縁取る）。
    /// 失敗したとき（床が 1 枚も無い）は前の描き方に戻る。
    /// </summary>
    public static bool UseFloorMeshes = true;   // 11/11 06:16 本人「1だね」

    /// <summary>ふつうの床の色（部屋・通路・分かれ道を同じ色にする。色の差が継ぎ目に見えないように）。</summary>
    static readonly Color FloorShapeColor = new(0.47f, 0.42f, 0.34f, 1f);

    sealed class FloorTriCache
    {
        public Vector3 Pos;
        public Quaternion Rot;
        public int RendererCount;
        public float At;
        public readonly List<Vector2> Tris = new List<Vector2>(512);   // 3 点ずつ（ワールドの XZ）
    }

    static readonly Dictionary<int, FloorTriCache> s_floorTris = new Dictionary<int, FloorTriCache>();
    static readonly List<Renderer> s_rendererBuf = new List<Renderer>(256);
    static readonly List<Vector3> s_vertBuf = new List<Vector3>(4096);
    static readonly List<int> s_triBuf = new List<int>(8192);

    /// <summary>モジュールの床の上向き三角形（ワールドの XZ）。部屋は動かないので覚えておく（動いたら・30 秒たったら取り直す）。</summary>
    static List<Vector2> FloorTrianglesOf(DungeonModule module)
    {
        int id = module.GetInstanceID();
        float now = Time.realtimeSinceStartup;
        if (s_floorTris.TryGetValue(id, out FloorTriCache c)
            && c.Pos == module.transform.position && c.Rot == module.transform.rotation && now - c.At < 30f && now >= c.At)
            return c.Tris;
        if (c == null) { c = new FloorTriCache(); s_floorTris[id] = c; }
        if (s_floorTris.Count > 512) { s_floorTris.Clear(); s_floorTris[id] = c; }
        c.Tris.Clear();
        c.Pos = module.transform.position;
        c.Rot = module.transform.rotation;
        c.At = now;
        module.GetComponentsInChildren(true, s_rendererBuf);
        int count = 0;
        foreach (Renderer r in s_rendererBuf)
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                continue;
            bool isFloor = DungeonModule.IsFloorRenderer(r);
            // 氷の洞窟のトンネル（Tunnel_N_0 など）は床・壁・天井が 1 つのメッシュで、名前に floor が無い。
            // 下の方の上向きの面だけを床として拾う（拾わないと部屋と通路の間が切れて見えた）
            bool isTunnel = !isFloor && IsTunnelPiece(r.transform, module.transform);
            if (!isFloor && !isTunnel)
                continue;
            float lowY = r.bounds.min.y + 1.0f;
            var mf = r.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null || !mesh.isReadable)
            {
                // 読めないメッシュは境界の四角で代わりにする
                Bounds b = r.bounds;
                AddQuad(c.Tris, new Vector2(b.min.x, b.min.z), new Vector2(b.max.x, b.max.z));
                count++;
                continue;
            }
            Matrix4x4 m = r.transform.localToWorldMatrix;
            mesh.GetVertices(s_vertBuf);
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                mesh.GetTriangles(s_triBuf, sub);
                for (int t = 0; t + 2 < s_triBuf.Count; t += 3)
                {
                    Vector3 a = m.MultiplyPoint3x4(s_vertBuf[s_triBuf[t]]);
                    Vector3 b = m.MultiplyPoint3x4(s_vertBuf[s_triBuf[t + 1]]);
                    Vector3 d = m.MultiplyPoint3x4(s_vertBuf[s_triBuf[t + 2]]);
                    Vector3 n = Vector3.Cross(b - a, d - a);
                    float len = n.magnitude;
                    if (len < 1e-6f || Mathf.Abs(n.y) / len < 0.6f) continue;   // 床の面だけ（側面・縁は塗らない）
                    if (isTunnel && (n.y < 0f || (a.y + b.y + d.y) / 3f > lowY)) continue;   // トンネルは足元の上向きの面だけ
                    c.Tris.Add(new Vector2(a.x, a.z));
                    c.Tris.Add(new Vector2(b.x, b.z));
                    c.Tris.Add(new Vector2(d.x, d.z));
                }
            }
            count++;
        }
        c.RendererCount = count;
        return c.Tris;
    }

    static bool IsTunnelPiece(Transform t, Transform moduleRoot)
    {
        for (; t != null && t != moduleRoot; t = t.parent)
        {
            string n = t.name;
            if (n.IndexOf("tunnel", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("connector", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    static void AddQuad(List<Vector2> tris, Vector2 min, Vector2 max)
    {
        tris.Add(min); tris.Add(new Vector2(max.x, min.y)); tris.Add(max);
        tris.Add(min); tris.Add(max); tris.Add(new Vector2(min.x, max.y));
    }

    static bool DrawFromFloorMeshes(
        Color32[] pixels,
        int texWidth,
        int texHeight,
        IReadOnlyList<DungeonModule> modules,
        int depth,
        ICollection<string> exploredModuleKeys,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ)
    {
        var mask = new byte[texWidth * texHeight];
        var pixelModule = new short[texWidth * texHeight];
        for (int i = 0; i < pixelModule.Length; i++)
            pixelModule[i] = -1;
        float ppmX = texWidth / sizeX, ppmZ = texHeight / sizeZ;
        int drawn = 0;

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible())
                continue;
            bool explored = exploredModuleKeys == null
                || exploredModuleKeys.Contains(DungeonModuleKey.Format(depth, i));
            Color32 color = ResolveShapeColor(module);
            byte value = explored ? (byte)1 : (byte)2;
            List<Vector2> tris = FloorTrianglesOf(module);
            for (int t = 0; t + 2 < tris.Count; t += 3)
            {
                Vector2 a = new Vector2((tris[t].x - minX) * ppmX, (tris[t].y - minZ) * ppmZ);
                Vector2 b = new Vector2((tris[t + 1].x - minX) * ppmX, (tris[t + 1].y - minZ) * ppmZ);
                Vector2 c = new Vector2((tris[t + 2].x - minX) * ppmX, (tris[t + 2].y - minZ) * ppmZ);
                FillTriangle(pixels, mask, pixelModule, texWidth, texHeight, a, b, c, value, explored, color, (short)i);
                drawn++;
            }
        }
        if (drawn == 0)
            return false;

        // 床タイルの合わせ目に残る 1px の隙間と、柱の足元などの閉じた抜きを埋める（形だけ見せる）
        CloseSmallNotches(pixels, mask, texWidth, texHeight, 1);
        FillEnclosedHoles(pixels, mask, pixelModule, texWidth, texHeight);
        DrawMaskOutline(pixels, mask, null, texWidth, texHeight);
        return true;
    }

    static Color32 ResolveShapeColor(DungeonModule module)
    {
        if (module.GetComponentInChildren<DungeonForcedCombatRoom>(true) != null)
            return ForcedCombatRoomColor;
        switch (module.kind)
        {
            case ModuleKind.Start:
            case ModuleKind.Stair:
                return ResolveModuleColor(module.kind);
            default:
                return FloorShapeColor;
        }
    }

    /// <summary>ピクセルの中心が三角形に入っていれば塗る（縁はわずかに広げて、隣の三角形との間に隙間を作らない）。</summary>
    static void FillTriangle(
        Color32[] pixels, byte[] mask, short[] pixelModule, int texWidth, int texHeight,
        Vector2 a, Vector2 b, Vector2 c, byte value, bool explored, Color32 color, short module)
    {
        float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        if (Mathf.Abs(area) < 1e-6f) return;
        if (area < 0f) { Vector2 tmp = b; b = c; c = tmp; area = -area; }
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - 1f));
        int x1 = Mathf.Min(texWidth - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + 1f));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - 1f));
        int y1 = Mathf.Min(texHeight - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + 1f));
        if (x0 > x1 || y0 > y1) return;
        // 辺ごとの「内側までの距離」で判定する。0.35px までは外でも塗る
        float lab = (b - a).magnitude, lbc = (c - b).magnitude, lca = (a - c).magnitude;
        const float pad = 0.35f;
        for (int y = y0; y <= y1; y++)
        {
            float py = y + 0.5f;
            int row = y * texWidth;
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f;
                float e0 = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) / lab;
                if (e0 < -pad) continue;
                float e1 = ((c.x - b.x) * (py - b.y) - (c.y - b.y) * (px - b.x)) / lbc;
                if (e1 < -pad) continue;
                float e2 = ((a.x - c.x) * (py - c.y) - (a.y - c.y) * (px - c.x)) / lca;
                if (e2 < -pad) continue;
                int idx = row + x;
                if (mask[idx] == 1 && value == 2) continue;   // 探索済みを未探索で上書きしない
                mask[idx] = value;
                pixelModule[idx] = module;
                if (explored) pixels[idx] = color;
            }
        }
    }

    // ──────────────────────────────────────────────────────────
    //  床占有グリッドからの描画（前の本命）
    // ──────────────────────────────────────────────────────────

    /// <summary>
    /// <see cref="DungeonFloorGrid"/> をそのままピクセルへ焼く。
    ///
    /// グリッドはベイク済み NavMesh をラスタライズしたものなので、
    /// 六角部屋・洞窟・リング状のボス部屋・L 字部屋・斜めに置かれたモジュールが
    /// すべて実際の形のまま出る（AABB 方式では全部ただの四角になっていた）。
    ///
    /// 輪郭はモジュール単位でも床タイル単位でもなく「塗ったピクセルの外周」から取る。
    /// 4m タイル 1 枚ずつに枠を描いていた頃の「四角の格子」が消え、部屋の外形が 1 本の線になる。
    /// </summary>
    static void DrawFromFloorGrid(
        Color32[] pixels,
        int texWidth,
        int texHeight,
        DungeonFloorGrid grid,
        IReadOnlyList<DungeonModule> modules,
        int depth,
        ICollection<string> exploredModuleKeys,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ)
    {
        // モジュールごとの色と探索済みフラグを先に引いておく（ピクセルごとに引くと重い）。
        var moduleColors = new Color32[modules.Count];
        var moduleExplored = new bool[modules.Count];
        var moduleVisible = new bool[modules.Count];
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null)
                continue;

            moduleVisible[i] = module.IsMinimapVisible();
            moduleColors[i] = ResolveModuleColor(module);
            moduleExplored[i] = exploredModuleKeys == null
                || exploredModuleKeys.Contains(DungeonModuleKey.Format(depth, i));
        }

        // 0 = 床でない / 1 = 探索済みの床 / 2 = 未探索の床
        var mask = new byte[texWidth * texHeight];
        // 探索済みの接続部（通路）だけを別に持つ。太らせと輪郭スキップに使う。
        var connector = new byte[texWidth * texHeight];

        // そのピクセルがどのモジュールの床か。抜きを埋めていいかの判定に使う。
        var pixelModule = new short[texWidth * texHeight];
        for (int i = 0; i < pixelModule.Length; i++)
            pixelModule[i] = -1;

        float pixelsPerMeterX = texWidth / sizeX;
        float pixelsPerMeterZ = texHeight / sizeZ;

        // ピクセル側ではなくセル側を走査する。
        // セル数（数万）はピクセル数（数十万）よりずっと少なく、
        // 1 セルが覆うピクセル矩形を塗るだけなので取りこぼしも出ない。
        // 接続部 → 部屋本体の順に 2 周して、境目では部屋の色を勝たせる。
        for (int pass = 0; pass < 2; pass++)
        {
            bool wantConnector = pass == 0;

            for (int cz = 0; cz < grid.Height; cz++)
            {
                float cellMinZ = grid.MinZ + cz * grid.CellSize;
                int py0 = Mathf.FloorToInt((cellMinZ - minZ) * pixelsPerMeterZ);
                int py1 = Mathf.CeilToInt((cellMinZ + grid.CellSize - minZ) * pixelsPerMeterZ) - 1;
                if (py1 < py0)
                    py1 = py0;
                py0 = Mathf.Max(py0, 0);
                py1 = Mathf.Min(py1, texHeight - 1);
                if (py0 > py1)
                    continue;

                for (int cx = 0; cx < grid.Width; cx++)
                {
                    if (!grid.IsWalkable(cx, cz))
                        continue;

                    if (grid.IsConnector(cx, cz) != wantConnector)
                        continue;

                    short m = grid.ModuleAt(cx, cz);
                    if (m < 0 || m >= modules.Count || !moduleVisible[m])
                        continue;

                    float cellMinX = grid.MinX + cx * grid.CellSize;
                    int px0 = Mathf.FloorToInt((cellMinX - minX) * pixelsPerMeterX);
                    int px1 = Mathf.CeilToInt((cellMinX + grid.CellSize - minX) * pixelsPerMeterX) - 1;
                    if (px1 < px0)
                        px1 = px0;
                    px0 = Mathf.Max(px0, 0);
                    px1 = Mathf.Min(px1, texWidth - 1);
                    if (px0 > px1)
                        continue;

                    bool explored = moduleExplored[m];
                    byte value = explored ? (byte)1 : (byte)2;
                    Color32 color = wantConnector ? (Color32)ConnectorFloorColor : moduleColors[m];
                    byte connectorFlag = (byte)(wantConnector && explored ? 1 : 0);

                    for (int py = py0; py <= py1; py++)
                    {
                        int row = py * texWidth;
                        for (int px = px0; px <= px1; px++)
                        {
                            mask[row + px] = value;
                            connector[row + px] = connectorFlag;
                            pixelModule[row + px] = m;
                            if (explored)
                                pixels[row + px] = color;
                        }
                    }
                }
            }
        }

        // 部屋の内側にできた閉じた抜き（柱・水面・リング部屋の中庭）を先に塗り潰す。
        FillEnclosedHoles(pixels, mask, pixelModule, texWidth, texHeight);

        // 壁際の小物が開けた欠けを閉じる。ここまでで部屋は「外形の中が一枚の面」になる。
        int close = Mathf.Clamp(
            Mathf.RoundToInt(PropNotchCloseMeters * Mathf.Min(pixelsPerMeterX, pixelsPerMeterZ)),
            1,
            16);
        CloseSmallNotches(pixels, mask, texWidth, texHeight, close);

        // 通路を太らせてから輪郭を描く。順番が逆だと太らせた分に輪郭が乗らない。
        int widen = Mathf.Clamp(
            Mathf.RoundToInt(ConnectorWidenMeters * Mathf.Min(pixelsPerMeterX, pixelsPerMeterZ)),
            1,
            4);
        WidenConnectors(pixels, mask, connector, texWidth, texHeight, widen);
        // 部屋どうしの壁を描き戻す。上の平滑化で消えてしまっているので、必ずこの順番で。
        DrawModuleSeparators(
            pixels, texWidth, texHeight, grid, modules, moduleExplored, moduleVisible,
            minX, minZ, sizeX, sizeZ);

        DrawMaskOutline(pixels, mask, connector, texWidth, texHeight);
    }

    /// <summary>部屋どうしの壁と認める隔たりの最大幅(m)。壁厚 ＋ エージェント半径で 1～1.4m ほど。</summary>
    /// <summary>
    /// 境目を探すときに見る距離(m)。
    /// 壁厚＋エージェント半径で 1～1.4m。行き止まりの前室が両側に付くと
    /// 部屋の床同士は 5m ほど離れるので、そこまで届かせる。
    /// </summary>
    const float ModuleSeparatorScanMeters = 6f;

    /// <summary>
    /// 隣り合うモジュールの間の壁を描き戻す。
    ///
    /// 床グリッドはベイク済み NavMesh なので、部屋と部屋の間の壁は
    /// 「歩けないセルの帯」として正しく空いている。ところが
    /// <see cref="FillEnclosedHoles"/> / <see cref="CloseSmallNotches"/> / <see cref="WidenConnectors"/>
    /// がその 1m 前後の帯を埋めてしまう。部屋が 4 つ正方形に並ぶと
    /// 中央の壁の十字ごと消え、一枚の広間に見えていた。
    /// （報告: 「境目がなくなって真ん中も部屋判定になってる」
    ///   「通路でつながってそうだから行ったのにつながってない」）
    ///
    /// 平滑化のあとに、グリッドから壁を描き直す。
    /// 歩けるセルを基点にして +X / +Z へ短く見ていき、
    /// 「別のモジュールの床が、歩けない帯を挙んで向こう側にある」ときだけ
    /// その帯を壁色で塗る。
    ///
    /// 実際に通れる出入口は床が隣接している（隔たり 0）ので、ここでは塗られない。
    /// 部屋の中の柱・小物の凹みは両側が同じモジュールなので平滑化されたまま残る。
    /// </summary>
    static void DrawModuleSeparators(
        Color32[] pixels,
        int texWidth,
        int texHeight,
        DungeonFloorGrid grid,
        IReadOnlyList<DungeonModule> modules,
        bool[] moduleExplored,
        bool[] moduleVisible,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ)
    {
        if (grid == null || modules == null)
            return;

        int maxScanCells = Mathf.Clamp(
            Mathf.CeilToInt(ModuleSeparatorScanMeters / Mathf.Max(0.05f, grid.CellSize)),
            2,
            32);

        float pixelsPerMeterX = texWidth / sizeX;
        float pixelsPerMeterZ = texHeight / sizeZ;
        Color32 wallColor = RoomOutlineColor;

        for (int cz = 0; cz < grid.Height; cz++)
        {
            for (int cx = 0; cx < grid.Width; cx++)
            {
                if (!grid.IsWalkable(cx, cz))
                    continue;

                short here = grid.ModuleAt(cx, cz);
                if (here < 0 || here >= modules.Count || !moduleVisible[here])
                    continue;

                // +X 方向と +Z 方向だけ見れば、すべての境目を 1 回ずつ拾える。
                for (int dir = 0; dir < 2; dir++)
                {
                    int stepX = dir == 0 ? 1 : 0;
                    int stepZ = dir == 0 ? 0 : 1;
                    bool sawWall = false;

                    for (int step = 1; step <= maxScanCells; step++)
                    {
                        int nx = cx + stepX * step;
                        int nz = cz + stepZ * step;
                        if (nx >= grid.Width || nz >= grid.Height)
                            break;

                        if (!grid.IsWalkable(nx, nz))
                        {
                            sawWall = true;
                            continue;
                        }

                        short other = grid.ModuleAt(nx, nz);

                        // モジュール未確定のセル（出入口の前室など）はまたいで先を見る。
                        // 行き止まりの前室同士が封鎖壁を挙んで向かい合う形を拾うにはこれが要る。
                        if (other < 0)
                            continue;

                        // 同じ部屋に戻った＝部屋の中の柱や凹み。壁にしない（平滑化のまま残す）。
                        if (other == here)
                            break;

                        if (other >= modules.Count || !moduleVisible[other])
                            break;

                        // 途中に歩けないセルが無ければ、床が続いている＝実際に通れる出入口。
                        if (!sawWall)
                            break;

                        if (moduleExplored[here] || moduleExplored[other])
                        {
                            for (int gap = 1; gap < step; gap++)
                            {
                                int gx = cx + stepX * gap;
                                int gz = cz + stepZ * gap;
                                if (grid.IsWalkable(gx, gz))
                                    continue;

                                FillGridCell(
                                    pixels, texWidth, texHeight,
                                    grid, gx, gz,
                                    wallColor, minX, minZ, pixelsPerMeterX, pixelsPerMeterZ);
                            }
                        }

                        break;
                    }
                }
            }
        }
    }

    /// <summary>グリッド 1 セルが覆うピクセル矩形を塗る。</summary>
    static void FillGridCell(
        Color32[] pixels,
        int texWidth,
        int texHeight,
        DungeonFloorGrid grid,
        int cx,
        int cz,
        Color32 color,
        float minX,
        float minZ,
        float pixelsPerMeterX,
        float pixelsPerMeterZ)
    {
        float cellMinX = grid.MinX + cx * grid.CellSize;
        float cellMinZ = grid.MinZ + cz * grid.CellSize;

        int px0 = Mathf.FloorToInt((cellMinX - minX) * pixelsPerMeterX);
        int px1 = Mathf.CeilToInt((cellMinX + grid.CellSize - minX) * pixelsPerMeterX) - 1;
        int py0 = Mathf.FloorToInt((cellMinZ - minZ) * pixelsPerMeterZ);
        int py1 = Mathf.CeilToInt((cellMinZ + grid.CellSize - minZ) * pixelsPerMeterZ) - 1;

        if (px1 < px0) px1 = px0;
        if (py1 < py0) py1 = py0;
        px0 = Mathf.Max(px0, 0);
        py0 = Mathf.Max(py0, 0);
        px1 = Mathf.Min(px1, texWidth - 1);
        py1 = Mathf.Min(py1, texHeight - 1);
        if (px0 > px1 || py0 > py1)
            return;

        for (int py = py0; py <= py1; py++)
        {
            int row = py * texWidth;
            for (int px = px0; px <= px1; px++)
                pixels[row + px] = color;
        }
    }


    /// <summary>
    /// 塗った領域に囲まれた「閉じた抜き」を、周りの部屋と同じ見た目で埋める。
    ///
    /// 床占有グリッドは歩ける面をそのまま写すので、柱・水面・リング部屋の中庭が
    /// 黒い抜きとして残り、そこにも輪郭が引かれる。実物には忠実だが、
    /// 地図としては部屋の中に意味不明な島が浮いているようにしか見えない。
    /// テクスチャの外周からたどり着けない空白だけを埋めるので、
    /// 部屋の外形（＝読ませたい輪郭）は一切変わらない。
    /// </summary>
    static void FillEnclosedHoles(
        Color32[] pixels,
        byte[] mask,
        short[] pixelModule,
        int texWidth,
        int texHeight)
    {
        int total = texWidth * texHeight;
        var outside = new bool[total];
        var queue = new Queue<int>(1024);

        // 外周から空白をたどる。ここへ届かない空白が「閉じた抜き」。
        for (int x = 0; x < texWidth; x++)
        {
            TryMarkOutside(mask, outside, queue, x, 0, texWidth, texHeight);
            TryMarkOutside(mask, outside, queue, x, texHeight - 1, texWidth, texHeight);
        }

        for (int y = 0; y < texHeight; y++)
        {
            TryMarkOutside(mask, outside, queue, 0, y, texWidth, texHeight);
            TryMarkOutside(mask, outside, queue, texWidth - 1, y, texWidth, texHeight);
        }

        while (queue.Count > 0)
        {
            int index = queue.Dequeue();
            int x = index % texWidth;
            int y = index / texWidth;

            TryMarkOutside(mask, outside, queue, x - 1, y, texWidth, texHeight);
            TryMarkOutside(mask, outside, queue, x + 1, y, texWidth, texHeight);
            TryMarkOutside(mask, outside, queue, x, y - 1, texWidth, texHeight);
            TryMarkOutside(mask, outside, queue, x, y + 1, texWidth, texHeight);
        }

        var region = new List<int>(256);
        var claimed = new bool[total];

        for (int start = 0; start < total; start++)
        {
            if (mask[start] != 0 || outside[start] || claimed[start])
                continue;

            region.Clear();
            queue.Clear();
            queue.Enqueue(start);
            claimed[start] = true;

            // 抜きを囲んでいる部屋の塗りをそのまま借りる。
            byte value = 0;
            Color32 color = default;

            // 囲んでいるのが 1 つの部屋だけか。
            short owner = -1;
            bool manyModules = false;

            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                region.Add(index);

                int x = index % texWidth;
                int y = index / texWidth;

                for (int dir = 0; dir < 4; dir++)
                {
                    int nx = x + (dir == 0 ? -1 : dir == 1 ? 1 : 0);
                    int ny = y + (dir == 2 ? -1 : dir == 3 ? 1 : 0);
                    if (nx < 0 || ny < 0 || nx >= texWidth || ny >= texHeight)
                        continue;

                    int neighbor = ny * texWidth + nx;
                    if (mask[neighbor] != 0)
                    {
                        if (value == 0)
                        {
                            value = mask[neighbor];
                            color = pixels[neighbor];
                        }

                        short m = pixelModule != null ? pixelModule[neighbor] : (short)-1;
                        if (m >= 0)
                        {
                            if (owner < 0) owner = m;
                            else if (owner != m) manyModules = true;
                        }

                        continue;
                    }

                    if (claimed[neighbor])
                        continue;

                    claimed[neighbor] = true;
                    queue.Enqueue(neighbor);
                }
            }

            if (value == 0)
                continue;

            // ※ 複数の部屋に囲まれた空白は埋めない。
            // 部屋が四つ正方形に並ぶと、四つの部屋とそれぞれの通路に囲まれた
            // 真ん中の空地（実際には入れない）が「閉じた抜き」になる。
            // これを埋めていたせいで、四つの部屋が一枚の広間に見えていた。
            // （報告: 「四角の部屋が4つ正方形みたいに並んだ時、境目がなくなって
            //   真ん中も部屋判定になっちゃてる」）
            // 柱・水面・リング部屋の中庭は 1 つの部屋に囲まれているので従来どおり埋まる。
            if (manyModules)
                continue;

            for (int i = 0; i < region.Count; i++)
            {
                mask[region[i]] = value;
                if (pixelModule != null && owner >= 0)
                    pixelModule[region[i]] = owner;

                // 未探索（2）は塗らずシルエットのままにする。輪郭だけ外形に寄る。
                if (value == 1)
                    pixels[region[i]] = color;
            }
        }
    }

    static void TryMarkOutside(
        byte[] mask,
        bool[] outside,
        Queue<int> queue,
        int x,
        int y,
        int texWidth,
        int texHeight)
    {
        if (x < 0 || y < 0 || x >= texWidth || y >= texHeight)
            return;

        int index = y * texWidth + x;
        if (outside[index] || mask[index] != 0)
            return;

        outside[index] = true;
        queue.Enqueue(index);
    }

    /// <summary>
    /// 半径 <paramref name="radius"/> px のクロージング（膨張 → 収縮）で、
    /// 部屋の縁に食い込んだ小さな欠けだけを埋める。
    ///
    /// <see cref="FillEnclosedHoles"/> は「外周からたどり着けない抜き」しか埋められない。
    /// 壁際に置かれた小物の穴は壁の外とつながってしまうので、そちらでは消えない。
    /// クロージングは幅 2*radius 未満のくびれだけを閉じるため、
    /// 部屋の外形・通路・出入口はほぼそのまま残る。
    /// </summary>
    static void CloseSmallNotches(
        Color32[] pixels, byte[] mask, int texWidth, int texHeight, int radius)
    {
        if (radius <= 0)
            return;

        int total = texWidth * texHeight;

        // 膨張: 塗り済みからのチェビシェフ距離が radius 以内のセル。
        var distanceToFilled = new int[total];
        ChebyshevDistance(mask, distanceToFilled, texWidth, texHeight);

        // 収縮: 膨張に入っていないセルからの距離が radius を超えたセルだけが残る。
        var beyondDilation = new byte[total];
        for (int i = 0; i < total; i++)
            beyondDilation[i] = (byte)(distanceToFilled[i] > radius ? 1 : 0);

        var distanceToBeyond = new int[total];
        ChebyshevDistance(beyondDilation, distanceToBeyond, texWidth, texHeight);

        var candidate = new byte[total];
        for (int i = 0; i < total; i++)
        {
            if (mask[i] != 0)
                continue;

            if (distanceToFilled[i] > radius || distanceToBeyond[i] <= radius)
                continue;

            candidate[i] = 1;
        }

        // 埋めるセルの見た目は、隣接する塗り済みセルから借りて外へ広げる。
        for (int pass = 0; pass <= radius; pass++)
        {
            bool changed = false;

            for (int y = 0; y < texHeight; y++)
            {
                for (int x = 0; x < texWidth; x++)
                {
                    int index = y * texWidth + x;
                    if (candidate[index] == 0 || mask[index] != 0)
                        continue;

                    int source = FindFilledNeighbor(mask, texWidth, texHeight, x, y);
                    if (source < 0)
                        continue;

                    mask[index] = mask[source];
                    if (mask[index] == 1)
                        pixels[index] = pixels[source];

                    changed = true;
                }
            }

            if (!changed)
                break;
        }
    }

    static int FindFilledNeighbor(byte[] mask, int texWidth, int texHeight, int x, int y)
    {
        if (x > 0 && mask[y * texWidth + x - 1] != 0)
            return y * texWidth + x - 1;
        if (x < texWidth - 1 && mask[y * texWidth + x + 1] != 0)
            return y * texWidth + x + 1;
        if (y > 0 && mask[(y - 1) * texWidth + x] != 0)
            return (y - 1) * texWidth + x;
        if (y < texHeight - 1 && mask[(y + 1) * texWidth + x] != 0)
            return (y + 1) * texWidth + x;

        return -1;
    }

    /// <summary>seed[i] != 0 のセルからのチェビシェフ距離を 2 パスで求める。</summary>
    static void ChebyshevDistance(byte[] seed, int[] outDistance, int texWidth, int texHeight)
    {
        const int Far = 1 << 20;
        int total = texWidth * texHeight;
        for (int i = 0; i < total; i++)
            outDistance[i] = seed[i] != 0 ? 0 : Far;

        for (int y = 0; y < texHeight; y++)
        {
            for (int x = 0; x < texWidth; x++)
            {
                int index = y * texWidth + x;
                if (outDistance[index] == 0)
                    continue;

                int best = outDistance[index];
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x - 1, y) + 1);
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x, y - 1) + 1);
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x - 1, y - 1) + 1);
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x + 1, y - 1) + 1);
                outDistance[index] = best;
            }
        }

        for (int y = texHeight - 1; y >= 0; y--)
        {
            for (int x = texWidth - 1; x >= 0; x--)
            {
                int index = y * texWidth + x;
                if (outDistance[index] == 0)
                    continue;

                int best = outDistance[index];
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x + 1, y) + 1);
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x, y + 1) + 1);
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x + 1, y + 1) + 1);
                best = Mathf.Min(best, SampleDistance(outDistance, texWidth, texHeight, x - 1, y + 1) + 1);
                outDistance[index] = best;
            }
        }
    }

    static int SampleDistance(int[] distance, int texWidth, int texHeight, int x, int y)
    {
        if (x < 0 || y < 0 || x >= texWidth || y >= texHeight)
            return 1 << 20;

        return distance[y * texWidth + x];
    }

    /// <summary>
    /// 通路の帯を左右へ広げる。空きピクセルにしか塗らないので部屋の形は変えない。
    /// モジュール間のわずかな隙間もここで埋まり、地図上で部屋同士が地続きになる。
    /// </summary>
    static void WidenConnectors(
        Color32[] pixels,
        byte[] mask,
        byte[] connector,
        int texWidth,
        int texHeight,
        int radius)
    {
        if (radius <= 0)
            return;

        var source = (byte[])connector.Clone();
        Color32 fill = ConnectorFloorColor;

        for (int y = 0; y < texHeight; y++)
        {
            for (int x = 0; x < texWidth; x++)
            {
                if (source[y * texWidth + x] == 0)
                    continue;

                for (int dy = -radius; dy <= radius; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= texHeight)
                        continue;

                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        int nx = x + dx;
                        if (nx < 0 || nx >= texWidth)
                            continue;

                        int index = ny * texWidth + nx;

                        // 部屋の塗りも未探索のシルエットも上書きしない。
                        if (mask[index] != 0)
                            continue;

                        mask[index] = 1;
                        connector[index] = 1;
                        pixels[index] = fill;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 塗った領域の外周 1px だけを輪郭にする。
    /// 探索済みは暗い線、未探索は塗りなしのシルエット線。
    /// </summary>
    static void DrawMaskOutline(
        Color32[] pixels, byte[] mask, byte[] connector, int texWidth, int texHeight)
    {
        Color32 explored = RoomOutlineColor;
        Color32 unexplored = UnexploredSilhouetteColor;

        for (int y = 0; y < texHeight; y++)
        {
            for (int x = 0; x < texWidth; x++)
            {
                int index = y * texWidth + x;
                byte value = mask[index];
                if (value == 0)
                    continue;

                // 通路には輪郭を描かない。数ピクセルしかない帯に外周を描くと
                // 芯が残らず、通路そのものが暗い線になって消える。
                if (connector != null && connector[index] != 0)
                    continue;

                if (IsMaskFilled(mask, texWidth, texHeight, x - 1, y)
                    && IsMaskFilled(mask, texWidth, texHeight, x + 1, y)
                    && IsMaskFilled(mask, texWidth, texHeight, x, y - 1)
                    && IsMaskFilled(mask, texWidth, texHeight, x, y + 1))
                {
                    continue;
                }

                pixels[index] = value == 1 ? explored : unexplored;
            }
        }
    }

    static bool IsMaskFilled(byte[] mask, int texWidth, int texHeight, int x, int y)
    {
        if (x < 0 || y < 0 || x >= texWidth || y >= texHeight)
            return false;

        return mask[y * texWidth + x] != 0;
    }

    /// <summary>グリッドが作れなかったとき用の従来描画（床 Renderer の AABB を並べる）。</summary>
    static void DrawFromModuleBounds(
        Color32[] pixels,
        int texWidth,
        int texHeight,
        IReadOnlyList<DungeonModule> modules,
        int depth,
        ICollection<string> exploredModuleKeys,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ)
    {
        var mask = new byte[texWidth * texHeight];
        var parts = new List<Bounds>(8);

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible())
                continue;

            bool explored = exploredModuleKeys == null
                || exploredModuleKeys.Contains(DungeonModuleKey.Format(depth, i));
            Color32 color = ResolveModuleColor(module);

            if (module.CollectFloorFootprintsCached(parts) > 0)
            {
                for (int k = 0; k < parts.Count; k++)
                {
                    FillBoundsIntoMask(
                        pixels, mask, texWidth, texHeight, parts[k], color, explored, minX, minZ, sizeX, sizeZ);
                }
            }
            else
            {
                FillBoundsIntoMask(
                    pixels, mask, texWidth, texHeight, module.GetMinimapFootprintBounds(), color, explored,
                    minX, minZ, sizeX, sizeZ);
            }
        }

        DrawMaskOutline(pixels, mask, null, texWidth, texHeight);
    }

    static void FillBoundsIntoMask(
        Color32[] pixels,
        byte[] mask,
        int texWidth,
        int texHeight,
        Bounds bounds,
        Color32 color,
        bool explored,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ)
    {
        if (!TryBoundsToPixelRect(bounds, minX, minZ, sizeX, sizeZ, texWidth, texHeight,
                out int left, out int right, out int bottom, out int top))
        {
            return;
        }

        for (int y = bottom; y <= top; y++)
        {
            for (int x = left; x <= right; x++)
            {
                int index = y * texWidth + x;
                mask[index] = explored ? (byte)1 : (byte)2;
                if (explored)
                    pixels[index] = color;
            }
        }
    }

    // ──────────────────────────────────────────────────────────
    //  ドア・接続口
    // ──────────────────────────────────────────────────────────

    /// <summary>
    /// モジュール同士の出入口を描く。
    ///
    /// これまでソケットも扉も一切描いていなかったため、隣り合う部屋と通路が
    /// 1 つの塊に見え、「どこから入れるのか」「この行き止まりは塞がっているのか」が
    /// 地図から読めなかった。
    /// 鍵付き扉は黄、封鎖された行き止まりは赤茶、通れる出入口は白で描き分ける。
    /// </summary>
    static void DrawDoorways(
        Color32[] pixels,
        int texWidth,
        int texHeight,
        IReadOnlyList<DungeonModule> modules,
        int depth,
        ICollection<string> exploredModuleKeys,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ,
        bool drawOpenDoors = true)
    {
        // 扉・封印の位置。ソケットに最も近いものをその出入口の種類として採用する。
        var keyDoors = new List<Vector3>(8);
        var seals = new List<Vector3>(8);
        var sockets = new List<(Vector3 position, Vector3 right, int moduleIndex)>(64);

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible())
                continue;

            bool explored = exploredModuleKeys == null
                || exploredModuleKeys.Contains(DungeonModuleKey.Format(depth, i));
            if (!explored)
                continue;

            var doors = module.GetComponentsInChildren<DungeonKeyDoor>(true);
            for (int d = 0; d < doors.Length; d++)
            {
                if (doors[d] != null)
                    keyDoors.Add(doors[d].transform.position);
            }

            var sealComponents = module.GetComponentsInChildren<DungeonDeadEndSeal>(true);
            for (int s = 0; s < sealComponents.Length; s++)
            {
                if (sealComponents[s] != null)
                    seals.Add(sealComponents[s].transform.position);
            }

            List<DungeonSocket> moduleSockets = module.Sockets;
            for (int s = 0; s < moduleSockets.Count; s++)
            {
                DungeonSocket socket = moduleSockets[s];
                if (socket != null)
                    sockets.Add((socket.transform.position, socket.transform.right, i));
            }
        }

        // 2 つのモジュールのソケットが向かい合っている所だけが実際の出入口。
        // 片側だけのソケット（未接続の壁）は描かない。
        const float pairDistance = 2.5f;
        const float doorMatchDistance = 3.5f;
        var drawn = new List<Vector3>(sockets.Count);

        for (int a = 0; a < sockets.Count; a++)
        {
            for (int b = a + 1; b < sockets.Count; b++)
            {
                if (sockets[a].moduleIndex == sockets[b].moduleIndex)
                    continue;

                Vector3 delta = sockets[a].position - sockets[b].position;
                delta.y = 0f;
                if (delta.sqrMagnitude > pairDistance * pairDistance)
                    continue;

                Vector3 center = (sockets[a].position + sockets[b].position) * 0.5f;
                if (IsAlreadyDrawn(drawn, center, 1.5f))
                    continue;

                drawn.Add(center);

                Color32 color = OpenDoorColor;
                if (IsNear(keyDoors, center, doorMatchDistance))
                    color = LockedDoorColor;
                else if (IsNear(seals, center, doorMatchDistance))
                    color = SealedDoorColor;
                else if (!drawOpenDoors)
                    continue;   // 通れる出入口は描かない（床がつながっていれば分かる。白い線は継ぎ目に見えた）

                // 開口はソケットの右方向に広がる。実寸に近い 2.4m ぶんの線を引く。
                DrawWorldSegment(
                    pixels, texWidth, texHeight,
                    center - sockets[a].right * 1.2f,
                    center + sockets[a].right * 1.2f,
                    color, minX, minZ, sizeX, sizeZ);
            }
        }

        // 封鎖された行き止まりはソケット対にならないので単独で描く。
        for (int i = 0; i < seals.Count; i++)
        {
            if (IsAlreadyDrawn(drawn, seals[i], 2f))
                continue;

            drawn.Add(seals[i]);
            DrawWorldSegment(
                pixels, texWidth, texHeight,
                seals[i] + Vector3.left * 1.2f,
                seals[i] + Vector3.right * 1.2f,
                SealedDoorColor, minX, minZ, sizeX, sizeZ);
        }
    }

    static bool IsNear(List<Vector3> positions, Vector3 target, float maxDistance)
    {
        float sqr = maxDistance * maxDistance;
        for (int i = 0; i < positions.Count; i++)
        {
            Vector3 d = positions[i] - target;
            d.y = 0f;
            if (d.sqrMagnitude <= sqr)
                return true;
        }

        return false;
    }

    static bool IsAlreadyDrawn(List<Vector3> drawn, Vector3 target, float minDistance) =>
        IsNear(drawn, target, minDistance);

    /// <summary>ワールド座標の線分を 2px 幅でテクスチャに描く。</summary>
    static void DrawWorldSegment(
        Color32[] pixels,
        int texWidth,
        int texHeight,
        Vector3 from,
        Vector3 to,
        Color32 color,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ)
    {
        int x0 = WorldToPixelX(from.x, minX, sizeX, texWidth);
        int y0 = WorldToPixelY(from.z, minZ, sizeZ, texHeight);
        int x1 = WorldToPixelX(to.x, minX, sizeX, texWidth);
        int y1 = WorldToPixelY(to.z, minZ, sizeZ, texHeight);

        int steps = Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0));
        steps = Mathf.Clamp(steps, 1, Mathf.Max(texWidth, texHeight));

        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            int px = Mathf.RoundToInt(Mathf.Lerp(x0, x1, t));
            int py = Mathf.RoundToInt(Mathf.Lerp(y0, y1, t));

            // 1px だと縮小表示で消えるので 3x3 に太らせる。
            // ここが「どこから入れるか」を示す唯一の記号なので、通路より優先して残す。
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                    SetPixelSafe(pixels, texWidth, texHeight, px + ox, py + oy, color);
            }
        }
    }

    static void SetPixelSafe(Color32[] pixels, int texWidth, int texHeight, int x, int y, Color32 color)
    {
        if (x < 0 || y < 0 || x >= texWidth || y >= texHeight)
            return;

        pixels[y * texWidth + x] = color;
    }

    public static MapSnapshot BuildFromMarkers(IReadOnlyList<MapMarker> markers, int textureSize)
    {
        if (markers == null || markers.Count == 0 || textureSize < 8)
            return null;

        float minX = float.MaxValue;
        float maxX = float.MinValue;
        float minZ = float.MaxValue;
        float maxZ = float.MinValue;

        for (int i = 0; i < markers.Count; i++)
        {
            Vector3 pos = markers[i].worldPosition;
            minX = Mathf.Min(minX, pos.x);
            maxX = Mathf.Max(maxX, pos.x);
            minZ = Mathf.Min(minZ, pos.z);
            maxZ = Mathf.Max(maxZ, pos.z);
        }

        const float margin = 12f;
        minX -= margin;
        maxX += margin;
        minZ -= margin;
        maxZ += margin;

        // ダンジョン地図と同じく、正方形テクスチャに合わせてワールド範囲の側を正方形にする。
        float rawSizeX = Mathf.Max(maxX - minX, 8f);
        float rawSizeZ = Mathf.Max(maxZ - minZ, 8f);
        float square = Mathf.Max(rawSizeX, rawSizeZ);
        minX -= (square - rawSizeX) * 0.5f;
        minZ -= (square - rawSizeZ) * 0.5f;

        float sizeX = square;
        float sizeZ = square;

        var texture = new Texture2D(textureSize, textureSize, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "HubMinimap",
        };

        Color32 bg = BackgroundColor;
        Color32[] pixels = new Color32[textureSize * textureSize];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = bg;
        texture.SetPixels32(pixels);

        for (int i = 0; i < markers.Count; i++)
            DrawMarker(texture, markers[i], minX, minZ, sizeX, sizeZ);

        DrawBorder(texture, UnexploredEdgeColor);
        texture.Apply(false, false);

        return new MapSnapshot
        {
            Texture = texture,
            MinX = minX,
            MinZ = minZ,
            SizeX = sizeX,
            SizeZ = sizeZ,
        };
    }

    static bool IsMarkerExplored(
        IReadOnlyList<DungeonModule> modules,
        int depth,
        ICollection<string> exploredModuleKeys,
        MapMarker marker)
    {
        const float markerMatchPadding = 1.5f;
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null)
                continue;

            Bounds bounds = module.WorldBoundsCached();
            bounds.Expand(markerMatchPadding);
            if (!bounds.Contains(marker.worldPosition))
                continue;

            return exploredModuleKeys.Contains(DungeonModuleKey.Format(depth, i));
        }

        return false;
    }

    static bool TryComputeWorldBounds(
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
        var floorBounds = new List<Bounds>(8);

        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule module = modules[i];
            if (module == null || !module.IsMinimapVisible())
                continue;

            // 床がある限り床だけで範囲を決める。
            // 以前はここで壁・天井・松明・壺まで含む WorldBounds() を無条件に足していたため、
            // 地図の範囲が実際に描く床より一回り大きくなり、床全体が縮んで中心もずれていた。
            if (module.CollectFloorFootprintsCached(floorBounds) > 0)
            {
                for (int f = 0; f < floorBounds.Count; f++)
                    EncapsulateBoundsXZ(floorBounds[f], ref minX, ref maxX, ref minZ, ref maxZ, ref any);
            }
            else
            {
                EncapsulateBoundsXZ(module.WorldBoundsCached(), ref minX, ref maxX, ref minZ, ref maxZ, ref any);
            }
        }

        return any;
    }

    static void EncapsulateBoundsXZ(
        Bounds bounds,
        ref float minX,
        ref float maxX,
        ref float minZ,
        ref float maxZ,
        ref bool any)
    {
        minX = Mathf.Min(minX, bounds.min.x);
        maxX = Mathf.Max(maxX, bounds.max.x);
        minZ = Mathf.Min(minZ, bounds.min.z);
        maxZ = Mathf.Max(maxZ, bounds.max.z);
        any = true;
    }

    static Color ResolveModuleColor(ModuleKind kind) =>
        kind switch
        {
            // 開始＝緑青、階段＝真鍮（行き先）。それ以外は暖色の灰で、明るさだけ差をつける。
            ModuleKind.Start => new Color(0.38f, 0.64f, 0.53f, 1f),
            // Boss 種別も通常部屋色。赤は強制戦闘部屋のみ（呼び出し側で上書き）。
            ModuleKind.Boss => new Color(0.45f, 0.40f, 0.33f, 1f),
            ModuleKind.Stair => new Color(0.80f, 0.64f, 0.36f, 1f),
            ModuleKind.Corridor => new Color(0.36f, 0.32f, 0.26f, 1f),
            ModuleKind.Junction => new Color(0.40f, 0.35f, 0.29f, 1f),
            _ => new Color(0.45f, 0.40f, 0.33f, 1f),
        };

    public static readonly Color ForcedCombatRoomColor = new(0.78f, 0.28f, 0.22f, 1f);

    public static Color ResolveModuleColor(DungeonModule module)
    {
        if (module == null)
            return ResolveModuleColor(ModuleKind.Room);

        if (module.GetComponentInChildren<DungeonForcedCombatRoom>(true) != null)
            return ForcedCombatRoomColor;

        return ResolveModuleColor(module.kind);
    }

    static bool TryBoundsToPixelRect(
        Bounds bounds,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ,
        int textureWidth,
        int textureHeight,
        out int left,
        out int right,
        out int bottom,
        out int top)
    {
        int x0 = WorldToPixelX(bounds.min.x, minX, sizeX, textureWidth);
        int x1 = WorldToPixelX(bounds.max.x, minX, sizeX, textureWidth);
        int z0 = WorldToPixelY(bounds.min.z, minZ, sizeZ, textureHeight);
        int z1 = WorldToPixelY(bounds.max.z, minZ, sizeZ, textureHeight);

        left = Mathf.Clamp(Mathf.Min(x0, x1), 0, textureWidth - 1);
        right = Mathf.Clamp(Mathf.Max(x0, x1), 0, textureWidth - 1);
        bottom = Mathf.Clamp(Mathf.Min(z0, z1), 0, textureHeight - 1);
        top = Mathf.Clamp(Mathf.Max(z0, z1), 0, textureHeight - 1);
        return left <= right && bottom <= top;
    }

    static void DrawMarker(
        Texture2D texture,
        MapMarker marker,
        float minX,
        float minZ,
        float sizeX,
        float sizeZ)
    {
        int cx = WorldToPixelX(marker.worldPosition.x, minX, sizeX, texture.width);
        int cy = WorldToPixelY(marker.worldPosition.z, minZ, sizeZ, texture.height);
        // テクスチャの縦横比はワールドに一致させてあるので、1m あたりのピクセル数は
        // どちらの軸で計算しても同じ。マーカーは真円のままでよい。
        float radiusPx = Mathf.Max(2f, marker.radiusMeters / Mathf.Max(sizeX, 1e-4f) * texture.width);
        int r = Mathf.CeilToInt(radiusPx);
        Color32 fill = marker.color;
        Color32 ring = Color.Lerp(fill, Color.white, 0.45f);

        for (int y = -r; y <= r; y++)
        {
            for (int x = -r; x <= r; x++)
            {
                int px = cx + x;
                int py = cy + y;
                if (px < 0 || py < 0 || px >= texture.width || py >= texture.height)
                    continue;

                float dist = Mathf.Sqrt(x * x + y * y);
                if (dist > r)
                    continue;

                texture.SetPixel(px, py, dist >= r - 1 ? ring : fill);
            }
        }
    }

    static int WorldToPixelX(float worldX, float minX, float sizeX, int textureWidth)
    {
        float t = (worldX - minX) / sizeX;
        return Mathf.RoundToInt(t * (textureWidth - 1));
    }

    static int WorldToPixelY(float worldZ, float minZ, float sizeZ, int textureHeight)
    {
        float t = (worldZ - minZ) / sizeZ;
        return Mathf.RoundToInt(t * (textureHeight - 1));
    }

    static void DrawBorder(Texture2D texture, Color color)
    {
        int w = texture.width;
        int h = texture.height;
        Color32 c = color;

        for (int x = 0; x < w; x++)
        {
            texture.SetPixel(x, 0, c);
            texture.SetPixel(x, h - 1, c);
        }

        for (int y = 0; y < h; y++)
        {
            texture.SetPixel(0, y, c);
            texture.SetPixel(w - 1, y, c);
        }
    }
}
