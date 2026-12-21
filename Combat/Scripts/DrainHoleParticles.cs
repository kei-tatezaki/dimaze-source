using UnityEngine;

/// <summary>
/// ドレインホールに吸い込まれる粒子。
///
/// <b>中身は2系統。</b>
/// ・吸い込みの筋 ―― <see cref="SuctionShards"/>（吸引シャード）。常時湧いて芯へ落ちる。
///   汎用の演出部品として切り出してあるので、ここは設定を渡して生やすだけ。
/// ・咀嚼の火花 ―― <see cref="_sparks"/>。飲み込んだ瞬間だけ外へ弾けて吸い戻される。
///   こちらはドレインホール固有（「噛んだ」の記号）なのでここに残す。
///
/// <b>粒子は「渦がある」ではなく「吸っている」を描くために足す。</b>
/// 触手のメッシュは形を示すだけで、空間そのものが引っ張られていることは言えない。
/// 外から芯へ落ちていく点があって初めて、穴に向きと勢いがあると読める。
///
/// <b>渦のメッシュの子にしない。</b>
/// メッシュの Transform は「手と口の中点」に置かれていて、口そのものではない
/// （<c>PlayerDrainHoleSkill.SyncVisual</c> が <c>root + forward * depth*0.5</c> に置く）。
/// 子にすると吸い込みの中心が口から最大 1.5m ほど手前にずれ、
/// <b>渦から離れた宙で破片が湧く</b>。しかもメッシュ側は口の大きさで
/// 非一様スケールされているので、子は歪んだ親スケールを背負うことになる。
/// だから独立したルートとして置き、口の位置を毎フレーム受け取る。
/// </summary>
[DisallowMultipleComponent]
public sealed class DrainHoleParticles : MonoBehaviour
{
    /// <summary>吸い込みの筋。実体は汎用の <see cref="SuctionShards"/>。</summary>
    SuctionShards _shards;

    /// <summary>飲み込んだ瞬間だけ弾ける火花。吸い込みとは別の系。</summary>
    ParticleSystem _sparks;

    bool _dying;
    float _dieDeadline;

    /// <summary>
    /// 世界に独立したルートとして作る。位置は <see cref="SetAnchor"/> で毎フレーム渡す。
    /// </summary>
    /// <param name="host">実行時生成オブジェクトの置き場を決めるための持ち主。</param>
    /// <param name="reachMultiplier">湧く輪を口の縁の何倍にするか。1 で縁ちょうど。</param>
    /// <param name="sparkColor">飲み込んだ瞬間の火花の色。</param>
    /// <param name="shardSizeMultiplier">吸引シャード1粒の大きさ倍率。1 で標準。</param>
    public static DrainHoleParticles Attach(
        Component host, Color tint, float glowIntensity, int rate,
        float reachMultiplier = 2.5f, Color sparkColor = default,
        float shardSizeMultiplier = 1f)
    {
        if (host == null)
            return null;

        var go = new GameObject("DrainHoleParticles");
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(go, host);

        var particles = go.AddComponent<DrainHoleParticles>();
        particles.Build(tint, glowIntensity, rate, reachMultiplier, shardSizeMultiplier);
        particles.BuildSparks(
            sparkColor == default ? new Color(1f, 0.72f, 0.30f, 1f) : sparkColor,
            glowIntensity, shardSizeMultiplier);

        return particles;
    }

    void Build(Color tint, float glowIntensity, int rate, float reachMultiplier, float sizeMultiplier)
    {
        var settings = SuctionShards.Settings.Default;
        settings.tint = tint;
        settings.glowIntensity = glowIntensity;
        settings.rate = rate;
        settings.reachMultiplier = reachMultiplier;
        settings.sizeMultiplier = sizeMultiplier;

        _shards = SuctionShards.Attach(transform, settings);
    }

    /// <summary>
    /// 口の位置・向き・大きさを毎フレーム渡す。
    /// </summary>
    /// <param name="mouthScale">口の直径ぶんのスケール。輪の実寸がこれに追従する。</param>
    /// <param name="open01">口の開き具合 0〜1。閉じるほど湧く量が減り、0 で止まる。</param>
    public void SetAnchor(Vector3 position, Quaternion rotation, float mouthScale, float open01)
    {
        if (_dying)
            return;

        transform.SetPositionAndRotation(position, rotation);

        if (_shards != null)
        {
            _shards.SetAnchor(position, rotation, mouthScale);
            _shards.SetOpenAmount(open01);
        }
    }

    /// <summary>
    /// 飲み込んだ瞬間だけ弾ける火花。
    ///
    /// <b>外へ飛ぶのはここだけ。</b>穴は吸うものなので、常時外へ吐いていると
    /// エンジンや爆発の記号になって、技の意味が反転する。
    /// 噛んだ一瞬だけは外向きが正しい ―― 「今なにかを噛み砕いた」になるので。
    ///
    /// しかも噴いたあと<b>吸い戻される</b>（radial が正から負へ渡る）。
    /// 出て終わりだと爆発、戻ってくると咀嚼になる。
    /// </summary>
    void BuildSparks(Color sparkColor, float glowIntensity, float sizeMultiplier)
    {
        float sizeScale = sizeMultiplier <= 0f ? 1f : sizeMultiplier;

        var go = new GameObject("DrainHoleSparks");
        go.transform.SetParent(transform, false);

        _sparks = go.AddComponent<ParticleSystem>();
        _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _sparks.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.55f);
        main.startSpeed = 0f;
        // 吸い込みの筋よりわずかに細い。火花が主役になると「噛んだ」より
        // 「爆ぜた」に寄るので、常時出ている粒より前へ出さない。
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f * sizeScale, 0.11f * sizeScale);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 300;
        main.useUnscaledTime = true;
        main.scalingMode = ParticleSystemScalingMode.Local;

        Color hdr = sparkColor * Mathf.Max(1f, glowIntensity);
        hdr.a = 1f;
        main.startColor = new ParticleSystem.MinMaxGradient(hdr * 0.6f, hdr);

        var emission = _sparks.emission;
        emission.rateOverTime = 0f;      // バーストでしか出さない

        var shape = _sparks.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.18f;

        // 噴いてから吸い戻される。ここが「咀嚼」の実体。
        var vel = _sparks.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.radial = new ParticleSystem.MinMaxCurve(6f, new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(0.28f, 0f), new Keyframe(1f, -0.85f)));
        vel.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.orbitalZ = new ParticleSystem.MinMaxCurve(1.5f, 4.5f);

        var color = _sparks.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(SuctionShards.BuildFadeGradient());

        var size = _sparks.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(1f, 0.1f)));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.16f;
        renderer.lengthScale = 2.4f;
        renderer.cameraVelocityScale = 0f;
        renderer.sharedMaterial = SuctionShards.SharedMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        _sparks.Play();
    }

    /// <summary>
    /// 飲み込んだ瞬間。まとめて吸い込み、火花を弾けさせる。
    /// </summary>
    /// <param name="keepSucking">
    /// 押しっぱなしで維持しているか。true なら湧かせ続ける ――
    /// まだ口は開いていて、次の一撃も飲めるので。
    /// false なら止める（掴んだあとも湧き続けると「まだ吸っている」と嘘をつく）。
    /// </param>
    public void PlayAbsorbBurst(int count = 90, bool keepSucking = false)
    {
        if (_dying)
            return;

        if (_shards != null)
        {
            _shards.Emit(count);

            if (!keepSucking)
                _shards.StopEmitting();
        }

        // 噛んだ音と同じ瞬間に、噛んだ絵を出す。
        if (_sparks != null)
            _sparks.Emit(Mathf.Max(8, count / 2));
    }

    /// <summary>湧かせるのをやめる。既に出ている粒子は最後まで落ちきる。</summary>
    public void StopEmitting()
    {
        if (_shards != null)
            _shards.StopEmitting();
    }

    /// <summary>
    /// 湧くのをやめて、飛んでいる粒が落ちきったら自分ごと消える。
    ///
    /// <b>渦のメッシュと同時に消さない。</b>メッシュが畳まれる瞬間に粒まで
    /// 一緒に消えると、落ちている途中の破片が空中でぷつりと途切れる ――
    /// 「飲まれた」ではなく「描画が切れた」に見える。
    /// 渦は先に畳んでよく、最後の一粒が芯に落ちてからここが畳まれる。
    /// </summary>
    public void StopAndFadeOut()
    {
        if (_dying)
            return;

        _dying = true;
        // 粒の寿命（0.85s）＋ 尾（0.42s）に余裕を足した打ち切り。
        // IsAlive が何かの拍子に false にならなくても、ここで必ず畳まれる。
        _dieDeadline = Time.unscaledTime + 2f;

        if (_shards != null)
        {
            _shards.StopEmitting();
            if (_shards.System != null)
                _shards.System.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        if (_sparks != null)
            _sparks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    void Update()
    {
        if (!_dying)
            return;

        bool alive = (_shards != null && _shards.IsAlive)
            || (_sparks != null && _sparks.IsAlive(true));

        if (!alive || Time.unscaledTime >= _dieDeadline)
            Destroy(gameObject);
    }
}
