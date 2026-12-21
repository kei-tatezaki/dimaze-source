using UnityEngine;

/// <summary>
/// 出したエフェクトを、相手（斬った敵など）の位置の動きに合わせて動かす（2026-10-11）。
/// <para>
/// ヒットエフェクトはワールドに置きっぱなしだったので、当てたあとも踏み込みで前へ出るプレイヤーが
/// その場所へ入り込み、「ヒットエフェクトがプレイヤーの頭から出ている」ように見えた（新しい武器ほど踏み込みが長く、毎回起きていた）。
/// 相手が吹き飛べばエフェクトも一緒に下がるので、プレイヤーの体と重ならない。
/// 相手が消えたら（倒した・プールに戻った）その場に残る。親子にしないのは、倒した瞬間に相手と一緒に消えないようにするため。
/// </para>
/// </summary>
public sealed class VfxFollowTarget : MonoBehaviour
{
    Transform _target;
    Vector3 _offset;
    bool _hasOffset;

    /// <summary>effect を target の動きに合わせて動かす。どちらかが null なら何もしない。</summary>
    public static void Attach(GameObject effect, Transform target)
    {
        if (effect == null || target == null)
            return;
        VfxFollowTarget f = effect.GetComponent<VfxFollowTarget>();
        if (f == null)
            f = effect.AddComponent<VfxFollowTarget>();
        f._target = target;
        f._hasOffset = false;   // 位置は最初の LateUpdate で覚える（VfxCameraPull などが Start で動かした後の位置）
        f.enabled = true;
    }

    void LateUpdate()
    {
        if (_target == null || !_target.gameObject.activeInHierarchy)
        {
            enabled = false;
            return;
        }
        if (!_hasOffset)
        {
            _offset = transform.position - _target.position;
            _hasOffset = true;
            return;
        }
        transform.position = _target.position + _offset;
    }
}
