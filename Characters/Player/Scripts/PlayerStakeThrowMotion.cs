using UnityEngine;

/// <summary>
/// 魔力の杭を投げた瞬間の腕の動き（2026-11-09 夜間作業）。
/// 投げる専用のアニメが無く、既存の上半身モーションは剣を振る前提で投げる形にならないので、
/// 杭を持つ右腕だけをアニメの後（LateUpdate）で手続き的に曲げる（2026-11-09 朝: 左手→右手に変更）:
///   振りかぶる（肘を上げて手を後ろへ）→ 投げた方向へ腕を伸ばす → 元のアニメへ戻す。
/// ついでに体を投げた方向へ素早く向ける。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerStakeThrowMotion : MonoBehaviour
{
    [SerializeField] float windupSeconds = 0.07f;
    [SerializeField] float swingSeconds = 0.08f;
    [SerializeField] float holdSeconds = 0.10f;
    [SerializeField] float releaseSeconds = 0.20f;
    [SerializeField] float turnSeconds = 0.06f;

    Transform _upper, _fore, _hand;
    float _t = -1f;
    Vector3 _dir;
    Quaternion _turnFrom, _turnTo;

    public bool IsThrowing { get { return _t >= 0f; } }

    /// <summary>true: 腕の手続きの曲げはしない（投げるアニメのクリップを使う）。</summary>
    public static bool ArmByClip = true;

    void Awake()
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "upper_arm.R") _upper = t;
            else if (t.name == "forearm.R") _fore = t;
            else if (t.name == "hand.R") _hand = t;
        }
    }

    public void Play(Vector3 throwDir)
    {
        _t = 0f;
        _dir = throwDir.sqrMagnitude > 1e-4f ? throwDir.normalized : transform.forward;
        Vector3 flat = new Vector3(_dir.x, 0f, _dir.z);
        _turnFrom = transform.rotation;
        _turnTo = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized, Vector3.up) : transform.rotation;
    }

    void Update()
    {
        if (_t < 0f)
            return;
        _t += Time.deltaTime;
        if (_t <= turnSeconds + 0.02f)
            transform.rotation = Quaternion.Slerp(_turnFrom, _turnTo, Mathf.Clamp01(_t / Mathf.Max(0.001f, turnSeconds)));
        if (_t > windupSeconds + swingSeconds + holdSeconds + releaseSeconds)
            _t = -1f;
    }

    void LateUpdate()
    {
        if (_t < 0f || _upper == null || _fore == null || _hand == null)
            return;
        // 腕はアニメ（hero_stakeThrow・層 StakeThrow）が動かす。ここは体の向きだけ（2026-11-10）
        if (ArmByClip)
            return;

        Vector3 up = Vector3.up;
        Vector3 fwd = _dir;
        Vector3 side = Vector3.Cross(up, new Vector3(fwd.x, 0f, fwd.z).normalized); // 右
        if (side.sqrMagnitude < 1e-4f) side = transform.right;

        // 振りかぶり: 上腕は横やや後ろ上、前腕は真上〜後ろ（手が頭の横に来る）
        Vector3 upperWind = (side * 0.7f + up * 0.55f - fwd * 0.35f).normalized;
        Vector3 foreWind = (up * 0.8f - fwd * 0.6f).normalized;
        // 投げ切り: 腕をまっすぐ投げた方向へ
        Vector3 upperRel = (fwd + up * 0.05f + side * 0.12f).normalized;
        Vector3 foreRel = fwd;

        float a, w;
        Vector3 upperDir, foreDir;
        if (_t < windupSeconds)
        {
            a = Smooth(_t / windupSeconds);
            w = a;
            upperDir = upperWind; foreDir = foreWind;
        }
        else if (_t < windupSeconds + swingSeconds)
        {
            a = Smooth((_t - windupSeconds) / swingSeconds);
            w = 1f;
            upperDir = Vector3.Slerp(upperWind, upperRel, a);
            foreDir = Vector3.Slerp(foreWind, foreRel, a);
        }
        else
        {
            float r = _t - windupSeconds - swingSeconds - holdSeconds;
            w = r <= 0f ? 1f : 1f - Smooth(r / Mathf.Max(0.001f, releaseSeconds));
            upperDir = upperRel; foreDir = foreRel;
        }
        if (w <= 0f)
            return;

        Aim(_upper, _fore.position, upperDir, w);
        Aim(_fore, _hand.position, foreDir, w);
    }

    static void Aim(Transform bone, Vector3 childPos, Vector3 wantDir, float weight)
    {
        Vector3 cur = childPos - bone.position;
        if (cur.sqrMagnitude < 1e-6f)
            return;
        Quaternion delta = Quaternion.FromToRotation(cur.normalized, wantDir);
        bone.rotation = Quaternion.Slerp(Quaternion.identity, delta, weight) * bone.rotation;
    }

    static float Smooth(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);
    }
}
