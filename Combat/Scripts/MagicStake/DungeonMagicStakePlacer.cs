using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 部屋に最初から刺さっている魔力の杭を置く（2026-11-09 本人「最初から刺したままで生成される場合もある」）。
/// 層ができるたび（<see cref="DungeonRunController.LayoutChanged"/>）、部屋（Room）ごとに確率で 1〜2 本、
/// 壁の高いところ（3.2〜5m）に刺す。「ここから飛べる」の道しるべにもなる。
/// </summary>
public sealed class DungeonMagicStakePlacer : MonoBehaviour
{
    [Tooltip("部屋に杭を置く確率")]
    [Range(0f, 1f)] public float roomChance = 0.6f;
    [Tooltip("1 部屋に置く最大本数")]
    [Range(1, 4)] public int maxPerRoom = 2;
    [Tooltip("部屋に杭でしか届かない高台（DungeonStakePerch）を作る確率")]
    [Range(0f, 1f)] public float perchChance = 0.4f;
    [Tooltip("部屋に空中のアスレチック（跳んで登った先に宝箱）を作る確率（2026-11-09）")]
    [Range(0f, 1f)] public float courseChance = 0.35f;
    [Range(0, 6)] public int maxCoursesPerLayer = 2;
    [Tooltip("1 層に作る高台の上限")]
    [Range(0, 6)] public int maxPerchesPerLayer = 3;
    [Tooltip("アスレの部屋（DungeonAthleticRooms が選んだ部屋・敵が出ない）にだけ置く。戦闘の部屋には杭もアスレも置かない（2026-11-12 本人「アスレと戦闘は完全に分けよう」）")]
    public bool athleticRoomsOnly = true;

    static DungeonMagicStakePlacer s_instance;

    public static void EnsureInstance()
    {
        if (s_instance != null)
            return;
        var go = new GameObject("DungeonMagicStakePlacer");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<DungeonMagicStakePlacer>();
    }

    void OnEnable() => DungeonRunController.LayoutChanged += OnLayout;
    void OnDisable() => DungeonRunController.LayoutChanged -= OnLayout;

    void OnLayout()
    {
        // 部屋に付いていない杭（どこにも属さない所に刺さった物）は、層が変わったら片付ける
        foreach (var st in new List<MagicStake>(MagicStake.Stuck))
            if (st != null && st.transform.parent == null)
                Destroy(st.gameObject);
        StartCoroutine(PlaceSoon());
    }

    IEnumerator PlaceSoon()
    {
        // 部屋の当たり判定ができるのを待つ
        for (int i = 0; i < 20; i++) yield return null;
        PlaceAll();
    }

    [ContextMenu("今の層に置く")]
    public void PlaceAll()
    {
        int placed = 0, perches = 0, courses = 0;
        bool separate = athleticRoomsOnly && DungeonGen.DungeonAthleticRooms.Enabled;
        foreach (var m in FindObjectsOfType<DungeonGen.DungeonModule>())
        {
            if (m == null || m.kind != DungeonGen.ModuleKind.Room)
                continue;
            if (m.GetComponent<MagicStakeRoomMark>() != null)
                continue;
            if (separate && !DungeonGen.DungeonAthleticRooms.IsAthletic(m))
                continue;   // 戦闘の部屋は平らなまま
            m.gameObject.AddComponent<MagicStakeRoomMark>();
            var rng = new System.Random(m.GetInstanceID() ^ (int)(m.transform.position.x * 31f) ^ (int)(m.transform.position.z * 17f));
            if (separate)
            {
                // アスレの部屋: 空中のアスレ（だめなら高台）を 1 つと、杭を必ず置く
                if (TryCourse(m, rng)) courses++;
                else if (TryPerch(m, rng)) perches++;
                placed += PlaceInRoom(m, rng, 1 + rng.Next(maxPerRoom));
                continue;
            }
            if (courses < maxCoursesPerLayer && rng.NextDouble() < courseChance && TryCourse(m, rng))
                courses++;
            else if (perches < maxPerchesPerLayer && rng.NextDouble() < perchChance && TryPerch(m, rng))
                perches++;
            if (rng.NextDouble() > roomChance)
                continue;
            int want = 1 + rng.Next(maxPerRoom);
            placed += PlaceInRoom(m, rng, want);
        }
        // 1 層に 1 つは高台を出す（運で 0 個だと試せない）。アスレの部屋を分けるときはしない（戦闘の部屋に置いてしまうため）
        if (!separate && perches == 0 && maxPerchesPerLayer > 0)
        {
            foreach (var m in FindObjectsOfType<DungeonGen.DungeonModule>())
            {
                if (m == null || m.kind != DungeonGen.ModuleKind.Room || m.GetComponentInChildren<PerchMark>() != null)
                    continue;
                if (TryPerch(m, new System.Random(m.GetInstanceID())))
                {
                    perches++;
                    break;
                }
            }
        }
        // 1 層に 1 つは空中のアスレチックを出す
        if (!separate && courses == 0 && maxCoursesPerLayer > 0)
        {
            foreach (var m in FindObjectsOfType<DungeonGen.DungeonModule>())
            {
                if (m == null || m.kind != DungeonGen.ModuleKind.Room || m.GetComponentInChildren<PerchMark>() != null)
                    continue;
                if (TryCourse(m, new System.Random(m.GetInstanceID() * 7)))
                {
                    courses++;
                    break;
                }
            }
        }
        if (placed > 0 || perches > 0 || courses > 0)
            Debug.Log($"[MagicStake] 部屋に杭を {placed} 本、高台を {perches} 個、空中のアスレチックを {courses} 個置いた");
    }

    /// <summary>この部屋に空中のアスレか高台が置けるか（何も作らない）。アスレの部屋を選ぶときに使う（2026-11-12）。</summary>
    public static bool CanHostAthletics(DungeonGen.DungeonModule room, int seed)
    {
        DungeonAthleticCourse.DryRun = true;
        DungeonStakePerch.DryRun = true;
        try
        {
            return TryCourse(room, new System.Random(seed)) || TryPerch(room, new System.Random(seed + 1));
        }
        finally
        {
            DungeonAthleticCourse.DryRun = false;
            DungeonStakePerch.DryRun = false;
        }
    }

    static bool TryCourse(DungeonGen.DungeonModule room, System.Random rng)
    {
        var floors = new List<Bounds>();
        room.CollectFloorFootprints(floors);
        if (floors.Count == 0)
            return false;
        Bounds b = floors[0];
        foreach (var f in floors) if (f.size.x * f.size.z > b.size.x * b.size.z) b = f;
        Vector3 center = new Vector3(b.center.x, b.max.y, b.center.z);
        if (!Physics.Raycast(center + Vector3.up * 2f, Vector3.down, out RaycastHit floorHit, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        return DungeonAthleticCourse.TryBuild(room, b, floorHit.point.y, rng);
    }

    static bool TryPerch(DungeonGen.DungeonModule room, System.Random rng)
    {
        var floors = new List<Bounds>();
        room.CollectFloorFootprints(floors);
        if (floors.Count == 0)
            return false;
        Bounds b = floors[0];
        foreach (var f in floors) if (f.size.x * f.size.z > b.size.x * b.size.z) b = f;
        Vector3 center = new Vector3(b.center.x, b.max.y, b.center.z);
        if (!Physics.Raycast(center + Vector3.up * 2f, Vector3.down, out RaycastHit floorHit, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        return DungeonStakePerch.TryBuild(room, b, floorHit.point.y, rng);
    }

    static int PlaceInRoom(DungeonGen.DungeonModule room, System.Random rng, int want)
    {
        var floors = new List<Bounds>();
        room.CollectFloorFootprints(floors);
        if (floors.Count == 0)
            return 0;
        Bounds b = floors[0];
        foreach (var f in floors) if (f.size.x * f.size.z > b.size.x * b.size.z) b = f;
        Vector3 center = new Vector3(b.center.x, b.max.y, b.center.z);
        // 部屋の真ん中が床の上か
        if (!Physics.Raycast(center + Vector3.up * 2f, Vector3.down, out RaycastHit floorHit, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return 0;
        float floorY = floorHit.point.y;
        int placed = 0;
        for (int attempt = 0; attempt < 16 && placed < want; attempt++)
        {
            float h = 3.2f + (float)rng.NextDouble() * 1.8f;
            Vector3 origin = new Vector3(center.x, floorY + h, center.z);
            // 天井が低すぎる部屋には置かない
            if (Physics.Raycast(origin, Vector3.up, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                continue;
            float a = (float)rng.NextDouble() * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            float maxD = Mathf.Max(b.extents.x, b.extents.z) * 1.2f;
            if (!Physics.Raycast(origin, dir, out RaycastHit wall, maxD, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                continue;   // 出入口から外へ抜けた
            if (Mathf.Abs(wall.normal.y) > 0.3f || wall.distance < 3f)
                continue;
            if (wall.collider.GetComponentInParent<Health>() != null)
                continue;   // 敵や壊れる物には刺さない
            // 近くにもう杭があれば置かない
            bool near = false;
            foreach (var s in MagicStake.Stuck) if (s != null && (s.BitePoint - wall.point).sqrMagnitude < 9f) { near = true; break; }
            if (near)
                continue;
            MagicStake.PlaceStuck(wall.point, wall.normal, room.transform);
            placed++;
        }
        return placed;
    }
}

/// <summary>高台の印（DungeonStakePerch が作った棚の根元に付く）。</summary>
public sealed class PerchMark : MonoBehaviour { }

/// <summary>杭を置き終えた部屋の印。</summary>
public sealed class MagicStakeRoomMark : MonoBehaviour { }
