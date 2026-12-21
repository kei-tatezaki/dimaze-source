using UnityEngine;

/// <summary>
/// 空中のアスレチック（2026-11-09 本人「空中にアスレチックみたいな要素も追加したい。アスレの先に宝箱があるみたいな」）。
/// 部屋の壁ぎわに、床から跳んで乗れる低い台 → 宙に浮いた足場 3 つ → 壁の高い棚（4.4m）と続く道を作り、棚の上に宝箱を置く。
///
/// 寸法（ジャンプは約 1.2m 上がる・走って跳ぶと 3m ほど進む）
///   上り 0.85m ずつ（1.0 → 1.85 → 2.7 → 3.55 → 4.4）。足場は 1.8m 四方、隙間は 0.8〜1.2m。
///   足場は壁から離れながら折り返す（壁沿いに一直線だと長い壁が要る）。最後の棚は壁に付く。
/// 見た目: 古い塔は足場の下に浮き岩、亡者の墓は天井から鎖で吊る（DungeonAthleticArt）。
/// 落ちても床に戻るだけ（即死なし）。敵の NavMesh は焼いた後に置くので、敵は上がってこない。
/// </summary>
public static class DungeonAthleticCourse
{
    public static bool Enabled = true;

    const float StepSize = 1.8f;
    const float StepThick = 0.5f;
    const float LedgeHeight = 4.4f;
    const float LedgeWidth = 3.4f;
    const float LedgeDepth = 2.3f;

    // 足場（壁の座標: lat = 壁に沿う向き、n = 壁から部屋の内側へ、h = 上面の高さ）。最初の 1 つは床から立つ台
    static readonly Vector3[] Steps =
    {
        new Vector3(-1.8f, 7.6f, 1.0f),
        new Vector3(0.8f, 6.2f, 1.85f),
        new Vector3(1.0f, 3.5f, 2.7f),
        new Vector3(1.8f, 1.6f, 3.55f),
    };
    const float LedgeLat = -1.8f;   // 棚は壁の当たった点から横にずらす（道全体を壁の真ん中に収める）

    static Renderer[] s_renderers;

    /// <summary>true の間は、置けるかだけ調べて何も作らない（2026-11-12）。</summary>
    public static bool DryRun;

    public static bool TryBuild(DungeonGen.DungeonModule room, Bounds floor, float floorY, System.Random rng)
    {
        if (!Enabled || room == null)
            return false;
        Vector3 center = new Vector3(floor.center.x, floorY, floor.center.z);
        s_renderers = null;
        bool mirror = rng.NextDouble() < 0.5;
        float startAngle = (float)rng.NextDouble() * 360f;
        for (int i = 0; i < 12; i++)
        {
            float a = (startAngle + i * 30f) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            if (TryAtDirection(room, center, dir, floorY, mirror, rng) || TryAtDirection(room, center, dir, floorY, !mirror, rng))
                return true;
        }
        return false;
    }

    public static string LastFail = "";

    static bool TryAtDirection(DungeonGen.DungeonModule room, Vector3 center, Vector3 dir, float floorY, bool mirror, System.Random rng)
    {
        const int mask = Physics.DefaultRaycastLayers;
        var qti = QueryTriggerInteraction.Ignore;
        if (!Physics.Raycast(center + Vector3.up * 1.2f, dir, out RaycastHit wall, 30f, mask, qti))
            { LastFail = "c0"; return false; }
        if (wall.distance < 9.5f || Mathf.Abs(wall.normal.y) > 0.2f)
            { LastFail = "c1"; return false; }
        if (wall.collider.GetComponentInParent<Health>() != null)
            { LastFail = "c2"; return false; }
        Vector3 n = wall.normal; n.y = 0f; n.Normalize();
        Vector3 into = -n;
        Vector3 side = Vector3.Cross(Vector3.up, n).normalized * (mirror ? -1f : 1f);
        Vector3 basePt = new Vector3(wall.point.x, floorY, wall.point.z);

        // 棚の後ろの壁が続いているか（出入口・窓を避ける）
        foreach (float l in new[] { -LedgeWidth * 0.5f - 0.6f, 0f, LedgeWidth * 0.5f + 0.6f })
            foreach (float h in new[] { 1.0f, 3.0f, LedgeHeight + 0.4f, LedgeHeight + 2.4f })
            {
                Vector3 from = basePt + n * 1.5f + side * (LedgeLat + l) + Vector3.up * h;
                if (!Physics.Raycast(from, into, out RaycastHit w2, 2.2f, mask, qti) || w2.distance < 0.4f)   // 穴（出入口）でなければよい。扉の枠などの出っ張りは許す
                    { LastFail = "c3"; return false; }
            }
        // 道の通る空間が空いているか（床の上 0.3m〜天井の手前）
        Quaternion rot = Quaternion.LookRotation(n, Vector3.up);
        foreach (var s in Steps)
        {
            Vector3 c = basePt + side * s.x + n * s.y;
            float bottom = s == Steps[0] ? 0.25f : Mathf.Max(0.25f, s.z - StepThick - 1.6f);   // 床に当てない
            float top = s.z + 2.4f;
            if (Blocked(c + Vector3.up * ((bottom + top) * 0.5f), new Vector3(StepSize * 0.55f, (top - bottom) * 0.5f, StepSize * 0.55f), rot))
                { LastFail = "c4"; return false; }
            // 足場の真下が床か（穴や段差の上に作らない）
            if (!Physics.Raycast(c + Vector3.up * 0.6f, Vector3.down, out RaycastHit fh, 1.2f, mask, qti) || Mathf.Abs(fh.point.y - floorY) > 0.15f)
                { LastFail = "c5"; return false; }
        }
        Vector3 ledgeC = basePt + side * LedgeLat + n * (LedgeDepth * 0.5f);
        if (Physics.CheckBox(ledgeC + Vector3.up * (LedgeHeight + 1.4f), new Vector3(LedgeWidth * 0.5f, 1.2f, LedgeDepth * 0.5f) * 0.9f, rot, mask, qti))
            { LastFail = "c6"; return false; }
        if (Physics.CheckBox(ledgeC + Vector3.up * 2f, new Vector3(LedgeWidth * 0.5f, 1.6f, LedgeDepth * 0.5f) * 0.9f, rot, mask, qti))
            { LastFail = "c7"; return false; }
        // 天井が低すぎないか（棚の上 3m）
        if (Physics.Raycast(ledgeC + Vector3.up * (LedgeHeight + 0.3f), Vector3.up, 2.7f, mask, qti))
            { LastFail = "c8"; return false; }
        if (BlockedByDecor(room, basePt, n, side))
            { LastFail = "c9"; return false; }
        foreach (var st in MagicStake.Stuck)
            if (st != null && (st.BitePoint - basePt).sqrMagnitude < 36f)
                { LastFail = "c10"; return false; }

        if (DryRun) return true;   // 置けるかだけ調べる（DungeonAthleticRooms がアスレの部屋を選ぶとき）
        Build(room, basePt, n, side, wall.collider, rng);
        return true;
    }

    /// <summary>箱の中に動かない物があるか（敵や拾える物・トリガーは数えない）。</summary>
    static bool Blocked(Vector3 center, Vector3 half, Quaternion rot)
    {
        foreach (var h in Physics.OverlapBox(center, half, rot, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (h.attachedRigidbody != null && !h.attachedRigidbody.isKinematic) continue;
            if (h.GetComponentInParent<Health>() != null) continue;
            if (h.GetComponentInParent<UnityEngine.AI.NavMeshAgent>() != null) continue;
            return true;
        }
        return false;
    }

    static readonly string[] DecorWords = { "jamb", "door", "portal", "gate", "statue", "window", "shrine", "altar", "chest", "vault", "perch", "athletic" };

    static bool BlockedByDecor(DungeonGen.DungeonModule room, Vector3 basePt, Vector3 n, Vector3 side)
    {
        Vector3 c = basePt + n * 4.5f + side * 2f + Vector3.up * 3.5f;
        var region = new Bounds(c, new Vector3(1f, 6f, 1f));
        region.Encapsulate(basePt + n * 9.5f + side * -2f + Vector3.up * 0.5f);
        region.Encapsulate(basePt + side * 6f + Vector3.up * 6.5f);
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
        var root = new GameObject("AthleticCourse");
        root.AddComponent<PerchMark>();
        root.transform.SetParent(room.transform, true);
        root.transform.position = basePt;
        Material mat = ResolveMaterial(wallCol);
        var art = Resources.Load<DungeonAthleticArt>("Dungeon/AthleticArt");
        int depth = WeaponRarityRules.ResolveCurrentDepth(room.transform);
        var theme = DungeonGen.DungeonTheme.ForDepth(depth);
        bool crypt = theme != null && theme.name.Contains("Crypt");
        Quaternion faceIn = Quaternion.LookRotation(n, Vector3.up);

        for (int i = 0; i < Steps.Length; i++)
        {
            var s = Steps[i];
            Vector3 top = basePt + side * s.x + n * s.y + Vector3.up * s.z;
            bool fromFloor = i == 0;
            float thick = fromFloor ? s.z : StepThick;
            var step = GameObject.CreatePrimitive(PrimitiveType.Cube);
            step.name = fromFloor ? "Athletic_Base" : "Athletic_Step" + i;
            step.transform.SetParent(root.transform, true);
            step.transform.SetPositionAndRotation(top + Vector3.down * thick * 0.5f, faceIn * Quaternion.Euler(0f, (float)(rng.NextDouble() * 16 - 8), 0f));
            step.transform.localScale = new Vector3(StepSize, thick, StepSize);
            step.GetComponent<Renderer>().sharedMaterial = mat;
            if (fromFloor)
                continue;
            if (crypt)
                HangChains(root.transform, art, top, step.transform.rotation);
            else
                AddRock(root.transform, art, top + Vector3.down * StepThick, rng);
            if (i == 2)
            {
                // 途中の足場に小さな明かり（見上げたとき道筋が読めるように）
                var lg = new GameObject("AthleticGlow");
                lg.transform.SetParent(root.transform, true);
                lg.transform.position = top + Vector3.up * 0.9f;
                var l = lg.AddComponent<Light>();
                l.type = LightType.Point; l.range = 6f; l.intensity = 4f; l.shadows = LightShadows.None;
                l.color = crypt ? new Color(0.55f, 0.85f, 1f) : new Color(1f, 0.75f, 0.45f);
            }
        }

        // 最後の棚（壁に付く）＋持ち送り
        var ledge = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ledge.name = "Athletic_Ledge";
        ledge.transform.SetParent(root.transform, true);
        ledge.transform.SetPositionAndRotation(basePt + side * LedgeLat + n * (LedgeDepth * 0.5f - 0.1f) + Vector3.up * (LedgeHeight - 0.275f), faceIn);
        ledge.transform.localScale = new Vector3(LedgeWidth, 0.55f, LedgeDepth + 0.2f);
        ledge.GetComponent<Renderer>().sharedMaterial = mat;
        for (int k = -1; k <= 1; k += 2)
        {
            var corbel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            corbel.name = "Corbel";
            corbel.transform.SetParent(root.transform, true);
            corbel.transform.SetPositionAndRotation(basePt + side * (LedgeLat + k * (LedgeWidth * 0.5f - 0.45f)) + n * 0.15f + Vector3.up * (LedgeHeight - 0.55f), faceIn * Quaternion.Euler(45f, 0f, 0f));
            corbel.transform.localScale = new Vector3(0.38f, 1.05f, 1.05f);
            corbel.GetComponent<Renderer>().sharedMaterial = mat;
            Object.Destroy(corbel.GetComponent<Collider>());
        }
        SpawnChest(room, root.transform, basePt + side * LedgeLat + n * (LedgeDepth * 0.55f) + Vector3.up * LedgeHeight, n, rng);
    }

    static void AddRock(Transform parent, DungeonAthleticArt art, Vector3 underTop, System.Random rng)
    {
        if (art == null || art.floatingRock == null)
            return;
        var go = Object.Instantiate(art.floatingRock, parent);
        go.name = "Athletic_Rock";
        go.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
        go.transform.localScale = Vector3.one;
        Bounds b = Bounds(go);
        float k = (StepSize * 1.05f) / Mathf.Max(0.01f, Mathf.Max(b.size.x, b.size.z));
        go.transform.localScale = Vector3.one * k;
        b = Bounds(go);
        go.transform.position += new Vector3(underTop.x - b.center.x, underTop.y + 0.12f - b.max.y, underTop.z - b.center.z);
        foreach (var c in go.GetComponentsInChildren<Collider>()) Object.Destroy(c);
    }

    static void HangChains(Transform parent, DungeonAthleticArt art, Vector3 top, Quaternion rot)
    {
        if (art == null || art.chain == null)
            return;
        float ceil = top.y + 8f;
        if (Physics.Raycast(top + Vector3.up * 0.2f, Vector3.up, out RaycastHit hit, 20f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            ceil = hit.point.y;
        for (int k = -1; k <= 1; k += 2)
        {
            Vector3 p = top + rot * new Vector3(k * StepSize * 0.4f, 0f, k * StepSize * 0.4f);
            var go = Object.Instantiate(art.chain, parent);
            go.name = "Athletic_Chain";
            go.transform.rotation = Quaternion.Euler(0f, k * 35f, 0f);
            go.transform.localScale = Vector3.one;
            Bounds b = Bounds(go);
            float len = Mathf.Max(0.5f, ceil - top.y);
            go.transform.localScale = new Vector3(0.35f / Mathf.Max(0.01f, b.size.x), len / Mathf.Max(0.01f, b.size.y), 0.35f / Mathf.Max(0.01f, b.size.z));
            b = Bounds(go);
            go.transform.position += new Vector3(p.x - b.center.x, top.y - b.min.y, p.z - b.center.z);
            foreach (var c in go.GetComponentsInChildren<Collider>()) Object.Destroy(c);
        }
    }

    static Bounds Bounds(GameObject go)
    {
        bool any = false;
        Bounds b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return b;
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
            Debug.Log("[AthleticChest] 頭上が低いので宝箱を置かない " + pos);
            return;
        }
        var go = Object.Instantiate(prefab, parent);
        go.name = "AthleticChest";
        if (!go.activeSelf) go.SetActive(true);
        go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(faceDir, Vector3.up));
        Bounds b = Bounds(go);
        go.transform.position += Vector3.up * (pos.y - b.min.y);
        int depth = WeaponRarityRules.ResolveCurrentDepth(room.transform);
        var chest = go.GetComponentInChildren<WorldTreasureChest>(true);
        if (chest != null)
            chest.ConfigureRarity(ChestRarityRules.Roll(rng, depth, 1));   // 取りに行く手間の分、1 層深い扱い
    }

    static Material s_fallbackMat;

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

