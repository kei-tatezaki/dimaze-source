using System.Collections.Generic;
using DungeonGen;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 3 層（魔法仕掛けの層）に設置罠を置く（2026-10-18）。
/// 部屋の型:
///   スイッチの広間: スイッチの陣 1・床の爆裂 2〜3・麻痺 1・壁の爆裂 最大 2
///   踏む部屋      : 床の陣 3〜4（爆裂:麻痺 = 2:1）
///   糸の廊下      : 廊下の真ん中に糸、少し先の両側の壁に爆裂（横に噴いて通路をふさぐ）
/// 設計: design/3層_魔法仕掛けの層_罠と敵の配分.md
/// </summary>
public static class RiggedFloorTrapPlacer
{
    public struct Counts { public int flameFloor, flameWall, paralysis, switches, wires; public string Log; }

    enum RoomPattern { None, FlameGallery, ParalysisRing, Misfire, Rest }
    static readonly List<DungeonKeyAltar> s_altars = new List<DungeonKeyAltar>();

    public static Counts Place(IReadOnlyList<DungeonModule> modules, Transform layerRoot, DungeonModule entryStair, DungeonFloorThemeSettings set)
    {
        var c = new Counts();
        if (modules == null || set == null)
            return c;

        // 部屋の型（2026-10-19・ユーザーと決めた 4 つ）。罠はばらばらに撒かず、意味のあるまとまりで置く。
        // どの型にも壁の爆裂を入れる（床だけだと簡単すぎる。ユーザー指示）。同じ型は続けない。休憩部屋は 1 階に 1 つまで。
        s_altars.Clear();
        s_altars.AddRange(Object.FindObjectsByType<DungeonKeyAltar>(FindObjectsSortMode.None));
        RoomPattern last = RoomPattern.None;
        bool restUsed = false;
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule m = modules[i];
            if (m == null || m == entryStair)
                continue;
            if (m.kind == ModuleKind.Room)
            {
                RoomPattern pat = ChoosePattern(m, last, ref restUsed);
                last = pat;
                switch (pat)
                {
                    case RoomPattern.FlameGallery: if (!PlaceBarrierRoom(m, layerRoot, set, ref c)) PlaceFlameGallery(m, layerRoot, set, ref c); break;
                    case RoomPattern.ParalysisRing: if (!PlaceBindRoom(m, layerRoot, set, ref c)) PlaceParalysisRing(m, layerRoot, set, ref c); break;
                    case RoomPattern.Misfire: if (!PlaceSweepRoom(m, layerRoot, set, ref c)) PlaceMisfireRoom(m, layerRoot, set, ref c); break;
                    case RoomPattern.Rest: break;
                }
                c.Log += pat + "(" + m.name + ") ";
                if (pat != RoomPattern.Rest && Random.value < set.trapWireCorridorChance)
                    PlaceDoorwayWire(m, layerRoot, set, ref c);
            }
            else if (m.kind == ModuleKind.Corridor && Random.value < set.trapWireCorridorChance)
            {
                PlaceWireCorridor(m, layerRoot, set, ref c);
            }
        }
        return c;
    }

    // ---------------------------------------------------------------- 部屋



    // ---------------------------------------------------------------- 通り道に置く（2026-10-19）
    // 広い部屋に陣を撒いても、プレイヤーは回り込んで当たらない（ユーザー指摘）。
    // ゼルダの罠のように「必ず通る所」を、壁から壁まで届く炎で横切る。線を越えた瞬間に短い予兆で噴く。
    //  A 炎の壁   : 通り道を炎の壁 3 本が横切る
    //  B 追いかける波: 入口にスイッチ。通り道に沿って炎の壁と床の炎が、手前から順に噴く（信号は 1m 0.12 秒）
    //  C 止めて当てる: 入口の先に麻痺。縛ったら、その真上を横切る炎の壁が起きる

    const float BarrierMaxLen = 14f;

    /// <summary>部屋の出入口どうしを結ぶ通り道（床の点を 1m おき）。出入口が 1 つなら、入口から真ん中まで。</summary>
    static List<Vector3> RoomPath(DungeonModule room, Bounds b)
    {
        var doors = new List<Vector3>();
        foreach (DungeonSocket so in room.Sockets)
        {
            if (so == null || so.ClosedByWall) continue;
            Vector3 inward = -so.transform.forward; inward.y = 0f;
            if (inward.sqrMagnitude < 0.01f) continue;
            Vector3 p = so.DoorPosition + inward.normalized * 1.6f;
            if (NavMesh.SamplePosition(p, out NavMeshHit nh, 2f, NavMesh.AllAreas) && room.ContainsWorldPositionXZ(nh.position))
                doors.Add(nh.position);
        }
        Vector3 a, z;
        if (doors.Count >= 2)
        {
            float best = -1f; a = doors[0]; z = doors[1];
            for (int i = 0; i < doors.Count; i++)
                for (int j = i + 1; j < doors.Count; j++)
                {
                    float d = (doors[i] - doors[j]).sqrMagnitude;
                    if (d > best) { best = d; a = doors[i]; z = doors[j]; }
                }
            if (Random.value < 0.5f) { Vector3 t = a; a = z; z = t; }
        }
        else if (doors.Count == 1 && RoomCore(room, b, out Vector3 core)) { a = doors[0]; z = core; }
        else return null;

        var path = new NavMeshPath();
        var pts = new List<Vector3>();
        if (NavMesh.CalculatePath(a, z, NavMesh.AllAreas, path) && path.corners.Length >= 2)
        {
            for (int i = 0; i < path.corners.Length - 1; i++)
            {
                Vector3 p0 = path.corners[i], p1 = path.corners[i + 1];
                float len = Vector3.Distance(p0, p1);
                int n = Mathf.Max(1, Mathf.CeilToInt(len));
                for (int k = 0; k < n; k++) pts.Add(Vector3.Lerp(p0, p1, k / (float)n));
            }
            pts.Add(path.corners[path.corners.Length - 1]);
        }
        return pts.Count >= 6 ? pts : null;
    }

    static Vector3 PathAt(List<Vector3> pts, float f, out Vector3 tangent)
    {
        int i = Mathf.Clamp(Mathf.RoundToInt(f * (pts.Count - 1)), 1, pts.Count - 2);
        tangent = pts[i + 1] - pts[i - 1]; tangent.y = 0f;
        tangent = tangent.sqrMagnitude > 1e-4f ? tangent.normalized : Vector3.forward;
        return pts[i];
    }

    /// <summary>通り道の点 p を、壁から壁まで炎で横切る（両側の壁から真ん中で重なるまで）。置けた陣を返す。</summary>
    static List<FlamePillarTrap> Barrier(Vector3 p, Vector3 tangent, Bounds b, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        var made = new List<FlamePillarTrap>();
        Vector3 across = Vector3.Cross(Vector3.up, tangent).normalized;
        Vector3 o = p + Vector3.up * 1.3f;
        bool hl = Physics.Raycast(o, across, out RaycastHit l, 16f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool hr = Physics.Raycast(o, -across, out RaycastHit r, 16f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (!hl && !hr) return made;
        float width = (hl ? l.distance : 8f) + (hr ? r.distance : 8f);
        // 壁が通り道に向いていないと、炎（壁の法線の向きに噴く）が通り道を外れる。正面を向いた壁だけ使う
        bool okL = hl && l.distance > 0.8f && Vector3.Dot(l.normal, -across) > 0.92f && IsFlatWall(l, 0.9f);
        bool okR = hr && r.distance > 0.8f && Vector3.Dot(r.normal, across) > 0.92f && IsFlatWall(r, 0.9f);
        if (okL && okR && width > BarrierMaxLen * 0.9f)
        {
            made.Add(MakeWallFlame(l.point + l.normal * 0.03f, l.normal, l.distance + 0.9f, b, parent, set, BarrierMaxLen));
            made.Add(MakeWallFlame(r.point + r.normal * 0.03f, r.normal, r.distance + 0.9f, b, parent, set, BarrierMaxLen));
        }
        else if (okL || okR)
        {
            RaycastHit h = okL ? l : r;
            made.Add(MakeWallFlame(h.point + h.normal * 0.03f, h.normal, width - 0.3f, b, parent, set, BarrierMaxLen));
        }
        c.flameWall += made.Count;
        return made;
    }

    /// <summary>通り道の f の辺りで、炎の壁が置ける所を少しずつずらして探す。</summary>
    static List<FlamePillarTrap> BarrierNear(List<Vector3> pts, float f, Bounds b, Transform parent, DungeonFloorThemeSettings set, ref Counts c, out Vector3 at)
    {
        float[] offs = { 0f, 0.05f, -0.05f, 0.1f, -0.1f };
        for (int i = 0; i < offs.Length; i++)
        {
            Vector3 p = PathAt(pts, Mathf.Clamp01(f + offs[i]), out Vector3 tg);
            if (NearAltar(p, 2.5f)) continue;
            var m = Barrier(p, tg, b, parent, set, ref c);
            if (m.Count > 0) { at = p; return m; }
        }
        at = default;
        return null;
    }

    static bool PlaceBarrierRoom(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        List<Vector3> pts = RoomPath(room, b);
        if (pts == null) return false;
        int n = 0;
        foreach (float f in new[] { 0.3f, 0.55f, 0.8f })
            if (BarrierNear(pts, f, b, parent, set, ref c, out _) != null) n++;
        return n > 0;
    }

    static bool PlaceSweepRoom(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        List<Vector3> pts = RoomPath(room, b);
        if (pts == null) return false;
        var used = new List<Vector3>();
        Vector3 sw = PathAt(pts, 0.1f, out Vector3 tg0);
        if (SnapFloor(room, sw, used, 1f, out Vector3 swf)) { used.Add(swf); MakeSwitch(swf, b, parent, set); c.switches++; }
        int n = 0;
        foreach (float f in new[] { 0.35f, 0.6f, 0.85f })
            if (BarrierNear(pts, f, b, parent, set, ref c, out _) != null) n++;
        // 炎の壁の間の床にも炎（壁をくぐって止まった所に）
        foreach (float f in new[] { 0.22f, 0.47f, 0.72f })
        {
            Vector3 p = PathAt(pts, f, out _);
            if (SnapFloor(room, p, used, 2f, out Vector3 ff)) { used.Add(ff); MakeFloorFlame(ff, b, parent, set); c.flameFloor++; }
        }
        return n > 0;
    }

    static bool PlaceBindRoom(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        List<Vector3> pts = RoomPath(room, b);
        if (pts == null) return false;
        var used = new List<Vector3>();
        int made = 0;
        foreach (float f in new[] { 0.22f, 0.65f })
        {
            var barrier = BarrierNear(pts, f, b, parent, set, ref c, out Vector3 at);
            if (barrier == null) continue;
            if (!SnapFloor(room, at, used, 3f, out Vector3 pf)) continue;
            used.Add(pf);
            ParalysisSigilTrap para = MakeParalysis(pf, b, parent, set); c.paralysis++;
            for (int i = 0; i < barrier.Count; i++) para.AddBindLink(barrier[i]);
            made++;
        }
        // 真ん中の床にも炎（2 つの罠の間で立ち止まらせない）
        Vector3 mid = PathAt(pts, 0.45f, out _);
        if (SnapFloor(room, mid, used, 2.5f, out Vector3 mf)) { MakeFloorFlame(mf, b, parent, set); c.flameFloor++; }
        return made > 0;
    }

    // ---------------------------------------------------------------- 部屋の型（2026-10-19）

    static RoomPattern ChoosePattern(DungeonModule room, RoomPattern last, ref bool restUsed)
    {
        Bounds b = room.WorldBounds();
        float lo = Mathf.Min(b.size.x, b.size.z), hi = Mathf.Max(b.size.x, b.size.z);
        if (lo < 25f) // 外枠は壁込み。23〜24m は小部屋
        {
            if (!restUsed) { restUsed = true; return RoomPattern.Rest; }
            return last == RoomPattern.ParalysisRing ? RoomPattern.FlameGallery : RoomPattern.ParalysisRing;
        }
        if (hi / Mathf.Max(1f, lo) > 1.45f && last != RoomPattern.FlameGallery)
            return RoomPattern.FlameGallery;
        var pick = new List<RoomPattern> { RoomPattern.ParalysisRing, RoomPattern.Misfire, RoomPattern.FlameGallery };
        pick.Remove(last);
        return pick[Random.Range(0, pick.Count)];
    }

    /// <summary>部屋の真ん中の床（祭壇があれば避けて、少しずらす）。</summary>
    static bool RoomCore(DungeonModule room, Bounds b, out Vector3 core)
    {
        // 部屋の外枠は壁・天井まで含むので、高さは部屋の根（床）から取る。真ん中に柱などがあれば、渦を巻いて近い床を探す。
        float floorY = room.transform.position.y + 0.3f;
        Vector3 c = new Vector3(b.center.x, floorY, b.center.z);
        for (int k = 0; k < 25; k++)
        {
            float ring = k == 0 ? 0f : 1.5f * Mathf.Ceil(k / 8f);
            float a = k * 0.785f;
            Vector3 tryAt = c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * ring;
            if (!NavMesh.SamplePosition(tryAt, out NavMeshHit nh, 1.5f, NavMesh.AllAreas) || !room.ContainsWorldPositionXZ(nh.position))
                continue;
            if (NearAltar(nh.position, 3.2f))
                continue;
            core = nh.position;
            return true;
        }
        core = default;
        return false;
    }

    static bool NearAltar(Vector3 p, float r)
    {
        for (int i = 0; i < s_altars.Count; i++)
            if (s_altars[i] != null && (s_altars[i].transform.position - p).sqrMagnitude < r * r)
                return true;
        return false;
    }

    /// <summary>その点の床（部屋の中・祭壇から離れている・ほかの陣と近すぎない）。</summary>
    static bool SnapFloor(DungeonModule room, Vector3 p, List<Vector3> used, float spacing, out Vector3 floor)
    {
        floor = default;
        if (!NavMesh.SamplePosition(p, out NavMeshHit nh, 1.6f, NavMesh.AllAreas) || !room.ContainsWorldPositionXZ(nh.position))
            return false;
        if (NearAltar(nh.position, 2.6f))
            return false;
        for (int i = 0; i < used.Count; i++)
            if ((used[i] - nh.position).sqrMagnitude < spacing * spacing)
                return false;
        floor = nh.position;
        return true;
    }

    /// <summary>origin から dir の先の壁に、こちらへ噴く壁の爆裂を置く（平らな壁だけ）。</summary>
    static FlamePillarTrap WallFlameToward(Vector3 floorOrigin, Vector3 dir, Bounds b, Transform parent, DungeonFloorThemeSettings set, float extraLen = 0.4f)
    {
        Vector3 o = floorOrigin + Vector3.up * 1.3f;
        if (!Physics.Raycast(o, dir, out RaycastHit hit, 16f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return null;
        if (hit.distance < 1.6f || !CombatLineOfSightUtility.IsEnvironmentOccluder(hit.collider) || Mathf.Abs(hit.normal.y) > 0.3f || !IsFlatWall(hit, 1.0f))
            return null;
        float len = hit.distance + extraLen;
        if (Physics.Raycast(hit.point + hit.normal * 0.2f, hit.normal, out RaycastHit far, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            len = Mathf.Min(len, far.distance - 0.4f);
        return MakeWallFlame(hit.point + hit.normal * 0.03f, hit.normal, len, b, parent, set);
    }

    static void LongAxis(Bounds b, out Vector3 along, out Vector3 across, out float halfLen)
    {
        bool x = b.size.x >= b.size.z;
        along = x ? Vector3.right : Vector3.forward;
        across = x ? Vector3.forward : Vector3.right;
        halfLen = (x ? b.size.x : b.size.z) * 0.5f;
    }

    static SwitchSigil MakeSwitch(Vector3 p, Bounds b, Transform parent, DungeonFloorThemeSettings set)
    {
        var go = new GameObject("SwitchSigil");
        go.transform.SetParent(parent, true);
        go.transform.position = p;
        var sws = go.AddComponent<SwitchSigil>();
        sws.Configure(b, set.switchCircleStyle, set.switchSkill);
        sws.SetSound(set.switchTriggerClip);
        return sws;
    }

    /// <summary>
    /// ① 炎の回廊: 長い向きの真ん中に床の爆裂を一列。両側の壁に、列を横切る壁の爆裂を互い違いに。
    /// 入口側にスイッチ。踏むと一斉に噴く → 走り抜けるか、吸って止める。
    /// </summary>
    static void PlaceFlameGallery(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        if (!RoomCore(room, b, out Vector3 core)) { PlaceStepRoom(room, parent, set, ref c); return; }
        LongAxis(b, out Vector3 along, out Vector3 across, out float half);
        var used = new List<Vector3>();
        float reach = Mathf.Max(3f, half - 2.4f);
        int n = Mathf.Clamp(Mathf.RoundToInt(reach * 2f / 2.4f) + 1, 3, 6);
        for (int i = 0; i < n; i++)
        {
            float t = n == 1 ? 0f : Mathf.Lerp(-reach, reach, i / (float)(n - 1));
            if (SnapFloor(room, core + along * t, used, 1.9f, out Vector3 f)) { used.Add(f); MakeFloorFlame(f, b, parent, set); c.flameFloor++; }
        }
        // 壁: 列の間の高さで、左右の壁から交互に
        int walls = 0;
        for (int i = 0; i < n - 1 && walls < 5; i++)
        {
            float t = Mathf.Lerp(-reach, reach, (i + 0.5f) / Mathf.Max(1, n - 1));
            Vector3 side = (i % 2 == 0) ? across : -across;
            if (!SnapFloor(room, core + along * t, new List<Vector3>(), 0f, out Vector3 f)) continue;
            if (WallFlameToward(f, side, b, parent, set, 1.2f) != null) { walls++; c.flameWall++; }
        }
        // スイッチ: 列の片端の先（入口に近い方）
        Vector3 end = core + along * (reach + 1.8f) * (Random.value < 0.5f ? 1f : -1f);
        if (SnapFloor(room, end, used, 1.6f, out Vector3 sw) || SnapFloor(room, core - (end - core), used, 1.6f, out sw))
        {
            used.Add(sw); MakeSwitch(sw, b, parent, set); c.switches++;
        }
    }

    /// <summary>
    /// ② 麻痺の罠: 麻痺の陣を真ん中に、周りを床の爆裂 6 つで囲む。壁の爆裂 2 つが輪の真ん中を横切る。
    /// 麻痺で止められると周りがまとめて当たる。糸（出入口）で外から先に起こせば安全に抜けられる。
    /// </summary>
    static void PlaceParalysisRing(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        if (!RoomCore(room, b, out Vector3 core)) { PlaceStepRoom(room, parent, set, ref c); return; }
        var used = new List<Vector3> { core };
        MakeParalysis(core, b, parent, set); c.paralysis++;
        float r = Mathf.Clamp(Mathf.Min(b.size.x, b.size.z) * 0.22f, 2.3f, 3.0f);
        float rot = Random.Range(0f, 60f) * Mathf.Deg2Rad;
        for (int k = 0; k < 6; k++)
        {
            float a = rot + k * Mathf.PI / 3f;
            Vector3 p = core + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            if (SnapFloor(room, p, used, 1.9f, out Vector3 f)) { used.Add(f); MakeFloorFlame(f, b, parent, set); c.flameFloor++; }
        }
        LongAxis(b, out Vector3 along, out Vector3 across, out _);
        Vector3[] dirs = { across, -along };
        for (int i = 0; i < dirs.Length; i++)
            if (WallFlameToward(core, dirs[i], b, parent, set, 0.8f) != null) c.flameWall++;
    }

    /// <summary>
    /// ③ 誤爆の部屋: スイッチ 1・床の爆裂 4〜5（四隅と真ん中寄り）・麻痺 1・壁の爆裂 最大 4（四方の壁）。
    /// ウォッチャーの光線がスイッチを通ると部屋全体が起きる → 敵の攻撃を誘って罠に巻き込む。
    /// </summary>
    static void PlaceMisfireRoom(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        if (!RoomCore(room, b, out Vector3 core)) { PlaceSwitchHall(room, parent, set, ref c); return; }
        LongAxis(b, out Vector3 along, out Vector3 across, out float half);
        float halfW = Mathf.Min(b.size.x, b.size.z) * 0.5f;
        var used = new List<Vector3>();
        Vector3 swPos = core + along * Mathf.Min(half * 0.45f, 4f);
        if (SnapFloor(room, swPos, used, 1.5f, out Vector3 sw)) { used.Add(sw); MakeSwitch(sw, b, parent, set); c.switches++; }
        float ax = Mathf.Max(2.5f, half * 0.55f), cx = Mathf.Max(2.5f, halfW * 0.55f);
        Vector3[] spots = { core + along * ax + across * cx, core + along * ax - across * cx, core - along * ax + across * cx, core - along * ax - across * cx, core };
        for (int i = 0; i < spots.Length; i++)
            if (SnapFloor(room, spots[i], used, 2.2f, out Vector3 f)) { used.Add(f); MakeFloorFlame(f, b, parent, set); c.flameFloor++; }
        if (SnapFloor(room, core - along * Mathf.Min(half * 0.45f, 4f), used, 1.9f, out Vector3 pz)) { used.Add(pz); MakeParalysis(pz, b, parent, set); c.paralysis++; }
        Vector3[] dirs = { across, -across, along, -along };
        int w = 0;
        for (int i = 0; i < dirs.Length && w < 4; i++)
        {
            Vector3 o = core + Vector3.Cross(Vector3.up, dirs[i]) * Random.Range(-1.5f, 1.5f);
            if (SnapFloor(room, o, new List<Vector3>(), 0f, out Vector3 of) && WallFlameToward(of, dirs[i], b, parent, set, 0.6f) != null) { w++; c.flameWall++; }
        }
    }

    static void PlaceSwitchHall(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        var used = new List<Vector3>();
        if (TrySampleFloor(room, b, used, 4f, out Vector3 sw) || TrySampleFloor(room, b, used, 4f, out sw, 1.2f, 0.08f))
        {
            used.Add(sw);
            var go = new GameObject("SwitchSigil");
            go.transform.SetParent(parent, true);
            go.transform.position = sw;
            var sws = go.AddComponent<SwitchSigil>();
            sws.Configure(b, set.switchCircleStyle, set.switchSkill);
            sws.SetSound(set.switchTriggerClip);
            c.switches++;
        }
        int flames = Random.Range(2, 4);
        for (int n = 0; n < flames; n++)
            if (TrySampleFloor(room, b, used, set.trapSpacing, out Vector3 p)) { used.Add(p); MakeFloorFlame(p, b, parent, set); c.flameFloor++; }
        if (TrySampleFloor(room, b, used, set.trapSpacing, out Vector3 q)) { used.Add(q); MakeParalysis(q, b, parent, set); c.paralysis++; }
        c.flameWall += PlaceRoomWallFlames(room, b, parent, set, 2);
    }

    static void PlaceStepRoom(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        var used = new List<Vector3>();
        int count = Random.Range(3, 5);
        for (int n = 0; n < count; n++)
        {
            if (!TrySampleFloor(room, b, used, set.trapSpacing, out Vector3 p))
                continue;
            used.Add(p);
            if (n % 3 == 2) { MakeParalysis(p, b, parent, set); c.paralysis++; }
            else { MakeFloorFlame(p, b, parent, set); c.flameFloor++; }
        }
    }

    static int PlaceRoomWallFlames(DungeonModule room, Bounds b, Transform parent, DungeonFloorThemeSettings set, int max)
    {
        int placed = 0;
        Vector3 center = new Vector3(b.center.x, b.min.y + 1.3f, b.center.z);
        if (NavMesh.SamplePosition(new Vector3(b.center.x, b.min.y + 0.5f, b.center.z), out NavMeshHit nh, 4f, NavMesh.AllAreas))
            center = nh.position + Vector3.up * 1.3f;
        var dirs = new List<Vector3> { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
        for (int i = 0; i < dirs.Count; i++) { int j = Random.Range(i, dirs.Count); var t = dirs[i]; dirs[i] = dirs[j]; dirs[j] = t; }
        for (int i = 0; i < dirs.Count && placed < max; i++)
        {
            Vector3 d = dirs[i];
            // 真ん中から少しずらした所から壁を探す（出入口の穴に当たりにくくする）
            Vector3 side = Vector3.Cross(Vector3.up, d) * Random.Range(-2f, 2f);
            if (!Physics.Raycast(center + side, d, out RaycastHit hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                continue;
            if (hit.distance < 2.5f || !CombatLineOfSightUtility.IsEnvironmentOccluder(hit.collider))
                continue;
            Vector3 normal = hit.normal;
            if (Mathf.Abs(normal.y) > 0.3f)
                continue;
            float across = 6f;
            if (Physics.Raycast(hit.point + normal * 0.2f, normal, out RaycastHit far, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                across = Mathf.Min(across, far.distance - 0.4f);
            if (across < 2f)
                continue;
            if (!IsFlatWall(hit, 1.0f))
                continue;
            MakeWallFlame(hit.point + normal * 0.03f, normal, across, b, parent, set);
            placed++;
        }
        return placed;
    }

    // ---------------------------------------------------------------- 廊下

    static void PlaceWireCorridor(DungeonModule corridor, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = corridor.WorldBounds();
        bool alongX = b.size.x >= b.size.z;
        Vector3 longAxis = alongX ? Vector3.right : Vector3.forward;
        Vector3 shortAxis = alongX ? Vector3.forward : Vector3.right;
        if (!NavMesh.SamplePosition(new Vector3(b.center.x, b.min.y + 0.5f, b.center.z), out NavMeshHit nh, 3f, NavMesh.AllAreas))
            return;
        Vector3 floor = nh.position;
        Vector3 probe = floor + Vector3.up * 1.2f;
        if (!Physics.Raycast(probe, shortAxis, out RaycastHit h1, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;
        if (!Physics.Raycast(probe, -shortAxis, out RaycastHit h2, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;
        float width = h1.distance + h2.distance;
        if (width < 1.5f || width > 9f)
            return;

        var links = new List<ISwitchableSigil>();
        float ahead = Mathf.Min(2.2f, (alongX ? b.size.x : b.size.z) * 0.3f);
        Vector3 flameProbe = probe + longAxis * ahead;
        if (Physics.Raycast(flameProbe, shortAxis, out RaycastHit w1, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && IsFlatWall(w1, 1.0f))
        { links.Add(MakeWallFlame(w1.point + w1.normal * 0.03f, w1.normal, width - 0.3f, b, parent, set)); c.flameWall++; }
        if (Physics.Raycast(flameProbe - longAxis * 0.01f, -shortAxis, out RaycastHit w2, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && IsFlatWall(w2, 1.0f))
        {
            Vector3 p2 = w2.point + w2.normal * 0.03f - longAxis * 0.9f; // 2 本目は少しずらして、柱が重ならないように
            links.Add(MakeWallFlame(p2, w2.normal, width - 0.3f, b, parent, set)); c.flameWall++;
        }

        var go = new GameObject("TrapTripwire");
        go.transform.SetParent(parent, true);
        go.transform.position = floor;
        var wire = go.AddComponent<TrapTripwire>();
        Vector3 a = new Vector3(h1.point.x, floor.y + 0.25f, h1.point.z) - shortAxis * 0.12f;
        Vector3 z = new Vector3(h2.point.x, floor.y + 0.25f, h2.point.z) + shortAxis * 0.12f;
        wire.Configure(a, z, links);
        wire.SetSound(set.wireSnapClip);
        c.wires++;
    }

    // ---------------------------------------------------------------- 出入口の糸（部屋の入ってすぐ）

    static void PlaceDoorwayWire(DungeonModule room, Transform parent, DungeonFloorThemeSettings set, ref Counts c)
    {
        Bounds b = room.WorldBounds();
        var open = new List<DungeonSocket>();
        foreach (DungeonSocket so in room.Sockets)
            if (so != null && !so.ClosedByWall)
                open.Add(so);
        if (open.Count == 0)
            return;
        DungeonSocket s = open[Random.Range(0, open.Count)];

        Vector3 inward = -s.transform.forward;
        inward.y = 0f;
        if (inward.sqrMagnitude < 0.01f)
            return;
        inward.Normalize();
        Vector3 across = Vector3.Cross(Vector3.up, inward);
        Vector3 mid = s.DoorPosition + inward * 1.4f;
        if (!NavMesh.SamplePosition(mid, out NavMeshHit nh, 1.5f, NavMesh.AllAreas) || !room.ContainsWorldPositionXZ(nh.position))
            return;
        Vector3 floor = nh.position;

        // 両端: 横の壁まで（無ければ 1.8m ずつ）
        float half = 1.8f;
        Vector3 probe = floor + Vector3.up * 0.4f;
        float l = Physics.Raycast(probe, across, out RaycastHit hl, half, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hl.distance - 0.1f : half;
        float r = Physics.Raycast(probe, -across, out RaycastHit hr, half, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hr.distance - 0.1f : half;
        Vector3 a = floor + across * l + Vector3.up * 0.25f;
        Vector3 z = floor - across * r + Vector3.up * 0.25f;

        // つなぐ陣: 糸の先 2.5m に床の爆裂を 1 つ新しく置き、部屋の近くの陣も足す
        var links = new List<ISwitchableSigil>();
        Vector3 ahead = floor + inward * 2.6f;
        if (NavMesh.SamplePosition(ahead, out NavMeshHit ah, 1.5f, NavMesh.AllAreas) && room.ContainsWorldPositionXZ(ah.position))
        {
            links.Add(MakeFloorFlame(ah.position, b, parent, set));
            c.flameFloor++;
        }
        var near = new List<ISwitchableSigil>();
        SigilRegistry.CollectInRoom(b, floor, 7f, null, near);
        for (int i = 0; i < near.Count; i++)
            if (!(near[i] is SwitchSigil) && (near[i].SigilCenter - floor).sqrMagnitude <= 7f * 7f && !links.Contains(near[i]))
                links.Add(near[i]);
        if (links.Count == 0)
            return;

        var go = new GameObject("TrapTripwire");
        go.transform.SetParent(parent, true);
        go.transform.position = floor;
        var tw = go.AddComponent<TrapTripwire>();
        tw.Configure(a, z, links);
        tw.SetSound(set.wireSnapClip);
        c.wires++;
    }

    // ---------------------------------------------------------------- 部品

    static FlamePillarTrap MakeFloorFlame(Vector3 pos, Bounds room, Transform parent, DungeonFloorThemeSettings set)
    {
        var go = new GameObject("FlamePillarTrap_Floor");
        go.transform.SetParent(parent, true);
        go.transform.position = pos;
        var t = go.AddComponent<FlamePillarTrap>();
        t.Configure(room, set.flameCircleStyle, set.flamePillarVfx, set.flameFloorLength);
        t.SetSounds(set.flameTelegraphClip, set.flameEruptClip);
        t.SetScorchTexture(set.scorchSmokeTexture);
        return t;
    }

    /// <summary>
    /// 陣（半径 r）がまるごと平らな壁に載るか。門の枠・柱・戸口の縁に陣が掛かると、
    /// 炎が向こう側へ抜けたり、壁の中から噴いて見えなくなる（2026-10-18 実プレイで確認）。
    /// </summary>
    static bool IsFlatWall(RaycastHit hit, float r)
    {
        string n = hit.collider.name;
        if (n.Contains("Gate") || n.Contains("Jamb") || n.Contains("Frame") || n.Contains("Pillar") || n.Contains("Door"))
            return false;
        Vector3 normal = hit.normal;
        Vector3 tan = Vector3.Cross(Vector3.up, normal).normalized;
        Vector3[] offs = { tan * r, -tan * r, Vector3.up * Mathf.Min(r, 0.9f), -Vector3.up * Mathf.Min(r, 1.0f) };
        for (int i = 0; i < offs.Length; i++)
        {
            Vector3 from = hit.point + offs[i] + normal * 0.5f;
            if (!Physics.Raycast(from, -normal, out RaycastHit h, 0.8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return false;
            if (Mathf.Abs(h.distance - 0.5f) > 0.12f || Vector3.Dot(h.normal, normal) < 0.95f)
                return false;
        }
        return true;
    }

    static FlamePillarTrap MakeWallFlame(Vector3 pos, Vector3 normal, float length, Bounds room, Transform parent, DungeonFloorThemeSettings set)
        => MakeWallFlame(pos, normal, length, room, parent, set, set.flameWallMaxLength);

    static FlamePillarTrap MakeWallFlame(Vector3 pos, Vector3 normal, float length, Bounds room, Transform parent, DungeonFloorThemeSettings set, float maxLen)
    {
        var go = new GameObject("FlamePillarTrap_Wall");
        go.transform.SetParent(parent, true);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal);
        var t = go.AddComponent<FlamePillarTrap>();
        t.Configure(room, set.flameCircleStyle, set.flamePillarVfx, Mathf.Clamp(length, 1.5f, maxLen));
        t.SetSounds(set.flameTelegraphClip, set.flameEruptClip);
        t.SetScorchTexture(set.scorchSmokeTexture);
        return t;
    }

    static ParalysisSigilTrap MakeParalysis(Vector3 pos, Bounds room, Transform parent, DungeonFloorThemeSettings set)
    {
        var go = new GameObject("ParalysisSigilTrap");
        go.transform.SetParent(parent, true);
        go.transform.position = pos;
        var t = go.AddComponent<ParalysisSigilTrap>();
        t.Configure(room, set.paralysisCircleStyle);
        t.SetSound(set.wireSnapClip);
        return t;
    }

    static bool TrySampleFloor(DungeonModule room, Bounds b, List<Vector3> used, float spacing, out Vector3 pos,
        float centerKeepOut = 3.5f, float edgeMargin01 = 0.15f)
    {
        for (int attempt = 0; attempt < 32; attempt++)
        {
            Vector3 c = new Vector3(
                Random.Range(b.min.x + b.size.x * edgeMargin01, b.max.x - b.size.x * edgeMargin01),
                b.min.y + 0.5f,
                Random.Range(b.min.z + b.size.z * edgeMargin01, b.max.z - b.size.z * edgeMargin01));
            if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                continue;
            if (!room.ContainsWorldPositionXZ(hit.position))
                continue;
            Vector3 fromCenter = hit.position - b.center;
            fromCenter.y = 0f;
            if (fromCenter.sqrMagnitude < centerKeepOut * centerKeepOut) // 真ん中（祭壇が来るかもしれない所）は空ける
                continue;
            bool tooClose = false;
            for (int i = 0; i < used.Count; i++)
                if ((used[i] - hit.position).sqrMagnitude < spacing * spacing) { tooClose = true; break; }
            if (tooClose)
                continue;
            pos = hit.position;
            return true;
        }
        pos = default;
        return false;
    }
}
