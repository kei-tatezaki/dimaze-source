using UnityEngine;
using UnityEngine.Events;

namespace DungeonGen
{
    /// <summary>
    /// 壁に付ける筒。<see cref="Fire"/> されると、予告のあと石球を撃ち出す。
    ///
    /// ■ 設計の決めごと
    /// ・撃つ前に必ず予告を挟む（既定 0.5 秒）。筒の奥が光り、音が鳴る。
    ///   踏んだ本人が避けられる猶予であり、敵を誘い込む駆け引きの余地でもある。
    /// ・同時に出せる球は <see cref="maxActiveBalls"/> 個まで。
    ///   ボタンの上で敵が足踏みしても、球が部屋を埋め尽くすことはない。
    /// ・発射方向は <see cref="muzzle"/> の前方（水平成分）。生成器が部屋を回転させても、
    ///   発射の瞬間のワールド姿勢から計算するので向きはずれない。
    /// </summary>
    [DisallowMultipleComponent]
    public class TrapBallLauncher : MonoBehaviour
    {
        [Header("球")]
        [SerializeField] TrapRollingBall ballPrefab;

        [Tooltip("球が出てくる位置。前方（+Z）が発射方向。高さは球の中心（床 + 球の半径）に合わせる。")]
        [SerializeField] Transform muzzle;

        [Header("タイミング")]
        [Tooltip("ボタンが押されてから球が出るまでの予告時間。\n\n" +
                 "**0.6 秒は石球・つらら・マグマで共通の数字。**（MagmaVent_Design.md §4-5）\n" +
                 "体が覚えた 0.6 秒が部屋をまたいで通用するように、ここだけ変えないこと。")]
        [SerializeField, Range(0f, 2f)] float telegraphSeconds = 0.6f;

        [Tooltip("発射してから次を撃てるまでの最短間隔。")]
        [SerializeField, Min(0f)] float reloadSeconds = 1.5f;

        [Tooltip("同時に転がっていられる球の数。")]
        [SerializeField, Min(1)] int maxActiveBalls = 1;

        [Header("予告の見た目・音")]
        [Tooltip("予告中だけ表示するもの（筒の奥の光など）。")]
        [SerializeField] GameObject telegraphIndicator;
        [SerializeField] AudioSource audioSource;
        [SerializeField] AudioClip telegraphClip;
        [SerializeField] AudioClip fireClip;

        [Tooltip("予告中、プレイヤーが近いほど強くなる小さな揺れ。0 で無効。")]
        [SerializeField, Min(0f)] float telegraphShake = 0.08f;
        [SerializeField, Min(1f)] float shakeRange = 18f;

        [Header("床の攻撃予兆（敵の攻撃予兆と同じ仕組み）")]
        [Tooltip("ボタンが押されてから球が砕けるまで、球の通り道を床に帯で出す。\n\n" +
                 "・予兆中: 塗りが筒の側から奥へ伸び、満ちた瞬間に球が出る（敵の攻撃予兆と同じ読み方）\n" +
                 "・転がっている間: 球が通り過ぎた後ろは消し、まだ危ない前方だけを示す\n\n" +
                 "帯の幅は球の直径、長さは球が実際に止まる壁まで（球と同じ壁判定で測る）。\n" +
                 "**敵を避けさせる処理（NavMesh の穴）は入れない。** 敵が自分の罠で事故を起こすのが狙いのため。")]
        [SerializeField] bool showGroundTelegraph = true;

        [Tooltip("帯の縁の色。MagmaVent と同じ環境ギミック用の色で、敵の攻撃予兆（赤）と混ざらないようにする。")]
        [SerializeField] Color telegraphOutlineColor = new Color(1.00f, 0.42f, 0.10f, 0.95f);
        [SerializeField] Color telegraphFillColor = new Color(1.00f, 0.22f, 0.04f, 0.34f);
        [SerializeField, Range(0f, 0.4f)] float telegraphYOffset = 0.06f;
        [Tooltip("床を探すレイの層。予兆は筒の高さではなく、実際の床の高さに出す。")]
        [SerializeField] LayerMask groundMask = ~0;

        [SerializeField] UnityEvent onTelegraph;
        [SerializeField] UnityEvent onFired;

        float _telegraphTimer = -1f;
        float _nextFireTime;
        int _activeBalls;
        Transform _lastPresser;

        EnemyExpandingRangeTelegraph _band;
        TrapRollingBall _rollingBall;
        Vector3 _laneDir;
        Vector3 _laneFarPoint;   // 球の前端が止まる位置（床の高さ）
        float _laneFloorY;

        public bool IsBusy => _telegraphTimer >= 0f || Time.time < _nextFireTime || _activeBalls >= maxActiveBalls;

        void Awake()
        {
            if (telegraphIndicator != null) telegraphIndicator.SetActive(false);
        }

        /// <summary>ボタンから呼ばれる。撃てない状態なら何もしない。</summary>
        /// <summary>ボタンから呼ばれる。撃てない状態なら何もしない。</summary>
        public void Fire(Transform presser = null)
        {
            if (IsBusy || ballPrefab == null) return;

            _lastPresser = presser;
            _telegraphTimer = telegraphSeconds;
            if (telegraphIndicator != null) telegraphIndicator.SetActive(true);
            if (audioSource != null && telegraphClip != null) audioSource.PlayOneShot(telegraphClip);
            ShowGroundTelegraph();
            onTelegraph.Invoke();

            if (telegraphSeconds <= 0f) Launch();
        }

        [ContextMenu("Fire")]
        void FireForDebug() => Fire(null);

        void Update()
        {
            // 転がっている間は、球の後ろを消して前方だけを示す
            if (_rollingBall != null) UpdateRollingBand();

            if (_telegraphTimer < 0f) return;

            if (telegraphShake > 0f)
            {
                float near = NearFactor();
                if (near > 0f) GameplayCameraShake.Rumble(telegraphShake * near, 16f, 0.2f * near);
            }

            _telegraphTimer -= Time.deltaTime;

            if (_band != null && telegraphSeconds > 0f)
            {
                // 塗りの立ち上がりは速く（遅れて動くと予兆が予兆にならない。MagmaVent と同じ考え方）
                float x = Mathf.Clamp01(1f - _telegraphTimer / telegraphSeconds);
                _band.SetFill01(1f - (1f - x) * (1f - x));
            }

            if (_telegraphTimer <= 0f) Launch();
        }

        void Launch()
        {
            _telegraphTimer = -1f;
            _nextFireTime = Time.time + reloadSeconds;
            if (telegraphIndicator != null) telegraphIndicator.SetActive(false);

            Vector3 dir = FireDirection();
            Transform m = muzzle != null ? muzzle : transform;

            // 部屋と一緒に片付くよう、筒の子として作る（位置はワールドで動かす）
            TrapRollingBall ball = Instantiate(ballPrefab, m.position, Quaternion.LookRotation(dir, Vector3.up), transform);
            _activeBalls++;
            ball.Launch(dir, transform, _lastPresser, OnBallFinished);
            _rollingBall = ball;
            if (_band != null) _band.SetFill01(1f);

            if (audioSource != null && fireClip != null) audioSource.PlayOneShot(fireClip);
            onFired.Invoke();
        }

        Vector3 FireDirection()
        {
            Transform m = muzzle != null ? muzzle : transform;
            Vector3 dir = m.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) dir = transform.forward;
            dir.y = 0f;
            return dir.normalized;
        }

        // ---------------------------------------------------------------- 床の予兆の帯

        void ShowGroundTelegraph()
        {
            DisposeBand();
            if (!showGroundTelegraph || ballPrefab == null) return;

            Transform m = muzzle != null ? muzzle : transform;
            _laneDir = FireDirection();
            float r = ballPrefab.Radius;

            // 予兆は筒の高さではなく実際の床の高さに出す
            _laneFloorY = transform.position.y;
            if (Physics.Raycast(m.position + Vector3.up * 0.2f, Vector3.down, out RaycastHit hit,
                                r + 2f, groundMask, QueryTriggerInteraction.Ignore))
                _laneFloorY = hit.point.y;

            // 球の中心が進める距離を、球と同じ壁判定で測る
            float travel = ballPrefab.PredictTravel(m.position, _laneDir, transform);

            // 帯の手前端は筒の口（壁の面）、奥端は球の前端が止まる位置
            Vector3 near = Flat(transform.position);
            Vector3 centerEnd = Flat(m.position) + _laneDir * travel;
            _laneFarPoint = centerEnd + _laneDir * r;
            float length = Vector3.Dot(_laneFarPoint - near, _laneDir);

            _band = EnemyExpandingRangeTelegraph.SpawnRectangle(
                near, _laneDir, length, r * 2f,
                telegraphOutlineColor, telegraphFillColor,
                EnemyExpandingRangeTelegraph.RectTelegraphFillMode.NearToFar,
                telegraphYOffset);
            _band.SetFill01(0f);
        }

        void UpdateRollingBand()
        {
            if (_band == null) return;

            // 球の後端より後ろは、もう安全
            Vector3 near = Flat(_rollingBall.transform.position) - _laneDir * _rollingBall.Radius;
            float length = Vector3.Dot(_laneFarPoint - near, _laneDir);
            if (length <= 0.1f) return;

            _band.SetWorldPose(near, _laneDir);
            _band.SetRectangleLength(length);
            _band.SetFill01(1f);
        }

        Vector3 Flat(Vector3 p) => new Vector3(p.x, _laneFloorY, p.z);

        void DisposeBand()
        {
            if (_band == null) return;
            _band.Dispose();
            _band = null;
        }

        void OnDisable()
        {
            DisposeBand();
            _rollingBall = null;
        }

        void OnBallFinished()
        {
            _activeBalls = Mathf.Max(0, _activeBalls - 1);
            _rollingBall = null;
            DisposeBand();   // 球が砕けたら予兆も消す
        }

        float NearFactor()
        {
            var player = GameObject.FindWithTag("Player");
            if (player == null) return 0f;
            float d = Vector3.Distance(player.transform.position, transform.position);
            return Mathf.Clamp01(1f - d / shakeRange);
        }

        void OnDrawGizmosSelected()
        {
            Transform m = muzzle != null ? muzzle : transform;
            Gizmos.color = Color.red;
            Gizmos.DrawLine(m.position, m.position + m.forward * 30f);
        }
    }
}
