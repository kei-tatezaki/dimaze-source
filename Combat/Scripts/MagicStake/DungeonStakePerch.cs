using UnityEngine;

/// <summary>
/// 杭でしか届かない高台（2026-11-09 夜間作業・試作）。
/// 部屋の壁に石の棚（床から 4m）を張り出させ、その上の壁に魔力の杭を 1 本刺し、棚の上に宝箱を置く。
/// 下から R で杭に食いつくと、足が棚の上に来る高さへ引き上げられ、そのまま棚に乗れる。
///
/// ねらい: 「吸った先で動ける」を、見上げた瞬間に分かる形で出す。宝箱のビーコンが下から見えるので、
/// 「あそこに何かある → どうやって行く？ → 杭がある」が説明なしで繋がる（アスレチックの小さな達成感）。
///
/// 宝箱は普段の部屋には置かない決まり（宝物庫だけ）だが、この高台は「取りに行く手間」が
/// 報酬の対価になるので例外として置いている。不要なら <see cref="PlaceChest"/> を false に。
/// </summary>
public static class DungeonStakePerch
{
    /// <summary>高台を作るか（全体スイッチ）。</summary>
    public static bool Enabled = true;
    /// <summary>高台に宝箱を置くか。</summary>
    public static bool PlaceChest = true;

    public const float LedgeHeight = 4.0f;     // 床から棚の上面まで
    const float LedgeWidth = 3.4f;
    const float LedgeDepth = 2.3f;
    const float LedgeThickness = 0.55f;
    const float StakeAboveLedge = 1.55f;       // 杭は棚の上面からこれだけ上の壁（着地で足が棚の上に来る）

    static Material s_fallbackMat;
    static Renderer[] s_renderers;

    /// <summary>部屋に高台を 1 つ作れたら true。</summary>
    /// <summary>true の間は、置けるかだけ調べて何も作らない（2026-11-12）。</summary>
    public static bool DryRun;

    public static bool TryBuild(DungeonGen.DungeonModule room, Bounds floor, float floorY, System.Random rng)
    {
        if (!Enabled || room == null)
            return false;
        Vector3 center = new Vector3(floor.center.x, floorY, floor.center.z);
        s_renderers = null;   // 部屋ごとに取り直す（飾りは層の生成で増えるので古い一覧を使わない）
        float startAngle = (float)rng.NextDouble() * 360f;
        for (int i = 0; i < 12; i++)
        {
            float a = (startAngle + i * 30f) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            if (TryAtDirection(room, center, dir, floorY, rng))
                return true;
        }
        return false;
    }

    static bool TryAtDirection(DungeonGen.DungeonModule room, Vector3 center, Vector3 dir, float floorY, System.Random rng)
    {
        const int mask = Physics.DefaultRaycastLayers;
        var qti = QueryTriggerInteraction.Ignore;
        Vector3 o1 = center + Vector3.up * 1.2f;
        if (!Physics.Raycast(o1, dir, out RaycastHit wall, 30f, mask, qti))
            return false;
        if (wall.distance < 6f || Mathf.Abs(wall.normal.y) > 0.2f)
            return false;
        if (wall.collider.GetComponentInParent<Health>() != null)
            return false;
        Vector3 n = wall.normal; n.y = 0f; n.Normalize();
        // 壁を正面から見るように向きを揃える（斜めの壁は面の法線で測り直す）
        Vector3 into = -n;
        Vector3 side = Vector3.Cross(Vector3.up, n).normalized;
        Vector3 basePt = new Vector3(wall.point.x, floorY, wall.point.z);
        float wallDist = Vector3.Dot(wall.point - center, into);

        // 壁が横にも上にも続いているか（出入口・窓・低い天井を避ける）
        float[] lat = { -LedgeWidth * 0.5f - 0.8f, -LedgeWidth * 0.25f, 0f, LedgeWidth * 0.25f, LedgeWidth * 0.5f + 0.8f };
        float[] hts = { 1.0f, 2.6f, LedgeHeight + 0.3f, LedgeHeight + StakeAboveLedge, LedgeHeight + 2.6f };
        foreach (float l in lat)
        {
            foreach (float h in hts)
            {
                Vector3 from = basePt + n * 1.5f + side * l + Vector3.up * h;
                if (!Physics.Raycast(from, into, out RaycastHit w2, 2.2f, mask, qti))
                    return false;
                if (Mathf.Abs(w2.distance - 1.5f) > 0.35f)
                    return false;
            }
        }
        // 棚の前と上が空いているか（天井・柱・別の物）
        Vector3 ledgeCenter = basePt + n * (LedgeDepth * 0.5f) + Vector3.up * (LedgeHeight - LedgeThickness * 0.5f);
        if (Physics.CheckBox(ledgeCenter + Vector3.up * 1.6f, new Vector3(LedgeWidth * 0.5f, 1.3f, LedgeDepth * 0.5f) * 0.9f,
                Quaternion.LookRotation(n), mask, qti))
            return false;
        // 棚の下も空いているか（扉の枠や置物の上に被せない）
        if (Physics.CheckBox(basePt + n * (LedgeDepth * 0.5f + 0.2f) + Vector3.up * 2f, new Vector3(LedgeWidth * 0.5f, 1.6f, LedgeDepth * 0.5f) * 0.9f,
                Quaternion.LookRotation(n), mask, qti))
            return false;
        // 壁の飾り・扉の枠・木・柱などに被せない（当たり判定の無い飾りも見た目で拾う）
        if (BlockedByDecor(room, basePt, n, side))
            return false;
        // 近くに杭があるならやめる
        foreach (var s in MagicStake.Stuck)
            if (s != null && (s.BitePoint - basePt).sqrMagnitude < 25f)
                return false;

        if (DryRun) return true;   // 置けるかだけ調べる（DungeonAthleticRooms がアスレの部屋を選ぶとき）
        Build(room, basePt, n, side, wall.collider, rng);
        return true;
    }

    static readonly string[] DecorWords =
    {
        // 柱は当たり判定で弾ける（棚の上下の CheckBox）ので入れない。壁沿いに並ぶので入れると置ける壁が無くなる
        "tree", "plant", "vine", "crack", "gash", "jamb", "door", "portal", "gate",
        "statue", "window", "shrine", "altar", "chest", "banner", "fairy", "vault"
    };

    static bool BlockedByDecor(DungeonGen.DungeonModule room, Vector3 basePt, Vector3 n, Vector3 side)
    {
        // 棚の前 5m・高さ 1.6〜7m・幅は棚＋左右 1.2m の箱（足元の草や茂みは気にしない）
        Vector3 c = basePt + n * 2.6f + Vector3.up * 4.3f;
        // side と n は水平で直交しているので、x・z の広がりは両方の成分を足して求める
        Vector3 ext = new Vector3(0f, 2.7f, 0f);
        ext.x = Mathf.Abs(side.x) * (LedgeWidth * 0.5f + 1.2f) + Mathf.Abs(n.x) * 2.5f;
        ext.z = Mathf.Abs(side.z) * (LedgeWidth * 0.5f + 1.2f) + Mathf.Abs(n.z) * 2.5f;
        var region = new Bounds(c, ext * 2f);
        if (s_renderers == null)
            s_renderers = Object.FindObjectsOfType<Renderer>();
        foreach (var r in s_renderers)
        {
            if (r == null || !r.enabled || !r.bounds.Intersects(region))
                continue;
            for (Transform t = r.transform; t != null && t != room.transform; t = t.parent)
            {
                string nm = t.name.ToLowerInvariant();
                foreach (var w in DecorWords)
                    if (nm.Contains(w))
                        return true;
            }
        }
        return false;
    }

    static void Build(DungeonGen.DungeonModule room, Vector3 basePt, Vector3 n, Vector3 side, Collider wallCol, System.Random rng)
    {
        var root = new GameObject("StakePerch");
        root.AddComponent<PerchMark>();
        root.transform.SetParent(room.transform, true);
        root.transform.SetPositionAndRotation(basePt, Quaternion.LookRotation(n, Vector3.up));

        Material mat = ResolveMaterial(wallCol);

        // 棚の板（少し壁に食い込ませる）
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "Ledge";
        slab.transform.SetParent(root.transform, false);
        slab.transform.localPosition = new Vector3(0f, LedgeHeight - LedgeThickness * 0.5f, LedgeDepth * 0.5f - 0.1f);
        slab.transform.localScale = new Vector3(LedgeWidth, LedgeThickness, LedgeDepth + 0.2f);
        slab.GetComponent<Renderer>().sharedMaterial = mat;

        // 縁石（前の縁を少し高く・明るく見せて、下から「棚」だと読めるように）
        var lip = GameObject.CreatePrimitive(PrimitiveType.Cube);
        lip.name = "Lip";
        lip.transform.SetParent(root.transform, false);
        lip.transform.localPosition = new Vector3(0f, LedgeHeight - LedgeThickness - 0.08f, LedgeDepth - 0.08f);
        lip.transform.localScale = new Vector3(LedgeWidth + 0.12f, 0.22f, 0.3f);
        lip.GetComponent<Renderer>().sharedMaterial = mat;
        Object.Destroy(lip.GetComponent<Collider>());

        // 持ち送り（棚を支える三角の石）2 本。45° 回した角材の上半分を板に、後ろ半分を壁に埋めて、
        // 見えている下半分だけが「壁から斜めに張り出す支え」になる
        for (int k = -1; k <= 1; k += 2)
        {
            var corbel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            corbel.name = "Corbel";
            corbel.transform.SetParent(root.transform, false);
            corbel.transform.localPosition = new Vector3(k * (LedgeWidth * 0.5f - 0.45f), LedgeHeight - LedgeThickness, 0.15f);
            corbel.transform.localRotation = Quaternion.Euler(45f, 0f, 0f);
            corbel.transform.localScale = new Vector3(0.38f, 1.05f, 1.05f);
            corbel.GetComponent<Renderer>().sharedMaterial = mat;
            Object.Destroy(corbel.GetComponent<Collider>());
        }

        // 杭: 棚の上の壁。片側に寄せ、反対側に宝箱
        float stakeSide = rng.NextDouble() < 0.5 ? -0.75f : 0.75f;
        Vector3 stakePt = basePt + side * stakeSide + Vector3.up * (LedgeHeight + StakeAboveLedge);
        MagicStake.PlaceStuck(stakePt + n * 0.02f, n, root.transform);

        if (PlaceChest)
            SpawnChest(room, root.transform, basePt + n * (LedgeDepth * 0.55f) - side * stakeSide * 1.2f + Vector3.up * LedgeHeight, n, rng);
    }

    static void SpawnChest(DungeonGen.DungeonModule room, Transform parent, Vector3 pos, Vector3 faceDir, System.Random rng)
    {
        GameObject prefab = null;
        foreach (var p in Object.FindObjectsOfType<DungeonGen.DungeonChestPlacer>())
            if (p != null && p.chestPrefab != null) { prefab = p.chestPrefab; break; }
        if (prefab == null)
            return;
        // 頭上が低い所には置かない（2026-11-10 本人報告。見た目だけの天井・梁も見る）
        if (!ChestHeadroom.IsClear(pos, room != null ? room.transform : null))
        {
            Debug.Log("[PerchChest] 頭上が低いので宝箱を置かない " + pos);
            return;
        }
        var go = Object.Instantiate(prefab, parent);
        go.name = "PerchChest";
        if (!go.activeSelf) go.SetActive(true);
        go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(faceDir, Vector3.up));
        SnapBottom(go, pos.y);
        int depth = WeaponRarityRules.ResolveCurrentDepth(room.transform);
        var chest = go.GetComponentInChildren<WorldTreasureChest>(true);
        if (chest != null)
            chest.ConfigureRarity(ChestRarityRules.Roll(rng, depth, 0));
    }

    static void SnapBottom(GameObject go, float floorY)
    {
        bool any = false;
        Bounds b = new Bounds();
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!r.enabled || r is ParticleSystemRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (any)
            go.transform.position += Vector3.up * (floorY - b.min.y);
    }

    static Material ResolveMaterial(Collider wallCol)
    {
        var r = wallCol != null ? wallCol.GetComponent<Renderer>() : null;
        if (r == null && wallCol != null) r = wallCol.GetComponentInParent<Renderer>();
        if (r != null && r.sharedMaterial != null)
            return r.sharedMaterial;
        if (s_fallbackMat == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            s_fallbackMat = new Material(sh != null ? sh : Shader.Find("Standard"));
            s_fallbackMat.color = new Color(0.42f, 0.4f, 0.38f);
        }
        return s_fallbackMat;
    }
}
