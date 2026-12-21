using UnityEngine;

/// <summary>
/// 流れ（コンボ）の音。素材を持たず、波形をその場で作る。
///
/// <para>
/// 画面の下は視界の端で、戦闘中は見られない。段が上がったことを確実に伝えられるのは音だけなので、
/// ここは削らない。段ごとに高くなる3つの短い音と、途切れたときの鼻を切る音を鳴らす。
/// </para>
/// <para>
/// 出力は <see cref="GameSfx.Play2D"/> を通す。直接 AudioSource を作るとミキサーを経由せず、
/// 音量設定にもダッキングにも従わない音になる。
/// </para>
/// </summary>
public static class ComboFlowSfx
{
    const int SampleRate = 44100;

    static AudioClip[] _stageUpClips;
    static AudioClip _breakClip;
    static AudioClip _confirmClip;
    static bool _subscribed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        _stageUpClips = null;
        _breakClip = null;
        _confirmClip = null;
        _subscribed = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Subscribe()
    {
        if (_subscribed)
            return;

        _subscribed = true;
        ComboFlowState.StageRaised += HandleStageRaised;
        ComboFlowState.Broke += HandleBroke;
        ComboFlowState.Expired += HandleExpired;
    }

    static void HandleStageRaised(int stage)
    {
        ComboFlowSettings s = ComboFlowState.Settings;
        if (s == null || !s.EnableSounds || s.StageUpVolume <= 0f)
            return;

        EnsureClips();
        int index = Mathf.Clamp(stage - 1, 0, _stageUpClips.Length - 1);
        // 段4以降は一番高い音を使い、段ごとに少しずつ上げる。青天井なので 1.7 で止める。
        float pitch = stage <= 3 ? 1f : Mathf.Min(1.7f, 1f + 0.07f * (stage - 3));
        GameSfx.Play2D(_stageUpClips[index], s.StageUpVolume, pitch, GameSfxBus.NoDuck);
    }

    static void HandleBroke()
    {
        ComboFlowSettings s = ComboFlowState.Settings;
        if (s == null || !s.EnableSounds || s.BreakVolume <= 0f)
            return;

        EnsureClips();
        GameSfx.Play2D(_breakClip, s.BreakVolume, 1f, GameSfxBus.Sfx);
    }

    static void HandleExpired()
    {
        ComboFlowSettings s = ComboFlowState.Settings;
        if (s == null || !s.EnableSounds || s.ConfirmVolume <= 0f)
            return;

        EnsureClips();
        GameSfx.Play2D(_confirmClip, s.ConfirmVolume, 1f, GameSfxBus.Sfx);
    }

    static void EnsureClips()
    {
        if (_stageUpClips != null && _breakClip != null && _confirmClip != null)
            return;

        // 段が上がる音。低い方から順に、三和音を積み上げるように高くする。
        _stageUpClips = new AudioClip[3];
        _stageUpClips[0] = BuildChime("ComboFlow_StageUp1", 784f, 0.16f, 0.9f);
        _stageUpClips[1] = BuildChime("ComboFlow_StageUp2", 988f, 0.17f, 1.0f);
        _stageUpClips[2] = BuildChime("ComboFlow_StageUp3", 1319f, 0.22f, 1.15f);

        _breakClip = BuildBreak("ComboFlow_Break");
        _confirmClip = BuildChime("ComboFlow_Confirm", 1568f, 0.12f, 0.55f);
    }

    /// <summary>短い鐘。基音＋5度＋オクターブを重ね、頭に小さな当たりを付ける。</summary>
    static AudioClip BuildChime(string name, float frequency, float seconds, float gain)
    {
        int count = Mathf.CeilToInt(SampleRate * seconds);
        var data = new float[count];

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float envelope = Mathf.Exp(-t * 18f);

            // 頭の 3ms だけ立ち上がりを作る。ここが無いとプチッと鳴る。
            float attack = Mathf.Clamp01(t / 0.003f);

            float body =
                Mathf.Sin(2f * Mathf.PI * frequency * t)
                + 0.45f * Mathf.Sin(2f * Mathf.PI * frequency * 1.5f * t)
                + 0.22f * Mathf.Sin(2f * Mathf.PI * frequency * 2f * t);

            // 頭の 6ms に軽いノイズ。打点が立つ。
            float click = t < 0.006f ? (Random.value * 2f - 1f) * 0.25f * (1f - t / 0.006f) : 0f;

            data[i] = (body * 0.33f + click) * envelope * attack * gain;
        }

        return CreateClip(name, data);
    }

    /// <summary>途切れる音。下へ落ちる短い唸りに、砂のようなノイズを混ぜる。</summary>
    static AudioClip BuildBreak(string name)
    {
        float seconds = 0.24f;
        int count = Mathf.CeilToInt(SampleRate * seconds);
        var data = new float[count];
        float phase = 0f;

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float k = t / seconds;

            // 420Hz から 150Hz へ落とす。位相を積むので滑らかに下がる。
            float frequency = Mathf.Lerp(420f, 150f, k * k);
            phase += 2f * Mathf.PI * frequency / SampleRate;

            float envelope = Mathf.Exp(-t * 11f) * Mathf.Clamp01(t / 0.004f);
            float noise = (Random.value * 2f - 1f) * 0.3f * Mathf.Exp(-t * 26f);

            data[i] = (Mathf.Sin(phase) * 0.6f + noise) * envelope;
        }

        return CreateClip(name, data);
    }

    static AudioClip CreateClip(string name, float[] data)
    {
        var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
