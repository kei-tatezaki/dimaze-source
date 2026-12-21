using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// <b>檻の間</b>（最初の部屋の閉じ込め・2026-11-13。本人 09:25「檻の間でいこう」）。最初にゴロツキがいる部屋で、ゴロツキは<b>部屋の真ん中で眠っている</b>。
    /// 部屋に入ると出入口に鉄の格子が落ち、ゴロツキが起きて襲ってくる。目標に「敵を倒せ」が出て、ゴロツキに印が付く。
    /// （未明は入口のスイッチ → 08:30「気づかれたら閉まる」→ 09:07 今の形。
    /// 本人 09:06「戦闘中に急に壁で塞がれたりいろいろバグりそう」: 戦いが始まる前に閉める。瞬間移動もしない。
    /// スイッチは <see cref="UseSwitch"/> で戻せる）
    /// 中の敵を全部倒すと格子が上がる。ゴロツキは籠手を必ず落とす（もう持っていなければ）。
    ///
    /// <para>
    /// 本人 2026-11-12「部屋の入り口にスイッチを用意して、最初の部屋でごろつきと Player を監禁しよう。
    /// 殺したら開く。その場合、サブクエストで敵を倒せって出てきて、ごろつきがマークされる」。
    /// 参考: ゼルダの「敵を全部倒すと開く部屋」（入ると格子が落ち、倒すと上がる・音で知らせる）、
    /// ベヨネッタ・ルイージマンションの「敵が残っている間だけ光る封印」、残りの数を出す作り（Sonic Rush など）。
    /// </para>
    ///
    /// <para>
    /// 格子は部屋の中心部分の出入口（トンネルの付け根）に落とす。トンネルの奥ではなく付け根なので、閉まる所が部屋から見える。
    /// 閉めるのは、プレイヤーが出入口から 1.2m 入って（入った瞬間に見えない壁が立ち、そのあと格子が降りる）、出入口の近く（2.5m）に誰もいない時だけ（格子の下敷き・挟まりを起こさない）。
    /// 眠っている間に外から殴られて起きた場合は、ゴロツキもプレイヤーも部屋の中に入るまで閉めない（外の敵を中へ瞬間移動させない）。
    /// </para>
    ///
    /// 置くのは <see cref="FirstRoomLockWatcher"/>。最小版（<see cref="SpellEaterMinimalRules.Enabled"/>）の 1 層目だけ。
    /// 設計: design/ゴロツキの隙_ナックル_最初の部屋_入れ替えUI_1112.md §3
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FirstRoomLockdown : MonoBehaviour
    {
        public const string QuestId = "sub.first_room";
        /// <summary>入口に踏むスイッチを置くか（11-13 未明の形）。既定は置かない（気づかれたら閉まる）。</summary>
        public static bool UseSwitch = false;
        const float LockDepth = 1.2f;       // 出入口からこれだけ入ったら閉める。閉めた瞬間に見えない壁（格子の当たり）が先に立つので、格子が降りる間にダッシュで逃げられない（本人 09:31）
        const float DoorClearance = 2.5f;   // 出入口からこの距離に誰かいる間は閉めない
        public static bool Log = true;

        enum State { Idle, Locked, Cleared, Done }

        DungeonModule _module;
        readonly List<DungeonDoorway> _doorways = new List<DungeonDoorway>();
        readonly List<FirstRoomGate> _gates = new List<FirstRoomGate>();
        readonly List<Health> _targets = new List<Health>();
        readonly List<Health> _assigned = new List<Health>();   // 置いた時にこの部屋にいた敵（徘徊して出て行っても、閉める時に連れ戻す）
        readonly List<FirstRoomTargetMarker> _markers = new List<FirstRoomTargetMarker>();
        Transform _plate;
        Transform _plateTop;
        float _plateTopBaseY;
        Renderer[] _plateGlow;
        MaterialPropertyBlock _mpb;
        Light _plateLight;
        Bounds _core;
        State _state = State.Idle;
        float _stateTime;
        float _nextCheck;
        float _nextClearCheck;
        float _playerOutsideSince = -1f;
        bool _targetsDown;
        AudioSource _audio2D;
        FirstRoomLockConfig _config;

        public bool IsLocked => _state == State.Locked;
        public bool IsFinished => _state == State.Cleared || _state == State.Done;
        public Bounds Core => _core;
        public Transform Plate => _plate;
        public IReadOnlyList<Health> Targets => _targets;

        const float PlateScale = 1.5f;
        const float PlateRadius = 0.9f * PlateScale;   // 板の見た目の半径（罠の板 1.8m × 1.5）
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly Color ArmedGlow = new Color(1f, 0.72f, 0.3f) * 1.6f;     // 罠（橙赤）と分けて金色
        static readonly Color PressedGlow = new Color(1f, 0.85f, 0.45f) * 4f;
        static readonly Color OffGlow = new Color(0.25f, 0.18f, 0.08f) * 0.3f;

        // ---------------------------------------------------------------- 置く

        /// <summary>部屋に付けて組み立てる。entrancePoint にいちばん近い出入口の内側にスイッチを置く。</summary>
        public static FirstRoomLockdown Install(DungeonModule module, Vector3 entrancePoint)
        {
            if (module == null) return null;
            var existing = module.GetComponent<FirstRoomLockdown>();
            if (existing != null) return existing;
            var room = module.gameObject.AddComponent<FirstRoomLockdown>();
            room.Build(module, entrancePoint);
            return room;
        }

        /// <summary>
        /// 最初の檻の間（1 層目）のゴロツキの殻を「割れる寸前」にする（2026-11-14 本人「最初のごろつきだけ、割れる寸前の殻にする」）。
        /// どの技でも 1 回で割れる → 食べた突進を返せば割れる。
        /// </summary>
        public static bool BrinkShellsInFirstRoom = true;
        public void MakeShellsBrink()
        {
            if (!BrinkShellsInFirstRoom) return;
            foreach (Health h in _assigned)
            {
                if (h == null) continue;
                var plates = h.GetComponentInParent<GorotsukiShellPlates>();
                if (plates == null) plates = h.GetComponentInChildren<GorotsukiShellPlates>();
                if (plates != null) plates.MakeBrink();
                // 体力も残り 1 割（2026-11-14 本人「今死にそうですよって HP バーでもアピールしたい」）
                if (FirstRoomHealthRatio > 0f && FirstRoomHealthRatio < 1f && !h.IsDead)
                {
                    h.SetVitality(Mathf.Max(1f, h.maxHealth * FirstRoomHealthRatio), h.maxHealth);
                    var ai = h.GetComponentInParent<GorotsukiCombatAI>();
                    if (ai != null) ai.RebaseSleepHealth();
                }
            }
        }
        public static float FirstRoomHealthRatio = 0.1f;

        void Build(DungeonModule module, Vector3 entrancePoint)
        {
            _module = module;
            _config = FirstRoomLockConfig.Load();
            _mpb = new MaterialPropertyBlock();
            _audio2D = gameObject.AddComponent<AudioSource>();
            _audio2D.playOnAwake = false;
            _audio2D.spatialBlend = 0f;

            DungeonDoorway entrance = null;
            float best = float.MaxValue;
            foreach (DungeonSocket s in module.Sockets)
            {
                if (s == null || s.ClosedByWall || s.Doorway == null || s.Doorway.IsClosed) continue;
                _doorways.Add(s.Doorway);
                float d = Planar(s.transform.position - entrancePoint).sqrMagnitude;
                if (d < best) { best = d; entrance = s.Doorway; }
            }

            _core = ComputeCoreBounds();
            foreach (DungeonDoorway d in _doorways)
                _gates.Add(FirstRoomGate.Create(transform, d.transform));
            if (UseSwitch && entrance != null)
                BuildPlate(entrance.transform);

            // この部屋の敵を、部屋の真ん中（入口から遠い側）で眠らせる。湧き場所がトンネルの中のこともあるので、置く時に一度だけ動かす
            // （まだプレイヤーは開始部屋にいる。戦闘中の瞬間移動はしない）
            // 眠らせるのはゴロツキだけ（ウィザードなどは眠らせても歩き回ったり瞬間移動したりする → 閉める時に部屋の中にいれば相手に数える）
            CollectTargets(true);
            foreach (Health h in _targets)
                if (GorotsukiOf(h) != null) _assigned.Add(h);
            for (int i = 0; i < _assigned.Count; i++)
            {
                Health h = _assigned[i];
                // 何かの拍子に外で倒しても、籠手は必ず落とす
                if (GorotsukiOf(h) != null) GorotsukiGauntletDrop.GuaranteeFor(h.transform);
                PutToSleep(h, entrancePoint, i);
            }
            _targets.Clear();

            if (Log) Debug.Log($"[FirstRoom] {module.name} に閉じ込めを置いた（出入口 {_doorways.Count}・中心 {_core.center:F1} 大きさ {_core.size:F1}・スイッチ {(_plate != null ? _plate.position.ToString("F1") : "なし")}）", this);
        }

        Bounds ComputeCoreBounds()
        {
            var floors = new List<Bounds>();
            _module.CollectFloorFootprints(floors);
            bool any = false;
            Bounds b = default;
            foreach (Bounds f in floors)
            {
                if (!InsideCore(f.center, 0.1f)) continue;
                if (!any) { b = f; any = true; } else b.Encapsulate(f);
            }
            if (!any) b = _module.WorldBoundsCached();
            return b;
        }

        /// <summary>部屋の中心部分（どのトンネルにも入っていない）か。</summary>
        public bool InsideCore(Vector3 p, float margin = 0.2f)
        {
            if (_module == null || !_module.ContainsWorldPositionXZ(p)) return false;
            for (int i = 0; i < _doorways.Count; i++)
            {
                Transform d = _doorways[i] != null ? _doorways[i].transform : null;
                if (d == null) continue;
                if (Vector3.Dot(Planar(p - d.position), Planar(d.forward).normalized) > -margin) return false;
            }
            return true;
        }

        void BuildPlate(Transform doorway)
        {
            Vector3 inward = -Planar(doorway.forward).normalized;
            Vector3 pos = doorway.position + inward * 3.2f;
            if (Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                pos.y = hit.point.y;

            GameObject go;
            if (_config != null && _config.platePrefab != null)
            {
                go = Instantiate(_config.platePrefab);
                // 罠の踏み板の動き（球を撃つ・勝手に場所を変える）は外して、見た目だけ使う
                foreach (var trap in go.GetComponentsInChildren<TrapPressurePlate>(true)) DestroyImmediate(trap);
                foreach (var col in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                DestroyImmediate(go.GetComponent<Collider>());
                go.transform.localScale = new Vector3(1.8f, 0.03f, 1.8f);
            }
            go.name = "FirstRoomSwitch";
            go.transform.SetParent(transform, true);
            go.transform.SetPositionAndRotation(pos + Vector3.up * 0.005f, Quaternion.LookRotation(inward, Vector3.up));
            go.transform.localScale = go.transform.localScale * PlateScale;
            _plate = go.transform;

            var glow = new List<Renderer>();
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.Contains("Glow") || r.name.Contains("Rune") && !r.name.Contains("Center")) glow.Add(r);
                if (r.name == "PlateTop") { _plateTop = r.transform; _plateTopBaseY = _plateTop.localPosition.y; }
            }
            _plateGlow = glow.ToArray();
            _plateLight = go.GetComponentInChildren<Light>(true);
            SetPlateGlow(ArmedGlow);
            ClearFoliageOnPlate(pos);
        }

        bool _foliageRecheck;

        /// <summary>スイッチの上に生えた草・花を隠す（板が見えないとスイッチだと分からない）。当たりの無い背の低い飾りだけ。</summary>
        void ClearFoliageOnPlate(Vector3 center)
        {
            float r = PlateRadius + 0.5f;
            int hidden = 0;
            foreach (var rend in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (rend == null || !rend.enabled || rend.transform.IsChildOf(_plate)) continue;
                if (!(rend is MeshRenderer) && !(rend is SpriteRenderer)) continue;   // 草・花の板だけ（粒・線・キャラは触らない）
                Bounds b = rend.bounds;
                if (b.size.y > 1.4f || Mathf.Max(b.size.x, b.size.z) > 2.5f) continue;
                if (Planar(b.center - center).magnitude > r || Mathf.Abs(b.min.y - center.y) > 0.6f) continue;
                if (rend.GetComponentInParent<Collider>() != null || rend.GetComponentInChildren<Collider>() != null) continue;
                if (rend.GetComponentInParent<Health>() != null) continue;
                rend.enabled = false;
                hidden++;
            }
            if (Log && hidden > 0) Debug.Log($"[FirstRoom] スイッチの上の草・花を {hidden} 個隠した", this);
        }

        // ---------------------------------------------------------------- 毎フレーム

        void Update()
        {
            _stateTime += Time.deltaTime;
            switch (_state)
            {
                case State.Idle: TickIdle(); break;
                case State.Locked: TickLocked(); break;
            }
        }

        void TickIdle()
        {
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * Mathf.PI * 2f / 1.6f);
            SetPlateGlow(ArmedGlow * pulse);

            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.1f;

            // 草・花は部屋より後に撒かれることがある → 少したってからもう一度隠す
            if (!_foliageRecheck && _stateTime > 2f && _plate != null) { _foliageRecheck = true; ClearFoliageOnPlate(_plate.position); }

            // 外から倒してしまったら、閉じ込めはしない
            // （前は Time.frameCount % 5 を重ねていた → fps によっては一度も通らなかった・2026-11-13 見回り）
            bool clearCheck = Time.time >= _nextClearCheck;
            if (clearCheck) _nextClearCheck = Time.time + 0.5f;
            if (clearCheck && !AnyAssignedAlive() && CollectTargets(false) == 0)
            {
                // 閉まる前に（外から）倒した: 目標を出してすぐ達成にする（本人 09:26「出る前に倒されたら、すぐにでて、クリアにする」）
                if (_assigned.Count > 0) StartCoroutine(CoQuickClear());
                else Finish(State.Done, "中の敵がもういない");
                return;
            }

            Transform player = ResolvePlayer();
            if (player == null) return;
            Vector3 p = player.position;
            bool onPlate = _plate != null && Planar(p - _plate.position).magnitude <= PlateRadius && Mathf.Abs(p.y - _plate.position.y) < 1.6f;
            if (!onPlate && !InsideCore(p, LockDepth)) return;
            // 起きている（外で殴られて起きた）この部屋の敵が、まだ部屋の外にいるなら待つ（追ってきて中に入ったら閉める）
            foreach (Health h in _assigned)
            {
                if (h == null || h.IsDead || !h.gameObject.activeInHierarchy || InsideCore(h.transform.position, 1.5f)) continue;
                var ai = GorotsukiOf(h);
                if (ai != null && !ai.IsSleeping && ai.IsEngagedWithPlayer) return;   // 追ってきている途中
            }
            if (SomeoneNearDoorway(player)) return;
            Lock(player, onPlate ? "スイッチを踏んだ" : "部屋に入った");
        }

        void TickLocked()
        {
            for (int i = _markers.Count - 1; i >= 0; i--)
                if (_markers[i] == null) _markers.RemoveAt(i);
            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.25f;
            if (AllTargetsDown())
            {
                StartCoroutine(CoClear());
                return;
            }
            // 閉じている間にプレイヤーが部屋の外へ戻された（落下で開始地点へ・壁抜け）→ 開ける。開けないと外から倒せず詰む（2026-11-13 見回り）
            Transform player = ResolvePlayer();
            bool outside = player != null && !InsideCore(player.position, -0.6f)
                && !(_module != null && _module.ContainsWorldPositionXZ(player.position) && Mathf.Abs(player.position.y - _core.min.y) < 4f);
            if (!outside) { _playerOutsideSince = -1f; return; }
            if (_playerOutsideSince < 0f) _playerOutsideSince = Time.time;
            else if (Time.time - _playerOutsideSince > 1.5f) Unlock("プレイヤーが部屋の外に出た");
        }

        /// <summary>閉じたのを取りやめて、入る前に戻す（格子を上げる・目標を外す）。敵は起きたまま。もう一度入れば閉まり直す。</summary>
        void Unlock(string reason)
        {
            if (Log) Debug.Log($"[FirstRoom] 閉じ込めをやめる（{reason}）", this);
            _state = State.Idle;
            _stateTime = 0f;
            _playerOutsideSince = -1f;
            foreach (var m in _markers) if (m != null) Destroy(m.gameObject);
            _markers.Clear();
            foreach (var g in _gates) if (g != null) g.Raise();
            DungeonCombatRoomContainment.Unregister(this);
            QuestLog.Abandon(QuestId);
            _targets.Clear();
        }

        // ---------------------------------------------------------------- 閉める

        void Lock(Transform player, string reason)
        {
            CollectTargets(true);
            foreach (Health h in _assigned)
                if (h != null && !h.IsDead && h.gameObject.activeInHierarchy && !_targets.Contains(h)) _targets.Add(h);
            if (_targets.Count == 0)
            {
                Finish(State.Done, "中の敵がいない");
                return;
            }
            _state = State.Locked;
            _stateTime = 0f;
            if (Log) Debug.Log($"[FirstRoom] 閉める（{reason}）。敵 {_targets.Count}", this);

            // 部屋の中（格子の内側）の敵だけを倒す相手にする。外の敵は閉じ込めない
            _targets.RemoveAll(h => h == null || !InsideCore(h.transform.position, 0f));
            if (_targets.Count == 0)
            {
                Finish(State.Done, "部屋の中に敵がいない");
                return;
            }

            foreach (Health h in _targets)
            {
                if (h.GetComponentInParent<GorotsukiCombatAI>() != null || h.GetComponentInChildren<GorotsukiCombatAI>() != null)
                    GorotsukiGauntletDrop.GuaranteeFor(h.transform);
                _markers.Add(FirstRoomTargetMarker.Attach(h));
            }

            if (_plateTop != null) _plateTop.localPosition = new Vector3(_plateTop.localPosition.x, _plateTopBaseY - 0.045f, _plateTop.localPosition.z);
            if (_config != null && _config.plateClick != null && _plate != null) AudioSource.PlayClipAtPoint(_config.plateClick, _plate.position, 1f);
            StartCoroutine(CoPlateFlash());

            for (int i = 0; i < _gates.Count; i++)
                _gates[i].Drop(0.12f + i * 0.07f, _config != null ? _config.gateSlam : null);

            DungeonCombatRoomContainment.Register(this, _core, 0.85f);
            BeginQuest();
            StartCoroutine(CoWake(player));
        }

        /// <summary>格子が落ちきってから起こす（閉まる → 起きる の順に見せる）。</summary>
        IEnumerator CoWake(Transform player)
        {
            yield return new WaitForSeconds(0.12f + _gates.Count * 0.07f + 0.45f);
            foreach (Health h in _targets)
            {
                var ai = GorotsukiOf(h);
                if (ai != null && ai.IsSleeping) ai.WakeUp(player);
                else if (h != null) { var st = EnemyStance.ResolveIn(h); if (st != null && !st.IsHostile) st.MakeHostile(player, false); }
            }
        }

        static GorotsukiCombatAI GorotsukiOf(Health h)
        {
            if (h == null) return null;
            var ai = h.GetComponentInParent<GorotsukiCombatAI>();
            return ai != null ? ai : h.GetComponentInChildren<GorotsukiCombatAI>();
        }

        /// <summary>出入口の格子の近く（DoorClearance）に、プレイヤー以外の誰か（敵）がいるか。プレイヤー自身は LockDepth で離れている。</summary>
        bool SomeoneNearDoorway(Transform player)
        {
            foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
            {
                if (h == null || h.IsDead || !h.gameObject.activeInHierarchy || h.CompareTag("Player")) continue;
                // 敵だけを数える（仲間・壊せる物は数えない）。眠っている敵は動かないので数えない（出入口の近くで寝ると永久に閉まらなかった・2026-11-13 見回り）
                if (h.GetComponentInParent<EnemyCombatVitality>() == null && h.GetComponentInParent<GorotsukiCombatAI>() == null
                    && h.GetComponentInParent<EnemyStance>() == null) continue;
                var sleeper = GorotsukiOf(h);
                if (sleeper != null && sleeper.IsSleeping) continue;
                Vector3 p = h.transform.position;
                foreach (FirstRoomGate g in _gates)
                {
                    if (g == null) continue;
                    Vector3 d = p - g.transform.position;
                    if (Mathf.Abs(d.y) > 4f) continue;
                    float along = Vector3.Dot(d, g.transform.right), depth = Vector3.Dot(d, g.transform.forward);
                    if (Mathf.Abs(along) <= g.Width * 0.5f + 0.8f && Mathf.Abs(depth) < DoorClearance) return true;
                }
            }
            return false;
        }

        /// <summary>今この部屋（トンネルも含む）にいる生きた敵。EnemyStance が付いていない・まだ眠っている敵も拾う。</summary>
        int CollectTargets(bool all)
        {
            _targets.Clear();
            Bounds room = _module != null ? _module.WorldBoundsCached() : _core;
            foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
            {
                if (h == null || h.IsDead || !h.gameObject.activeInHierarchy || h.CompareTag("Player") || _targets.Contains(h)) continue;
                if (h.GetComponentInParent<EnemyCombatVitality>() == null && h.GetComponentInParent<GorotsukiCombatAI>() == null
                    && h.GetComponentInParent<EnemyStance>() == null) continue;
                Vector3 p = h.transform.position;
                if (p.y < room.min.y - 3f || p.y > room.max.y + 2f) continue;
                if (!_module.ContainsWorldPositionXZ(p)) continue;
                _targets.Add(h);
                if (!all) break;
            }
            return _targets.Count;
        }

        bool AnyAssignedAlive()
        {
            foreach (Health h in _assigned)
                if (h != null && !h.IsDead) return true;   // 遠くて眠っている（非表示の）敵も生きているうちは待つ
            return false;
        }

        /// <summary>部屋の真ん中（入口から遠い側に少し寄せる）へ移して眠らせる。置いた時（プレイヤーが来る前）だけ。</summary>
        void PutToSleep(Health h, Vector3 entrance, int index)
        {
            if (h == null) return;
            Vector3 away = Planar(_core.center - entrance);
            if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
            away.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, away);
            float reach = Mathf.Max(0f, Mathf.Min(_core.extents.x, _core.extents.z) * 0.3f);
            Vector3 target = _core.center + away * reach + side * ((index % 2 == 0 ? 1f : -1f) * 2.5f * ((index + 1) / 2));
            target.y = _core.min.y;
            Vector3 pos = h.transform.position;
            if (NavMesh.SamplePosition(target, out NavMeshHit hit, 4f, NavMesh.AllAreas)
                || NavMesh.SamplePosition(new Vector3(_core.center.x, _core.min.y, _core.center.z), out hit, 6f, NavMesh.AllAreas))
            {
                var agent = h.GetComponentInParent<NavMeshAgent>();
                if (agent == null) agent = h.GetComponentInChildren<NavMeshAgent>();
                if (agent != null && agent.isActiveAndEnabled) agent.Warp(hit.position);
                else h.transform.position = hit.position;
                pos = hit.position;
                // 入口の方を向いて眠る（入ってきたプレイヤーに顔が見える）
                Vector3 face = Planar(entrance - pos);
                if (face.sqrMagnitude > 0.01f) h.transform.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);
            }
            var ai = GorotsukiOf(h);
            if (ai != null) ai.BeginSleep(pos);
            else { var st = EnemyStance.ResolveIn(h); if (st != null) st.ForceNeutral(); }
            if (Log) Debug.Log($"[FirstRoom] {h.name} を部屋の真ん中で眠らせた → {pos:F1}", this);
        }

        bool AllTargetsDown()
        {
            for (int i = 0; i < _targets.Count; i++)
            {
                Health h = _targets[i];
                if (h == null || h.IsDead || !h.gameObject.activeInHierarchy) continue;
                if (h.transform.position.y < _core.min.y - 25f) continue;   // 床から落ちた
                return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- 開ける

        IEnumerator CoClear()
        {
            _state = State.Cleared;
            _stateTime = 0f;
            _targetsDown = true;
            QuestLog.Reevaluate();   // 「敵を倒せ」に線が引かれる
            if (Log) Debug.Log("[FirstRoom] 全部倒した。格子を上げる", this);
            foreach (var m in _markers) if (m != null) Destroy(m.gameObject);
            _markers.Clear();

            yield return new WaitForSeconds(1.1f);   // 倒した余韻（籠手が落ちる・達成の帯）を見せてから
            if (_config != null && _config.clearChime != null) _audio2D.PlayOneShot(_config.clearChime, 0.8f);
            yield return new WaitForSeconds(0.25f);
            if (_config != null && _config.gateOpen != null) _audio2D.PlayOneShot(_config.gateOpen, 0.9f);
            foreach (var g in _gates) g.Raise();
            DungeonCombatRoomContainment.Unregister(this);
            SetPlateGlow(OffGlow);
        }

        IEnumerator CoQuickClear()
        {
            _state = State.Cleared;
            _targets.Clear();
            _targets.AddRange(_assigned);
            if (Log) Debug.Log("[FirstRoom] 閉まる前に倒された。目標を出してすぐ達成にする", this);
            BeginQuest();
            yield return new WaitForSecondsRealtime(2.2f);   // 「新しい目標」の帯を見せてから
            _targetsDown = true;
            QuestLog.Reevaluate();
            SetPlateGlow(OffGlow);
        }

        void Finish(State state, string reason)
        {
            _state = state;
            foreach (var m in _markers) if (m != null) Destroy(m.gameObject);
            _markers.Clear();
            SetPlateGlow(OffGlow);
            if (_plateLight != null) _plateLight.enabled = false;
            if (Log) Debug.Log($"[FirstRoom] 閉じ込めはしない（{reason}）", this);
        }

        void OnDestroy()
        {
            // 閉じたまま（または達成待ちのまま）層ごと消えた（死んで作り直し・タイトルへ）: 目標を残さない。
            // 前は条件に this == null があり、拠点で残った目標が次の出来事で勝手に「達成」になっていた（2026-11-13 見回り）
            if (!_targetsDown) QuestLog.Abandon(QuestId);
        }

        void OnDisable()
        {
            DungeonCombatRoomContainment.Unregister(this);
            foreach (var m in _markers) if (m != null) Destroy(m.gameObject);
            _markers.Clear();
        }

        // ---------------------------------------------------------------- 目標

        void BeginQuest()
        {
            // 「檻の間：敵を倒せ（0/1）」（本人 09:25「檻の間でいこう」）。倒した数は表示のたびに数え直す
            var def = new QuestDefinition(QuestId, QuestCategory.Floor, null) { Priority = -100 };
            def.AddStep(new QuestStepDefinition("quest.sub.cage_defeat", new LiveCount(CountDefeated), _targets.Count)
                .With(new ConditionObjective(() => _targetsDown)));
            QuestLog.Begin(def);
        }

        int CountDefeated()
        {
            int n = 0;
            foreach (Health h in _targets)
                if (h == null || h.IsDead || !h.gameObject.activeInHierarchy) n++;
            return n;
        }

        /// <summary>文言の {0} に入れる「今の数」。文字にするたびに数え直す（目標の欄が読み直すと数が進む）。</summary>
        sealed class LiveCount
        {
            readonly System.Func<int> _get;
            public LiveCount(System.Func<int> get) { _get = get; }
            public override string ToString() { try { return _get().ToString(); } catch { return "0"; } }
        }

        // ---------------------------------------------------------------- スイッチの光

        IEnumerator CoPlateFlash()
        {
            float t = 0f;
            while (t < 0.5f)
            {
                t += Time.deltaTime;
                SetPlateGlow(Color.Lerp(PressedGlow, ArmedGlow * 0.5f, t / 0.5f));
                yield return null;
            }
            SetPlateGlow(ArmedGlow * 0.35f);   // 閉じている間はうっすら（もう押せない）
        }

        void SetPlateGlow(Color c)
        {
            if (_plateGlow == null) return;
            foreach (var r in _plateGlow)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionId, c);
                r.SetPropertyBlock(_mpb);
            }
            if (_plateLight != null)
            {
                _plateLight.color = new Color(1f, 0.78f, 0.4f);
                _plateLight.intensity = c.maxColorComponent * 1.5f;
            }
        }

        // ---------------------------------------------------------------- 小物

        static Transform s_player;
        static Transform ResolvePlayer()
        {
            if (s_player == null)
            {
                var go = GameObject.FindWithTag("Player");
                s_player = go != null ? go.transform : null;
            }
            return s_player;
        }

        static Vector3 Planar(Vector3 v) { v.y = 0f; return v; }
    }
}
