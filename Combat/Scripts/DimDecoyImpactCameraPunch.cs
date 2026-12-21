using UnityEngine;

/// <summary>
/// DIM DECOY が攻撃を吸った瞬間に、カメラを「突かれた」ように動かす。
///
/// <para>
/// 今の命中演出は停止・敵グリッチ・破砕吸収と情報量はあるが、
/// <b>カメラが一切動いていない</b>ため、画面としては「静かに何かが起きた」に見える。
/// 手応えは画角の変化で伝わるので、ここで
/// ①敵→プレイヤー方向へのキック ②Perlin の揺れ ③FOV の一瞬の絞り
/// を同時に入れる。
/// </para>
///
/// <para>
/// <b>カメラの持ち主は触らない。</b>
/// 位置と回転は既存の <see cref="GameplayCameraShake"/>（実行順 300・追従カメラの後に足すだけ）へ
/// 委譲する。FOV だけはこのスクリプトが足すが、
/// <c>Update</c>（実行順 310）で前フレームぶんを必ず引いてから
/// <c>LateUpdate</c> で足し直すので、追従カメラ（実行順 75・LateUpdate）が読む値は常に素の値になる。
/// 積み上がりも、追従カメラ側の FOV 補間を汚すこともない。
/// </para>
///
/// Player に付けて使う。既存スクリプトは一切変更していない。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(310)]
public sealed class DimDecoyImpactCameraPunch : MonoBehaviour
{
    [Header("全体")]
    [SerializeField]
    [Tooltip("OFF で丸ごと止める。従来の見え方と比較したいときに使う。")]
    bool enablePunch = true;

    [Header("方向つきキック")]
    [SerializeField, Min(0f)]
    [Tooltip("敵→プレイヤーの向きにカメラを押し込む距離（m）。"
        + " 揺れと違って向きが読めるので、どこから斬られたかが画で分かる。0 で無効。")]
    float kickDistance = 0.58f;

    [SerializeField, Min(0.01f)]
    [Tooltip("キックが戻りきるまでの秒数（実時間）。")]
    float kickSecondsUnscaled = 0.30f;

    [Header("揺れ")]
    [SerializeField, Min(0f)]
    [Tooltip("Perlin の揺れ幅（m）。0.15〜0.30 が目安。大きいと壁抜けして見える。0 で無効。")]
    float shakeAmplitude = 0.36f;

    [SerializeField, Min(0.01f)]
    [Tooltip("揺れの長さ（実時間）。停止（0.08s）より少し長くして、解放後まで尾を引かせる。")]
    float shakeSecondsUnscaled = 0.42f;

    [SerializeField, Min(1f)]
    [Tooltip("揺れの速さ。高いほど細かい。")]
    float shakeFrequency = 26f;

    [SerializeField, Min(0f)]
    [Tooltip("揺れの回転量（度）。1.5 を超えると酔う。")]
    float shakeRotationDegrees = 1.5f;

    [Header("FOV キック")]
    [SerializeField, Range(-20f, 20f)]
    [Tooltip("命中の瞬間に足す FOV（度）。<b>負でズームイン</b>。"
        + " -3〜-5 で「引き込まれる」感じになる。正にすると引きの衝撃波になる。0 で無効。")]
    float fovKickDegrees = -8f;

    [SerializeField, Min(0.001f)]
    [Tooltip("FOV が振り切るまでの秒数（実時間）。短いほど鋭い。")]
    float fovAttackSecondsUnscaled = 0.04f;

    [SerializeField, Min(0.01f)]
    [Tooltip("FOV が元へ戻るまでの秒数（実時間）。ここを長くすると余韻が伸びる。")]
    float fovReleaseSecondsUnscaled = 0.55f;

    [Header("設置の瞬間（R を押したとき）")]
    [SerializeField]
    [Tooltip("ON: 囮を置いた瞬間にも小さく揺らす。押した手応えが出る。"
        + "命中のときより必ず弱くすること。強いと『置いた』が『当たった』に見える。")]
    bool enableCastKick = true;

    [SerializeField, Min(0f)]
    [Tooltip("設置時の揺れ幅（m）。命中の 1/3 以下が目安。")]
    float castShakeAmplitude = 0.14f;

    [SerializeField, Min(0.01f)]
    [Tooltip("設置時の揺れの長さ（実時間）。")]
    float castShakeSecondsUnscaled = 0.20f;

    [SerializeField, Range(-8f, 8f)]
    [Tooltip("設置時に足す FOV（度）。<b>正で一瞬引く</b>＝置いたものが見える方向。0 で無効。")]
    float castFovKickDegrees = 3.2f;

    [Header("デバッグ")]
    [SerializeField] bool enableDebugLog;

    Camera resolvedCamera;
    float cameraLookupAtUnscaled = -999f;

    bool fovActive;
    float fovElapsed;
    float fovAppliedOffset;

    // 設置と命中で強さ・長さが違うので、発火時に写し取って使う。
    float fovAmplitude;
    float fovAttack = 0.05f;
    float fovRelease = 0.45f;

    void OnEnable()
    {
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += HandleJustSuccess;
        PlayerAbsorbState.OnAbsorbWindowOpened += HandleCast;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= HandleJustSuccess;
        PlayerAbsorbState.OnAbsorbWindowOpened -= HandleCast;
        RevertFovOffset();
        fovActive = false;
    }

    /// <summary>囮を置いた瞬間。命中とは別枠の、ごく軽い一撃。</summary>
    void HandleCast()
    {
        if (!enablePunch || !enableCastKick)
            return;

        if (castShakeAmplitude > 0.0001f)
        {
            GameplayCameraShake.Impulse(
                castShakeAmplitude, castShakeSecondsUnscaled, 30f, 0.35f);
        }

        if (Mathf.Abs(castFovKickDegrees) > 0.01f)
        {
            fovActive = true;
            fovElapsed = 0f;
            fovAmplitude = castFovKickDegrees;
            fovAttack = 0.03f;
            fovRelease = 0.22f;
        }

        if (enableDebugLog)
            Debug.Log("[DimDecoyImpactCameraPunch] 設置キック。", this);
    }

    void HandleJustSuccess(Transform dealerRoot)
    {
        if (!enablePunch)
            return;

        Vector3 direction = ResolvePushDirection(dealerRoot);
        // 吸ったものの段（2026-10-19、AbsorbFeel）で強さを変える
        float feelW = Mathf.Clamp(AbsorbFeel.Weight, 0.15f, 1.6f);

        if (kickDistance > 0.0001f)
            GameplayCameraShake.Kick(direction, kickDistance * feelW, kickSecondsUnscaled);

        if (shakeAmplitude > 0.0001f)
        {
            GameplayCameraShake.Impulse(
                shakeAmplitude * feelW, shakeSecondsUnscaled, shakeFrequency, shakeRotationDegrees * feelW);
        }

        if (Mathf.Abs(fovKickDegrees) > 0.01f)
        {
            fovActive = true;
            fovElapsed = 0f;
            fovAmplitude = fovKickDegrees * feelW;
            fovAttack = fovAttackSecondsUnscaled;
            fovRelease = fovReleaseSecondsUnscaled;
        }

        if (enableDebugLog)
        {
            Debug.Log(
                $"[DimDecoyImpactCameraPunch] 命中。dir={direction} kick={kickDistance:F2}m "
                + $"shake={shakeAmplitude:F2} fov={fovKickDegrees:F1}deg dealer={dealerRoot?.name}", this);
        }
    }

    /// <summary>
    /// カメラを押す向き。敵→プレイヤーの向き＝攻撃が進んできた向きに合わせる。
    /// 敵が取れないときは、プレイヤーの正面から殴られたものとして扱う。
    /// </summary>
    Vector3 ResolvePushDirection(Transform dealerRoot)
    {
        if (dealerRoot == null)
            return transform.forward.sqrMagnitude > 1e-4f ? -transform.forward : Vector3.back;

        Vector3 delta = transform.position - dealerRoot.position;
        delta.y *= 0.25f;   // 上下に振ると酔うので寝かせる

        if (delta.sqrMagnitude < 1e-4f)
            return -transform.forward;

        return delta.normalized;
    }

    // ─────────────────────────────────────────────
    // FOV：Update で戻し、LateUpdate で足す
    // ─────────────────────────────────────────────

    void Update()
    {
        // 全ての Update は全ての LateUpdate より前に走る。
        // ここで戻しておけば、追従カメラ（LateUpdate・実行順 75）が読む FOV は必ず素の値になる。
        RevertFovOffset();
    }

    void LateUpdate()
    {
        if (!fovActive)
            return;

        fovElapsed += Time.unscaledDeltaTime;

        float attack = Mathf.Max(0.001f, fovAttack);
        float release = Mathf.Max(0.01f, fovRelease);

        float k;
        if (fovElapsed < attack)
        {
            k = fovElapsed / attack;                    // 立ち上がりは線形＝鋭い
        }
        else
        {
            float t = (fovElapsed - attack) / release;
            if (t >= 1f)
            {
                fovActive = false;
                return;
            }

            k = 1f - t;
            k *= k;                                     // 戻りは二次で減衰
        }

        Camera cam = ResolveCamera();
        if (cam == null)
        {
            fovActive = false;
            return;
        }

        float offset = fovAmplitude * k;
        float applied = Mathf.Clamp(cam.fieldOfView + offset, 1f, 179f) - cam.fieldOfView;

        cam.fieldOfView += applied;
        fovAppliedOffset = applied;
    }

    void RevertFovOffset()
    {
        if (Mathf.Abs(fovAppliedOffset) < 0.0001f)
            return;

        Camera cam = ResolveCamera();
        if (cam != null)
            cam.fieldOfView = Mathf.Clamp(cam.fieldOfView - fovAppliedOffset, 1f, 179f);

        fovAppliedOffset = 0f;
    }

    Camera ResolveCamera()
    {
        if (resolvedCamera != null)
            return resolvedCamera;

        // 毎フレーム探すと重いので間隔を空ける。
        if (Time.unscaledTime - cameraLookupAtUnscaled < 0.5f)
            return null;

        cameraLookupAtUnscaled = Time.unscaledTime;
        resolvedCamera = Camera.main;
        return resolvedCamera;
    }
}
