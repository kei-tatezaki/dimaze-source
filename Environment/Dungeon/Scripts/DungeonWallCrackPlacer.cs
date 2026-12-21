using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の壁に「裂け目」（外の景色が見える割れ目 = 風の入口）を貼る。モジュールのプレハブに付けておく（実行時には足さない）。
    /// 部屋の中心から壁へレイを飛ばし、平らな壁（flatWidth × flatHeight）を探して貼る。
    /// 開口（DungeonSocket）・照明・ほかの裂け目から離す。実行順 140（自然の Dresser 150 より先。自然は裂け目の近くに寄る）。
    ///
    /// 2026-10-02: SSD 破損で失われたため、設計メモ（dungeon_ambience_0930.md）から作り直した版。
    /// 2026-10-05: 貼るタイミングを Start から「層の生成完了後」（PlaceForLayer）へ変更。壁が後から消える/増えるせいで裂け目が空中に出ていた。
    /// </summary>
    [DefaultExecutionOrder(140)]
    [DisallowMultipleComponent]
    public sealed class DungeonWallCrackPlacer : MonoBehaviour
    {
        [Tooltip("P_WallCrack_Slit / Hole / Gash")]
        [SerializeField] GameObject[] crackPrefabs;
        [SerializeField] Vector2Int cracksPerRoom = new Vector2Int(1, 2);
        [SerializeField, Min(0)] int cracksInStartRoom = 1;
        [Header("平らな壁")]
        [SerializeField, Min(0.5f)] float flatWidth = 2.4f;
        [SerializeField, Min(0.5f)] float flatHeight = 2.6f;
        [SerializeField, Min(0.5f)] float centerHeight = 1.55f;
        [Header("離す距離")]
        [SerializeField, Min(0f)] float socketClearance = 4.5f;
        [SerializeField, Min(0f)] float lightClearance = 2.2f;
        [SerializeField, Min(0f)] float otherCrackClearance = 9f;
        [SerializeField] bool placeOnStart = true;

        public const string RootName = "WallCracks";
        static readonly List<Vector3> s_placed = new List<Vector3>(32);
        static int s_frame = -1;

        readonly List<Bounds> _floors = new List<Bounds>(8);

        // 2026-10-05: Start では貼らない。生成器が SealOpenings / DoorFill で壁を消したり足したりするのは
        // 各モジュールの Start より後なので、Start で貼ると壁が無くなった空中に裂け目が残っていた。
        // 層の生成が終わったあとに DungeonRunController が PlaceForLayer() を呼ぶ。
        void Start() { }

        public void Place()
        {
            if (crackPrefabs == null || crackPrefabs.Length == 0)
                return;
            var module = GetComponent<DungeonModule>();
            if (module == null || module.kind == ModuleKind.Corridor || module.kind == ModuleKind.Junction || module.kind == ModuleKind.Stair)
                return;

            // 層を作り直したら（別のフレーム）以前の記録は捨てる
            if (Time.frameCount - s_frame > 2)
                s_placed.Clear();
            s_frame = Time.frameCount;

            Transform old = transform.Find(RootName);
            if (old != null)
                Destroy(old.gameObject);

            _floors.Clear();
            if (module.CollectFloorFootprints(_floors) == 0)
                return;
            Bounds total = _floors[0];
            for (int i = 1; i < _floors.Count; i++)
                total.Encapsulate(_floors[i]);

            var rng = new System.Random(Seed());
            int want = module.kind == ModuleKind.Start ? cracksInStartRoom : rng.Next(cracksPerRoom.x, cracksPerRoom.y + 1);
            if (want <= 0)
                return;

            Transform root = new GameObject(RootName).transform;
            root.SetParent(transform, false);
            Physics.SyncTransforms();

            int placed = 0;
            for (int attempt = 0; attempt < 40 && placed < want; attempt++)
            {
                float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 origin = new Vector3(total.center.x, total.max.y + centerHeight, total.center.z);
                if (!Physics.Raycast(origin, dir, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                Vector3 n = hit.normal; n.y = 0f;
                if (n.sqrMagnitude < 0.8f)
                    continue;
                n.Normalize();
                if (!IsFlat(hit.point, n, origin))
                    continue;
                if (!FarFromEverything(hit.point))
                    continue;

                GameObject prefab = crackPrefabs[rng.Next(crackPrefabs.Length)];
                if (prefab == null)
                    continue;
                GameObject go = Instantiate(prefab, root);
                go.transform.SetPositionAndRotation(hit.point + n * 0.01f, Quaternion.LookRotation(n, Vector3.up));
                s_placed.Add(hit.point);
                placed++;
            }
        }

        /// <summary>層の生成が全部終わったあとに、その層のモジュール全部へ裂け目を貼る（DungeonRunController から呼ぶ）。</summary>
        public static void PlaceForLayer(IReadOnlyList<DungeonModule> modules)
        {
            if (modules == null)
                return;
            s_placed.Clear();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null)
                    continue;
                var placer = m.GetComponent<DungeonWallCrackPlacer>();
                if (placer != null && placer.isActiveAndEnabled && placer.placeOnStart)
                    placer.Place();
            }
        }

        bool IsFlat(Vector3 p, Vector3 n, Vector3 origin)
        {
            Vector3 side = Vector3.Cross(Vector3.up, n);
            float hw = flatWidth * 0.5f, hh = flatHeight * 0.5f;
            Vector3[] offs = { side * hw + Vector3.up * hh, -side * hw + Vector3.up * hh, side * hw - Vector3.up * hh, -side * hw - Vector3.up * hh };
            foreach (Vector3 o in offs)
            {
                Vector3 from = p + o + n * 1.0f;
                if (!Physics.Raycast(from, -n, out RaycastHit h, 1.4f, ~0, QueryTriggerInteraction.Ignore))
                    return false;
                if (Mathf.Abs(h.distance - 1.0f) > 0.12f || Vector3.Dot(h.normal, n) < 0.95f)
                    return false;
            }
            return true;
        }

        bool FarFromEverything(Vector3 p)
        {
            foreach (DungeonSocket s in GetComponentsInChildren<DungeonSocket>(true))
                if (Flat(s.DoorPosition - p) < socketClearance)
                    return false;
            foreach (Light l in GetComponentsInChildren<Light>(false))
                if ((l.transform.position - p).magnitude < lightClearance)
                    return false;
            for (int i = 0; i < s_placed.Count; i++)
                if ((s_placed[i] - p).magnitude < otherCrackClearance)
                    return false;
            return true;
        }

        static float Flat(Vector3 d) { d.y = 0f; return d.magnitude; }

        int Seed()
        {
            Vector3 p = transform.position;
            unchecked { return (0x43524B ^ Mathf.RoundToInt(p.x * 3f) * 73856093) ^ (Mathf.RoundToInt(p.z * 3f) * 19349663) ^ (Mathf.RoundToInt(p.y) * 83492791); }
        }
    }
}
