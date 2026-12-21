using UnityEngine;

/// <summary>
/// 通常プレイ中のカメラ揺れ。
///
/// このプロジェクトは通常時 Cinemachine Brain を切って
/// <c>ThirdPersonFollowCamera</c>（実行順 75・LateUpdate）が直接カメラを動かしている。
/// そのため Cinemachine Impulse も <see cref="CinematicShotShaker"/>（演出カメラ用・実行順 -200）も
/// ゲームプレイ中は効かない。
///
/// ここでは実行順を 300 にして「追従カメラが書き込んだ後」に
/// オフセットを足すだけにしてある。次のフレームで追従カメラが再計算するので、
/// ずれが蓄積することはない。
///
/// 使い方（どこからでも1行）:
/// <code>
/// GameplayCameraShake.Impulse(0.35f, 0.4f);        // 着弾・着地・激突などの一発
/// GameplayCameraShake.Rumble(0.12f);               // 毎フレーム呼ぶと持続する地響き
/// </code>
///
/// 揺れは Perlin ノイズなので、ランダムより「重いものが動いている」感じになる。
/// タイムスケールの影響を受けないよう unscaled 時間で回している
/// （吸収のスロー中でも揺れが止まらない）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(300)]
public class GameplayCameraShake : MonoBehaviour
{
    [Header("安全弁")]
    [Tooltip("位置揺れの最大量（m）。これを超えると壁にめり込んで見えるので上限を切る。")]
    [SerializeField, Min(0f)] float maxAmplitude = 0.7f;

    [Tooltip("回転揺れの最大量（度）。大きすぎると酔う。")]
    [SerializeField, Min(0f)] float maxRotationDegrees = 3.0f;

    [Tooltip("方向つきの一撃（Kick）の最大量（m）。揺れと違って一方向に効くので別枠。")]
    [SerializeField, Min(0f)] float maxKickDistance = 0.9f;

    static GameplayCameraShake _instance;
    static float _lastCameraLookupTime;

    float _impulseAmp, _impulseRot, _impulseFreq, _impulseDuration, _impulseElapsed;
    float _sustainAmp, _sustainRot, _sustainFreq;
    float _sustainStamp;
    float _seed;

    Vector3 _kickDirection;
    float _kickDistance, _kickDuration, _kickElapsed;

    // 回転の一撃（反動の跳ね上げ）。上下・左右の角度（度）。
    Vector2 _recoilDegrees;
    float _recoilRise, _recoilDuration, _recoilElapsed;

    void Awake()
    {
        _instance = this;
        _seed = Random.value * 100f;
    }

    void OnDestroy()
    {
        if (_instance == this) _instance = null;
    }

    static GameplayCameraShake Resolve()
    {
        if (_instance != null) return _instance;

        // 毎フレーム探しに行くと重いので間隔を空ける
        if (Time.unscaledTime - _lastCameraLookupTime < 0.5f) return null;
        _lastCameraLookupTime = Time.unscaledTime;

        Camera cam = Camera.main;
        if (cam == null) return null;

        _instance = cam.GetComponent<GameplayCameraShake>();
        if (_instance == null) _instance = cam.gameObject.AddComponent<GameplayCameraShake>();
        return _instance;
    }

    /// <summary>一発の揺れ。着地・被弾・激突など。</summary>
    public static void Impulse(float amplitude, float durationSeconds,
                               float frequency = 24f, float rotationDegrees = 0.8f)
    {
        amplitude *= ExtraSettings.ShakeScale;   // 設定「画面の揺れ」（2026-11-14）
        if (amplitude <= 0.0001f || durationSeconds <= 0.001f) return;
        var s = Resolve();
        if (s == null) return;

        // 連続で来たら強い方を残す（打ち消し合わせない）
        if (amplitude >= s._impulseAmp || s._impulseElapsed >= s._impulseDuration)
        {
            s._impulseAmp = amplitude;
            s._impulseRot = rotationDegrees;
            s._impulseFreq = Mathf.Max(1f, frequency);
            s._impulseDuration = durationSeconds;
            s._impulseElapsed = 0f;
        }
    }

    /// <summary>
    /// 方向つきの一撃。カメラをその向きへ突き飛ばして戻す。
    ///
    /// <see cref="Impulse"/> は Perlin ノイズなので「揺れた」としか読めない。
    /// 殴られた向きを画面で伝えたいときはこちらを使う。
    /// 立ち上がりは瞬間、戻りは二次で減衰する＝殴られた形になる。
    /// </summary>
    /// <param name="worldDirection">押される向き（ワールド）。正規化していなくてよい。</param>
    /// <param name="distance">押される距離（m）。</param>
    /// <param name="durationSeconds">戻りきるまでの秒数。</param>
    public static void Kick(Vector3 worldDirection, float distance, float durationSeconds)
    {
        distance *= ExtraSettings.ShakeScale;
        if (distance <= 0.0001f || durationSeconds <= 0.001f) return;
        if (worldDirection.sqrMagnitude < 1e-6f) return;

        var s = Resolve();
        if (s == null) return;

        // 連続で来たら強い方を残す（打ち消し合わせない）
        float remaining = s._kickDistance * (1f - Mathf.Clamp01(s._kickElapsed / Mathf.Max(0.001f, s._kickDuration)));
        if (distance < remaining) return;

        s._kickDirection = worldDirection.normalized;
        s._kickDistance = distance;
        s._kickDuration = durationSeconds;
        s._kickElapsed = 0f;
    }

    /// <summary>
    /// 回転の一撃。カメラを<b>一瞬で跳ね上げて、なめらかに戻す</b>（撃った反動）。
    /// 位置の一撃（<see cref="Kick"/>）は数 cm では見た目がほとんど変わらないが、角度は 1° でもはっきり分かる。
    /// </summary>
    /// <param name="pitchUpDegrees">上へ跳ねる角度（度）。</param>
    /// <param name="yawDegrees">横へずれる角度（度、正で右）。</param>
    /// <param name="riseSeconds">跳ね上がりきるまで。ごく短く。</param>
    /// <param name="durationSeconds">戻りきるまで（跳ね上がりを含む）。</param>
    public static void Recoil(float pitchUpDegrees, float yawDegrees, float riseSeconds, float durationSeconds)
    {
        pitchUpDegrees *= ExtraSettings.ShakeScale; yawDegrees *= ExtraSettings.ShakeScale;
        if (durationSeconds <= 0.001f || (Mathf.Abs(pitchUpDegrees) < 0.001f && Mathf.Abs(yawDegrees) < 0.001f)) return;
        var s = Resolve();
        if (s == null) return;

        // 連続で来たら強い方を残す（連射で積み上がって空を向かないように）。
        if (Mathf.Abs(pitchUpDegrees) < Mathf.Abs(s.CurrentRecoil().x))
            return;

        s._recoilDegrees = new Vector2(pitchUpDegrees, yawDegrees);
        s._recoilRise = Mathf.Clamp(riseSeconds, 0.005f, durationSeconds * 0.5f);
        s._recoilDuration = durationSeconds;
        s._recoilElapsed = 0f;
    }

    /// <summary>いまの跳ね上げの角度（上下・左右）。跳ね上がりは直線、戻りは二次でなめらかに。</summary>
    Vector2 CurrentRecoil()
    {
        if (_recoilElapsed >= _recoilDuration)
            return Vector2.zero;
        float k;
        if (_recoilElapsed < _recoilRise)
            k = _recoilElapsed / _recoilRise;
        else
        {
            float u = 1f - Mathf.Clamp01((_recoilElapsed - _recoilRise) / Mathf.Max(0.001f, _recoilDuration - _recoilRise));
            k = u * u;
        }
        return _recoilDegrees * k;
    }

    /// <summary>持続する地響き。鳴らしたいフレームで毎回呼ぶ。呼ばなくなると自然に止まる。</summary>
    public static void Rumble(float amplitude, float frequency = 14f, float rotationDegrees = 0.35f)
    {
        amplitude *= ExtraSettings.ShakeScale;
        if (amplitude <= 0.0001f) return;
        var s = Resolve();
        if (s == null) return;

        s._sustainAmp = Mathf.Max(s._sustainAmp, amplitude);
        s._sustainRot = Mathf.Max(s._sustainRot, rotationDegrees);
        s._sustainFreq = Mathf.Max(1f, frequency);
        s._sustainStamp = Time.unscaledTime;
    }

    Vector3 _appliedPos;
    Quaternion _appliedRot = Quaternion.identity;
    Vector3 _leftPos;
    Quaternion _leftRot = Quaternion.identity;
    bool _hasApplied;

    /// <summary>
    /// 前フレームに足したオフセットを取り消す。
    ///
    /// 追従カメラは毎フレーム位置を書き直すので普段は何もしなくてよいが、
    /// メニューを開くなどで追従カメラが止まると、足したオフセットが毎フレーム積み上がって
    /// カメラがどこかへ飛んでいく。
    /// 「自分が置いていった姿勢のままか」を見て、書き直されていないときだけ戻す。
    /// </summary>
    void RevertPreviousOffset()
    {
        if (!_hasApplied) return;
        _hasApplied = false;

        bool untouched =
            (transform.position - _leftPos).sqrMagnitude < 1e-8f &&
            Quaternion.Angle(transform.rotation, _leftRot) < 0.01f;

        if (untouched)
        {
            transform.position -= _appliedPos;
            transform.rotation = transform.rotation * Quaternion.Inverse(_appliedRot);
        }

        _appliedPos = Vector3.zero;
        _appliedRot = Quaternion.identity;
    }

    void LateUpdate()
    {
        RevertPreviousOffset();

        float dt = Time.unscaledDeltaTime;

        // --- 一発ぶん ---
        float impulse = 0f, impulseRot = 0f;
        if (_impulseElapsed < _impulseDuration)
        {
            _impulseElapsed += dt;
            float k = 1f - Mathf.Clamp01(_impulseElapsed / _impulseDuration);
            k *= k;                       // 後半で素早く収まる
            impulse = _impulseAmp * k;
            impulseRot = _impulseRot * k;
        }

        // --- 持続ぶん（呼ばれなくなったら 0.15 秒で消える）---
        float sustain = 0f, sustainRot = 0f;
        if (Time.unscaledTime - _sustainStamp < 0.15f)
        {
            sustain = _sustainAmp;
            sustainRot = _sustainRot;
        }
        _sustainAmp = Mathf.MoveTowards(_sustainAmp, 0f, dt * 3f);
        _sustainRot = Mathf.MoveTowards(_sustainRot, 0f, dt * 6f);

        // --- 方向つきの一撃 ---
        Vector3 kickOffset = Vector3.zero;
        if (_kickElapsed < _kickDuration)
        {
            _kickElapsed += dt;
            float k = 1f - Mathf.Clamp01(_kickElapsed / _kickDuration);
            k *= k;                       // 立ち上がりは瞬間、戻りは二次で減衰
            kickOffset = _kickDirection * Mathf.Min(_kickDistance * k, maxKickDistance);
        }

        // --- 回転の一撃（反動の跳ね上げ）---
        Vector2 recoil = Vector2.zero;
        if (_recoilElapsed < _recoilDuration)
        {
            _recoilElapsed += dt;
            recoil = CurrentRecoil();
            recoil.x = Mathf.Clamp(recoil.x, -maxRotationDegrees, maxRotationDegrees);
            recoil.y = Mathf.Clamp(recoil.y, -maxRotationDegrees, maxRotationDegrees);
        }

        float amp = Mathf.Min(Mathf.Max(impulse, sustain), maxAmplitude);
        float rot = Mathf.Min(Mathf.Max(impulseRot, sustainRot), maxRotationDegrees);
        if (amp <= 0.0001f && rot <= 0.0001f && kickOffset.sqrMagnitude <= 1e-8f && recoil.sqrMagnitude <= 1e-8f) return;

        float freq = Mathf.Max(_impulseFreq, _sustainFreq);
        if (freq <= 0f) freq = 18f;
        float t = Time.unscaledTime * freq;

        // Perlin にすると「重いものが動いている」揺れになる（ランダムだとノイズに見える）
        float nx = (Mathf.PerlinNoise(_seed, t) - 0.5f) * 2f;
        float ny = (Mathf.PerlinNoise(_seed + 11.3f, t) - 0.5f) * 2f;
        float nz = (Mathf.PerlinNoise(_seed + 27.7f, t) - 0.5f) * 2f;

        // 追従カメラが書き込んだ後なので、単純に足すだけでよい。
        // 足したぶんは覚えておき、次のフレーム頭で取り消す（メニュー中の積み上がり防止）。
        Vector3 posOffset = transform.right * (nx * amp) + transform.up * (ny * amp) + kickOffset;
        // 跳ね上げはカメラの向きのまま上へ（ピッチを負に）。揺れの回転の後に掛ける。
        Quaternion rotOffset = Quaternion.Euler(ny * rot, nx * rot, nz * rot * 0.6f) * Quaternion.Euler(-recoil.x, recoil.y, 0f);

        // 揺れも壁を見る。追従カメラの衝突解決はこの行より前に終わっているので、
        // 素の加算だと壁際の揺れがそのまま壁の内側へ入る。
        // 突き出し（Kick）は特に一方向へ丸ごと動くので効きが大きい。
        Vector3 basePos = transform.position;
        transform.position =
            ThirdPersonFollowCamera.ResolveOffsetSafePosition(basePos, basePos + posOffset);
        transform.rotation = transform.rotation * rotOffset;

        // 壁で縮められた場合、次フレームの取り消しは<b>実際に動いた量</b>で行う。
        posOffset = transform.position - basePos;

        _appliedPos = posOffset;
        _appliedRot = rotOffset;
        _leftPos = transform.position;
        _leftRot = transform.rotation;
        _hasApplied = true;
    }
}
