using UnityEngine;

/// <summary>
/// 吸収スロー中、世界の音を絞る。
///
/// 「奪った」を音で伝えるとき、新しい音を足すより他を引く方が効く。
/// SEKIRO の忍殺やベヨネッタのウィッチタイムがやっているのも結局これで、
/// 音が減るぶん、残った音が相対的に巨大になる。
///
/// ミキサーのスナップショットやローパスは足していない（.mixer アセットの改変が必要になるため）。
/// 露出済みの BgmVol / SfxVol を、ユーザー設定値に対する「掛け算」として下げる。
/// スロー解除時はユーザー設定値ちょうどに戻して書き込みを止めるので、
/// 設定画面の値が権威であり続ける。
/// </summary>
public static class CombatSlowdownAudioDuck
{
    public static bool Enabled { get; set; } = true;

    /// <summary>スロー中の BGM 倍率。</summary>
    public static float BgmDuck { get; set; } = 0.22f;

    /// <summary>スロー中の SFX 倍率。奪取音を潰さないよう BGM ほど下げない。</summary>
    public static float SfxDuck { get; set; } = 0.55f;

    /// <summary>
    /// スロー中に高域も削るか。
    /// 音量だけ下げると「小さい同じ音」だが、高域を削ると「遠ざかった音」になる。
    /// 水中まで行かないよう、SFX は輪郭が残る程度に留める。
    /// </summary>
    public static bool LowpassEnabled { get; set; } = true;

    /// <summary>スロー中の BGM カットオフ（Hz）。</summary>
    public static float BgmCutoffHz { get; set; } = 900f;

    /// <summary>スロー中の SFX カットオフ（Hz）。打撃の芯が消えない下限のあたり。</summary>
    public static float SfxCutoffHz { get; set; } = 2600f;

    /// <summary>絞りきるまでの時間（実時間秒）。速いほど「音が引く」瞬間が立つ。</summary>
    public static float AttackSecondsUnscaled { get; set; } = 0.06f;

    /// <summary>戻しきるまでの時間（実時間秒）。スローの復帰より少し遅らせると自然。</summary>
    public static float ReleaseSecondsUnscaled { get; set; } = 0.38f;

    static float _amount;
    static bool _writing;

    // ─── 一撃ダック（ドレインホールが飲んだ瞬間だけ） ───
    //
    // スロー中のダック（上）は 0.06 秒かけて SFX 0.55 まで下げるだけで、
    // 「飲んだ瞬間」を立てるには浅く、遅い。聞こえ方としては
    // <b>世界の音が少し小さくなった</b>であって、<b>音が抜けた</b>にならない。
    //
    // こちらは飲んだフレームに一気にほぼ無音まで落として、短く保ってから戻す。
    // 吸収音・渦ループ・2拍目は NoDuck バスなので、この穴の中でそれだけが鳴る。
    // 戻りの途中でスロー中のダックと合流する（両方掛かっているときは深い方を採る）。
    static float _punchStartedUnscaled = -1f;
    static float _punchHold;
    static float _punchRelease;
    static float _punchSfx = 1f;
    static float _punchBgm = 1f;

    /// <summary>
    /// 一瞬だけ世界の音を落とす。<paramref name="sfx"/> / <paramref name="bgm"/> は倍率（0 で無音）。
    /// 立ち上がりは即時 ―― ヒットストップの同じフレームで抜けるのが要。
    /// </summary>
    public static void Punch(float sfx, float bgm, float holdSeconds, float releaseSeconds)
    {
        if (!Enabled)
            return;

        // 前の一撃がまだ深いうちに浅いのが来ても、浅くしない。
        float current = PunchAmount();
        float curSfx = Mathf.Lerp(1f, _punchSfx, current);
        float curBgm = Mathf.Lerp(1f, _punchBgm, current);

        _punchSfx = Mathf.Min(Mathf.Clamp01(sfx), curSfx);
        _punchBgm = Mathf.Min(Mathf.Clamp01(bgm), curBgm);
        _punchHold = Mathf.Max(0f, holdSeconds);
        _punchRelease = Mathf.Max(0.01f, releaseSeconds);
        _punchStartedUnscaled = Time.unscaledTime;
    }

    /// <summary>一撃ダックの掛かり具合（1 = 最深、0 = 無し）。実時間。</summary>
    static float PunchAmount()
    {
        if (_punchStartedUnscaled < 0f)
            return 0f;

        float t = Time.unscaledTime - _punchStartedUnscaled;
        if (t <= _punchHold)
            return 1f;

        float k = (t - _punchHold) / _punchRelease;
        if (k >= 1f)
        {
            _punchStartedUnscaled = -1f;
            return 0f;
        }

        // 戻りは頭で速く、尻でゆっくり。音量は対数で聞こえるので、線形に戻すと最後だけ急に戻って聞こえる。
        return (1f - k) * (1f - k);
    }

    /// <summary>0 = 通常、1 = 絞りきり。</summary>
    public static float CurrentAmount => _amount;

    /// <summary><see cref="PlayerAbsorbTimeSlowdown"/> の LateUpdate から毎フレーム呼ぶ。</summary>
    public static void Tick()
    {
        if (!Enabled)
        {
            if (_writing)
                ReleaseImmediate();
            return;
        }

        bool slow = PlayerAbsorbState.IsWorldSlowdownActive;
        float target = slow ? 1f : 0f;

        float duration = slow
            ? Mathf.Max(0.01f, AttackSecondsUnscaled)
            : Mathf.Max(0.01f, ReleaseSecondsUnscaled);

        _amount = Mathf.MoveTowards(_amount, target, Time.unscaledDeltaTime / duration);

        float punch = PunchAmount();

        if (_amount <= 0.0001f && punch <= 0.0001f)
        {
            if (_writing)
                ReleaseImmediate();
            return;
        }

        // スロー中のダックと一撃ダック、深い方を採る（掛け算にすると重なった瞬間に無音まで落ちる）。
        float bgm = Mathf.Min(
            Mathf.Lerp(1f, Mathf.Clamp01(BgmDuck), _amount),
            Mathf.Lerp(1f, _punchBgm, punch));
        float sfx = Mathf.Min(
            Mathf.Lerp(1f, Mathf.Clamp01(SfxDuck), _amount),
            Mathf.Lerp(1f, _punchSfx, punch));

        GameAudioMixerService.SetVolume01(
            GameAudioMixerService.BgmParam, GameSettings.BgmVolume * bgm);
        GameAudioMixerService.SetVolume01(
            GameAudioMixerService.SfxParam, GameSettings.SfxVolume * sfx);

        // 途中で無効化されたときに、そのときのカットオフで固まらないよう毎フレーム書く。
        float bgmHz = LowpassEnabled
            ? CutoffAt(BgmCutoffHz, Mathf.Max(_amount, punch))
            : GameAudioMixerService.NeutralCutoffHz;
        float sfxHz = LowpassEnabled
            ? CutoffAt(SfxCutoffHz, Mathf.Max(_amount, punch))
            : GameAudioMixerService.NeutralCutoffHz;

        GameAudioMixerService.SetFloat(GameAudioMixerService.BgmLowpassParam, bgmHz);
        GameAudioMixerService.SetFloat(GameAudioMixerService.SfxLowpassParam, sfxHz);

        _writing = true;
    }

    /// <summary>
    /// 素通し（22kHz）から目標カットオフへの補間。
    /// 周波数は対数で聞こえるので、線形に動かすと後半だけ一気に曇る。
    /// </summary>
    static float CutoffAt(float targetHz, float amount)
    {
        float neutral = GameAudioMixerService.NeutralCutoffHz;
        float target = Mathf.Clamp(targetHz, 20f, neutral);

        float t = Mathf.Lerp(Mathf.Log10(neutral), Mathf.Log10(target), Mathf.Clamp01(amount));
        return Mathf.Pow(10f, t);
    }

    /// <summary>ユーザー設定値ちょうどへ戻し、以後の書き込みをやめる。</summary>
    static void ReleaseImmediate()
    {
        _amount = 0f;

        bool ok = true;
        ok &= GameAudioMixerService.SetVolume01(
            GameAudioMixerService.BgmParam, GameSettings.BgmVolume);
        ok &= GameAudioMixerService.SetVolume01(
            GameAudioMixerService.SfxParam, GameSettings.SfxVolume);

        // ローパスは掛けっぱなしが一番怖い。無効化されていても必ず素通しへ戻す。
        float neutral = GameAudioMixerService.NeutralCutoffHz;
        ok &= GameAudioMixerService.SetFloat(GameAudioMixerService.BgmLowpassParam, neutral);
        ok &= GameAudioMixerService.SetFloat(GameAudioMixerService.SfxLowpassParam, neutral);

        // SetFloat はミキサーウィンドウを編集中だと黙って false を返す。
        // そこで書き込みをやめると絞ったまま戻らないので、成功するまで手放さない。
        _writing = !ok;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        // Domain Reload を切っていると前回の再生の絞り具合が残る。
        _amount = 0f;
        _writing = false;
        _punchStartedUnscaled = -1f;
    }

    /// <summary>シーン遷移やコンポーネント無効化で絞ったまま残さない。</summary>
    public static void ForceRestore()
    {
        _punchStartedUnscaled = -1f;
        if (_writing || _amount > 0f)
            ReleaseImmediate();
    }
}
