using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace DungeonGen
{
    /// <summary>
    /// 踏むと発動する床のボタン。プレイヤーも敵も押せる。
    ///
    /// ■ 設計の決めごと
    /// ・直径はプレイヤーの体の直径の約 2 倍（既定 1.8m）。通路（4m）を塞がず、避けて通れる。
    /// ・「押した」の判定は体の中心が板の上に来たとき。かすっただけでは押さない。
    /// ・足が板から離れている者（浮遊する敵など）は押せない。敵ごとの個性になる。
    /// ・押された瞬間に 1 回だけ発動する。乗り続けても連射しない。
    ///   全員が降りてから <see cref="rearmDelaySeconds"/> 経つと再び押せる。
    /// ・敵が押しても発動する。敵が自分の罠で事故を起こすのがこの罠の面白さの本体。
    ///
    /// 当たり判定のコライダーは持たない（足元の 7cm の段差で引っかからないように）。
    /// 検出は毎フレームの OverlapBox で行う。
    /// </summary>
    [DisallowMultipleComponent]
    public class TrapPressurePlate : MonoBehaviour
    {
        [Header("大きさ")]
        [Tooltip("板の半径（m）。プレイヤーの体の直径（約 0.9m）の 2 倍 → 直径 1.8m → 半径 0.9m。")]
        [SerializeField, Min(0.1f)] float radius = 0.9f;

        [Tooltip("足がこの高さより上にある者は押せない（浮遊する敵を除外するため）。")]
        [SerializeField, Min(0.05f)] float maxFootHeight = 0.45f;

        [Tooltip("上方向の検出範囲。背の高い敵の体の中心も拾えるように。")]
        [SerializeField, Min(0.5f)] float detectHeight = 2.5f;

        [Header("誰が押せるか")]
        [SerializeField] bool triggeredByPlayer = true;
        [SerializeField] bool triggeredByEnemies = true;

        [Header("再装填")]
        [Tooltip("全員が降りてから、再び押せるようになるまでの秒数。")]
        [SerializeField, Min(0f)] float rearmDelaySeconds = 0.6f;

        [Header("配置")]
        [Tooltip("ON: 部屋の床の中からランダムな位置を選んで移動する（部屋が置かれた後、1 フレーム待ってから）。")]
        [SerializeField] bool randomizeInRoom = true;

        [Tooltip("部屋の壁からこれだけ離す（m）。")]
        [SerializeField, Min(0f)] float wallMargin = 1.5f;

        [Tooltip("つながっている筒からこれだけ離す（m）。踏んだ瞬間に目の前から球が出て避けようがない、を防ぐ。")]
        [SerializeField, Min(0f)] float minDistanceFromLaunchers = 4f;

        [Tooltip("置き場所を探す回数。壺や宝箱と重ならない場所が見つからなければ、元の位置のまま。")]
        [SerializeField, Min(1)] int maxPlacementAttempts = 40;

        [Header("つながる仕掛け")]
        [Tooltip("押されたら発射する筒。")]
        [SerializeField] List<TrapBallLauncher> launchers = new List<TrapBallLauncher>();

        [SerializeField] UnityEvent onPressed;

        [Header("見た目・音")]
        [Tooltip("押されたときに沈む部分。")]
        [SerializeField] Transform plateVisual;
        [Tooltip("押したときに沈む深さ。板の下の光る縁より下まで沈めると、縁の円が表に出て全体が光ってしまう。")]
        [SerializeField, Min(0f)] float pressDepth = 0.055f;

        [Header("光（目につく・押せるか分かる・押したと分かる）")]
        [Tooltip("状態に応じて光らせるレンダラ（縁の輪・表面の輪）。材質は発光付きにしておく。")]
        [SerializeField] Renderer[] glowRenderers;
        [Tooltip("足元を照らす小さな明かり。暗い部屋でも目に入るように。")]
        [SerializeField] Light glowLight;
        [Tooltip("押せる状態。ゆっくり明滅させる。")]
        [SerializeField, ColorUsage(false, true)] Color armedGlow = new Color(1f, 0.35f, 0.05f) * 1.6f;
        [Tooltip("押した瞬間の閃光。")]
        [SerializeField, ColorUsage(false, true)] Color pressedGlow = new Color(1f, 0.06f, 0.02f) * 3.5f;
        [Tooltip("押せない状態（押した直後・球が転がっていて撃てない間）。暗くくすませる。")]
        [SerializeField, ColorUsage(false, true)] Color inactiveGlow = new Color(0.35f, 0.06f, 0.03f) * 0.4f;
        [SerializeField, Min(0.1f)] float pulsePeriod = 1.4f;
        [SerializeField, Range(0f, 1f)] float pulseDepth = 0.45f;
        [SerializeField, Min(0.05f)] float pressFlashSeconds = 0.4f;
        [Tooltip("再び押せるようになった瞬間に、一度強く光らせる長さ。")]
        [SerializeField, Min(0.05f)] float rearmPingSeconds = 0.3f;
        [SerializeField, Min(0f)] float lightIntensityPerGlow = 2f;
        [SerializeField] AudioSource audioSource;
        [SerializeField] AudioClip clickClip;

        bool _armed = true;
        bool _placed;
        float _flashTimer;
        float _pingTimer;
        bool _wasActive;
        Color _glow;
        MaterialPropertyBlock _mpb;
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        bool _occupied;
        float _emptySince;
        float _visualBaseY;
        float _visualPressT;

        static readonly Collider[] _buffer = new Collider[32];

        /// <summary>今だれかが乗っているか（デバッグ・演出用）。</summary>
        public bool IsOccupied => _occupied;
        public bool IsArmed => _armed;
        public float Radius => radius;

        public IReadOnlyList<TrapBallLauncher> Launchers => launchers;

        public void SetLaunchers(IEnumerable<TrapBallLauncher> list)
        {
            launchers.Clear();
            if (list != null) launchers.AddRange(list);
        }

        void Awake()
        {
            if (plateVisual != null) _visualBaseY = plateVisual.localPosition.y;
        }

        System.Collections.IEnumerator Start()
        {
            if (!randomizeInRoom)
            {
                _placed = true;
                yield break;
            }

            // 生成器は部屋を置いた後に回転・移動させ、壺や宝箱もその後に置かれる。
            // それらが済んでから場所を決めるため 1 フレーム待つ。
            yield return null;
            PlaceRandomlyInRoom();
            _placed = true;
        }

        /// <summary>
        /// 部屋の床の中から、壁・筒・壺や宝箱と重ならない位置をランダムに選んで移動する。
        ///
        /// 乱数は生成に使ったシードと部屋の位置から作るので、違うシードなら違う場所、
        /// 同じシードで生成したマップなら毎回同じ場所になる
        /// （気になったマップを再現して確かめられるように）。
        /// </summary>
        [ContextMenu("Place Randomly In Room")]
        public void PlaceRandomlyInRoom()
        {
            if (!TryGetRoomFloorBounds(out Bounds floor))
                return;

            float floorY = transform.position.y;
            float minX = floor.min.x + wallMargin, maxX = floor.max.x - wallMargin;
            float minZ = floor.min.z + wallMargin, maxZ = floor.max.z - wallMargin;
            if (minX > maxX || minZ > maxZ)
                return;

            var module = GetComponentInParent<DungeonModule>();
            Vector3 anchor = module != null ? module.transform.position : transform.position;
            int seed;
            unchecked
            {
                seed = 17;
                // 生成に使ったシードを混ぜる。部屋の位置だけだと、スタートの次の部屋のように
                // 毎回同じ座標に来る部屋では、ボタンもいつも同じ場所になってしまう。
                seed = seed * 31 + ModularDungeonGenerator.LastBuildSeed;
                seed = seed * 31 + Mathf.RoundToInt(anchor.x * 10f);
                seed = seed * 31 + Mathf.RoundToInt(anchor.y * 10f);
                seed = seed * 31 + Mathf.RoundToInt(anchor.z * 10f);
                seed = seed * 31 + transform.GetSiblingIndex();
            }
            var rng = new System.Random(seed);

            Physics.SyncTransforms();
            for (int attempt = 0; attempt < maxPlacementAttempts; attempt++)
            {
                var p = new Vector3(
                    Mathf.Lerp(minX, maxX, (float)rng.NextDouble()),
                    floorY,
                    Mathf.Lerp(minZ, maxZ, (float)rng.NextDouble()));

                if (IsTooCloseToLauncher(p)) continue;
                if (IsBlocked(p, floorY)) continue;

                transform.position = p;
                return;
            }
        }

        /// <summary>
        /// 部屋本体の床の範囲。名前に floor を含むものの合計で、トンネル（Corr / Tunnel）の床は除く。
        /// 部屋は 90° 刻みでしか回らないので、ワールドの AABB でそのまま正しい範囲になる。
        /// </summary>
        bool TryGetRoomFloorBounds(out Bounds result)
        {
            result = default;
            var module = GetComponentInParent<DungeonModule>();
            if (module == null) return false;

            bool any = false;
            foreach (var r in module.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name;
                if (n.IndexOf("floor", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (n.IndexOf("Corr", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (n.IndexOf("Tunnel", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (r.transform.IsChildOf(transform)) continue;

                if (!any) { result = r.bounds; any = true; }
                else result.Encapsulate(r.bounds);
            }

            return any;
        }

        bool IsTooCloseToLauncher(Vector3 p)
        {
            for (int i = 0; i < launchers.Count; i++)
            {
                if (launchers[i] == null) continue;
                Vector3 d = launchers[i].transform.position - p;
                d.y = 0f;
                if (d.sqrMagnitude < minDistanceFromLaunchers * minDistanceFromLaunchers) return true;
            }
            return false;
        }

        /// <summary>床より高い物（壁・壺・宝箱・装飾・筒）と重なるか。人は数えない。</summary>
        bool IsBlocked(Vector3 p, float floorY)
        {
            Vector3 center = new Vector3(p.x, floorY + 1.0f, p.z);
            Vector3 half = new Vector3(radius + 0.1f, 0.9f, radius + 0.1f);
            int n = Physics.OverlapBoxNonAlloc(center, half, _buffer, Quaternion.identity, ~0,
                                               QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = _buffer[i];
                if (c == null || !c.enabled) continue;
                if (c.transform.IsChildOf(transform)) continue;
                if (c is CharacterController) continue;
                if (c.GetComponentInParent<Health>() != null) continue;
                if (c.bounds.max.y <= floorY + 0.15f) continue;   // 床そのもの
                return true;
            }
            return false;
        }


        void Update()
        {
            // 置き場所が決まるまでは反応しない（生成直後の一瞬に、元の位置で誤って押されないように）
            if (randomizeInRoom && !_placed) return;

            bool occupied = DetectOccupant(out Transform presser);

            if (occupied && !_occupied && _armed)
                Press(presser);

            if (!occupied)
            {
                if (_occupied) _emptySince = Time.time;
                if (!_armed && Time.time - _emptySince >= rearmDelaySeconds)
                    _armed = true;
            }

            _occupied = occupied;
            AnimateVisual();
        }

        void Press(Transform presser)
        {
            _armed = false;
            _flashTimer = pressFlashSeconds;
            if (audioSource != null && clickClip != null) audioSource.PlayOneShot(clickClip);

            for (int i = 0; i < launchers.Count; i++)
                if (launchers[i] != null) launchers[i].Fire(presser);

            onPressed.Invoke();
        }

        /// <summary>外部（デバッグ）から押す。</summary>
        [ContextMenu("Press")]
        public void PressForDebug()
        {
            _armed = true;
            Press(null);
        }

        bool DetectOccupant(out Transform presser)
        {
            presser = null;
            Vector3 center = transform.position + Vector3.up * (detectHeight * 0.5f);
            Vector3 half = new Vector3(radius + 0.6f, detectHeight * 0.5f, radius + 0.6f);
            int n = Physics.OverlapBoxNonAlloc(center, half, _buffer, transform.rotation, ~0,
                                               QueryTriggerInteraction.Ignore);

            float plateTop = transform.position.y;
            for (int i = 0; i < n; i++)
            {
                Collider c = _buffer[i];
                if (c == null || !c.enabled) continue;

                if (!IsEligible(c, out Transform who)) continue;

                Bounds b = c.bounds;

                // 足が板の近くにあること（浮いている者は押せない）
                if (b.min.y > plateTop + maxFootHeight) continue;

                // 体の中心が板の上にあること（水平距離）
                Vector3 d = b.center - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude > radius * radius) continue;

                presser = who;
                return true;
            }

            return false;
        }

        bool IsEligible(Collider c, out Transform who)
        {
            who = null;

            if (c.GetComponentInParent<TrapRollingBall>() != null) return false;

            var cc = c as CharacterController;
            Health hp = c.GetComponentInParent<Health>();
            bool isPlayer = (hp != null && hp.CompareTag("Player")) || c.CompareTag("Player")
                            || (cc != null && c.transform.root.CompareTag("Player"));

            if (isPlayer)
            {
                if (!triggeredByPlayer) return false;
                if (hp != null && hp.IsDead) return false;
                who = hp != null ? hp.transform : c.transform;
                return true;
            }

            if (hp == null || hp.IsDead) return false;
            if (!triggeredByEnemies) return false;
            who = hp.transform;
            return true;
        }

        /// <summary>
        /// 今押せば球が出るか。ボタンが装填済みで、つながっている筒のどれかが撃てる状態のとき。
        /// 球が転がっている間に踏んでも何も起きないので、その間は「押せない」と見せる。
        /// </summary>
        public bool IsActive
        {
            get
            {
                if (!_armed || (randomizeInRoom && !_placed)) return false;
                if (launchers.Count == 0) return true;
                for (int i = 0; i < launchers.Count; i++)
                    if (launchers[i] != null && !launchers[i].IsBusy) return true;
                return false;
            }
        }

        void AnimateVisual()
        {
            float dt = Time.deltaTime;
            bool active = IsActive;

            // --- 沈み込み: 乗っている間と押した直後は深く、押せない間は半分沈んだまま（使用済みの印）
            if (plateVisual != null)
            {
                float sinkTarget = (_occupied || _flashTimer > 0f) ? 1f : (active ? 0f : 0.5f);
                float speed = sinkTarget > _visualPressT ? 25f : 3f;   // 押すときは一瞬、戻るときはゆっくり
                _visualPressT = Mathf.MoveTowards(_visualPressT, sinkTarget, dt * speed);
                Vector3 p = plateVisual.localPosition;
                p.y = _visualBaseY - pressDepth * _visualPressT;
                plateVisual.localPosition = p;
            }

            // --- 光
            if (active && !_wasActive) _pingTimer = rearmPingSeconds;   // 押せるようになった合図
            _wasActive = active;

            Color target;
            if (active)
            {
                float s = 1f + pulseDepth * Mathf.Sin(Time.time * (2f * Mathf.PI / pulsePeriod));
                target = armedGlow * s;
            }
            else
            {
                target = inactiveGlow;
            }

            _glow = Color.Lerp(_glow, target, 1f - Mathf.Exp(-10f * dt));
            Color shown = _glow;

            if (_pingTimer > 0f)
            {
                shown = Color.Lerp(shown, armedGlow * 2.2f, _pingTimer / rearmPingSeconds);
                _pingTimer -= dt;
            }

            if (_flashTimer > 0f)
            {
                shown = Color.Lerp(shown, pressedGlow, _flashTimer / pressFlashSeconds);
                _flashTimer -= dt;
            }

            ApplyGlow(shown);
        }

        void ApplyGlow(Color c)
        {
            if (glowRenderers != null && glowRenderers.Length > 0)
            {
                if (_mpb == null) _mpb = new MaterialPropertyBlock();
                for (int i = 0; i < glowRenderers.Length; i++)
                {
                    Renderer r = glowRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(_mpb);
                    _mpb.SetColor(EmissionColorId, c);
                    r.SetPropertyBlock(_mpb);
                }
            }

            if (glowLight != null)
            {
                float peak = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                glowLight.intensity = peak * lightIntensityPerGlow;
                if (peak > 1e-4f) glowLight.color = new Color(c.r / peak, c.g / peak, c.b / peak);
            }
        }

        void OnDrawGizmos()
        {
            Gizmos.color = _armed ? new Color(1f, 0.6f, 0.1f, 0.9f) : new Color(0.5f, 0.5f, 0.5f, 0.9f);
            const int seg = 32;
            Vector3 prev = transform.position + transform.right * radius;
            for (int i = 1; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                Vector3 p = transform.position + (transform.right * Mathf.Cos(a) + transform.forward * Mathf.Sin(a)) * radius;
                Gizmos.DrawLine(prev, p);
                prev = p;
            }

            Gizmos.color = new Color(1f, 0.3f, 0.1f, 0.8f);
            foreach (var l in launchers)
                if (l != null) Gizmos.DrawLine(transform.position + Vector3.up * 0.1f, l.transform.position);
        }
    }
}
