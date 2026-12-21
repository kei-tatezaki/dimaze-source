using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋に属性鉱石をときどき置く。設計: Docs/Design/属性鉱石_設計.md
    ///
    /// <para>
    /// <b>必ず壁際に置く。</b>床の箱（タイル 1 枚ずつのことがある）の縁は壁とは限らないので、
    /// 床の点から横へレイを飛ばして本物の壁を見つけ、その壁から <see cref="wallGap"/> 離した所に置く。
    /// 扉の前と部屋の中央は空ける（<see cref="DungeonPotPlacer"/> と同じ）。
    /// 違いは「毎部屋ではなく確率で 1 個」だけ ―― 鉱石は色どりで、壺のように数で押すものではない。
    /// </para>
    ///
    /// <para>
    /// 壺より後に走る（<see cref="DefaultExecutionOrder"/> 130）。置かれた壺・柱・小物を避けるため。
    /// NavMesh には焼かない（壊れて消えるので）。鉱石自身の NavMeshObstacle（carve）が、置いてある間だけ敵をよけさせる。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DungeonModule))]
    [DefaultExecutionOrder(130)]
    public class DungeonOrePlacer : MonoBehaviour
    {
        public const string OreRootName = "ElementOres";

        [Header("プレハブ（雷・炎・毒・氷）")]
        public List<GameObject> orePrefabs = new List<GameObject>();

        [Header("数")]
        [Tooltip("この部屋に鉱石を置く確率。")]
        [Range(0f, 1f)] public float spawnChance = 0.35f;
        [Min(1)] public int maxOres = 1;

        [Header("置き場所（必ず壁際）")]
        [Tooltip("壁からこの距離（m）に鉱石の中心を置く。鉱石の半径（約 0.75m）より少し大きく。")]
        [Min(0.3f)] public float wallGap = 0.95f;
        [Tooltip("候補の点から、この距離（m）以内の壁を探す。")]
        [Min(0.5f)] public float wallSearchDistance = 5f;
        [Min(0.1f)] public float footprintRadius = 0.9f;
        [Min(0f)] public float doorClearRadius = 2.6f;
        [Min(0f)] public float centerClearRadius = 3f;
        [Min(0f)] public float minFloorSpan = 2.4f;
        [Min(1)] public int attempts = 30;
        public LayerMask solidMask = ~0;
        [Min(0.05f)] public float floorHeightTolerance = 0.35f;

        [Header("乱数")]
        public bool seedFromWorldPosition = true;
        public int seed = 7310;

        [Header("実行")]
        public bool placeOnStart = true;
        public bool logGeneration;

        readonly List<Bounds> _floors = new List<Bounds>(16);
        readonly List<Vector4> _occupied = new List<Vector4>(64);
        Transform _root;

        void Start()
        {
            if (placeOnStart) Place();
        }

        [ContextMenu("Place Ores")]
        public void Place()
        {
            Clear();
            if (orePrefabs == null || orePrefabs.Count == 0) return;

            var module = GetComponent<DungeonModule>();
            if (module == null || module.CollectFloorFootprints(_floors) == 0) return;
            for (int i = _floors.Count - 1; i >= 0; i--)
            {
                Bounds b = _floors[i];
                if (b.size.x < minFloorSpan || b.size.z < minFloorSpan) _floors.RemoveAt(i);
            }
            if (_floors.Count == 0) return;

            Bounds total = _floors[0];
            for (int i = 1; i < _floors.Count; i++) total.Encapsulate(_floors[i]);

            var rng = new System.Random(ResolveSeed());
            int placed = 0;
            for (int n = 0; n < Mathf.Max(1, maxOres); n++)
            {
                if (rng.NextDouble() >= spawnChance) continue;

                if (_root == null)
                {
                    _root = new GameObject(OreRootName).transform;
                    _root.SetParent(transform, false);
                    var modifier = _root.gameObject.AddComponent<NavMeshModifier>();
                    modifier.ignoreFromBuild = true;
                    modifier.applyToChildren = true;
                    SeedOccupied();
                    Physics.SyncTransforms();
                }

                if (!TryFindSpot(rng, total, out Vector3 pos)) continue;

                GameObject prefab = orePrefabs[rng.Next(orePrefabs.Count)];
                if (prefab == null) continue;

                GameObject go = Instantiate(prefab, _root);
                go.name = prefab.name;
                go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                _occupied.Add(new Vector4(pos.x, pos.y, pos.z, footprintRadius));
                placed++;
            }

            if (logGeneration)
                Debug.Log($"[OrePlacer] {name}: 鉱石 {placed} 個", this);
        }

        [ContextMenu("Clear Ores")]
        public void Clear()
        {
            _occupied.Clear();
            _floors.Clear();
            _root = null;
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (c != null && c.name == OreRootName)
                {
                    if (Application.isPlaying) Destroy(c.gameObject);
                    else DestroyImmediate(c.gameObject);
                }
            }
        }

        int ResolveSeed()
        {
            if (!seedFromWorldPosition) return seed;
            Vector3 p = transform.position;
            unchecked
            {
                int h = seed ^ 0x51ED;
                h = h * 397 ^ Mathf.RoundToInt(p.x * 2f);
                h = h * 397 ^ Mathf.RoundToInt(p.y * 2f);
                h = h * 397 ^ Mathf.RoundToInt(p.z * 2f);
                return h;
            }
        }

        static readonly Vector3[] SearchDirs =
        {
            new Vector3(1f, 0f, 0f), new Vector3(-1f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, -1f),
            new Vector3(0.7071f, 0f, 0.7071f), new Vector3(-0.7071f, 0f, 0.7071f),
            new Vector3(0.7071f, 0f, -0.7071f), new Vector3(-0.7071f, 0f, -0.7071f),
        };

        bool TryFindSpot(System.Random rng, Bounds total, out Vector3 pos)
        {
            pos = default;
            for (int a = 0; a < attempts; a++)
            {
                Bounds floor = _floors[rng.Next(_floors.Count)];
                float x = Mathf.Lerp(floor.min.x + 0.3f, floor.max.x - 0.3f, (float)rng.NextDouble());
                float z = Mathf.Lerp(floor.min.z + 0.3f, floor.max.z - 0.3f, (float)rng.NextDouble());
                var probe = new Vector3(x, floor.max.y, z);
                if (!TryFloorAt(ref probe)) continue;

                // いちばん近い壁を探す（向きの違う 8 本のレイ。最初の向きは乱数でずらす）
                int offset = rng.Next(SearchDirs.Length);
                bool found = false;
                RaycastHit wall = default;
                for (int d = 0; d < SearchDirs.Length; d++)
                {
                    Vector3 dir = SearchDirs[(d + offset) % SearchDirs.Length];
                    if (!Physics.Raycast(probe + Vector3.up * 0.8f, dir, out RaycastHit h, wallSearchDistance, solidMask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (Mathf.Abs(h.normal.y) > 0.3f) continue;          // 床・坂は壁ではない
                    if (!IsRoomWall(h.collider)) continue;
                    // 背の高い物だけを壁とみなす（同じ向きに 2.6m の高さでも同じくらいの距離で当たる）
                    if (!Physics.Raycast(probe + Vector3.up * 2.6f, dir, out RaycastHit high, h.distance + 0.6f, solidMask, QueryTriggerInteraction.Ignore)
                        || !IsRoomWall(high.collider))
                        continue;
                    if (!found || h.distance < wall.distance) { wall = h; found = true; }
                }
                if (!found) continue;

                Vector3 normal = wall.normal;
                normal.y = 0f;
                normal.Normalize();
                var c = wall.point + normal * wallGap;
                c.y = probe.y;
                if (!TryFloorAt(ref c)) continue;

                float dx = c.x - total.center.x, dz = c.z - total.center.z;
                if (dx * dx + dz * dz < centerClearRadius * centerClearRadius) continue;
                if (IsNearSocket(c)) continue;
                if (!IsFree(c)) continue;

                // 鉱石の胴が入る隙間があるか（壁からは wallGap 離れているので、半径は少し小さめで見る）
                float clearR = Mathf.Min(footprintRadius * 0.85f, wallGap - 0.15f);
                if (Physics.CheckSphere(c + Vector3.up * (clearR + 0.2f), clearR, solidMask, QueryTriggerInteraction.Ignore))
                    continue;

                pos = c;
                return true;
            }
            return false;
        }

        bool TryFloorAt(ref Vector3 p)
        {
            if (!Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 4f, solidMask, QueryTriggerInteraction.Ignore))
                return false;
            if (Mathf.Abs(hit.point.y - p.y) > floorHeightTolerance) return false;
            p.y = hit.point.y;
            return true;
        }

        /// <summary>
        /// この部屋自身の壁・柱・出入口の枠か。
        /// 以前は「壺・鉱石・Health を持つ物以外は全部壁」としていたため、置く瞬間に部屋の真ん中に立っている敵
        /// （Health ではなく EnemyCombatVitality を持つ）や小物に寄せてしまい、鉱石が部屋の真ん中に出て
        /// 敵の攻撃を受け止める盾になっていた（2026-10-16 自分「鉱石が全然壁際に生成されないで真ん中とかに」）。
        /// 部屋の子のうち、壺・宝箱・鉱石・自然・裂け目のまとめ役の下に無い物だけを壁とみなす。
        /// </summary>
        bool IsRoomWall(Collider c)
        {
            if (c == null || c.isTrigger) return false;
            if (!c.transform.IsChildOf(transform)) return false;
            for (Transform t = c.transform; t != null && t != transform; t = t.parent)
            {
                string n = t.name;
                if (n == OreRootName || n == DungeonPotPlacer.PotRootName || n == DungeonChestPlacer.ChestRootName
                    || n == DungeonNatureDresser.RootName || n == DungeonWallCrackPlacer.RootName)
                    return false;
            }
            if (c.GetComponentInParent<ElementalOre>() != null) return false;
            if (c.GetComponentInParent<PotCrusherCore.PotBreakable>() != null) return false;
            if (c.GetComponentInParent<Health>() != null) return false;
            return true;
        }

        void SeedOccupied()
        {
            foreach (Transform child in transform)
            {
                if (child == null || child.name == OreRootName) continue;
                if (child.name.StartsWith("Wall", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (child.name.StartsWith("Floor", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (child.name.StartsWith("Ceil", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (child.GetComponent<DungeonSocket>() != null) continue;

                bool container = child.name == DungeonRoomDresser.SolidRootName
                    || child.name == DungeonRoomDresser.DecoRootName
                    || child.name == DungeonPotPlacer.PotRootName;
                if (container)
                {
                    foreach (Transform prop in child)
                        if (prop != null) MarkByRenderers(prop);
                }
                else
                {
                    MarkByRenderers(child);
                }
            }
        }

        void MarkByRenderers(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return;
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            // 床より 1m 以上浮いている = 天井・松明・壁飾り。足元は空いているので占有にしない
            //（DungeonPotPlacer と同じ判定。これが無いと天井タイルで部屋が全部埋まる）。
            if (TryGetFloorTop(b.center.x, b.center.z, out float floorY) && b.min.y > floorY + 1f)
                return;
            float r = Mathf.Max(b.extents.x, b.extents.z);
            if (r > 3f) return; // 部屋の構造まるごと、は障害物にしない
            _occupied.Add(new Vector4(b.center.x, b.center.y, b.center.z, Mathf.Max(0.35f, r)));
        }

        bool TryGetFloorTop(float x, float z, out float y)
        {
            y = 0f;
            bool found = false;
            for (int i = 0; i < _floors.Count; i++)
            {
                Bounds b = _floors[i];
                if (x < b.min.x || x > b.max.x || z < b.min.z || z > b.max.z) continue;
                if (!found || b.max.y > y) { y = b.max.y; found = true; }
            }
            return found;
        }

        bool IsFree(Vector3 p)
        {
            for (int i = 0; i < _occupied.Count; i++)
            {
                Vector4 o = _occupied[i];
                float dx = o.x - p.x, dz = o.z - p.z, min = o.w + footprintRadius;
                if (dx * dx + dz * dz < min * min) return false;
            }
            return true;
        }

        bool IsNearSocket(Vector3 p)
        {
            if (doorClearRadius <= 0f) return false;
            foreach (DungeonSocket s in GetComponentsInChildren<DungeonSocket>(true))
            {
                if (s == null) continue;
                Vector3 d = s.DoorPosition - p;
                d.y = 0f;
                if (d.sqrMagnitude < doorClearRadius * doorClearRadius) return true;
            }
            return false;
        }
    }
}
