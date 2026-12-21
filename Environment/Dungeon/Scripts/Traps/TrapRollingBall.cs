using System;
using System.Collections.Generic;
using PotCrusherCore;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 筒から撃ち出され、壁にぶつかるまでまっすぐ転がる石球。
    ///
    /// ■ 設計の決めごと（StoneBallTrap の考え方を引き継ぐ）
    /// ・プレイヤーには 1 回の通過で 1 回だけ当たる。並走しても連続ヒットしない。
    /// ・敵は同じ球で 1 体 1 回だけ。敵が押したボタンで敵が潰れるのが狙いだが、
    ///   即死にすると罠任せで片付いてしまうので、雑魚が 1 発では倒れない程度に抑える。
    /// ・壺は割りながら進む（壁扱いにしない）。
    /// ・止まるのは「壁」に当たったとき。人・壺・落ちているアイテム・トリガーは壁ではない。
    ///   出入口の開口はそのまま抜けて、トンネルの先の壁まで行く。
    /// ・物理コライダーは持たない。押し合いで人が壁に挟まる事故を起こさないため、
    ///   当たりはすべてスクリプトの距離判定で行う。
    /// </summary>
    [DisallowMultipleComponent]
    public class TrapRollingBall : MonoBehaviour
    {
        [Header("動き")]
        [Tooltip("球の半径（m）。床からの中心の高さもこれ。石球部屋の球は 1.6m。")]
        [SerializeField, Min(0.1f)] float radius = 1.6f;

        [Tooltip("最高速度（m/秒）。")]
        [SerializeField, Min(0.1f)] float speed = 9f;

        [Tooltip("最高速度に達するまでの秒数。筒から出た直後だけ少し遅い。")]
        [SerializeField, Min(0.01f)] float accelSeconds = 0.3f;

        [Tooltip("壁が見つからなかった場合の安全装置。この距離を進んだら砕ける。")]
        [SerializeField, Min(5f)] float maxTravel = 120f;

        [Tooltip("壁として扱うレイヤー。")]
        [SerializeField] LayerMask wallMask = ~0;

        [Header("プレイヤーへの当たり")]
        [SerializeField, Min(0f)] float playerDamage = 30f;
        [SerializeField, Min(0.1f)] float playerRadius = 0.45f;
        [SerializeField, Min(0.01f)] float knockbackSpeed = 0.4f;
        [SerializeField, Min(0.01f)] float knockbackUpSpeed = 4f;
        [SerializeField, Range(0.5f, 6f)] float knockbackImmunitySeconds = 2.0f;
        [SerializeField, Range(0.2f, 5f)] float downSeconds = 1.6f;

        [Header("敵への当たり")]
        [SerializeField] bool crushEnemies = true;
        [Tooltip("敵に与えるダメージ。一撃で倒すと罠が強すぎて攻略が単調になるので、" +
                 "雑魚（HP60）が 1 発では倒れない値にしている。")]
        [SerializeField, Min(1f)] float enemyDamage = 40f;
        [SerializeField, Min(0f)] float enemyHitMargin = 0.3f;

        [Header("壺")]
        [SerializeField] bool smashPots = true;

        [Header("激突")]
        [Tooltip("破砕済みプレハブ（StoneBall_Broken）。StoneShardCrumble が付いていればそれで崩す。")]
        [SerializeField] GameObject brokenPrefab;
        [SerializeField, Min(0f)] float crashShake = 0.6f;
        [SerializeField, Min(0f)] float hitShake = 0.5f;
        [SerializeField, Min(1f)] float shakeRange = 25f;
        [SerializeField] AudioSource rumbleLoop;
        [SerializeField] AudioClip crashClip;
        [SerializeField, Range(0f, 1f)] float crashVolume = 1f;
        [Tooltip("敵を轢いたときの音。")]
        [SerializeField] AudioClip enemyHitClip;
        [SerializeField, Range(0f, 1f)] float enemyHitVolume = 1f;
        [Tooltip("低めにすると巨石に轢かれた重さが出る。")]
        [SerializeField, Range(0.3f, 2f)] float enemyHitPitch = 0.8f;
        [SerializeField, Min(0.1f)] float crashSoundMinDistance = 3f;
        [SerializeField, Min(1f)] float crashSoundMaxDistance = 40f;

        Vector3 _dir;
        float _speed;
        float _traveled;
        bool _launched;
        bool _crashed;
        bool _hitThisPass;
        Transform _ignoreRoot;
        Transform _player;
        Health _playerHealth;
        PlayerKnockbackController _playerKnockback;
        Action _onFinished;
        WorldThreatMarker _threat;
        readonly HashSet<int> _crushed = new HashSet<int>();

        static readonly RaycastHit[] _castHits = new RaycastHit[32];
        static readonly Collider[] _overlap = new Collider[32];

        /// <summary>転がり始める。筒から呼ばれる。</summary>
        /// <param name="direction">水平の進行方向。</param>
        /// <param name="ignoreRoot">この下のコライダーは壁扱いしない（筒自身）。</param>
        /// <param name="presser">ボタンを押した者（今は記録のみ）。</param>
        /// <param name="onFinished">砕けて消えるときに呼ばれる。</param>
        public void Launch(Vector3 direction, Transform ignoreRoot, Transform presser, Action onFinished)
        {
            direction.y = 0f;
            _dir = direction.sqrMagnitude > 1e-4f ? direction.normalized : transform.forward;
            _ignoreRoot = ignoreRoot;
            _onFinished = onFinished;
            _speed = 0f;
            _traveled = 0f;
            _launched = true;

            ResolvePlayer();
            _threat = GetComponent<WorldThreatMarker>();
            if (_threat != null) _threat.Arm();
            if (rumbleLoop != null) { rumbleLoop.loop = true; rumbleLoop.Play(); }
        }

        void ResolvePlayer()
        {
            var go = GameObject.FindWithTag("Player");
            if (go == null) return;
            _player = go.transform;
            _playerHealth = go.GetComponent<Health>();
            _playerKnockback = go.GetComponent<PlayerKnockbackController>();
        }

        void Update()
        {
            if (!_launched || _crashed) return;

            _speed = Mathf.MoveTowards(_speed, speed, (speed / accelSeconds) * Time.deltaTime);
            float step = _speed * Time.deltaTime;

            // 先に壁を探し、ぶつかるならそこで止める
            if (FindWall(step, out float wallDistance))
            {
                Move(Mathf.Max(0f, wallDistance));
                Crash();
                return;
            }

            Move(step);

            if (_player == null) ResolvePlayer();
            TryHitPlayer();
            if (crushEnemies) TryCrushEnemies();
            if (smashPots) TrySmashPots();

            if (_traveled >= maxTravel) Crash();
        }

        void Move(float step)
        {
            transform.position += _dir * step;
            _traveled += step;

            Vector3 axis = Vector3.Cross(Vector3.up, _dir);
            transform.Rotate(axis, step / radius * Mathf.Rad2Deg, Space.World);
        }

        /// <summary>
        /// 進行方向に球を少し細くして投げ、最初に当たった「壁」までの距離を返す。
        /// 少し細くするのは、床や天井をこすって誤って止まらないため。
        /// </summary>
        bool FindWall(float step, out float distance)
        {
            distance = 0f;
            float castRadius = radius * 0.9f;
            int n = Physics.SphereCastNonAlloc(transform.position, castRadius, _dir, _castHits,
                                               step + 0.05f, wallMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _castHits[i];
                if (!IsWall(h.collider)) continue;

                // 開始時点で既に重なっている相手（distance 0, point 0）は、進行方向の先にあるときだけ壁とみなす
                if (h.distance <= 0f && h.point == Vector3.zero)
                {
                    Vector3 to = h.collider.bounds.center - transform.position;
                    to.y = 0f;
                    if (Vector3.Dot(to, _dir) <= 0f) continue;
                }

                if (h.distance < best) { best = h.distance; found = true; }
            }

            distance = found ? best : 0f;
            return found;
        }

        bool IsWall(Collider c) => IsWallFor(c, _ignoreRoot);

        bool IsWallFor(Collider c, Transform ignoreRoot)
        {
            if (c == null || c.isTrigger) return false;
            if (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)) return false;
            if (c.transform.IsChildOf(transform)) return false;
            if (c is CharacterController) return false;
            if (c.GetComponentInParent<Health>() != null) return false;
            if (c.GetComponentInParent<PotBreakable>() != null) return false;
            if (c.GetComponentInParent<TrapPressurePlate>() != null) return false;
            var rb = c.attachedRigidbody;
            if (rb != null && !rb.isKinematic) return false;   // 転がっている破片や落ちている物
            return true;
        }

        public float Radius => radius;

        /// <summary>
        /// start から direction へ転がしたとき、球の中心が進める距離（壁に当たって止まるまで）。
        /// 筒が床の予兆の帯の長さを決めるのに使う。
        ///
        /// **転がるときの壁判定（<see cref="FindWall"/>）と同じ太さ・同じ条件で測る。**
        /// ここがズレると「帯の外で止まる」「帯の先まで転がってくる」が起きて、予兆が嘘をつく。
        /// プレハブ（アセット）の上で呼んでも動く。
        /// </summary>
        public float PredictTravel(Vector3 start, Vector3 direction, Transform ignoreRoot)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 1e-6f) return 0f;
            direction.Normalize();

            RaycastHit[] hits = Physics.SphereCastAll(start, radius * 0.9f, direction, maxTravel, wallMask,
                                                      QueryTriggerInteraction.Ignore);
            float best = maxTravel;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
                if (!IsWallFor(h.collider, ignoreRoot)) continue;
                if (h.distance <= 0f && h.point == Vector3.zero)
                {
                    Vector3 to = h.collider.bounds.center - start;
                    to.y = 0f;
                    if (Vector3.Dot(to, direction) <= 0f) continue;
                }
                if (h.distance < best) best = h.distance;
            }
            return best;
        }

        void TryHitPlayer()
        {
            if (_player == null) return;

            float clearance = radius + playerRadius;
            float along = Vector3.Dot(transform.position - _player.position, _dir);

            if (_hitThisPass)
            {
                // 完全に追い越したら再び当たるようにする（通過ごとに 1 回）
                if (along > clearance + 0.6f) _hitThisPass = false;
                return;
            }

            Vector3 a = transform.position; a.y = 0f;
            Vector3 b = _player.position; b.y = 0f;
            if ((a - b).sqrMagnitude > clearance * clearance) return;

            // 高さも見る（段差の上下などで別の階にいる場合は当てない）
            if (Mathf.Abs(_player.position.y + 0.9f - transform.position.y) > radius + 1.2f) return;

            _hitThisPass = true;
            // 発生源に球を渡す（死因の表示と、敵のヘイト先の解決に使われる）
            if (_playerHealth != null && !_playerHealth.IsDead)
                _playerHealth.TakeDamage(playerDamage, DamageHitContext.AtPoint(_player.position + Vector3.up, -1, transform));
            if (_playerKnockback != null)
            {
                _playerKnockback.TryBeginKnockback(_dir, knockbackSpeed, knockbackUpSpeed);
                _playerKnockback.RequestDownDuration(downSeconds);
                _playerKnockback.GrantKnockbackImmunity(knockbackImmunitySeconds);
            }

            GameplayCameraShake.Impulse(hitShake, 0.5f, 30f, 1.6f);
        }

        void TryCrushEnemies()
        {
            int n = Physics.OverlapSphereNonAlloc(transform.position, radius + enemyHitMargin, _overlap, ~0,
                                                  QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = _overlap[i];
                if (c == null) continue;
                Health hp = c.GetComponentInParent<Health>();
                if (hp == null || hp.IsDead) continue;
                if (_player != null && hp.transform == _player) continue;
                if (hp.CompareTag("Player")) continue;
                if (!_crushed.Add(hp.GetInstanceID())) continue;

                Vector3 hitPoint = c.ClosestPoint(transform.position);
                hp.TakeDamage(enemyDamage, DamageHitContext.AtPoint(hitPoint, -1, transform));
                if (enemyHitClip != null) PlayDetachedOneShot(enemyHitClip, hitPoint, enemyHitVolume, enemyHitPitch);
                GameplayCameraShake.Impulse(hitShake * 0.5f * NearFactor(), 0.25f, 28f, 0.6f);
            }
        }

        void TrySmashPots()
        {
            int n = Physics.OverlapSphereNonAlloc(transform.position, radius + 0.2f, _overlap, ~0,
                                                  QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                Collider c = _overlap[i];
                if (c == null) continue;
                var pot = c.GetComponentInParent<PotBreakable>();
                if (pot == null || !_crushed.Add(pot.GetInstanceID())) continue;
                pot.ApplyDamage(9999f, c.ClosestPoint(transform.position), _dir, 2f);
            }
        }

        void Crash()
        {
            if (_crashed) return;
            _crashed = true;
            _launched = false;

            if (_threat != null) _threat.Disarm();
            if (rumbleLoop != null) rumbleLoop.Stop();
            if (crashClip != null) PlayDetachedOneShot(crashClip, transform.position, crashVolume, 1f);

            float near = NearFactor();
            if (crashShake > 0f && near > 0f) GameplayCameraShake.Impulse(crashShake * near, 0.6f, 28f, 1.8f * near);

            if (brokenPrefab != null)
            {
                GameObject debris = Instantiate(brokenPrefab, transform.position, transform.rotation);
                debris.transform.localScale = Vector3.Scale(debris.transform.localScale, transform.lossyScale);
                var crumble = debris.GetComponent<StoneShardCrumble>();
                if (crumble != null) crumble.Play(-_dir);
                else Destroy(debris, 7f);
            }

            _onFinished?.Invoke();
            _onFinished = null;
            Destroy(gameObject);
        }

        /// <summary>
        /// 球が消えた後も鳴り終わるまで残る一回きりの音。
        /// AudioSource.PlayClipAtPoint は減衰が既定値（対数・500m）固定で、遠くの激突音まで聞こえてしまうため、
        /// 転がる音の AudioSource と同じ減衰設定で鳴らす。
        /// </summary>
        /// <summary>
        /// 球が消えた後も鳴り終わるまで残る一回きりの音。
        /// AudioSource.PlayClipAtPoint は減衰が既定値（対数・500m）固定で、遠くの激突音まで聞こえてしまうため、
        /// 転がる音の AudioSource と同じ減衰設定で鳴らす。
        /// </summary>
        void PlayDetachedOneShot(AudioClip clip, Vector3 position, float volume, float pitch)
        {
            var go = new GameObject("TrapBallSound_" + clip.name);
            go.transform.position = position;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = crashSoundMinDistance;
            src.maxDistance = crashSoundMaxDistance;
            src.volume = volume;
            src.pitch = pitch;
            src.dopplerLevel = 0f;
            if (rumbleLoop != null) src.outputAudioMixerGroup = rumbleLoop.outputAudioMixerGroup;
            src.Play();
            Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 0.1f);
        }


        void OnDestroy()
        {
            // 部屋ごと片付けられた場合でも、筒の「転がっている数」を戻す
            _onFinished?.Invoke();
            _onFinished = null;
        }

        float NearFactor()
        {
            if (_player == null) return 1f;
            float d = Vector3.Distance(_player.position, transform.position);
            return Mathf.Clamp01(1f - d / shakeRange);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.7f);
            Gizmos.DrawWireSphere(transform.position, radius);
        }
    }
}
