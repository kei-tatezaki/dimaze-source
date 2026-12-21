using UnityEngine;

/// <summary>
/// スペルイーターの機嫌（2026-11-12 夕方）。「食べればすぐ出せる・外すと出せない」を、HUD を見なくても体と耳で分かるようにする。
/// 設計: design/戦闘の価値観_奪う者が勝つ_剣なし試作_1112.md §4（口は自分の体でできている＋空腹で暴れる・満腹で素直）
///
/// <para>参考にしたもの（調査は claude/spell_eater_feel_1112.md）</para>
/// <list type="bullet">
/// <item>サムス リターンズのメレーカウンター: 成功すると「次の一手」がすぐ用意される（ここでは、食べたら口がすぐ出せる）</item>
/// <item>ULTRAKILL のパリィ: 成功の報酬がその場で返ってくる（ここでは、連続で食べるほど口を鳴らす音が上がる）</item>
/// <item>セキロ: 失敗しても無音にしない（ここでは、空を噛む「カチッ」と、ほどけた体が千切れて散る粒）</item>
/// <item>前に決めた「失敗が語る」（design/ドレインホール_手触り_必要な演出_一覧.md §3-4）: しぼむ・煙を吐く・気の抜けた音</item>
/// </list>
///
/// <para>出すもの</para>
/// <list type="bullet">
/// <item><b>外した</b>: 口が空を噛む「カチカチッ」＋気の抜けた「ぷしゅ」。口の所で、ほどいた体（紫の筋）が千切れて散る</item>
/// <item><b>引きちぎられた</b>: 張った首が切れる「ブチッ」。相手の側に切れ端が散る。口はその場で手元へ跳ね戻る（<see cref="SpellEaterVisual.TearOff"/>）</item>
/// <item><b>生え直す間</b>: 手の甲のつぼみがしおれて垂れ、小さく縮む。待つほど持ち上がる（<see cref="WiltAmount"/>。見た目は SpellEaterVisual が使う）</item>
/// <item><b>生え直した</b>: つぼみがポンと開いて閉じる＋小さな「ポン」と光の粒。もう出せる合図（外した後だけ。食べた後は 0 秒なので鳴らさない）</item>
/// <item><b>食べた</b>: しまった後、手の甲のつぼみが 2 回カチカチ口を鳴らす（もっとよこせ）。4 秒以内に続けて食べると音が上がっていく</item>
/// </list>
/// 音は素材を持たず、波形をその場で作る（ComboFlowSfx と同じ）。音量は控えめ。一番大きい音は今までどおり「食べた瞬間」のまま。
/// </summary>
public static class SpellEaterMoodFx
{
    public static bool Enabled = true;

    // 音量（GameSfx.Play2D に渡す）
    // 音量の釣り合い（2026-11-12 夜・50ms 窓の RMS×音量で比べた）: 外しが生え直しの「ポン」より小さく、連打の「ポコッ」より小さかった → 外しを上げ、ポコッを下げた
    public static float MissVolume = 0.5f;
    public static float TornVolume = 0.5f;
    public static float ReadyVolume = 0.28f;
    public static float ChompVolume = 0.2f;

    /// <summary>この秒数以内に次を食べると「続けて食べた」として、鳴らす音を半音ずつ上げる。</summary>
    public static float ChainWindow = 4f;
    /// <summary>外した瞬間から、空を噛む音と粒を出すまで（口が閉じきるまで。SpellEaterVisual の Snap と同じ長さ）。</summary>
    public static float MissFxDelay = 0.08f;
    /// <summary>粒の明るさの倍率（HDR。ブルームで光る）。</summary>
    public static float Glow = 2.2f;
    /// <summary>粒の大きさの倍率。</summary>
    public static float SizeScale = 2.4f;

    /// <summary>しおれ具合（0＝元気、1＝外した直後）。SpellEaterVisual が手の甲のつぼみに使う。</summary>
    public static float WiltAmount { get; private set; }
    /// <summary>生え直した瞬間からの秒（負＝まだ／関係ない）。つぼみのポンに使う。</summary>
    public static float ReadyAge { get; private set; } = -1f;
    /// <summary>食べた瞬間からの秒（負＝まだ）。つぼみのカチカチに使う。</summary>
    public static float AteAge { get; private set; } = -1f;
    /// <summary>続けて食べた数（1 回目＝0）。</summary>
    public static int Chain { get; private set; }

    const int SampleRate = 44100;
    static AudioClip s_miss, s_torn, s_ready, s_chomp;
    static bool s_hooked;
    static float s_lastAte = -99f, s_ateAt = -99f, s_readyAt = -99f;
    static bool s_wilting;
    static int s_chompsPlayed;
    static PlayerDrainHoleSkill s_skill;
    static float s_nextFind;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_hooked = false;
        s_miss = s_torn = s_ready = s_chomp = null;
        s_lastAte = s_ateAt = s_readyAt = -99f;
        s_missPendingAt = -99f;
        s_rejectedAt = -99f; s_deny = null;
        s_grewAt = -99f; s_grow = null;
        s_wilting = false;
        s_chompsPlayed = 0;
        WiltAmount = 0f; ReadyAge = -1f; AteAge = -1f; Chain = 0;
        s_skill = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_hooked) return;
        s_hooked = true;
        PlayerDrainHoleSkill.MissedOrTorn += OnMissed;
        PlayerDrainHoleSkill.AteAndReady += OnAte;
        SpellEaterTug.TornOff += OnTorn;
        SpellEaterGrowth.BudGrown += OnBudGrown;
        var go = new GameObject("__SpellEaterMoodFx") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave };
        Object.DontDestroyOnLoad(go);
        go.AddComponent<Runner>();
    }

    // ─────────────────────────────── 出来事

    static float s_tornAt = -99f;

    static void OnTorn(string reason)
    {
        if (!Enabled) return;
        s_tornAt = Time.unscaledTime;
        Vector3 at = SpellEaterTug.LastBreakPoint;
        Vector3 from = SpellEaterVisual.TryGetHandBud(out Vector3 hp, out _) ? hp : at;
        Vector3 away = at - from; away.y = 0f;
        away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
        // 相手の側: 切れ端が相手の向こうへ散る
        Burst(at, away + Vector3.up * 0.35f, 28, new Color(0.88f, 0.55f, 1f, 1f), 2.4f, 5.6f, 0.08f, 0.6f, 2.4f, 55f, true);
        Wisps(at, 6, new Color(0.45f, 0.2f, 0.7f, 0.8f));
        // 手の側: だらりと垂れる切り口から少しこぼれる
        Burst(from, Vector3.down + away * 0.2f, 10, new Color(0.8f, 0.5f, 1f, 1f), 0.6f, 1.6f, 0.05f, 0.5f, 3f, 40f, true);
        SpellEaterVisual.TearOff();
        EnsureClips();
        GameSfx.Play2D(s_torn, TornVolume, Random.Range(0.97f, 1.03f));
    }

    static void OnMissed()
    {
        if (!Enabled) return;
        s_wilting = true;
        s_readyAt = -99f;
        Chain = 0;
        // 粒と音は、口が空を噛んで閉じきる瞬間に出す（技の終わりは口の見た目より 1 コマ早いので、少し待つ）
        s_missPendingAt = Time.unscaledTime;
    }

    static float s_missPendingAt = -99f;

    static void FireMissFx()
    {
        if (Time.unscaledTime - SpellEaterTug.LastBreakTime < 0.6f) return;   // 引きちぎられは OnTorn で鳴らす（どちらが先に呼ばれても二重にしない）
        // 口が空を噛んだ所。取れなければ手の甲
        Vector3 at;
        if (!SpellEaterVisual.TryGetLastRetractMouth(0.5f, out at) && !SpellEaterVisual.TryGetHandBud(out at, out _))
            return;
        Vector3 up = Vector3.up;
        // 三人称のカメラから見える大きさに（初版の 3cm の粒は画面で見えなかった）
        Burst(at, up, 24, new Color(0.85f, 0.55f, 1f, 1f), 1.6f, 4.2f, 0.07f, 0.55f, 2.2f, 80f, true);
        Wisps(at, 7, new Color(0.55f, 0.3f, 0.8f, 0.8f));
        EnsureClips();
        GameSfx.Play2D(s_miss, MissVolume, Random.Range(0.95f, 1.05f));
    }

    static void OnAte()
    {
        if (!Enabled) return;
        float now = Time.unscaledTime;
        Chain = now - s_lastAte <= ChainWindow ? Mathf.Min(Chain + 1, 7) : 0;
        s_lastAte = now;
        s_ateAt = now;
        s_chompsPlayed = 0;
        s_wilting = false;
        WiltAmount = 0f;
    }

    // ─────────────────────────────── 毎フレーム

    sealed class Runner : MonoBehaviour
    {
        void Update()
        {
            float now = Time.unscaledTime;
            if (s_skill == null && now >= s_nextFind)
            {
                s_nextFind = now + 0.5f;
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p != null) s_skill = p.GetComponentInChildren<PlayerDrainHoleSkill>(true);
                if (s_skill != null) { s_skill.OnCastRejected -= OnRejected; s_skill.OnCastRejected += OnRejected; }
            }
            AteAge = s_ateAt > 0f ? now - s_ateAt : -1f;
            ReadyAge = s_readyAt > 0f ? now - s_readyAt : -1f;

            // しおれ: 外しのクールタイムの残り
            float w = 0f;
            if (s_skill != null && s_wilting)
            {
                float rem = s_skill.CooldownRemainingSeconds, tot = s_skill.CooldownTotalSeconds;
                if (rem > 0.001f && tot >= 1f) w = Mathf.Clamp01(rem / tot);
                else
                {
                    // 生え直した
                    s_wilting = false;
                    if (Enabled && tot >= 1f) Ready();
                }
            }
            WiltAmount = w;

            if (s_missPendingAt > 0f && now - s_missPendingAt >= MissFxDelay)
            {
                s_missPendingAt = -99f;
                if (Enabled) FireMissFx();
            }

            // 食べた後、つぼみが手に戻ったらカチカチ（もっとよこせ）。つぼみが出ていなければ鳴らさない
            if (Enabled && AteAge >= 0f && s_chompsPlayed < 2 && AteAge < 3f)
            {
                if (SpellEaterVisual.HandBudVisible && SpellEaterVisual.HandBudShownFor >= 0.06f)
                {
                    float since = SpellEaterVisual.HandBudShownFor;
                    if ((s_chompsPlayed == 0 && since >= 0.06f) || (s_chompsPlayed == 1 && since >= 0.2f))
                    {
                        EnsureClips();
                        float pitch = Mathf.Pow(2f, ChainSemis(Chain) / 12f) * (s_chompsPlayed == 1 ? 1.12f : 1f);
                        GameSfx.Play2D(s_chomp, ChompVolume * (s_chompsPlayed == 1 ? 0.8f : 1f), pitch);
                        s_chompsPlayed++;
                    }
                }
            }
        }
    }

    /// <summary>生え直す前に押した瞬間からの秒（負＝まだ）。照準の輪がブルッと揺れる。</summary>
    public static float RejectedAge => s_rejectedAt > 0f ? Time.unscaledTime - s_rejectedAt : -1f;
    public static float DenyVolume = 0.18f;
    static float s_rejectedAt = -99f;
    static AudioClip s_deny;

    // 生え直す前に押した: 「まだ」と分かるよう、こもった「ポコッ」と照準の輪の揺れ（何も起きないと、壊れたのか待ちなのか分からない）
    static void OnRejected()
    {
        if (!Enabled || WiltAmount <= 0.001f) return;
        float now = Time.unscaledTime;
        if (now - s_rejectedAt < 0.15f) return;   // 連打で鳴りっぱなしにしない
        s_rejectedAt = now;
        if (s_deny == null) s_deny = BuildDeny();
        GameSfx.Play2D(s_deny, DenyVolume);
    }

    /// <summary>こもった「ポコッ」（まだ出せない）。</summary>
    static AudioClip BuildDeny()
    {
        float seconds = 0.11f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float f = Mathf.Lerp(260f, 150f, Mathf.Clamp01(t / 0.08f));
            phase += 2f * Mathf.PI * f / SampleRate;
            d[i] = (Mathf.Sin(phase) + 0.25f * Mathf.Sin(phase * 2f)) * Mathf.Exp(-t * 40f) * Mathf.Clamp01(t / 0.002f) * 0.7f;
        }
        return Clip("SpellEater_Deny", d);
    }

    // ── つぼみが増えた（2026-11-12）: 成長は数少ない「勝ち取った瞬間」なので、音と光ではっきり祝う（文字は出さない）──
    public static float GrowVolume = 0.4f;
    static AudioClip s_grow;
    static float s_grewAt = -99f;
    /// <summary>つぼみが増えた瞬間からの秒（負＝まだ）。照準の輪が大きく咲く。</summary>
    public static float GrewAge => s_grewAt > 0f ? Time.unscaledTime - s_grewAt : -1f;

    static void OnBudGrown()
    {
        if (!Enabled) return;
        s_grewAt = Time.unscaledTime;
        if (SpellEaterVisual.TryGetHandBud(out Vector3 at, out Vector3 up))
        {
            Burst(at, Vector3.up, 26, new Color(0.6f, 1f, 0.6f, 1f), 1.2f, 3f, 0.05f, 0.8f, -0.4f, 35f, false);
            Wisps(at, 6, new Color(0.5f, 0.9f, 0.55f, 0.7f));
        }
        if (s_grow == null) s_grow = BuildGrow();
        GameSfx.Play2D(s_grow, GrowVolume, 1f, GameSfxBus.NoDuck);
    }

    /// <summary>花が開く「ポロロン」: 上がる三和音（ド・ミ・ソ・ド）を少しずつずらして重ねる。</summary>
    static AudioClip BuildGrow()
    {
        float seconds = 0.9f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float v = 0f;
            for (int k = 0; k < notes.Length; k++)
            {
                float tk = t - k * 0.075f;
                if (tk < 0f) continue;
                float env = Mathf.Exp(-tk * 5.5f) * Mathf.Clamp01(tk / 0.004f);
                v += (Mathf.Sin(2f * Mathf.PI * notes[k] * tk) + 0.35f * Mathf.Sin(2f * Mathf.PI * notes[k] * 2f * tk)) * env * 0.3f;
            }
            d[i] = v;
        }
        return Clip("SpellEater_Grow", d);
    }

    // ── 入れ替え UI で選んだ（2026-11-12 夜）: 押したら窓が黙って消えるだけで、選べたのか分からなかった ──
    public static float SwapVolume = 0.3f;
    static AudioClip s_swapIn, s_feed;

    /// <summary>入れ替え UI の結果の音。swapped = つぼみに収めた「カチャッ」／false = 養分にした「ごくん」。</summary>
    public static void PlaySwapResult(bool swapped)
    {
        if (!Enabled) return;
        if (swapped) { if (s_swapIn == null) s_swapIn = BuildSwapIn(); GameSfx.Play2D(s_swapIn, SwapVolume, 1f, GameSfxBus.NoDuck); }
        else { if (s_feed == null) s_feed = BuildFeed(); GameSfx.Play2D(s_feed, SwapVolume, 1f, GameSfxBus.NoDuck); }
    }

    /// <summary>つぼみに収まる「カチャッ」: 短い歯の音＋上がる 2 音（ソ→ド）。</summary>
    static AudioClip BuildSwapIn()
    {
        float seconds = 0.32f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        uint seed = 777;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float click = Noise(ref seed) * Mathf.Exp(-t * 260f) * 0.5f;
            float a = Mathf.Sin(2f * Mathf.PI * 783.99f * t) * Mathf.Exp(-t * 22f) * Mathf.Clamp01(t / 0.003f);
            float tb = t - 0.06f;
            float b = tb > 0f ? (Mathf.Sin(2f * Mathf.PI * 1046.5f * tb) + 0.3f * Mathf.Sin(2f * Mathf.PI * 2093f * tb)) * Mathf.Exp(-tb * 12f) * Mathf.Clamp01(tb / 0.003f) : 0f;
            d[i] = (click + a * 0.45f + b * 0.5f) * 0.75f;
        }
        return Clip("SpellEater_SwapIn", d);
    }

    /// <summary>養分にした「ごくん」: 下がる丸い音＋小さなきらめき（つぼみの養分の輪へ）。</summary>
    static AudioClip BuildFeed()
    {
        float seconds = 0.42f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float f = Mathf.Lerp(330f, 140f, Mathf.Clamp01(t / 0.12f));
            phase += 2f * Mathf.PI * f / SampleRate;
            float gulp = (Mathf.Sin(phase) + 0.3f * Mathf.Sin(phase * 2f)) * Mathf.Exp(-t * 16f) * Mathf.Clamp01(t / 0.004f);
            float ts = t - 0.11f;
            float spark = ts > 0f ? (Mathf.Sin(2f * Mathf.PI * 1318.5f * ts) + Mathf.Sin(2f * Mathf.PI * 1975.5f * ts) * 0.5f) * Mathf.Exp(-ts * 14f) * Mathf.Clamp01(ts / 0.003f) * 0.25f : 0f;
            d[i] = (gulp * 0.7f + spark) * 0.75f;
        }
        return Clip("SpellEater_Feed", d);
    }

    static float ChainSemis(int chain)
    {
        int[] steps = { 0, 2, 4, 7, 9, 12, 14, 16 };
        return steps[Mathf.Clamp(chain, 0, steps.Length - 1)];
    }

    static void Ready()
    {
        s_readyAt = Time.unscaledTime;
        if (SpellEaterVisual.TryGetHandBud(out Vector3 at, out Vector3 up))
            Burst(at, up, 12, new Color(0.9f, 0.7f, 1f, 1f), 0.5f, 1.4f, 0.05f, 0.45f, -0.3f, 50f, false);
        EnsureClips();
        GameSfx.Play2D(s_ready, ReadyVolume);
    }

    /// <summary>確認用: 外した／生え直した／食べた／引きちぎられたの音と粒を、今すぐ出す。</summary>
    public static void DebugFire(string which)
    {
        switch (which)
        {
            case "miss": OnMissed(); s_missPendingAt = -99f; FireMissFx(); break;
            case "ready": Ready(); break;
            case "ate": OnAte(); break;
            case "torn": OnTorn("debug"); break;
        }
    }

    // ─────────────────────────────── 粒

    static void Burst(Vector3 at, Vector3 dir, int count, Color color, float speedMin, float speedMax, float size, float life, float gravity, float cone, bool stretch)
    {
        var go = new GameObject("SpellEaterMoodBurst") { hideFlags = HideFlags.DontSave };
        go.transform.position = at;
        go.transform.rotation = Quaternion.LookRotation(dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.up);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.1f;
        main.loop = false;
        main.playOnAwake = false;
        main.useUnscaledTime = true;   // 止め（ヒットストップ）の間も散る
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        size *= SizeScale;
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.3f);
        main.startColor = color * Glow;   // ブルームで光らせる（1 以下だと明るい壁の前で灰色の点に見えた）
        main.gravityModifier = gravity;
        main.maxParticles = count + 4;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = cone;
        sh.radius = 0.04f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.6f, 0.4f, 0.8f), 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = VfxSoftParticle.SharedAdditive;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (stretch)
        {
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.lengthScale = 2.2f;
            r.velocityScale = 0.06f;
        }
        ps.Play(true);
    }

    /// <summary>ふわっと漂って消える煙のような紫（ほどけた魔力）。</summary>
    static void Wisps(Vector3 at, int count, Color color)
    {
        var go = new GameObject("SpellEaterMoodWisp") { hideFlags = HideFlags.DontSave };
        go.transform.position = at;
        go.transform.rotation = Quaternion.LookRotation(Vector3.up);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.1f;
        main.loop = false;
        main.playOnAwake = false;
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.85f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
        main.startColor = color * (Glow * 0.6f);
        main.gravityModifier = -0.15f;
        main.maxParticles = count + 2;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Sphere;
        sh.radius = 0.08f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0.7f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.7f, 1f, 1.6f));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = VfxSoftParticle.SharedAdditive;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play(true);
    }

    // ─────────────────────────────── 音（波形をその場で作る）

    static void EnsureClips()
    {
        if (s_miss == null) s_miss = BuildMiss();
        if (s_torn == null) s_torn = BuildTorn();
        if (s_ready == null) s_ready = BuildReady();
        if (s_chomp == null) s_chomp = BuildChomp();
    }

    static float Noise(ref uint seed)
    {
        seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
        return (seed & 0xFFFFFF) / (float)0x7FFFFF - 1f;
    }

    /// <summary>歯が空を噛む 2 回の「カチッ」＋気の抜けた「ぷしゅ」。</summary>
    static AudioClip BuildMiss()
    {
        float seconds = 0.42f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        uint seed = 12345;
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float v = 0f;
            // 歯: 0 と 0.05 秒に、乾いた短い当たり（高い音＋ノイズ）と、小さな胴鳴り
            for (int k = 0; k < 2; k++)
            {
                float tk = t - k * 0.05f;
                if (tk < 0f || tk > 0.06f) continue;
                float env = Mathf.Exp(-tk * 260f) * Mathf.Clamp01(tk / 0.0008f);
                v += (Mathf.Sin(2f * Mathf.PI * (k == 0 ? 2300f : 2650f) * tk) * 0.55f + Noise(ref seed) * 0.45f) * env * (k == 0 ? 0.9f : 0.7f);
                v += Mathf.Sin(2f * Mathf.PI * 170f * tk) * Mathf.Exp(-tk * 55f) * 0.35f;
            }
            // ぷしゅ: 0.08 秒から、こもっていくノイズ（気が抜ける）
            float tp = t - 0.08f;
            if (tp > 0f)
            {
                float a = Mathf.Lerp(0.35f, 0.03f, Mathf.Clamp01(tp / 0.3f));   // だんだんこもる
                lp += (Noise(ref seed) - lp) * a;
                float env = Mathf.Clamp01(tp / 0.015f) * Mathf.Exp(-tp * 9f);
                v += lp * env * 0.8f;
            }
            d[i] = v * 0.7f;
        }
        return Clip("SpellEater_Miss", d);
    }

    /// <summary>張った首が切れる「ブチッ」: 下へ落ちる弦の弾き＋裂けるノイズ。</summary>
    static AudioClip BuildTorn()
    {
        float seconds = 0.36f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        uint seed = 777;
        float phase = 0f, prev = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float f = Mathf.Lerp(90f, 620f, Mathf.Exp(-t * 28f));   // 620 → 90Hz へ一気に落ちる
            phase += 2f * Mathf.PI * f / SampleRate;
            float twang = (Mathf.Sin(phase) + 0.3f * Mathf.Sin(phase * 2.01f)) * Mathf.Exp(-t * 12f) * Mathf.Clamp01(t / 0.001f);
            float nz = Noise(ref seed);
            float hp = nz - prev; prev = nz;   // 高い方だけのノイズ（裂ける）
            float tear = hp * Mathf.Exp(-t * 38f) * 0.9f + nz * Mathf.Exp(-t * 60f) * 0.3f;
            float thump = Mathf.Sin(2f * Mathf.PI * 70f * t) * Mathf.Exp(-t * 30f) * 0.4f;
            d[i] = (twang * 0.5f + tear + thump) * 0.7f;
        }
        return Clip("SpellEater_Torn", d);
    }

    /// <summary>生え直した「ポン」: 上がる泡の音＋小さな鈴。</summary>
    static AudioClip BuildReady()
    {
        float seconds = 0.34f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float f = Mathf.Lerp(380f, 1050f, Mathf.Clamp01(t / 0.07f));
            phase += 2f * Mathf.PI * f / SampleRate;
            float pop = Mathf.Sin(phase) * Mathf.Exp(-t * 24f) * Mathf.Clamp01(t / 0.003f);
            float tb = t - 0.05f;
            float bell = tb > 0f ? (Mathf.Sin(2f * Mathf.PI * 1568f * tb) + 0.4f * Mathf.Sin(2f * Mathf.PI * 2352f * tb)) * Mathf.Exp(-tb * 13f) * Mathf.Clamp01(tb / 0.003f) * 0.3f : 0f;
            d[i] = (pop * 0.6f + bell) * 0.7f;
        }
        return Clip("SpellEater_Ready", d);
    }

    /// <summary>つぼみが口を鳴らす「カチッ」（小さな歯の音＋短い上がり調子）。</summary>
    static AudioClip BuildChomp()
    {
        float seconds = 0.12f;
        int n = Mathf.CeilToInt(SampleRate * seconds);
        var d = new float[n];
        uint seed = 4242;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float click = (Noise(ref seed) * 0.5f + Mathf.Sin(2f * Mathf.PI * 3100f * t) * 0.5f) * Mathf.Exp(-t * 320f);
            float blip = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(620f, 880f, Mathf.Clamp01(t / 0.05f)) * t) * Mathf.Exp(-t * 38f) * Mathf.Clamp01(t / 0.002f);
            d[i] = (click * 0.6f + blip * 0.5f) * 0.7f;
        }
        return Clip("SpellEater_Chomp", d);
    }

    static AudioClip Clip(string name, float[] data)
    {
        // 割れないように山を 0.85 までに抑える（「ブチッ」は重ねた分で 1.6 まで出て割れていた）
        float peak = 0f;
        foreach (var v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
        if (peak > 0.85f) { float g = 0.85f / peak; for (int i = 0; i < data.Length; i++) data[i] *= g; }
        // 頭と尻のプチッを消す
        int fade = Mathf.Min(64, data.Length / 4);
        for (int i = 0; i < fade; i++) data[data.Length - 1 - i] *= i / (float)fade;
        var c = AudioClip.Create(name, data.Length, 1, SampleRate, false);
        c.SetData(data, 0);
        return c;
    }
}
