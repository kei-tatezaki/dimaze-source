using UnityEngine;

/// <summary>
/// 構え・待機・横歩きのクリップは体が斜め（40〜50°）を向いた「半身」で作られている。
/// ルートはプレイヤーを向いているのに、胸と剣が横を向いて見える ―― 「こっちを見ていない」違和感の正体。
///
/// 指定したステートの間だけ、背骨（Spine）を Y 軸で回して<b>胸（両肩を結ぶ線の正面）をルートの正面へ戻す</b>。
/// 腰（Hips）から回すと脚まで回り、歩く向きと足の向きがずれて足が滑って見えるので、上半身だけ回す。
/// 斬り・突進・怯みなどは元のクリップの捻りが「振り」そのものなので触らない。
///
/// Animator が骨を書いた後に掛けるので LateUpdate。槍構え（EnemyLanceChargePose, 実行順 120）より先に掛ける。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(100)]
public sealed class HumanoidStanceFacingFix : MonoBehaviour
{
    [SerializeField] Animator animator;
    [Tooltip("Base Layer でこのステートにいる間だけ直す。")]
    [SerializeField] string[] baseLayerStates = { "Idle", "StrafeLocomotion", "WalkRun" };
    [Tooltip("上半身レイヤーでこのステートにいる間は直さない（斬りの捻りを消さない）。")]
    [SerializeField] string[] skipWhenUpperLayerIn = { "GuardCut" };
    [SerializeField] int upperLayerIndex = 1;
    [Tooltip("どれだけ戻すか（1 = 胸が真正面）。")]
    [SerializeField, Range(0f, 1f)] float strength = 1f;
    [Tooltip("これ以上は回さない（度）。")]
    [SerializeField, Range(0f, 120f)] float maxCorrectionDegrees = 70f;
    [Tooltip("掛け始め・外すときのなめらかさ（秒）。")]
    [SerializeField, Min(0.01f)] float blendSeconds = 0.15f;

    Transform _hips, _lUpperArm, _rUpperArm;
    int[] _baseHashes, _skipHashes;
    float _weight;
    float _yaw;

    void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (animator != null && animator.isHuman)
        {
            _hips = animator.GetBoneTransform(HumanBodyBones.Spine) ?? animator.GetBoneTransform(HumanBodyBones.Hips);
            _lUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _rUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        }
        _baseHashes = Hashes(baseLayerStates);
        _skipHashes = Hashes(skipWhenUpperLayerIn);
    }

    static int[] Hashes(string[] names)
    {
        if (names == null) return new int[0];
        var h = new int[names.Length];
        for (int i = 0; i < names.Length; i++) h[i] = Animator.StringToHash(names[i]);
        return h;
    }

    static bool InStates(AnimatorStateInfo st, int[] hashes)
    {
        for (int i = 0; i < hashes.Length; i++)
            if (st.shortNameHash == hashes[i]) return true;
        return false;
    }

    bool ShouldCorrect()
    {
        if (animator == null || !animator.isActiveAndEnabled) return false;
        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
        bool baseOk = InStates(cur, _baseHashes);
        if (animator.IsInTransition(0))
            baseOk = baseOk && InStates(animator.GetNextAnimatorStateInfo(0), _baseHashes);
        if (!baseOk) return false;
        if (upperLayerIndex >= 0 && upperLayerIndex < animator.layerCount && animator.GetLayerWeight(upperLayerIndex) > 0.01f)
        {
            AnimatorStateInfo up = animator.GetCurrentAnimatorStateInfo(upperLayerIndex);
            if (InStates(up, _skipHashes)) return false;
            if (animator.IsInTransition(upperLayerIndex) && InStates(animator.GetNextAnimatorStateInfo(upperLayerIndex), _skipHashes)) return false;
        }
        return true;
    }

    void LateUpdate()
    {
        if (_hips == null || _lUpperArm == null || _rUpperArm == null) return;

        float target = ShouldCorrect() ? 1f : 0f;
        _weight = Mathf.MoveTowards(_weight, target, Time.deltaTime / blendSeconds);
        if (_weight <= 0.001f) return;

        // 胸の正面（両肩の線に直交）とルートの正面の差
        Vector3 shoulders = _rUpperArm.position - _lUpperArm.position;
        shoulders.y = 0f;
        if (shoulders.sqrMagnitude < 1e-6f) return;
        Vector3 chestFwd = Vector3.Cross(shoulders, Vector3.up);
        Vector3 rootFwd = transform.forward; rootFwd.y = 0f;
        float off = Vector3.SignedAngle(rootFwd, chestFwd, Vector3.up);
        float want = Mathf.Clamp(-off * strength, -maxCorrectionDegrees, maxCorrectionDegrees);
        // 毎フレームの揺れ（歩きの肩の振り）までは追わない
        _yaw = Mathf.LerpAngle(_yaw, want, 1f - Mathf.Exp(-12f * Time.deltaTime));

        _hips.rotation = Quaternion.AngleAxis(_yaw * _weight, Vector3.up) * _hips.rotation;
    }
}
