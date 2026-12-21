using UnityEngine;

/// <summary>
/// AudioSource を短くフェードして止める／立ち上げるための小さなヘルパー。
///
/// <b>なぜ必要か</b>: <c>AudioSource.Stop()</c> は波形の途中で問答無用に切るので、
/// そこに段差ができて「ブツッ」というクリックノイズが鳴る。
/// 攻撃の終わりごとにこれが鳴ると、音そのものが良くても安っぽく聞こえる。
/// 数十ミリ秒でも音量を落としてから止めれば段差が消える。
///
/// <b>なぜ AudioSource 側に付けるか</b>: 呼び出し元（敵の AI 等）は死亡・スタン・
/// 無効化でコンポーネントごと止まることがあり、そこで走らせたフェードは途中で死ぬ。
/// AudioSource の GameObject 自身に載せておけば、鳴らしている本人が生きているかぎり
/// 最後まで落としきれる。
/// </summary>
[DisallowMultipleComponent]
public sealed class AudioSourceFader : MonoBehaviour
{
    AudioSource _source;
    float _fadeSeconds;
    float _elapsed;
    float _startVolume;
    float _targetVolume;
    bool _stopAtEnd;
    bool _active;

    /// <summary>フェードアウトしてから停止する。seconds が 0 以下なら即停止。</summary>
    public static void FadeOutAndStop(AudioSource source, float seconds)
    {
        if (source == null)
            return;

        if (!source.isPlaying)
            return;

        if (seconds <= 0.001f || !source.gameObject.activeInHierarchy)
        {
            source.Stop();
            return;
        }

        Begin(source, seconds, source.volume, 0f, stopAtEnd: true);
    }

    /// <summary>0 から立ち上げる。鳴り始めの段差（プチッ）も同じ理屈で出るため。</summary>
    public static void FadeIn(AudioSource source, float seconds, float targetVolume)
    {
        if (source == null)
            return;

        if (seconds <= 0.001f || !source.gameObject.activeInHierarchy)
        {
            source.volume = targetVolume;
            return;
        }

        source.volume = 0f;
        Begin(source, seconds, 0f, targetVolume, stopAtEnd: false);
    }

    /// <summary>フェード中なら打ち切る。音量を自前で書き換える処理へ戻すとき用。</summary>
    public static void Cancel(AudioSource source)
    {
        if (source == null)
            return;

        var fader = source.GetComponent<AudioSourceFader>();
        if (fader != null)
            fader._active = false;
    }

    static void Begin(AudioSource source, float seconds, float from, float to, bool stopAtEnd)
    {
        var fader = source.GetComponent<AudioSourceFader>();
        if (fader == null)
            fader = source.gameObject.AddComponent<AudioSourceFader>();

        fader._source = source;
        fader._fadeSeconds = Mathf.Max(0.001f, seconds);
        fader._elapsed = 0f;
        fader._startVolume = from;
        fader._targetVolume = to;
        fader._stopAtEnd = stopAtEnd;
        fader._active = true;
        source.volume = from;
    }

    void Update()
    {
        if (!_active || _source == null)
            return;

        // 音の演出は時間停止の影響を受けたくないので unscaled で進める。
        _elapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(_elapsed / _fadeSeconds);
        _source.volume = Mathf.Lerp(_startVolume, _targetVolume, t);

        if (t < 1f)
            return;

        _active = false;
        if (_stopAtEnd)
            _source.Stop();
    }
}
