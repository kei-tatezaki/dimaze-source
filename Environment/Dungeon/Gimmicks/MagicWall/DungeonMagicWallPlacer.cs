using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 層の生成と NavMesh の焼き上げが終わったあと、部屋と部屋のつなぎ目に魔法壁を置く。
    /// 階段・ボス部屋・強制戦闘部屋の入口には置かない（強制戦闘部屋は自分で封印を魔法壁にする）。
    /// 壁は割れる・吸えるので、どこに置いても詰むことはない（剣なら 4 振り、素手でも 8 発）。
    /// </summary>
    public static class DungeonMagicWallPlacer
    {
        struct Link
        {
            public DungeonSocket socket;
            public DungeonModule a;
            public DungeonModule b;
        }

        public static void PlaceForLayer(int depth, IReadOnlyList<DungeonModule> modules, Transform parent)
        {
            if (SpellEaterMinimalRules.NoMagicWalls) return;   // 2026-11-14 本人「魔法壁を消す」
            DungeonMagicWallSettings settings = DungeonMagicWallSettings.Instance;
            if (settings == null || settings.wallPrefab == null || modules == null || modules.Count == 0)
                return;

            List<Link> links = CollectLinks(modules);
            if (links.Count == 0)
                return;

            int placed = 0;
            var usedModules = new HashSet<DungeonModule>();

            // 1 層: スタート部屋から出る最初のつなぎ目に必ず。
            if (depth == 0 && settings.firstFloorStartExit)
            {
                for (int i = 0; i < links.Count; i++)
                {
                    Link l = links[i];
                    bool fromStart = (l.a != null && l.a.kind == ModuleKind.Start) || (l.b != null && l.b.kind == ModuleKind.Start);
                    if (!fromStart || IsExcluded(l.a) || IsExcluded(l.b))
                        continue;
                    if (Place(settings, l, parent, "最初の通路"))
                    {
                        placed++;
                        if (l.a != null) usedModules.Add(l.a);
                        if (l.b != null) usedModules.Add(l.b);
                        links.RemoveAt(i);
                    }
                    break;
                }
            }

            if (depth < settings.randomFromDepth || settings.maxRandomPerLayer <= 0 || settings.corridorChance <= 0f)
                return;

            // ランダム: つなぎ目を混ぜて、確率で置く。同じ部屋に 2 枚は置かない（行き来が面倒になりすぎる）。
            for (int i = links.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                Link t = links[i]; links[i] = links[j]; links[j] = t;
            }

            int random = 0;
            for (int i = 0; i < links.Count && random < settings.maxRandomPerLayer; i++)
            {
                Link l = links[i];
                if (IsExcluded(l.a) || IsExcluded(l.b))
                    continue;
                if ((l.a != null && usedModules.Contains(l.a)) || (l.b != null && usedModules.Contains(l.b)))
                    continue;
                if (Random.value > settings.corridorChance)
                    continue;
                if (!Place(settings, l, parent, "通路(ランダム)"))
                    continue;
                random++;
                placed++;
                if (l.a != null) usedModules.Add(l.a);
                if (l.b != null) usedModules.Add(l.b);
            }
        }

        /// <summary>別々のモジュールの開口が重なっている所＝つなぎ目。</summary>
        static List<Link> CollectLinks(IReadOnlyList<DungeonModule> modules)
        {
            var sockets = new List<DungeonSocket>();
            var owner = new Dictionary<DungeonSocket, DungeonModule>();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null)
                    continue;
                List<DungeonSocket> list = m.Sockets;
                for (int k = 0; k < list.Count; k++)
                {
                    DungeonSocket s = list[k];
                    if (s == null || s.ClosedByWall || !s.gameObject.activeInHierarchy)
                        continue;
                    if (s.GetComponent<DungeonStairDescentSocket>() != null || s.GetComponent<DungeonStairUpSocket>() != null)
                        continue;
                    sockets.Add(s);
                    owner[s] = m;
                }
            }

            var links = new List<Link>();
            var taken = new HashSet<DungeonSocket>();
            for (int i = 0; i < sockets.Count; i++)
            {
                DungeonSocket s = sockets[i];
                if (taken.Contains(s))
                    continue;
                for (int k = i + 1; k < sockets.Count; k++)
                {
                    DungeonSocket o = sockets[k];
                    if (taken.Contains(o) || owner[o] == owner[s])
                        continue;
                    if ((o.transform.position - s.transform.position).sqrMagnitude > 0.6f * 0.6f)
                        continue;
                    taken.Add(s);
                    taken.Add(o);
                    links.Add(new Link { socket = s, a = owner[s], b = owner[o] });
                    break;
                }
            }
            return links;
        }

        /// <summary>階段・ボス・強制戦闘部屋の口には置かない。</summary>
        static bool IsExcluded(DungeonModule m)
        {
            if (m == null)
                return false;
            if (m.kind == ModuleKind.Stair || m.kind == ModuleKind.Boss)
                return true;
            if (m.GetComponentInChildren<DungeonForcedCombatRoom>(true) != null)
                return true;
            if (m.GetComponentInChildren<DungeonKeyDoor>(true) != null)
                return true;
            return false;
        }

        static bool Place(DungeonMagicWallSettings settings, Link link, Transform parent, string reason)
        {
            Transform socket = link.socket.transform;
            Vector3 forward = socket.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f)
                return false;
            forward.Normalize();

            Vector3 floor = socket.position;
            if (Physics.Raycast(floor + Vector3.up * 1f, Vector3.down, out RaycastHit ground, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                floor.y = ground.point.y;

            Vector2 size = MeasureOpening(settings, floor, forward, out Vector3 center);
            MagicWall wall = Object.Instantiate(settings.wallPrefab, parent);
            wall.name = "MagicWall_" + reason;
            wall.transform.SetPositionAndRotation(center, Quaternion.LookRotation(forward, Vector3.up));
            wall.ConfigureAsDungeonWall(size);
            Debug.Log($"[DungeonMagicWallPlacer] {reason} に魔法壁を置いた: {link.a?.name} ⇔ {link.b?.name} 幅 {size.x:0.0}m 高さ {size.y:0.0}m at {center}", wall);
            return true;
        }

        /// <summary>
        /// 開口の左右の壁・天井まで測って、壁の大きさと中心（床の高さ）を決める。
        /// 2026-10-29 本人「最初の部屋の目の前に生成する魔法壁が通路全体を埋めてない」: ビルドで 1 層の並びが
        /// スタート ⇔ PlainHall_Long になったとき、左右を測る線がつなぎ目のすぐ横（9cm）で何かに当たり、幅が 2.3m（通路は 4m）になっていた。
        /// → 測る線は地形だけを数える（小物・壺・敵・トリガー・背の低いものは飛ばす）。
        ///   呼ぶ所はどれもつなぎ目＝開口の真ん中なので、左右の長いほうを半分の幅にして左右対称に置く。
        /// </summary>
        public static Vector2 MeasureOpening(DungeonMagicWallSettings settings, Vector3 floor, Vector3 forward, out Vector3 center)
        {
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            float half = settings.maxWidth * 0.5f;
            float fallbackHalf = settings.fallbackWidth * 0.5f;
            // 高さを変えて 3 本ずつ測り、いちばん遠い所までを開口とみなす（低い棚や吊り下げ物で狭くならないように）
            float l = -1f, r = -1f;
            foreach (float h in ProbeHeights)
            {
                Vector3 probe = floor + Vector3.up * h;
                l = Mathf.Max(l, Cast(probe, -right, half));
                r = Mathf.Max(r, Cast(probe, right, half));
            }
            float side;
            if (l < 0f && r < 0f) side = fallbackHalf;
            else side = Mathf.Max(l, r);
            float width = Mathf.Min(settings.maxWidth, side * 2f + 0.2f);
            center = floor;

            float height = settings.fallbackHeight;
            float up = Cast(floor + Vector3.up * 0.3f, Vector3.up, settings.maxHeight + 2f);
            if (up >= 0f)
                height = Mathf.Clamp(up + 0.3f + 0.1f, 2.2f, settings.maxHeight);
            return new Vector2(width, height);
        }

        static readonly float[] ProbeHeights = { 0.6f, 1.2f, 2.2f };

        /// <summary>地形（壁・柱・天井）に当たるまでの距離。当たらなければ -1。</summary>
        static float Cast(Vector3 from, Vector3 dir, float max)
        {
            RaycastHit[] hits = Physics.RaycastAll(from, dir, max, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = -1f;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (!IsStructure(hit.collider))
                    continue;
                if (best < 0f || hit.distance < best)
                    best = hit.distance;
            }
            return best;
        }

        /// <summary>壁・柱・天井のような地形か。壺・鉱石・敵・魔法壁・動く物・背の低い物は数えない。</summary>
        static bool IsStructure(Collider c)
        {
            if (c == null || c.isTrigger || c.attachedRigidbody != null)
                return false;
            if (!CombatLineOfSightUtility.IsEnvironmentOccluder(c))
                return false;
            if (c.GetComponentInParent<MagicWall>() != null)
                return false;
            if (c.GetComponentInParent<Health>() != null)
                return false;
            Bounds b = c.bounds;
            // 天井・床・梁は横に長い。壁・柱は背が高い。どちらでもない小さな物（壺・飾り・鉱石）は飛ばす
            bool tall = b.size.y >= 1.8f;
            bool wide = Mathf.Max(b.size.x, b.size.z) >= 2.5f;
            return tall || wide;
        }
    }
}
