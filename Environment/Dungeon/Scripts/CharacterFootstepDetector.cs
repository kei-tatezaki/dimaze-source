using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// つま先ボーンの高さを見て、足が地に着いた瞬間に音を出す。
    ///
    /// <para>
    /// 5m のボスが無音で歩いていた。<c>MajarkBossAudio.PlayStep</c> も
    /// <c>PlayStomp</c> もクリップまで割り当ててあるのに、呼ぶ人が居なかった。
    /// </para>
    ///
    /// <para>
    /// <b>なぜアニメーションイベントにしないか。</b>
    /// クリップは FBX の中にあり、イベントを刺すには再インポートが要る。
    /// さらに歩きと走りはブレンドツリーなので、両方のクリップに別々に打ったうえで
    /// 混ざり具合による二重発火を自分で潰すことになる。
    /// 足の高さは混ざった結果そのものなので、実測すればその手間が全部消える。
    /// </para>
    ///
    /// <para>
    /// 二重発火は「一度上がってからでないと次は着けない」というヒステリシスで防ぐ。
    /// これが無いと、着地の閾値付近で足が震えるだけで連打になる。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterFootstepDetector : MonoBehaviour
    {
        [Tooltip("見張るつま先ボーン。空なら名前に toe を含むボーンを自動で拾う。")]
        [SerializeField] Transform[] toeBones;

        [Tooltip("音を渡す先。空なら自分と親から IFootstepAudio を探す。")]
        [SerializeField] MonoBehaviour audioRigBehaviour;

        [Header("接地の判定")]
        [Tooltip("この高さより下へ来たら『着いた』とみなす（足元の床からの m）。")]
        [SerializeField, Min(0.01f)] float plantHeight = 0.12f;

        [Tooltip("この高さより上へ上がるまで、その足は次の着地を出さない。\n"
            + "plantHeight と近すぎると、閾値の上下で連打になる。")]
        [SerializeField, Min(0.02f)] float liftHeight = 0.3f;

        [Tooltip("同じ足が続けて鳴るまでの最短間隔（秒）。保険。")]
        [SerializeField, Min(0.02f)] float minIntervalSeconds = 0.15f;

        [Header("強さ")]
        [Tooltip("この速さ（m/s）以上で移動していれば強さ 1（踏みつけ）になる。")]
        [SerializeField, Min(0.1f)] float fullStrengthSpeed = 4.5f;

        [Tooltip("止まっている時の強さ。0 にすると立ち止まりの足の揺れで無音になる。")]
        [SerializeField, Range(0f, 1f)] float idleStrength = 0.25f;

        [Header("床")]
        [Tooltip("足元の床を測るレイヤ。キャラのレイヤは外しておくこと。")]
        [SerializeField] LayerMask groundMask = ~0;

        [Tooltip("床を測り直す間隔（秒）。毎フレーム撃つ必要はない。")]
        [SerializeField, Min(0.02f)] float groundProbeIntervalSeconds = 0.2f;

        IFootstepAudio _rig;
        bool[] _airborne;
        float[] _nextAllowedAt;
        Vector3 _lastPosition;
        float _speed;
        float _groundY;
        float _nextGroundProbeAt;
        bool _ready;

        void Awake() => Prepare();

        void Prepare()
        {
            if (_ready)
                return;

            _ready = true;

            if (toeBones == null || toeBones.Length == 0)
            {
                var found = new System.Collections.Generic.List<Transform>();
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                    if (t != null && t.name.ToLowerInvariant().Contains("toe"))
                        found.Add(t);

                toeBones = found.ToArray();
            }

            _rig = audioRigBehaviour as IFootstepAudio;
            if (_rig == null)
                _rig = GetComponentInParent<IFootstepAudio>();

            _airborne = new bool[toeBones.Length];
            _nextAllowedAt = new float[toeBones.Length];

            // 最初のフレームで全部の足が「着いた」ことにならないよう、空中から始める。
            for (int i = 0; i < _airborne.Length; i++)
                _airborne[i] = true;

            _lastPosition = transform.position;
            _groundY = transform.position.y;

            if (_rig == null)
                Debug.LogWarning(
                    $"[{nameof(CharacterFootstepDetector)}] {name} に {nameof(IFootstepAudio)} が"
                    + " 見つからず、足音は鳴りません。",
                    this);
        }

        void LateUpdate()
        {
            if (_rig == null || toeBones == null || toeBones.Length == 0)
                return;

            Vector3 pos = transform.position;
            float dt = Mathf.Max(0.0001f, Time.deltaTime);
            Vector3 flat = pos - _lastPosition;
            flat.y = 0f;
            // 速さは均す。1 フレームの値をそのまま使うと、テレポート補正で跳ねる。
            _speed = Mathf.Lerp(_speed, flat.magnitude / dt, 1f - Mathf.Exp(-8f * dt));
            _lastPosition = pos;

            UpdateGroundHeight(pos);

            float strength = Mathf.Lerp(
                idleStrength, 1f, Mathf.Clamp01(_speed / fullStrengthSpeed));

            for (int i = 0; i < toeBones.Length; i++)
            {
                Transform toe = toeBones[i];
                if (toe == null)
                    continue;

                float height = toe.position.y - _groundY;

                if (_airborne[i])
                {
                    if (height > plantHeight || Time.time < _nextAllowedAt[i])
                        continue;

                    _airborne[i] = false;
                    _nextAllowedAt[i] = Time.time + minIntervalSeconds;
                    _rig.PlayFootstep(strength);
                    continue;
                }

                // 一度しっかり上がるまで、次の着地は出さない。
                if (height > liftHeight)
                    _airborne[i] = true;
            }
        }

        void UpdateGroundHeight(Vector3 pos)
        {
            if (Time.time < _nextGroundProbeAt)
                return;

            _nextGroundProbeAt = Time.time + groundProbeIntervalSeconds;

            if (Physics.Raycast(
                    pos + (Vector3.up * 1.5f),
                    Vector3.down,
                    out RaycastHit hit,
                    12f,
                    groundMask,
                    QueryTriggerInteraction.Ignore))
            {
                _groundY = hit.point.y;
                return;
            }

            _groundY = pos.y;
        }
    }
}
