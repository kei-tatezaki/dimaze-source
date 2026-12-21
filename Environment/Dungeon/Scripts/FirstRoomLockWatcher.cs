using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 層ができたら、<b>檻の間</b>（<see cref="FirstRoomLockdown"/>）にする部屋を 1 つ選んで付ける（2026-11-13）。
    ///
    /// <list type="bullet">
    /// <item><b>1 層目</b>: 開始部屋からつながりをたどって、いちばん近い「ゴロツキがいる普通の部屋」（最初の檻の間・ゴロツキと籠手の手ほどき）。</item>
    /// <item><b>2 層目から</b>: <b>迂回できる部屋</b>だけから選ぶ（本人 10:42「基本は、迂回ができる部屋が特別な部屋になるように生成したい」）。
    /// その部屋を通れなくしても、入口から階段・ほかの部屋へ行ける部屋＝輪の上にある部屋。無ければ行き止まりの寄り道の部屋。
    /// 通らないと先へ進めない部屋（つなぎ目の部屋）は選ばない。</item>
    /// </list>
    /// 檻の間は特別な部屋（本人 10:42「1」）。ほかの部屋の敵は今まで通り歩き回る。
    /// 最小版（<see cref="SpellEaterMinimalRules.Enabled"/>）のときだけ。層ごとに 1 回。
    /// 敵が後から湧く層でも拾えるよう、層ができてから 30 秒はゴロツキを探し続ける。
    /// 層の部屋の一覧は <see cref="RegisterLayer"/>（DungeonRunController が層を作った時に呼ぶ）。登録が無ければ開始部屋から探す（前の動き）。
    /// </summary>
    public sealed class FirstRoomLockWatcher : MonoBehaviour
    {
        public static bool Enabled = true;
        public static bool Log = true;

        // 今の層（DungeonRunController から）
        static int s_depth = -1;
        static readonly List<DungeonModule> s_modules = new List<DungeonModule>();
        static DungeonModule s_entry;
        static int s_layerSerial;
        static float s_registeredAt;

        int _doneSerial = -1;          // この層ではもう付けた（または諦めた）
        DungeonModule _doneStart;      // 登録が無い時の、前の動きの印
        DungeonModule _legacyStart;
        float _legacyFrom;
        int _searchSerial = -2;
        float _searchStart;
        float _next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_depth = -1; s_modules.Clear(); s_entry = null; s_layerSerial = 0; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindFirstObjectByType<FirstRoomLockWatcher>() != null) return;
            var go = new GameObject("[FirstRoomLockWatcher]");
            go.hideFlags = HideFlags.DontSave;
            DontDestroyOnLoad(go);
            go.AddComponent<FirstRoomLockWatcher>();
        }

        /// <summary>層ができた（敵を置いた後）。depth は 0 始まり（0 = 1 層目）。entry は 2 層目からの入口（1 層目は null で開始部屋）。</summary>
        public static void RegisterLayer(int depth, IReadOnlyList<DungeonModule> modules, DungeonModule entry)
        {
            s_depth = depth;
            s_modules.Clear();
            if (modules != null) for (int i = 0; i < modules.Count; i++) if (modules[i] != null) s_modules.Add(modules[i]);
            s_entry = entry;
            s_layerSerial++;
            s_registeredAt = Time.unscaledTime;
        }

        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            if (!Enabled || !SpellEaterMinimalRules.Enabled) return;

            if (s_layerSerial == 0)
            {
                TickLegacy();
                return;
            }
            // 登録した層が消えた（拠点へ戻った・手置きの層）: 何もしない（前は 0.5 秒ごとに重い探索を回し続けた・2026-11-13 見回り）
            if (s_modules.Count == 0 || s_modules.TrueForAll(m => m == null)) return;
            if (_doneSerial == s_layerSerial) return;
            // 層を作った直後の数フレームは、前の層もまだ表示されている（同じ原点）→ 前の層のゴロツキを拾わないよう 1 秒待つ
            if (Time.unscaledTime - s_registeredAt < 1f) return;
            if (_searchSerial != s_layerSerial) { _searchSerial = s_layerSerial; _searchStart = Time.unscaledTime; }

            DungeonModule entry = s_entry != null ? s_entry : s_modules.Find(m => m != null && m.kind == ModuleKind.Start);
            if (entry == null) { _doneSerial = s_layerSerial; return; }

            DungeonModule room = s_depth <= 0
                ? FindFirstGorotsukiRoom(entry, s_modules)
                : FindBypassableGorotsukiRoom(entry, s_modules);
            if (room != null)
            {
                if (Log) Debug.Log($"[FirstRoom] {s_depth + 1} 層の檻の間 → {room.name}（{(s_depth <= 0 ? "最初の部屋" : "迂回できる部屋")}）");
                var lockdown = FirstRoomLockdown.Install(room, ResolveEntrancePoint(entry));
                if (lockdown != null && s_depth <= 0) lockdown.MakeShellsBrink();   // 最初の檻の間だけ割れる寸前の殻（2026-11-14）
                _doneSerial = s_layerSerial;
                if (entry.kind == ModuleKind.Start) _doneStart = entry;
            }
            else if (Time.unscaledTime - _searchStart > 30f)
            {
                Debug.Log($"[FirstRoom] {s_depth + 1} 層: 檻の間にできる部屋が無かった（ゴロツキのいる{(s_depth <= 0 ? "" : "迂回できる")}部屋が無い）");
                _doneSerial = s_layerSerial;
            }
        }

        /// <summary>層の登録が無い時（シーンを直接開いた等）: 開始部屋から 1 層目の形で探す。</summary>
        void TickLegacy()
        {
            DungeonModule start = null;
            foreach (var m in FindObjectsByType<DungeonModule>(FindObjectsSortMode.None))
                if (m != null && m.kind == ModuleKind.Start && m.isActiveAndEnabled) { start = m; break; }
            if (start == null || start == _doneStart) return;
            if (start != _legacyStart) { _legacyStart = start; _legacyFrom = Time.unscaledTime; }
            if (Time.unscaledTime - _legacyFrom > 30f) return;   // 30 秒探して無ければ諦める
            var all = new List<DungeonModule>(FindObjectsByType<DungeonModule>(FindObjectsSortMode.None));
            DungeonModule room = FindFirstGorotsukiRoom(start, all);
            if (room != null)
            {
                var lockdown = FirstRoomLockdown.Install(room, ResolveEntrancePoint(start));
                if (lockdown != null) lockdown.MakeShellsBrink();
                _doneStart = start;
            }
        }

        /// <summary>入口の出口（つながっているつなぎ目）。</summary>
        static Vector3 ResolveEntrancePoint(DungeonModule entry)
        {
            foreach (var s in entry.Sockets)
                if (s != null && !s.ClosedByWall) return s.transform.position;
            return entry.WorldBoundsCached().center;
        }

        // ---------------------------------------------------------------- 1 層目: いちばん近いゴロツキの部屋

        static DungeonModule FindFirstGorotsukiRoom(DungeonModule start, List<DungeonModule> all)
        {
            var gorotsuki = FindObjectsByType<GorotsukiCombatAI>(FindObjectsSortMode.None);
            if (gorotsuki.Length == 0) return null;
            var seen = new HashSet<DungeonModule> { start };
            var queue = new Queue<DungeonModule>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                DungeonModule cur = queue.Dequeue();
                if (cur != start && cur.kind == ModuleKind.Room && HasLivingGorotsuki(cur, gorotsuki))
                    return cur;
                if (cur != start && cur.kind != ModuleKind.Corridor && cur.kind != ModuleKind.Junction && cur.kind != ModuleKind.Room)
                    continue;   // 宝物庫・階段の先はたどらない
                foreach (var next in all)
                {
                    if (next == null || seen.Contains(next) || !Connected(cur, next)) continue;
                    seen.Add(next);
                    queue.Enqueue(next);
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- 2 層目から: 迂回できる部屋

        /// <summary>
        /// 輪の上にある部屋（取り除いても、入口からほかの全部の部屋へ行ける・出入口 2 つ以上）を先に、
        /// 無ければ行き止まりの寄り道の部屋（出入口 1 つ・入口の隣ではない）から、ゴロツキのいる部屋を選ぶ。
        /// </summary>
        static DungeonModule FindBypassableGorotsukiRoom(DungeonModule entry, List<DungeonModule> all)
        {
            var gorotsuki = FindObjectsByType<GorotsukiCombatAI>(FindObjectsSortMode.None);
            if (gorotsuki.Length == 0) return null;

            var nodes = all.FindAll(m => m != null);
            var adj = new Dictionary<DungeonModule, List<DungeonModule>>();
            foreach (var a in nodes) adj[a] = new List<DungeonModule>();
            for (int i = 0; i < nodes.Count; i++)
                for (int j = i + 1; j < nodes.Count; j++)
                    if (Connected(nodes[i], nodes[j])) { adj[nodes[i]].Add(nodes[j]); adj[nodes[j]].Add(nodes[i]); }

            int reachableAll = CountReachable(entry, null, adj);
            var loop = new List<DungeonModule>();
            var deadEnd = new List<DungeonModule>();
            foreach (var m in nodes)
            {
                if (m == entry || m.kind != ModuleKind.Room) continue;
                if (!HasLivingGorotsuki(m, gorotsuki)) continue;
                int degree = adj[m].Count;
                if (degree >= 2 && CountReachable(entry, m, adj) == reachableAll - 1) loop.Add(m);       // 取り除いてもほかは全部つながる
                else if (degree == 1 && !adj[m].Contains(entry)) deadEnd.Add(m);                         // 寄り道の行き止まり
            }
            var pick = loop.Count > 0 ? loop : deadEnd;
            if (pick.Count == 0) return null;
            return pick[Random.Range(0, pick.Count)];
        }

        static int CountReachable(DungeonModule from, DungeonModule removed, Dictionary<DungeonModule, List<DungeonModule>> adj)
        {
            var seen = new HashSet<DungeonModule> { from };
            var stack = new Stack<DungeonModule>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                foreach (var n in adj[cur])
                {
                    if (n == removed || seen.Contains(n)) continue;
                    seen.Add(n);
                    stack.Push(n);
                }
            }
            return seen.Count;
        }

        static bool Connected(DungeonModule a, DungeonModule b)
        {
            foreach (var sa in a.Sockets)
            {
                if (sa == null || sa.ClosedByWall) continue;
                foreach (var sb in b.Sockets)
                {
                    if (sb == null || sb.ClosedByWall) continue;
                    if ((sa.transform.position - sb.transform.position).sqrMagnitude < 1f) return true;
                }
            }
            return false;
        }

        static bool HasLivingGorotsuki(DungeonModule m, GorotsukiCombatAI[] list)
        {
            Bounds b = m.WorldBoundsCached();
            foreach (var g in list)
            {
                if (g == null || !g.gameObject.activeInHierarchy) continue;
                var h = g.GetComponentInParent<Health>();
                if (h != null && h.IsDead) continue;
                Vector3 p = g.transform.position;
                if (p.y < b.min.y - 3f || p.y > b.max.y + 2f) continue;
                if (m.ContainsWorldPositionXZ(p)) return true;
            }
            return false;
        }
    }
}
