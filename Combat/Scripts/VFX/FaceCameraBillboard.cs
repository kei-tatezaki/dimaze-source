using UnityEngine;

/// <summary>
/// 板ポリを常にカメラへ向ける。小さく速く動く粒は、これが無いと
/// 角度によって消えたり線に潰れたりする。
/// </summary>
[DisallowMultipleComponent]
public sealed class FaceCameraBillboard : MonoBehaviour
{
    Camera _cam;

    void LateUpdate()
    {
        if (_cam == null)
        {
            _cam = Camera.main;
            if (_cam == null)
                return;
        }

        // カメラの向きに揃える（カメラ位置を向くと端で歪むので、平面に平行にする）
        transform.rotation = _cam.transform.rotation;
    }
}
