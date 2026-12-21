using UnityEngine;

/// <summary>
/// 倒れた瞬間のカメラ（2026-11-16 夜、他のゲームと比べて足りなかった物）。
/// 前は倒れてもカメラがそのままで、崩れた体の脚が画面の下から突き出て見えた。
/// エルデンリング・Hades などと同じく、倒れたらゆっくり引いて、倒れた体を画面に収める。
/// 外からの要求（RequestExtraDistance）を毎フレーム出すだけなので、起き上がれば元に戻る。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerDeathCameraPull : MonoBehaviour
{
    public static bool Enabled = true;
    public static float PullMeters = 2.6f;
    public static float EaseSeconds = 2.2f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindAnyObjectByType<PlayerDeathCameraPull>() != null) return;
        var go = new GameObject("PlayerDeathCameraPull");
        DontDestroyOnLoad(go);
        go.AddComponent<PlayerDeathCameraPull>();
    }

    Health _player;
    ThirdPersonFollowCamera _cam;
    float _deadSince = -1f;
    float _nextFind;

    void LateUpdate()
    {
        if (!Enabled) return;
        if ((_player == null || _cam == null) && Time.unscaledTime >= _nextFind)
        {
            _nextFind = Time.unscaledTime + 1f;
            GameObject p = GameObject.FindWithTag("Player");
            _player = p != null ? p.GetComponentInChildren<Health>() : null;
            _cam = FindAnyObjectByType<ThirdPersonFollowCamera>();
        }
        if (_player == null || _cam == null) return;

        if (!_player.IsDead) { _deadSince = -1f; return; }
        if (_deadSince < 0f) _deadSince = Time.unscaledTime;
        float k = Mathf.Clamp01((Time.unscaledTime - _deadSince) / EaseSeconds);
        k = k * k * (3f - 2f * k);
        _cam.RequestExtraDistance(PullMeters * k);   // 見上げ（RequestLookUp）はカメラが下がって脚が余計に映るので使わない
    }
}
