using UnityEngine;

/// <summary>
/// 演出カメラ（<see cref="CinematicShotRig"/> の Virtual Camera）を揺らす。
///
/// <para>
/// このプロジェクトの通常時は Cinemachine Brain を切って
/// <c>ThirdPersonFollowCamera</c> が直接カメラを動かしているため、
/// Cinemachine の Impulse は演出中しか効かない。
/// 演出中は Brain が有効で、かつ VCam は手置きの静止カメラなので、
/// 「VCam の Transform を毎フレームずらして元に戻す」のが一番素直で確実。
/// </para>
///
/// <para>
/// Brain より先に動かす必要があるので実行順を早めている。
/// 使い終わったら自分で消える。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-200)]
public sealed class CinematicShotShaker : MonoBehaviour
{
    Vector3 _baseLocalPosition;
    Quaternion _baseLocalRotation;
    bool _captured;

    float _amplitude;
    float _rotationAmplitudeDegrees;
    float _frequency;
    float _duration;
    float _elapsed;
    float _seed;

    // 立ち上がり型（地鳴り）用。既定は false ＝ 従来どおり減衰する衝撃。
    bool _rampUp;
    float _startAmplitude;

    /// <summary>Rig の Wide / Close 両方を揺らす。</summary>
    public static void Shake(
        CinematicShotRig rig,
        float amplitude,
        float durationSeconds,
        float frequency = 22f,
        float rotationAmplitudeDegrees = 1.1f)
    {
        if (rig == null || amplitude <= 0.0001f || durationSeconds <= 0.001f)
            return;

        ShakeTransform(rig.WideVcam != null ? rig.WideVcam.transform : null,
            amplitude, durationSeconds, frequency, rotationAmplitudeDegrees);
        ShakeTransform(rig.CloseVcam != null ? rig.CloseVcam.transform : null,
            amplitude, durationSeconds, frequency, rotationAmplitudeDegrees);
    }

    /// <summary>
    /// 弱→強へ立ち上がる揺れ。落下の前触れ（地鳴り）用。
    ///
    /// <para>
    /// <see cref="Shake"/> は「一発の衝撃」なので強く始まって減衰する。
    /// 前触れはその逆で、何かが近づいてくる感じを出すには
    /// 揺れが<b>育っていく</b>必要がある。減衰カーブのまま使うと
    /// 「最初に一発揺れて、あとは静かになってから落ちてくる」ことになり、
    /// 溜めとして機能しない。
    /// </para>
    /// </summary>
    public static void Rumble(
        CinematicShotRig rig,
        float startAmplitude,
        float endAmplitude,
        float durationSeconds,
        float frequency = 26f,
        float rotationAmplitudeDegrees = 0.5f)
    {
        if (rig == null || endAmplitude <= 0.0001f || durationSeconds <= 0.001f)
            return;

        RumbleTransform(rig.WideVcam != null ? rig.WideVcam.transform : null,
            startAmplitude, endAmplitude, durationSeconds, frequency, rotationAmplitudeDegrees);
        RumbleTransform(rig.CloseVcam != null ? rig.CloseVcam.transform : null,
            startAmplitude, endAmplitude, durationSeconds, frequency, rotationAmplitudeDegrees);
    }

    public static void RumbleTransform(
        Transform target,
        float startAmplitude,
        float endAmplitude,
        float durationSeconds,
        float frequency,
        float rotationAmplitudeDegrees)
    {
        if (target == null)
            return;

        CinematicShotShaker shaker = target.GetComponent<CinematicShotShaker>();
        if (shaker == null)
            shaker = target.gameObject.AddComponent<CinematicShotShaker>();

        shaker.BeginRumble(
            startAmplitude, endAmplitude, durationSeconds, frequency, rotationAmplitudeDegrees);
    }

    public static void ShakeTransform(
        Transform target,
        float amplitude,
        float durationSeconds,
        float frequency,
        float rotationAmplitudeDegrees)
    {
        if (target == null)
            return;

        CinematicShotShaker shaker = target.GetComponent<CinematicShotShaker>();
        if (shaker == null)
            shaker = target.gameObject.AddComponent<CinematicShotShaker>();

        shaker.Begin(amplitude, durationSeconds, frequency, rotationAmplitudeDegrees);
    }

    void Begin(float amplitude, float durationSeconds, float frequency, float rotationAmplitudeDegrees)
    {
        CaptureBaseIfNeeded();

        // 連続で呼ばれたら強い方を優先し、揺れが打ち消し合わないようにする。
        _amplitude = Mathf.Max(_amplitude, amplitude);
        _rotationAmplitudeDegrees = Mathf.Max(_rotationAmplitudeDegrees, rotationAmplitudeDegrees);
        _frequency = Mathf.Max(1f, frequency);
        _duration = Mathf.Max(_duration - _elapsed, durationSeconds);
        _elapsed = 0f;
        _seed = Random.Range(0f, 1000f);
        _rampUp = false;
        enabled = true;
    }

    void BeginRumble(
        float startAmplitude,
        float endAmplitude,
        float durationSeconds,
        float frequency,
        float rotationAmplitudeDegrees)
    {
        CaptureBaseIfNeeded();

        // 前触れは他の揺れと混ぜない。上書きして最初からやり直す。
        // 混ぜると立ち上がりの読みが崩れる。
        _startAmplitude = Mathf.Max(0f, startAmplitude);
        _amplitude = Mathf.Max(0f, endAmplitude);
        _rotationAmplitudeDegrees = Mathf.Max(0f, rotationAmplitudeDegrees);
        _frequency = Mathf.Max(1f, frequency);
        _duration = Mathf.Max(0.05f, durationSeconds);
        _elapsed = 0f;
        _seed = Random.Range(0f, 1000f);
        _rampUp = true;
        enabled = true;
    }

    void CaptureBaseIfNeeded()
    {
        if (_captured)
            return;

        _baseLocalPosition = transform.localPosition;
        _baseLocalRotation = transform.localRotation;
        _captured = true;
    }

    void LateUpdate()
    {
        if (!_captured)
            return;

        _elapsed += Time.deltaTime;
        if (_elapsed >= _duration)
        {
            Restore();
            Destroy(this);
            return;
        }

        float progress = Mathf.Clamp01(_elapsed / _duration);

        float falloff;
        float amplitude;
        if (_rampUp)
        {
            // 立ち上がりは後半で急に強くなるほうが「近づいてくる」感じが出る。
            // 線形だと最初から揺れているだけに見える。
            float k = progress * progress;
            amplitude = Mathf.Lerp(_startAmplitude, _amplitude, k);
            falloff = 1f;
        }
        else
        {
            // 減衰。最後まで同じ強さだと止まり際が不自然になる。
            falloff = 1f - progress;
            falloff *= falloff;
            amplitude = _amplitude;
        }

        float t = _elapsed * _frequency;
        // Perlin を軸ごとに位相をずらして使う。Random だと安いノイズに見える。
        float nx = Mathf.PerlinNoise(_seed, t) * 2f - 1f;
        float ny = Mathf.PerlinNoise(_seed + 37.1f, t) * 2f - 1f;
        float nz = Mathf.PerlinNoise(_seed + 71.7f, t) * 2f - 1f;

        Vector3 offset = new Vector3(nx, ny, nz) * (amplitude * falloff);
        transform.localPosition = _baseLocalPosition + offset;

        float roll = (Mathf.PerlinNoise(_seed + 13.3f, t) * 2f - 1f)
            * _rotationAmplitudeDegrees * falloff;
        transform.localRotation = _baseLocalRotation * Quaternion.Euler(ny * roll, nx * roll, roll);
    }

    void Restore()
    {
        if (!_captured)
            return;

        transform.localPosition = _baseLocalPosition;
        transform.localRotation = _baseLocalRotation;
    }

    void OnDisable() => Restore();
}
