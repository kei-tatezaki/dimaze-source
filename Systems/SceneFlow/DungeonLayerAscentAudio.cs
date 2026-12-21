using System;
using UnityEngine;

/// <summary>
/// 層上昇演出の音。
///
/// <para>
/// 上昇の音で一番効くのは<b>速さが聞こえること</b>。うねりのループを1本流しっぱなしにして、
/// その音量とピッチを実際の上昇速度に毎フレーム追従させる。溜めのあいだは静かに、
/// 加速で立ち上がり、減速で落ちる。画と同じ緩急が音でも起きるので、
/// 「上がっている」がタイミングを合わせなくても勝手に一致する。
/// </para>
///
/// <para>
/// その上に、層の境目を越えた瞬間の突き上げを重ねる。連続した流れの中に
/// 区切りの点が入ることで、初めて「何層ぶん上がったか」が耳で分かる。
/// </para>
///
/// <para>
/// 演出区間は <c>Time.timeScale = 0</c> で走る。AudioSource は timeScale の影響を
/// 受けないのでそのまま鳴るが、破棄の遅延やフェードは実時間（unscaled）で回すこと。
/// </para>
/// </summary>
public sealed class DungeonLayerAscentAudio : IDisposable
{
    readonly DungeonAscentAudioBank _bank;

    AudioSource _loop;
    GameObject _loopHost;

    float _loopFade = 1f;
    float _fadeOutSeconds;
    bool _fadingOut;
    int _lastPassedFloor = int.MinValue;
    float _previousAltitude;
    bool _hasPreviousAltitude;
    int _floorPassIndex;

    public DungeonLayerAscentAudio(DungeonAscentAudioBank bank)
    {
        _bank = bank;
    }

    /// <summary>使えるクリップがひとつも無いなら true。呼び出し側が黙って飛ばせる。</summary>
    public bool IsSilent => _bank == null;

    /// <summary>上昇の開始。飛び出しの一撃を鳴らし、うねりを流し始める。</summary>
    public void Begin(float altitudeFloor)
    {
        _previousAltitude = altitudeFloor;
        _hasPreviousAltitude = true;
        _lastPassedFloor = Mathf.FloorToInt(altitudeFloor);

        if (_bank == null)
            return;

        if (_bank.departure != null)
            GameSfx.Play2D(_bank.departure, _bank.departureVolume);

        if (_bank.riseLoop == null)
            return;

        _loopHost = new GameObject("AscentRiseLoop")
        {
            // 使い捨て。シーンに保存させない。
            hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
        };
        UnityEngine.Object.DontDestroyOnLoad(_loopHost);

        _loop = _loopHost.AddComponent<AudioSource>();
        _loop.clip = _bank.riseLoop;
        _loop.loop = true;
        _loop.playOnAwake = false;
        _loop.spatialBlend = 0f;
        _loop.volume = 0f;
        GameSfx.Route(_loop, GameSfxBus.Sfx);
        _loop.Play();
    }

    /// <summary>
    /// 毎フレーム。高度の変化から速さを測り、うねりを追従させる。
    /// 層の境目を越えていたら突き上げを鳴らす。
    /// </summary>
    /// <param name="altitudeFloor">現在の高度（小数の階層番号）。</param>
    /// <param name="unscaledDeltaTime">実時間の経過。timeScale=0 でも進む値を渡すこと。</param>
    public void Tick(float altitudeFloor, float unscaledDeltaTime)
    {
        if (_bank == null)
        {
            _previousAltitude = altitudeFloor;
            return;
        }

        float dt = Mathf.Max(0.0001f, unscaledDeltaTime);
        FlushPending();

        if (!_hasPreviousAltitude)
        {
            _previousAltitude = altitudeFloor;
            _hasPreviousAltitude = true;
        }

        float floorsPerSecond = Mathf.Abs(altitudeFloor - _previousAltitude) / dt;
        _previousAltitude = altitudeFloor;

        UpdateLoop(floorsPerSecond, dt);
        UpdateFloorPass(altitudeFloor);
    }

    void UpdateLoop(float floorsPerSecond, float dt)
    {
        if (_loop == null)
            return;

        if (_fadingOut)
        {
            _loopFade = Mathf.MoveTowards(_loopFade, 0f, dt / Mathf.Max(0.01f, _fadeOutSeconds));
            if (_loopFade <= 0.0001f)
            {
                _loop.Stop();
                return;
            }
        }

        float speed01 = Mathf.Clamp01(floorsPerSecond / Mathf.Max(0.1f, _bank.riseLoopFullSpeed));

        // 速さの見え方は線形ではない。平方根を通すと、動き出しの一番おいしい所で
        // 音がすぐ立ち上がり、巡航中は張り付かずに済む。
        float shaped = Mathf.Sqrt(speed01);

        float target = Mathf.Lerp(_bank.riseLoopIdleVolume, 1f, shaped) * _bank.riseLoopVolume * _loopFade;

        // 急な段差を作らない。速度そのものはフレームごとに跳ねるので、音側で均す。
        _loop.volume = Mathf.MoveTowards(_loop.volume, target, dt * 4f);
        _loop.pitch = Mathf.Lerp(1f, _bank.riseLoopMaxPitch, shaped);
    }

    void UpdateFloorPass(float altitudeFloor)
    {
        int floor = Mathf.FloorToInt(altitudeFloor);
        if (floor <= _lastPassedFloor)
            return;

        // 一気に複数層飛んでも音は 1 回。連打すると団子になって「越えた」が消える。
        _lastPassedFloor = floor;

        AudioClip clip = PickFloorPassClip();
        if (clip == null)
            return;

        // 上へ行くほど少しずつ高く。同じ音の繰り返しに階段の向きが付く。
        float pitch = 1f + Mathf.Min(0.18f, _floorPassIndex * 0.045f);
        GameSfx.Play2D(clip, _bank.floorPassVolume, pitch);
    }

    AudioClip PickFloorPassClip()
    {
        if (_bank.floorPass == null || _bank.floorPass.Length == 0)
            return null;

        // 順に回す。ランダムだと同じ音が続くことがあり、それが一番安っぽく聞こえる。
        AudioClip clip = _bank.floorPass[_floorPassIndex % _bank.floorPass.Length];
        _floorPassIndex++;
        return clip;
    }

    // 遅らせて鳴らす点火の余韻（実時間で数える）。
    readonly System.Collections.Generic.List<(float at, float volume, float pitch)> _pending = new();

    /// <summary>
    /// 到達層の松明が点く瞬間。正面の「ボウッ」と、火が塔の裏へ回っていく小さく低い余韻。
    /// </summary>
    public void Ignite(bool bossFloor)
    {
        if (_bank == null || _bank.torchIgnite == null)
            return;

        float basePitch = bossFloor ? _bank.bossIgnitePitch : 0.95f;
        GameSfx.Play2D(_bank.torchIgnite, _bank.torchIgniteVolume, basePitch);

        float now = Time.unscaledTime;
        for (int i = 1; i <= _bank.torchIgniteTails; i++)
            _pending.Add((now + 0.17f * i, _bank.torchIgniteVolume * Mathf.Pow(0.45f, i), basePitch * (1f - 0.06f * i)));
    }

    void FlushPending()
    {
        float now = Time.unscaledTime;
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (now < _pending[i].at)
                continue;
            if (_bank != null && _bank.torchIgnite != null)
                GameSfx.Play2D(_bank.torchIgnite, _pending[i].volume, _pending[i].pitch);
            _pending.RemoveAt(i);
        }
    }

    /// <summary>到達の瞬間。着地とその余韻。</summary>
    public void Arrive()
    {
        if (_bank == null)
            return;

        if (_bank.arrival != null)
            GameSfx.Play2D(_bank.arrival, _bank.arrivalVolume);

        if (_bank.arrivalChime != null)
            GameSfx.Play2D(_bank.arrivalChime, _bank.arrivalChimeVolume);
    }

    /// <summary>うねりを落とし始める。実際の減衰は <see cref="Tick"/> が進める。</summary>
    public void BeginFadeOut(float seconds)
    {
        _fadingOut = true;
        _fadeOutSeconds = seconds;
    }

    public void Dispose()
    {
        if (_loopHost != null)
        {
            UnityEngine.Object.Destroy(_loopHost);
            _loopHost = null;
        }

        _loop = null;
    }
}
