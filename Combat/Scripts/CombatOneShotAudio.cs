using UnityEngine;

/// <summary>3D ワンショット SE 用の共通再生。</summary>
public static class CombatOneShotAudio
{
    public static bool PlayAtPoint(
        AudioClip clip,
        Vector3 worldPosition,
        float volume,
        float pitchMin = 1f,
        float pitchMax = 1f,
        GameSfxBus bus = GameSfxBus.Sfx,
        bool emitWorldSound = true,
        float spatialBlend = 1f)
    {
        if (clip == null || volume <= 0.0001f)
            return false;
        if (TooManySameClip(clip))
            return false;

        // ピッチが 1 でも PlayClipAtPoint には落とさない。
        // あれはミキサーグループを持たない AudioSource を作るので、
        // 音量設定にもスロー中のダッキングにも従わない音になる。
        float pitch = ResolvePitch(pitchMin, pitchMax);
        PlayEphemeral(worldPosition, clip, volume, pitch, bus, spatialBlend);

        // 鳴らすことと、敵の耳に届けることは別。
        // プレイヤーへのご褒美として鳴らす音まで索敵の材料にすると、
        // 上手く避けたほうが見つかりやすいという妙な収支になる。
        if (emitWorldSound)
            EmitWorldSound(worldPosition, volume);

        return true;
    }

    // 同じ音が同じ瞬間に何十も重なるのを止める（2026-11-06: 子ゴロツキの群れを一掃すると、死ぬ声が 10 体分いっぺんに鳴っていた）。
    // 同じクリップは 0.07 秒の間に 2 回まで。3 回目からは鳴らさない（重ねても大きくなるだけで、聞き分けられない）。
    const float SameClipWindow = 0.07f;
    const int SameClipMax = 2;
    static readonly System.Collections.Generic.Dictionary<AudioClip, Vector2> s_recent = new System.Collections.Generic.Dictionary<AudioClip, Vector2>();

    static bool TooManySameClip(AudioClip clip)
    {
        float now = Time.unscaledTime;
        if (s_recent.TryGetValue(clip, out Vector2 r) && now - r.x < SameClipWindow)
        {
            if (r.y >= SameClipMax)
                return true;
            s_recent[clip] = new Vector2(r.x, r.y + 1f);
            return false;
        }
        if (s_recent.Count > 256)
            s_recent.Clear();
        s_recent[clip] = new Vector2(now, 1f);
        return false;
    }

    static void EmitWorldSound(Vector3 worldPosition, float volume)
    {
        float radius = Mathf.Lerp(6f, 14f, Mathf.Clamp01(volume));
        WorldCombatSound.Emit(worldPosition, radius, WorldCombatSound.Kind.Generic);
    }

    public static bool PlayOnSource(
        AudioSource source,
        AudioClip clip,
        float volume,
        float pitchMin = 1f,
        float pitchMax = 1f,
        bool emitWorldSound = true)
    {
        if (source == null || clip == null || volume <= 0.0001f)
            return false;

        float pitch = ResolvePitch(pitchMin, pitchMax);
        if (Mathf.Approximately(pitch, 1f))
        {
            source.PlayOneShot(clip, volume);
        }
        else
        {
            PlayEphemeral(source.transform.position, clip, volume, pitch);
        }

        if (emitWorldSound)
            EmitWorldSound(source.transform.position, volume);

        return true;
    }

    /// <summary>
    /// 長い素材の尾を切って鳴らす（重ねる層が濁らないように）。trimSeconds で音量をフェードしながら止める。
    /// ワールド音（索敵）は出さない。本体の音側で出す。
    /// </summary>
    public static bool PlayTrimmed(
        AudioClip clip, Vector3 worldPosition, float volume, float pitch,
        GameSfxBus bus, float spatialBlend, float trimSeconds, float fadeSeconds = 0.08f)
    {
        if (clip == null || volume <= 0.0001f)
            return false;

        float life = Mathf.Min(clip.length / Mathf.Max(0.1f, pitch), Mathf.Max(0.05f, trimSeconds)) + 0.05f;
        AudioSource src = GameSfx.CreateEphemeral("CombatOneShotAudio", worldPosition, bus, pitch, life);
        src.spatialBlend = spatialBlend;
        src.dopplerLevel = 0.15f;
        src.minDistance = 1f;
        src.maxDistance = 28f;
        src.rolloffMode = AudioRolloffMode.Linear;
        // PlayOneShot の volumeScale は 1 を超えて増幅できる（loudnessGain 用）。フェードは src.volume 側で行う。
        src.volume = 1f;
        src.PlayOneShot(clip, volume);
        #if UNITY_EDITOR
        src.gameObject.name += ":" + clip.name; // どの音が鳴ったかを Hierarchy で見分けるため（エディタだけ）
        #endif

        var fade = src.gameObject.AddComponent<CombatOneShotFadeOut>();
        fade.Arm(src, Mathf.Max(0.02f, trimSeconds - fadeSeconds), fadeSeconds);
        return true;
    }

    public static AudioClip PickRandom(AudioClip primary, AudioClip[] variants)
    {
        if (variants != null && variants.Length > 0)
        {
            int index = Random.Range(0, variants.Length);
            AudioClip fromArray = variants[index];
            if (fromArray != null)
                return fromArray;
        }

        return primary;
    }

    static float ResolvePitch(float pitchMin, float pitchMax)
    {
        if (pitchMin >= pitchMax)
            return pitchMin;

        return Random.Range(pitchMin, pitchMax);
    }

    static void PlayEphemeral(
        Vector3 worldPosition, AudioClip clip, float volume, float pitch,
        GameSfxBus bus = GameSfxBus.Sfx, float spatialBlend = 1f)
    {
        // 生成・ルーティング・後始末は GameSfx に任せ、ここは戦闘用の距離設定だけ詰める。
        AudioSource src = GameSfx.CreateEphemeral(
            "CombatOneShotAudio", worldPosition, bus, pitch, clip.length);

        src.spatialBlend = spatialBlend;
        src.dopplerLevel = 0.15f;
        src.minDistance = 1f;
        src.maxDistance = 28f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.PlayOneShot(clip, volume);
        #if UNITY_EDITOR
        src.gameObject.name += ":" + clip.name; // どの音が鳴ったかを Hierarchy で見分けるため（エディタだけ）
        #endif
    }
}

/// <summary>
/// <see cref="CombatOneShotAudio"/> が作る使い捨て再生オブジェクトの後始末。
/// timeScale に左右されないよう実時間で寿命を数える。
/// </summary>
[DisallowMultipleComponent]
public sealed class CombatOneShotAudioAutoRelease : MonoBehaviour
{
    float _releaseAt = -1f;

    public void Arm(float lifetimeSeconds)
    {
        _releaseAt = Time.unscaledTime + Mathf.Max(0.05f, lifetimeSeconds);
    }

    void Update()
    {
        if (_releaseAt < 0f || Time.unscaledTime < _releaseAt)
            return;

        Destroy(gameObject);
    }
}

/// <summary>PlayTrimmed 用：指定時刻からフェードアウトして止める（実時間）。</summary>
[DisallowMultipleComponent]
public sealed class CombatOneShotFadeOut : MonoBehaviour
{
    AudioSource _src;
    float _startAt;
    float _fade;
    float _baseVolume;

    public void Arm(AudioSource source, float startAfterSeconds, float fadeSeconds)
    {
        _src = source;
        _baseVolume = source != null ? source.volume : 0f;
        _startAt = Time.unscaledTime + startAfterSeconds;
        _fade = Mathf.Max(0.01f, fadeSeconds);
    }

    void Update()
    {
        if (_src == null) return;
        float k = (Time.unscaledTime - _startAt) / _fade;
        if (k <= 0f) return;
        if (k >= 1f) { _src.Stop(); return; }
        _src.volume = _baseVolume * (1f - k);
    }
}
