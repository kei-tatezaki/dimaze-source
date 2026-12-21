using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 三人称の聞き手（AudioListener）を「位置 = 主人公、向き = カメラ」に分ける。
///
/// 既定の Unity は AudioListener が Main Camera に付いているため、
/// カメラが主人公の周りを公転すると聞き手ごと振り回され、
/// ・3D 音源との相対速度でピッチが揺れる（ドップラー＝グワングワン）
/// ・左右のパンが大きく振れる
/// が起きる。位置だけ主人公に固定すれば揺れは消え、
/// 向きをカメラから貰えば「画面で右にある音は右から鳴る」も保てる。
///
/// Player プレハブに付ける。専用の子オブジェクトを実行時に作り、
/// シーン側のカメラに付いている AudioListener は有効な間だけ止める
/// （このコンポーネントが消えたら元に戻すので、Player 不在のシーンは従来どおり）。
/// </summary>
[DefaultExecutionOrder(10000)]
[DisallowMultipleComponent]
public class PlayerAudioListenerRig : MonoBehaviour
{
    [Header("聞き手の置き場所")]
    [Tooltip("主人公の足元から何 m 上に耳を置くか。頭ボーンは呼吸や被弾で揺れるので使わない")]
    [SerializeField] private float earHeight = 1.35f;

    [Tooltip("0 = 完全に主人公の位置。1 = カメラの位置。少しだけカメラ寄りにしたいときに上げる（0.2 程度まで）")]
    [Range(0f, 1f)]
    [SerializeField] private float cameraBlend = 0f;

    [Header("向き")]
    [Tooltip("OFF にすると向きも主人公基準になる（カメラを回しても音の左右が動かない）")]
    [SerializeField] private bool useCameraRotation = true;

    [Tooltip("向きをカメラに合わせるとき、水平方向の向き（ヨー）だけ使う。見下ろしカメラの傾きで左右の判定が狂うのを防ぐ")]
    [SerializeField] private bool cameraYawOnly = true;

    [Tooltip("カメラの向きへ追従する滑らかさ（秒）。0 で即追従。カメラを速く振っても近くの音の左右が振り回されないよう、少しだけ遅らせる")]
    [Range(0f, 1f)]
    [SerializeField] private float cameraYawSmoothTime = 0.3f;

    [Header("後始末")]
    [Tooltip("ON の間、カメラ等に付いている他の AudioListener を止める。無効化したものは戻す")]
    [SerializeField] private bool disableOtherListeners = true;

    private Transform _rig;
    private AudioListener _listener;
    private Transform _cameraTransform;
    private float _nextGuardAt;
    private float _yaw;
    private float _yawVelocity;
    private bool _yawInitialized;
    private readonly List<AudioListener> _suppressed = new List<AudioListener>();

    private void OnEnable()
    {
        EnsureRig();
        SyncImmediate();
        SuppressOtherListeners();
        if (_listener != null)
        {
            _listener.enabled = true;
            // シーン追加ロード時に聞き手を一本化する既存の仕組み（AudioListenerUtility）へ、
            // 「残すのはこれ」と申告する。しないとカメラ側の聞き手に戻されてしまう。
            AudioListenerUtility.SetPreferred(_listener);
        }
    }

    private void OnDisable()
    {
        if (_listener != null)
        {
            AudioListenerUtility.ClearPreferred(_listener);
            _listener.enabled = false;
        }
        RestoreOtherListeners();
    }

    private void OnDestroy()
    {
        if (_listener != null) AudioListenerUtility.ClearPreferred(_listener);
        RestoreOtherListeners();
        if (_rig != null) Destroy(_rig.gameObject);
    }

    private void LateUpdate()
    {
        Sync();
        GuardAgainstSilence();
    }

    /// <summary>
    /// 聞き手が一つも有効でない瞬間を作らないための保険。
    /// 他の仕組みがこちらの聞き手を切った（＝無音になった）ときに拾い直す。
    /// </summary>
    private void GuardAgainstSilence()
    {
        if (_listener == null)
            return;

        if (Time.unscaledTime < _nextGuardAt)
            return;

        _nextGuardAt = Time.unscaledTime + 0.25f;

        if (_listener.enabled)
            return;

        if (AudioListenerUtility.CountEnabledListeners() > 0)
            return;

        _listener.enabled = true;
        AudioListenerUtility.SetPreferred(_listener);
        Debug.LogWarning(
            "[PlayerAudioListenerRig] 有効な AudioListener が無くなっていたので拾い直しました。", this);
    }

    private void EnsureRig()
    {
        if (_rig != null) return;

        var go = new GameObject("AudioListenerRig (runtime)");
        go.transform.SetParent(transform, false);
        _rig = go.transform;
        _listener = go.AddComponent<AudioListener>();
    }

    private Transform ResolveCamera()
    {
        if (_cameraTransform != null && _cameraTransform.gameObject.activeInHierarchy)
            return _cameraTransform;

        var cam = Camera.main;
        if (cam == null) cam = Camera.current;
        _cameraTransform = cam != null ? cam.transform : null;
        return _cameraTransform;
    }

    private void SyncImmediate()
    {
        Sync();
    }

    private void Sync()
    {
        if (_rig == null) return;

        var basePos = transform.position + Vector3.up * earHeight;
        var cam = ResolveCamera();

        if (cam != null && cameraBlend > 0f)
            basePos = Vector3.Lerp(basePos, cam.position, cameraBlend);

        _rig.position = basePos;

        if (useCameraRotation && cam != null)
        {
            if (!cameraYawOnly)
            {
                _rig.rotation = cam.rotation;
            }
            else
            {
                float target = cam.eulerAngles.y;
                if (!_yawInitialized || cameraYawSmoothTime <= 0.0001f)
                {
                    _yaw = target;
                    _yawVelocity = 0f;
                    _yawInitialized = true;
                }
                else
                {
                    _yaw = Mathf.SmoothDampAngle(_yaw, target, ref _yawVelocity,
                        cameraYawSmoothTime, Mathf.Infinity, Mathf.Min(Time.unscaledDeltaTime, 0.1f));
                }
                _rig.rotation = Quaternion.Euler(0f, _yaw, 0f);
            }
        }
        else
        {
            _rig.rotation = transform.rotation;
        }
    }

    private void SuppressOtherListeners()
    {
        if (!disableOtherListeners) return;

#if UNITY_2022_2_OR_NEWER
        var all = Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
#else
        var all = Object.FindObjectsOfType<AudioListener>();
#endif
        foreach (var l in all)
        {
            if (l == null || l == _listener) continue;
            if (!l.enabled) continue;
            l.enabled = false;
            _suppressed.Add(l);
        }
    }

    private void RestoreOtherListeners()
    {
        for (int i = 0; i < _suppressed.Count; i++)
        {
            var l = _suppressed[i];
            if (l != null) l.enabled = true;
        }
        _suppressed.Clear();
    }
}
