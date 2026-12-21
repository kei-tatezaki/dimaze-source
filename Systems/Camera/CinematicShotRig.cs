using Cinemachine;
using UnityEngine;

/// <summary>
/// Wide → Close の2台 Virtual Camera を Brain でブレンドする演出セット。
/// 受付・ポータルなど、シーン上に手置きして Inspector / Scene ビューで調整する。
/// </summary>
[DisallowMultipleComponent]
public sealed class CinematicShotRig : MonoBehaviour
{
    [Header("Virtual Cameras（手置き）")]
    [SerializeField] CinemachineVirtualCamera wideVcam;
    [SerializeField] CinemachineVirtualCamera closeVcam;
    [Tooltip("未設定なら Play 時に BindLookAt の fallback を使う。")]
    [SerializeField] Transform lookAt;

    [Header("タイミング")]
    [SerializeField, Min(0f)] float wideHoldSeconds = 0.2f;
    [SerializeField, Min(0.05f)] float blendToCloseSeconds = 1.4f;
    [SerializeField, Min(0f)] float closeHoldSeconds = 0.9f;

    [Header("シーン遷移（ポータル用・任意）")]
    [SerializeField, Min(0f)] float sceneFadeLeadSeconds = 0.35f;

    Vector3 wideShotDefaultLocalPosition;
    bool wideShotMoved;

    public bool IsConfigured => wideVcam != null && closeVcam != null;
    public CinemachineVirtualCamera WideVcam => wideVcam;
    public CinemachineVirtualCamera CloseVcam => closeVcam;
    public float WideHoldSeconds => wideHoldSeconds;
    public float BlendToCloseSeconds => blendToCloseSeconds;
    public float CloseHoldSeconds => closeHoldSeconds;
    public float SceneFadeLeadSeconds => sceneFadeLeadSeconds;

    /// <summary>Inspector で指定された注視先。未設定なら null。フレーミングの基準高さを知りたい側が使う。</summary>
    public Transform AuthoredLookAt => lookAt;

    public void BindLookAt(Transform fallback)
    {
        Transform target = lookAt != null ? lookAt : fallback;
        if (target == null)
            return;

        ApplyLookAt(target);
    }

    /// <summary>
    /// Inspector で刺した <see cref="lookAt"/> を無視して、呼び出し側が指定した注視先を強制する。
    ///
    /// <para>
    /// ボスの登場演出のように「ボス本体ではなく着地点を見る」必要がある場面で使う。
    /// ボスに同梱した Rig の lookAt はボスの子（＝落下中は上空）を指しているため、
    /// これを優先すると開幕でカメラが天井を向いてしまう。
    /// </para>
    /// </summary>
    public void BindLookAtOverride(Transform target)
    {
        if (target == null)
            return;

        ApplyLookAt(target);
    }

    void ApplyLookAt(Transform target)
    {
        if (wideVcam != null)
            wideVcam.LookAt = target;
        if (closeVcam != null)
            closeVcam.LookAt = target;
    }

    public void PrepareStaticVcams()
    {
        PrepareStaticLookAtVcam(wideVcam);
        PrepareStaticLookAtVcam(closeVcam);
    }

    /// <summary>
    /// 引きの絵だけをワールド座標で置き直す。
    /// 主人公を手前に入れた肩越し構図にするために、登場演出の直前に呼ばれる。
    /// 向きは Composer が LookAt を追うので、位置だけ差し替えればよい。
    /// </summary>
    public void PlaceWideShot(Vector3 worldPosition)
    {
        if (wideVcam == null)
            return;

        if (!wideShotMoved)
        {
            wideShotDefaultLocalPosition = wideVcam.transform.localPosition;
            wideShotMoved = true;
        }

        wideVcam.transform.position = worldPosition;
    }

    /// <summary>Inspector で組んだ元の引き位置へ戻す。</summary>
    public void RestoreWideShot()
    {
        if (wideVcam == null || !wideShotMoved)
            return;

        wideVcam.transform.localPosition = wideShotDefaultLocalPosition;
        wideShotMoved = false;
    }

    public void ResetPriorities(int gameplayPriority)
    {
        if (wideVcam != null)
            wideVcam.Priority = gameplayPriority;
        if (closeVcam != null)
            closeVcam.Priority = gameplayPriority;
    }

    static void PrepareStaticLookAtVcam(CinemachineVirtualCamera vcam)
    {
        if (vcam == null)
            return;

        vcam.Follow = null;

        CinemachineTransposer transposer = vcam.GetCinemachineComponent<CinemachineTransposer>();
        if (transposer != null)
            vcam.DestroyCinemachineComponent<CinemachineTransposer>();

        if (vcam.GetCinemachineComponent<CinemachineComposer>() == null)
            vcam.AddCinemachineComponent<CinemachineComposer>();
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        Transform target = lookAt;
        if (target == null)
            return;

        DrawVcamGizmo(wideVcam, target, new Color(0.2f, 0.85f, 1f, 0.95f), "Wide");
        DrawVcamGizmo(closeVcam, target, new Color(1f, 0.85f, 0.2f, 0.95f), "Close");

        Gizmos.color = new Color(0.95f, 0.45f, 0.95f, 0.9f);
        Gizmos.DrawWireSphere(target.position, 0.16f);
    }

    static void DrawVcamGizmo(CinemachineVirtualCamera vcam, Transform lookAtTarget, Color color, string label)
    {
        if (vcam == null || lookAtTarget == null)
            return;

        Vector3 pos = vcam.transform.position;
        Gizmos.color = color;
        Gizmos.DrawWireSphere(pos, 0.2f);
        Gizmos.DrawLine(pos, lookAtTarget.position);
        UnityEditor.Handles.color = color;
        UnityEditor.Handles.Label(pos + Vector3.up * 0.35f, label);
    }
#endif
}
