using UnityEngine;

/// <summary>
/// 暴食（スペルイーターの巨大化・2026-11-14）の間だけ、カメラを少し後ろへ引いて大きな口を画面に収める。
///
/// <para>
/// 追従カメラの「外からの引き要求」（<see cref="ThirdPersonFollowCamera.RequestExtraDistance"/>・毎フレーム呼ぶ・呼ばなければ戻る）を使う。
/// 最初は自分でカメラを動かしたが全部だめだった（2026-11-14 確認）:
/// 位置に足す → 追従のなめらかさで積もって床の中へ／描く間だけずらす → 床に貼り付いた絵／画角に足す → 発動中の寄り（DrainHoleCameraFocus）が戻す値に混ざって 143° まで積もった。
/// </para>
/// </summary>
public static class GiantCameraPull
{
    public static float ExtraDistance = 1.6f;   // m（追従カメラ側の上限は 2.5m）
    static ThirdPersonFollowCamera s_cam;
    static float s_nextFind;

    /// <summary>巨大化している間、毎フレーム呼ぶ。</summary>
    public static void Tick()
    {
        if (s_cam == null)
        {
            if (Time.unscaledTime < s_nextFind) return;
            s_nextFind = Time.unscaledTime + 1f;
            s_cam = Object.FindFirstObjectByType<ThirdPersonFollowCamera>();
            if (s_cam == null) return;
        }
        s_cam.RequestExtraDistance(ExtraDistance);
    }
}
