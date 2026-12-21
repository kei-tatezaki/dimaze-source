using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// ドレインホールが飲んだ瞬間のカメラ。<b>掴む瞬間は口へ寄り、奪った物が手に届く瞬間に体へ戻る。</b>
///
/// <b>何をするか。</b>
///   掴む（0〜0.14s）: 画角を一気に狭めて（寄り）、視線を口の方へ少し振る ―― 奥の小さな口を一瞬だけ主役にする
///   引く（0.14〜0.42s）: 視線は引き戻される光の塊を追いながら元へ戻り、画角も戻る
///   届く（0.42s〜）  : 画角をわずかに広げて（引き）すぐ戻す ―― 「手に収まった衝撃」
/// 後方カメラの「奪う・引く」系は、視線を<b>奥 → 手前</b>へ運ぶのが肝。カメラがその運びを先導する。
///
/// <b>描画の間だけ掛ける。</b>
/// URP の beginCameraRendering で姿勢と画角を変えて、endCameraRendering で元に戻す。
/// 追従カメラ（ThirdPersonFollowCamera）は画角を毎フレーム前の値から補間しているので、
/// 普通に書き換えると値が積み上がってずれる。描画の間だけなら追従の計算にも、
/// カメラ基準の照準・判定にも一切触れない。見えている絵だけが寄る。
///
/// 実時間で動く（飲んだ瞬間はヒットストップと吸収スローの中）。
/// </summary>
public static class DrainHoleCameraFocus
{
    static float s_startedUnscaled = -1f;
    static Transform s_follow;
    static Vector3 s_fallbackPoint;
    static float s_weight = 1f;
    static float s_grabZoomDeg = 7f;
    static float s_arrivalWidenDeg = 3f;
    static float s_lookFraction = 0.35f;
    static float s_lookMaxDeg = 6f;
    static float s_holdSeconds = 0.14f;
    static float s_totalSeconds = 0.42f;
    static bool s_hooked;

    static Camera s_cam;
    static Quaternion s_savedRot;
    static float s_savedFov;
    static bool s_applied;

    /// <param name="follow">視線で追う物（引き戻される光の塊）。消えたら最後の位置を使う。</param>
    /// <param name="mouthWorld">塊が無いときの注視点（渦の口）。</param>
    /// <param name="weight">強さ。押しっぱなしで連続して飲むときは下げる。</param>
    public static void Play(
        Transform follow, Vector3 mouthWorld, float weight,
        float grabZoomDeg, float arrivalWidenDeg, float lookFraction, float lookMaxDeg,
        float holdSeconds, float totalSeconds)
    {
        s_follow = follow;
        s_fallbackPoint = mouthWorld;
        s_weight = Mathf.Clamp01(weight);
        s_grabZoomDeg = Mathf.Max(0f, grabZoomDeg);
        s_arrivalWidenDeg = Mathf.Max(0f, arrivalWidenDeg);
        s_lookFraction = Mathf.Clamp01(lookFraction);
        s_lookMaxDeg = Mathf.Max(0f, lookMaxDeg);
        s_holdSeconds = Mathf.Max(0.01f, holdSeconds);
        s_totalSeconds = Mathf.Max(s_holdSeconds + 0.05f, totalSeconds);
        s_startedUnscaled = Time.unscaledTime;
        Hook();
    }

    static void Hook()
    {
        if (s_hooked)
            return;

        RenderPipelineManager.beginCameraRendering += OnBegin;
        RenderPipelineManager.endCameraRendering += OnEnd;
        s_hooked = true;
    }

    static void Unhook()
    {
        if (!s_hooked)
            return;

        RenderPipelineManager.beginCameraRendering -= OnBegin;
        RenderPipelineManager.endCameraRendering -= OnEnd;
        s_hooked = false;
    }

    /// <summary>画角のずれ（度、負で寄り）。</summary>
    static float ZoomAt(float t)
    {
        const float attack = 0.05f;
        float releaseEnd = s_totalSeconds - 0.06f;
        const float widenTail = 0.25f;

        if (t < attack)
            return -s_grabZoomDeg * Mathf.Sin(t / attack * Mathf.PI * 0.5f);
        if (t < s_holdSeconds)
            return -s_grabZoomDeg;
        if (t < releaseEnd)
            return -s_grabZoomDeg * (1f - Mathf.SmoothStep(0f, 1f, (t - s_holdSeconds) / Mathf.Max(0.01f, releaseEnd - s_holdSeconds)));
        if (t < s_totalSeconds)
            return s_arrivalWidenDeg * ((t - releaseEnd) / Mathf.Max(0.01f, s_totalSeconds - releaseEnd));
        float k = 1f - Mathf.Clamp01((t - s_totalSeconds) / widenTail);
        return s_arrivalWidenDeg * k * k;
    }

    /// <summary>視線をどれだけ注視点へ振るか（0..1）。</summary>
    static float LookAt(float t)
    {
        const float attack = 0.05f;
        if (t < attack)
            return Mathf.SmoothStep(0f, 1f, t / attack);
        float fadeStart = s_totalSeconds * 0.7f;
        if (t < fadeStart)
            return 1f;
        return 1f - Mathf.SmoothStep(0f, 1f, (t - fadeStart) / Mathf.Max(0.01f, s_totalSeconds - fadeStart));
    }

    static void OnBegin(ScriptableRenderContext ctx, Camera cam)
    {
        if (s_startedUnscaled < 0f || cam == null || cam != Camera.main)
            return;

        float t = Time.unscaledTime - s_startedUnscaled;
        if (t > s_totalSeconds + 0.3f)
        {
            s_startedUnscaled = -1f;
            Unhook();
            return;
        }

        if (s_follow != null)
            s_fallbackPoint = s_follow.position;

        s_cam = cam;
        s_savedRot = cam.transform.rotation;
        s_savedFov = cam.fieldOfView;

        // 視線: 注視点への回転の一部だけを足す（振り切ると酔うし、体が画面から外れる）。
        Vector3 to = s_fallbackPoint - cam.transform.position;
        if (to.sqrMagnitude > 1e-4f)
        {
            Quaternion full = Quaternion.FromToRotation(cam.transform.forward, to.normalized);
            float angle = Quaternion.Angle(Quaternion.identity, full);
            float want = Mathf.Min(angle * s_lookFraction, s_lookMaxDeg) * LookAt(t) * s_weight;
            if (angle > 0.01f && want > 0.01f)
                cam.transform.rotation = Quaternion.Slerp(Quaternion.identity, full, want / angle) * s_savedRot;
        }

        cam.fieldOfView = Mathf.Clamp(s_savedFov + ZoomAt(t) * s_weight, 10f, 120f);
        s_applied = true;
    }

    static void OnEnd(ScriptableRenderContext ctx, Camera cam)
    {
        if (!s_applied || cam != s_cam)
            return;

        cam.transform.rotation = s_savedRot;
        cam.fieldOfView = s_savedFov;
        s_applied = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Unhook();
        s_startedUnscaled = -1f;
        s_follow = null;
        s_applied = false;
        s_cam = null;
    }
}
