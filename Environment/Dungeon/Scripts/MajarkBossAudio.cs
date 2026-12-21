using System.Collections;
using UnityEngine;

/// <summary>
/// マジャーク戦の音を担当する。地響きと衝撃は実録素材（ボイラー、地震ラトル、砂利、
/// コンクリの実打）を重ねて作ってあり、そこに叫び声を 8〜9 倍へ引き伸ばした層が
/// 薄く混ざっている（＝質感は実録、同じ生物だという繋がりは声が担う）。
/// クリップの焼き直しは <c>Editor/MajarkAudioBuild.cs</c> にレシピがある。
/// なお咆哮だけは録り下ろしに差し替わっているので、地響きに混ざっている声の層とは別テイク。
/// 地響きを焼き直すときに揃えたくなったら、レシピ側の素材を差し替えること。
///
/// <para>
/// 音は3層で構成する。
/// </para>
/// <list type="number">
/// <item><description>
/// <b>地響き</b> — 距離に応じて 弱/中/強 の3ループをクロスフェードする土台。鳴りっぱなしで音量だけ動かす。
/// </description></item>
/// <item><description>
/// <b>咆哮</b> — 地響きを引かせて無音 → 咆哮、の2拍。<see cref="PlayRoar"/> 一発で走る。
/// </description></item>
/// <item><description>
/// <b>衝撃</b> — 足音・踏みつけ・着地のワンショット。減衰時間で重さを描き分けてある。
/// </description></item>
/// </list>
///
/// <para>
/// <b>この演出の肝は音量ではなく無音。</b>
/// 咆哮を単発で鳴らすと、どれだけ小さくしても「びっくり」で終わる。
/// 直前に <see cref="rumbleDuckLevel"/> まで地響きを引かせて 0.5 秒ほどの空白を作ると、
/// 同じ音量のまま「怖さ」に変わる。ここを削ると演出ごと死ぬので、
/// うるさいと言われたときに真っ先に触るべきは音量ではなくこの間のほう。
/// </para>
///
/// <para>
/// 以前は「前振り（唸り）→ 無音 → 叫び」の3拍を別クリップ2本で組んでいた。
/// いまは録り下ろしの咆哮1本に置き換わっていて、前振りの層はそのクリップの
/// 立ち上がり側に含まれている。<see cref="telegraphClip"/> は空のままでよく、
/// 空なら前振りを飛ばして無音と咆哮だけが鳴る。
/// </para>
///
/// <para>
/// ワンショットに <c>CombatOneShotAudio</c> を使っていないのは、あちらが
/// <c>WorldCombatSound.Emit</c> で周囲の敵に音を知らせてしまうため。
/// ボスの足音で雑魚を起こしたいわけではない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class MajarkBossAudio : MonoBehaviour, IBossIntroAudio, IFootstepAudio
{
    /// <summary>
    /// 咆哮の系統。音量は揃えてあるので、切り替えても体感の大きさは変わらない。
    ///
    /// <para>
    /// いまは 2 系統とも同じ録り下ろしクリップを差してある（＝どちらを渡しても同じ音が鳴る）。
    /// 呼び出し側の意図は残しておきたいので枠だけ残してあり、系統を鳴らし分けたく
    /// なったら <see cref="screamMadnessClip"/> に別テイクを差せばそれで済む。
    /// </para>
    /// </summary>
    public enum RoarVariant
    {
        /// <summary>通常時・遠距離・徘徊中向け。</summary>
        Pipe = 0,

        /// <summary>第2形態・断末魔・発見の瞬間向け。</summary>
        Madness = 1,
    }

    // ------------------------------------------------------------- Inspector

    [Header("有効化")]
    [Tooltip("OFF で音を丸ごと止める（デバッグ用）。")]
    [SerializeField] bool enableAudio = true;

    [Tooltip("空なら自分の Transform。ボス本体に付けないときはここにボスを差す。")]
    [SerializeField] Transform emitter;

    [Header("① 地響き（距離でクロスフェードする3ループ）")]
    [Tooltip("遠い。存在の予告。分厚い LP の向こうに床だけを置いてある。")]
    [SerializeField] AudioClip rumbleFarClip;
    [Tooltip("接近。地震のラトルと砂利の粒が前に出てくる。")]
    [SerializeField] AudioClip rumbleMidClip;
    [Tooltip("至近。砂利と声の層が最大。ここから咆哮の前振りに繋ぐ。\n"
        + "3段は音量差ではなく質感差で作ってある。音量だけを動かすと、\n"
        + "クロスフェードの途中で『同じ音が大きくなっただけ』に聞こえる。")]
    [SerializeField] AudioClip rumbleNearClip;

    [Tooltip("地響き全体の音量。3ループ共通の上限。")]
    [SerializeField, Range(0f, 1f)] float rumbleVolume = 0.5f;
    [Tooltip("SetProximity で指定した距離に追従する速さ（秒）。0 で即座に切り替わる。")]
    [SerializeField, Min(0f)] float rumbleFollowSeconds = 1.2f;
    [Tooltip("StartRumble / StopRumble のフェード秒数。")]
    [SerializeField, Min(0.01f)] float rumbleFadeSeconds = 1.5f;

    [Header("② 咆哮")]
    [Tooltip("前振り（任意）。空でよい。\n"
        + "咆哮クリップが立ち上がりの唸りごと持っているので、いまは差していない。\n"
        + "別録りの前振りを重ねたくなったときだけ差す。")]
    [SerializeField] AudioClip telegraphClip;
    [Tooltip("咆哮 — 通常。")]
    [SerializeField] AudioClip screamPipeClip;
    [Tooltip("咆哮 — 狂気側。いまは通常と同じクリップを差してある。")]
    [SerializeField] AudioClip screamMadnessClip;

    [SerializeField, Range(0f, 1f)] float telegraphVolume = 0.55f;
    [SerializeField, Range(0f, 1f)] float screamVolume = 1f;

    [Tooltip("咆哮の再生ピッチ。1 未満で低く、そのぶん長くなる。\n"
        + "素の咆哮クリップは声の帯域が高くて『唸り』寄りに聞こえるので、\n"
        + "ここを下げて体格に見合う低さまで持っていく。\n"
        + "下げすぎると子音が潰れて『唸り』に戻るので、0.7〜0.85 のあたりで耳で決める。\n"
        + "\n"
        + "尺も 1/ピッチ 倍に伸びる。余韻の待ち時間はこの値込みで計算しているので、\n"
        + "ここを動かしても地響きの戻りが咆哮の尾を食うことはない。")]
    [SerializeField, Range(0.5f, 1.5f)] float roarPitch = 0.75f;

    [Tooltip("シーケンス開始から咆哮までの秒数。地響きが引ききってから鳴るよう調整してある。\n"
        + "縮めるときは duckSeconds と restoreStartSeconds も一緒に詰めること。\n"
        + "引ききる前に咆哮が来ると、無音が作れないまま鳴って『びっくり』に戻る。")]
    [SerializeField, Min(0f)] float screamDelaySeconds = 0.7f;

    [Header("② 咆哮中の地響きの引き（ここが演出の本体）")]
    [Tooltip("シーケンス開始から、地響きを引かせ始めるまでの秒数。")]
    [SerializeField, Min(0f)] float duckStartSeconds = 0f;
    [Tooltip("引ききるまでの秒数。")]
    [SerializeField, Min(0.01f)] float duckSeconds = 0.25f;
    [Tooltip("引ききったときの地響きの倍率。0 にすると空気まで消えて不自然になるので、少しだけ残す。")]
    [SerializeField, Range(0f, 1f)] float rumbleDuckLevel = 0.05f;
    [Tooltip("咆哮の前に地響きを戻し始める秒数（シーケンス開始から）。咆哮と同時に戻すと間に合わない。")]
    [SerializeField, Min(0f)] float restoreStartSeconds = 0.35f;
    [Tooltip("戻しきるまでの秒数。")]
    [SerializeField, Min(0.01f)] float restoreSeconds = 1.2f;
    [Tooltip("咆哮の余韻での地響きの倍率。等倍に戻すと咆哮の尾を食う。")]
    [SerializeField, Range(0f, 1f)] float rumbleAfterRoarLevel = 0.6f;
    [Tooltip("余韻のあと、通常の地響きに戻るまでの秒数。")]
    [SerializeField, Min(0.01f)] float afterRoarHoldSeconds = 2.5f;

    [Header("② 咆哮中の BGM")]
    [Tooltip("ON で咆哮中は BGM も引っ込める。無音が深くなるぶん咆哮が立つ。")]
    [SerializeField] bool duckBgmDuringRoar = true;
    [Tooltip("咆哮中の BGM 音量倍率。")]
    [SerializeField, Range(0f, 1f)] float bgmDuckScale = 0.15f;
    [Tooltip("BGM が元に戻るまでの秒数。叫びの余韻より長くかけると復帰が目立たない。")]
    [SerializeField, Min(0.01f)] float bgmRestoreSeconds = 3f;

    [Header("③ 衝撃")]
    [Tooltip("足音（軽）。減衰 41ms。連打しても濁らない。")]
    [SerializeField] AudioClip stepLightClip;
    [Tooltip("踏みつけ。減衰 194ms。攻撃の予備動作向け。")]
    [SerializeField] AudioClip stompHeavyClip;
    [Tooltip("着地の衝撃。尾は瓦礫が落ち着く実録なので 1.3 秒ほどで終わる。\n"
        + "以前は尾に地響きループそのものを混ぜていて、着地後も地響きが鳴り続けるせいで\n"
        + "『着地音の余韻が終わらない』ように聞こえていた。混ぜるのを止めてある。")]
    [SerializeField] AudioClip landImpactClip;

    [Tooltip("足音（軽）の音量。0 で完全に黙る（ワンショットの生成ごと止まる）。\n"
        + "この足音は低域の重みを 0 で焼いてあり、体格に対して軽く聞こえる。\n"
        + "しかも歩き・旋回中は強さが footstepStompThreshold に届かないので、\n"
        + "戦闘中はほぼ全ての足音がこちらで鳴る。うるさければ 0 にして、\n"
        + "存在感は地響きと踏みつけ・着地に任せてよい。")]
    [SerializeField, Range(0f, 1.5f)] float stepVolume;
    [SerializeField, Range(0f, 1.5f)] float stompVolume = 0.85f;
    [Tooltip("着地の衝撃の音量。1 を超えても効く（PlayOneShot の倍率で上げる）。\n"
        + "クリップ自体がピーク -1dBFS まで詰めてあるので、上げすぎると SFX バスで割れる。\n"
        + "大きくしたいときは先にこっちではなく landSubVolume（重さ）を触る。")]
    [SerializeField, Range(0f, 2f)] float landVolume = 1f;

    [Tooltip("着地の重低音。着地の衝撃に 2D で重ねる別の層（70Hz→34Hz、1.4 秒ほどで消える）。\n"
        + "重低音は方向の分からない帯域なので距離で減らさない。空なら鳴らさない。")]
    [SerializeField] AudioClip landSubClip;
    [Tooltip("着地の重低音の音量。0 で鳴らさない。\n"
        + "着地の衝撃と頭が重なるので、0.75 で合計のピークがほぼ 0dBFS（衝撃 1.0 のとき）。\n"
        + "上げると重くなるが、SFX の音量設定が高い環境では割れ始める。")]
    [SerializeField, Range(0f, 1.5f)] float landSubVolume = 0.75f;

    [Tooltip("着地の瞬間だけ地響きを引く倍率。1 で引かない。\n"
        + "着地と同時に地響きが至近（L3、sub62%）へ振り切るので、そのままだと\n"
        + "着地の重低音が地響きに埋もれる。一瞬だけ空けて衝撃を立たせる。")]
    [SerializeField, Range(0f, 1f)] float landRumbleDuckLevel = 0.3f;
    [Tooltip("地響きを引いたまま待つ秒数。")]
    [SerializeField, Min(0f)] float landRumbleDuckHoldSeconds = 0.35f;
    [Tooltip("地響きが戻りきるまでの秒数。")]
    [SerializeField, Min(0.01f)] float landRumbleDuckRecoverSeconds = 1.2f;

    [Tooltip("衝撃音のピッチ揺らぎ。同じ音の連打を機械的に聞かせないため。")]
    [SerializeField, Range(0f, 0.3f)] float impactPitchJitter = 0.05f;

    [Tooltip("足音を踏みつけへ切り替える強さ。移動が速いほど強さが上がる。\n"
        + "下げすぎると歩きでも重い音になり、上げすぎると走っても軽いままになる。")]
    [SerializeField, Range(0f, 1f)] float footstepStompThreshold = 0.62f;

    [Header("3D で鳴らすときの減衰")]
    [Tooltip("地響きは 2D（距離に関係なく足元から鳴る）。衝撃と咆哮は 3D。")]
    [SerializeField] bool spatialImpacts = true;
    [SerializeField, Min(0.1f)] float spatialMinDistance = 3f;
    [SerializeField, Min(1f)] float spatialMaxDistance = 45f;

    // ------------------------------------------------------------- 内部状態

    AudioSource _rumbleFar;
    AudioSource _rumbleMid;
    AudioSource _rumbleNear;
    AudioSource _roarSource;

    /// <summary>0=遠い 1=至近。<see cref="SetProximity"/> の目標値。</summary>
    float _proximityTarget;

    /// <summary>実際に鳴っている距離。<see cref="_proximityTarget"/> へ追従する。</summary>
    float _proximity;

    /// <summary>地響き全体にかかる倍率。StartRumble / StopRumble 用。</summary>
    float _bedGain;
    float _bedGainTarget;

    /// <summary>咆哮中のダッキング倍率。地響きに掛け算で乗る。</summary>
    float _duck = 1f;

    /// <summary>着地の瞬間の地響きの引き。_duck とは別に掛け算で乗る。</summary>
    float _landDuck = 1f;
    Coroutine _landDuckRoutine;

    Coroutine _roarRoutine;
    bool _sourcesReady;

    /// <summary>咆哮のシーケンスが走っている間 true。</summary>
    public bool IsRoaring => _roarRoutine != null;

    /// <summary>いま鳴っている距離（0=遠い 1=至近）。</summary>
    public float Proximity => _proximity;

    Transform Emitter => emitter != null ? emitter : transform;

    // ------------------------------------------------------------- 外部 API

    /// <summary>地響きを鳴らし始める。すでに鳴っていれば何もしない。</summary>
    public void StartRumble()
    {
        if (!enableAudio || !isActiveAndEnabled)
            return;

        EnsureSources();
        PlayBedIfNeeded();
        _bedGainTarget = 1f;
    }

    /// <summary>地響きをフェードアウトさせて止める。</summary>
    public void StopRumble()
    {
        _bedGainTarget = 0f;
    }

    /// <summary>
    /// ボスとの距離を伝える。0=遠い（弱） 0.5=接近（中） 1=至近（強）。
    /// 3ループは鳴らしっぱなしで音量だけ動かすので、いつ呼んでも継ぎ目が出ない。
    /// 毎フレーム呼んでよい。
    /// </summary>
    public void SetProximity(float proximity01)
    {
        _proximityTarget = Mathf.Clamp01(proximity01);
    }

    /// <summary>追従を待たずに距離を確定させる。戦闘開始の瞬間など、飛ばしたいとき用。</summary>
    public void SetProximityImmediate(float proximity01)
    {
        _proximityTarget = Mathf.Clamp01(proximity01);
        _proximity = _proximityTarget;
        ApplyBedVolumes();
    }

    /// <summary>
    /// 咆哮を鳴らす。地響きを引かせて無音 → 咆哮、までを1回で走らせる。
    /// すでに咆哮中なら鳴らし直さない（重ねると無音が埋まって台無しになる）。
    /// </summary>
    public void PlayRoar(RoarVariant variant = RoarVariant.Pipe)
    {
        if (!enableAudio || !isActiveAndEnabled || IsRoaring)
            return;

        EnsureSources();
        _roarRoutine = StartCoroutine(CoRoar(variant));
    }

    /// <summary>間を作らず咆哮だけ鳴らす。会話中の割り込みなど、無音を挟めない場面用。</summary>
    public void PlayScreamOnly(RoarVariant variant = RoarVariant.Pipe)
    {
        if (!enableAudio || !isActiveAndEnabled)
            return;

        EnsureSources();
        AudioClip clip = PickScream(variant);
        if (clip != null)
        {
            _roarSource.pitch = roarPitch;
            _roarSource.PlayOneShot(clip, screamVolume);
        }
    }

    /// <summary>足音。歩行中に連打してよい。<see cref="stepVolume"/> が 0 なら何も鳴らない。</summary>
    public void PlayStep() => PlayImpact(stepLightClip, stepVolume);

    /// <summary>踏みつけ。攻撃の予備動作向け。</summary>
    public void PlayStomp() => PlayImpact(stompHeavyClip, stompVolume);

    /// <summary>着地の衝撃。尾が長いので多用しない。</summary>
    public void PlayLand()
    {
        PlayImpact(landImpactClip, landVolume);
        PlayLandSub();
        DuckRumbleForLanding();
    }

    /// <summary>
    /// 足が着いた。速く動いているほど重い音へ振る。
    ///
    /// <para>
    /// 歩きと走りで別のクリップを持たず、同じ 2 本を強さで撃ち分ける。
    /// 減衰 41ms の足音と 194ms の踏みつけは、重さの差がそのまま速さの差に読める。
    /// </para>
    /// </summary>
    public void PlayFootstep(float strength01)
    {
        if (strength01 >= footstepStompThreshold)
            PlayStomp();
        else
            PlayStep();
    }

    // ------------------------------------------------- 登場演出との同期（IBossIntroAudio）

    /// <summary>
    /// シーケンス開始から咆哮までの秒数。director はこれを見て、
    /// アニメが吼える瞬間に咆哮が重なるよう合図を早める。
    /// </summary>
    public float RoarCueLeadSeconds => screamDelaySeconds;

    /// <summary>
    /// 落下前の予兆。地響きを立ち上げる。
    ///
    /// <para>
    /// ここで一気に至近まで上げない。予兆の間に遠 → 中へ寄っていき、
    /// 着地で至近に切り替わる。3 ループは鳴らしっぱなしで音量だけ動くので継ぎ目は出ない。
    /// </para>
    /// </summary>
    public void OnBossIntroPremonition()
    {
        StartRumble();
        SetProximityImmediate(0.25f);
        SetProximity(0.75f);
    }

    /// <summary>着地。距離を至近へ振り切って、衝撃を 1 発置く。</summary>
    public void OnBossIntroLanded()
    {
        SetProximityImmediate(1f);
        PlayLand();
    }

    /// <summary>咆哮の合図。無音 → 咆哮、の 2 拍がここから走る。</summary>
    public void OnBossIntroRoarCue() => PlayRoar(RoarVariant.Madness);

    /// <summary>演出終了。地響きは戦闘の土台としてそのまま残す。</summary>
    public void OnBossIntroFinished() => SetProximity(1f);

    /// <summary>咆哮を中断して地響きと BGM を戻す。戦闘が畳まれたときの保険。</summary>
    public void ForceStopRoar()
    {
        if (_roarRoutine != null)
        {
            StopCoroutine(_roarRoutine);
            _roarRoutine = null;
        }

        if (_roarSource != null)
            _roarSource.Stop();

        _duck = 1f;
        ApplyBgmDuck(1f);

        if (_landDuckRoutine != null)
        {
            StopCoroutine(_landDuckRoutine);
            _landDuckRoutine = null;
        }

        _landDuck = 1f;
    }

    // ------------------------------------------------------------- ライフサイクル

    void OnDisable()
    {
        ForceStopRoar();
        _bedGain = 0f;
        _bedGainTarget = 0f;
        ApplyBedVolumes();
    }

    void OnDestroy() => ApplyBgmDuck(1f);

    void Update()
    {
        if (!_sourcesReady)
            return;

        // 距離とベース音量はここで一括して詰める。
        // 咆哮のダッキングは掛け算で乗るだけなので、途中で距離が変わっても破綻しない。
        _proximity = Approach(_proximity, _proximityTarget, rumbleFollowSeconds);
        _bedGain = Approach(_bedGain, _bedGainTarget, rumbleFadeSeconds);
        ApplyBedVolumes();
    }

    static float Approach(float current, float target, float seconds)
    {
        if (seconds <= 0.001f)
            return target;

        return Mathf.MoveTowards(current, target, Time.unscaledDeltaTime / seconds);
    }

    // ------------------------------------------------------------- ① 地響き

    void PlayBedIfNeeded()
    {
        PlayLoop(_rumbleFar, rumbleFarClip);
        PlayLoop(_rumbleMid, rumbleMidClip);
        PlayLoop(_rumbleNear, rumbleNearClip);
    }

    static void PlayLoop(AudioSource source, AudioClip clip)
    {
        if (source == null || clip == null || source.isPlaying)
            return;

        source.clip = clip;
        source.loop = true;
        source.volume = 0f;
        source.Play();
    }

    /// <summary>
    /// 距離から3ループの音量を出す。3本は別々の素材なので、
    /// 単純な線形クロスフェードだと切り替えの真ん中で音圧が落ちる。
    /// 平方根を掛けて等パワーで繋ぐ。
    /// </summary>
    void ApplyBedVolumes()
    {
        float p = _proximity;
        float far, mid, near;

        if (p < 0.5f)
        {
            float t = p * 2f;
            far = 1f - t;
            mid = t;
            near = 0f;
        }
        else
        {
            float t = (p - 0.5f) * 2f;
            far = 0f;
            mid = 1f - t;
            near = t;
        }

        float gain = rumbleVolume * _bedGain * _duck * _landDuck;
        SetVolume(_rumbleFar, Mathf.Sqrt(far) * gain);
        SetVolume(_rumbleMid, Mathf.Sqrt(mid) * gain);
        SetVolume(_rumbleNear, Mathf.Sqrt(near) * gain);
    }

    static void SetVolume(AudioSource source, float volume)
    {
        if (source != null)
            source.volume = volume;
    }

    // ------------------------------------------------------------- ② 咆哮

    IEnumerator CoRoar(RoarVariant variant)
    {
        AudioClip scream = PickScream(variant);

        // ピッチはソースに乗るので、前振りごとまとめて下がる。
        // 鳴っている最中に書き換えても効いてしまうので、シーケンスの頭で一度だけ決める。
        _roarSource.pitch = roarPitch;

        if (telegraphClip != null)
            _roarSource.PlayOneShot(telegraphClip, telegraphVolume);

        if (duckBgmDuringRoar)
            ApplyBgmDuck(bgmDuckScale);

        bool screamFired = false;
        float elapsed = 0f;
        float tail = Mathf.Max(screamDelaySeconds, restoreStartSeconds + restoreSeconds);

        while (elapsed < tail || !screamFired)
        {
            elapsed += Time.unscaledDeltaTime;

            // 引き → 戻し。両方の区間を毎フレーム評価して重ねる。
            float duckT = duckSeconds <= 0.001f
                ? 1f
                : Mathf.Clamp01((elapsed - duckStartSeconds) / duckSeconds);
            float ducked = Mathf.Lerp(1f, rumbleDuckLevel, duckT);

            float restoreT = Mathf.Clamp01((elapsed - restoreStartSeconds) / restoreSeconds);
            _duck = Mathf.Lerp(ducked, rumbleAfterRoarLevel, restoreT);

            if (!screamFired && elapsed >= screamDelaySeconds)
            {
                screamFired = true;
                if (scream != null)
                    _roarSource.PlayOneShot(scream, screamVolume);
            }

            yield return null;
        }

        // 咆哮の余韻のあいだは地響きを控えめに保ち、それから通常へ戻す。
        // ピッチを下げたぶん実際の尺は伸びているので、クリップ長をピッチで割って測る。
        float screamLength = scream != null ? scream.length / Mathf.Max(0.01f, roarPitch) : 0f;
        float hold = Mathf.Max(0f, screamLength - (tail - screamDelaySeconds));
        if (hold > 0f)
            yield return new WaitForSecondsRealtime(hold);

        float from = _duck;
        float back = Mathf.Max(0.01f, afterRoarHoldSeconds);
        elapsed = 0f;
        while (elapsed < back)
        {
            elapsed += Time.unscaledDeltaTime;
            _duck = Mathf.Lerp(from, 1f, Mathf.Clamp01(elapsed / back));
            yield return null;
        }

        _duck = 1f;

        // BGM は地響きより長くかけて戻す。同時に戻すと復帰が耳につく。
        float restore = Mathf.Max(0.01f, bgmRestoreSeconds);
        float bgmFrom = duckBgmDuringRoar ? bgmDuckScale : 1f;
        elapsed = 0f;
        while (elapsed < restore)
        {
            elapsed += Time.unscaledDeltaTime;
            ApplyBgmDuck(Mathf.Lerp(bgmFrom, 1f, Mathf.Clamp01(elapsed / restore)));
            yield return null;
        }

        ApplyBgmDuck(1f);
        _roarRoutine = null;
    }

    AudioClip PickScream(RoarVariant variant) =>
        variant == RoarVariant.Madness ? screamMadnessClip : screamPipeClip;

    // ------------------------------------------------------------- ③ 衝撃

    void PlayImpact(AudioClip clip, float volume)
    {
        if (!enableAudio || !isActiveAndEnabled || clip == null || volume <= 0.0001f)
            return;

        float pitch = impactPitchJitter <= 0.0001f
            ? 1f
            : Random.Range(1f - impactPitchJitter, 1f + impactPitchJitter);

        if (!spatialImpacts)
        {
            EnsureSources();

            // 咆哮ソースを間借りする経路。ここでピッチを 1 に戻すと、
            // 咆哮の最中に足音が入ったときに咆哮まで元の高さに戻ってしまう。
            _roarSource.pitch = IsRoaring ? roarPitch : 1f;
            _roarSource.PlayOneShot(clip, volume);
            return;
        }

        SpawnOneShot(clip, volume, pitch, spatial: true, priority: 128);
    }

    /// <summary>着地の重低音。2D・ピッチ揺らぎなし（重さの基準なので毎回同じ高さで鳴らす）。</summary>
    void PlayLandSub()
    {
        if (!enableAudio || !isActiveAndEnabled || landSubClip == null || landSubVolume <= 0.0001f)
            return;

        // 他の SFX に押し出されると着地の重さごと消えるので、咆哮の次に優先する。
        SpawnOneShot(landSubClip, landSubVolume, 1f, spatial: false, priority: 24);
    }

    /// <summary>着地の瞬間だけ地響きを引いて、戻す。</summary>
    void DuckRumbleForLanding()
    {
        if (!enableAudio || !isActiveAndEnabled || landRumbleDuckLevel >= 0.999f)
            return;

        if (_landDuckRoutine != null)
            StopCoroutine(_landDuckRoutine);
        _landDuckRoutine = StartCoroutine(CoLandDuck());
    }

    IEnumerator CoLandDuck()
    {
        // 着地は SetProximityImmediate(1) の直後に来るので、引きも同じフレームで確定させる。
        _landDuck = landRumbleDuckLevel;
        ApplyBedVolumes();

        // 着地のヒットストップ中も進むよう、実時間で待つ。
        if (landRumbleDuckHoldSeconds > 0f)
            yield return new WaitForSecondsRealtime(landRumbleDuckHoldSeconds);

        float elapsed = 0f;
        while (elapsed < landRumbleDuckRecoverSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / landRumbleDuckRecoverSeconds);
            // 頭はゆっくり、後半で戻す。衝撃の尾が抜けるまで空けておきたい。
            _landDuck = Mathf.Lerp(landRumbleDuckLevel, 1f, t * t);
            yield return null;
        }

        _landDuck = 1f;
        _landDuckRoutine = null;
    }

    void SpawnOneShot(AudioClip clip, float volume, float pitch, bool spatial, int priority)
    {
        var go = new GameObject(spatial ? "MajarkImpactSfx" : "MajarkImpactSfx2D")
        {
            // 使い捨てなので、再生中にシーンを保存しても .unity に焼き付かないようにする。
            hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
        };
        go.transform.position = Emitter.position;

        AudioSource src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.pitch = pitch;
        src.priority = priority;
        src.spatialBlend = spatial ? 1f : 0f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = spatialMinDistance;
        src.maxDistance = spatialMaxDistance;
        src.playOnAwake = false;

        // AudioSource.volume は 1 で頭打ちになる。1 を超える指定は PlayOneShot の倍率で渡す。
        if (volume <= 1f)
        {
            src.clip = clip;
            src.volume = volume;
            src.Play();
        }
        else
        {
            src.volume = 1f;
            src.PlayOneShot(clip, volume);
        }

        // timeScale に左右されない寿命管理は既存の実装を借りる。
        float lifetime = clip.length / Mathf.Max(0.01f, pitch) + 0.12f;
        go.AddComponent<CombatOneShotAudioAutoRelease>().Arm(lifetime);
    }

    // ------------------------------------------------------------- 共通

    static void ApplyBgmDuck(float scale)
    {
        GameBgmController.CinematicDuck01 = Mathf.Clamp01(scale);
    }

    void EnsureSources()
    {
        if (_sourcesReady)
            return;

        _rumbleFar = EnsureChildSource(_rumbleFar, "MajarkRumbleFar", loop: true);
        _rumbleMid = EnsureChildSource(_rumbleMid, "MajarkRumbleMid", loop: true);
        _rumbleNear = EnsureChildSource(_rumbleNear, "MajarkRumbleNear", loop: true);
        _roarSource = EnsureChildSource(_roarSource, "MajarkRoar", loop: false);

        // 咆哮は演出の中心なので、他の SFX に押し出されないよう優先度を上げておく。
        if (_roarSource != null)
        {
            _roarSource.priority = 16;

            // ここを 1 に戻すのを忘れると、咆哮が<b>完全な無音</b>になる。
            //
            // EnsureChildSource は全部のソースを volume 0 で作る。地響きの3本は
            // ApplyBedVolumes が毎フレーム音量を書くので問題にならないが、
            // 咆哮ソースは PlayOneShot でしか鳴らさないので誰も書き戻さない。
            // そして PlayOneShot の第2引数は「AudioSource.volume に掛ける倍率」であって
            // 音量そのものではない。0 に何を掛けても 0 なので、telegraphVolume や
            // screamVolume をいくら上げても鳴らない。
            _roarSource.volume = 1f;
        }

        _sourcesReady = true;
    }

    AudioSource EnsureChildSource(AudioSource current, string childName, bool loop)
    {
        if (current != null)
            return current;

        Transform child = transform.Find(childName);
        GameObject host;
        if (child != null)
        {
            host = child.gameObject;
        }
        else
        {
            host = new GameObject(childName);
            host.transform.SetParent(transform, false);
        }

        AudioSource src = host.GetComponent<AudioSource>();
        if (src == null)
            src = host.AddComponent<AudioSource>();

        GameAudioRouter.RouteAsSfxIfUnset(src);

        src.playOnAwake = false;
        src.loop = loop;
        // 地響きと咆哮は「その場から鳴る音」ではなく「空間そのものが鳴る音」なので 2D。
        // 距離感は SetProximity のクロスフェードで作る。
        src.spatialBlend = 0f;
        src.volume = 0f;
        src.priority = 32;
        return src;
    }
}
