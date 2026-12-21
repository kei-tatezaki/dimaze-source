using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>スペルイーター（PlayerDrainHoleSkill）の「手応え」部分: 飲み込みの音と衝撃・出している間のループ音・スタミナで口が弱る演出。フィールドと Unity のイベントは PlayerDrainHoleSkill.cs。</summary>
public sealed partial class PlayerDrainHoleSkill
{
    /// <summary>スタミナで口が弱る: 毎フレーム。押しっぱなしで開けている間だけ効く。</summary>
    void UpdateStaminaMouth()
    {
        float targetMul = 1f, targetPitch = 1f, blink = 1f;
        if (staminaMouthFeedback && castActive && collapseStartedUnscaled <= 0f && sustainStartedUnscaled > 0f && locomotionStamina != null)
        {
            float ratio = locomotionStamina.Normalized;
            float s01 = Mathf.Clamp01(ratio / 0.7f); s01 = s01 * s01 * (3f - 2f * s01); // 7 割を切ってから縮み始める
            targetMul = Mathf.Lerp(lowStaminaMouthScale, 1f, s01);
            if (lowStaminaWarnRatio > 0f && ratio < lowStaminaWarnRatio)
            {
                float danger = 1f - ratio / lowStaminaWarnRatio; // 0→1
                float hz = Mathf.Lerp(7f, 22f, danger);
                if (lowStaminaTremble > 0f)
                    targetMul *= 1f + lowStaminaTremble * danger * Mathf.Sin(Time.unscaledTime * hz * Mathf.PI * 2f);
                // 点滅: 少なくなるほど速く。位相を積み上げるので、速さが変わっても飛ばない
                _staminaBlinkPhase += Time.unscaledDeltaTime * Mathf.Lerp(lowStaminaBlinkHz.x, lowStaminaBlinkHz.y, danger);
                float wave = Mathf.Cos(_staminaBlinkPhase * Mathf.PI * 2f) * 0.5f + 0.5f; // 1 で明るい
                wave = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((wave - 0.35f) / 0.3f)); // 明るい／暗いをはっきり
                blink = Mathf.Lerp(lowStaminaBlinkDim, 1f, wave);
            }
            targetPitch = 1f + lowStaminaPitchRise * (1f - ratio);
            float tired = Mathf.Clamp01((staminaTiredStartRatio - ratio) / Mathf.Max(0.01f, staminaTiredStartRatio - staminaTiredFullRatio));
            _staminaTired = Mathf.Max(_staminaTired, tired); // 戻らない（閉じるまで）
        }
        else if (!castActive)
            _staminaTired = 0f;
        float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 25f);
        _staminaVisualMul = Mathf.Lerp(_staminaVisualMul, targetMul, k);
        _staminaPitchMul = Mathf.Lerp(_staminaPitchMul, targetPitch, k);
        if (blink >= 0.999f) _staminaBlinkPhase = 0f;
        _staminaBlinkMul = blink;
        if (vortexMaterial != null) vortexMaterial.SetFloat(GlowIntensityId, vortexGlowIntensity * _staminaBlinkMul);
        if (mouthMaterial != null) mouthMaterial.SetFloat(GlowIntensityId, vortexGlowIntensity * _staminaBlinkMul);
        if (vortexMaterial != null)
        {
            vortexMaterial.SetFloat(TiredId, staminaTiredTint ? _staminaTired : 0f);
            vortexMaterial.SetColor(TiredColorId, staminaTiredColor);
        }
    }

    /// <summary>スタミナが尽きて閉じた: 煙を吐いて『ぷしゅ』。手は休んでいる間、煙を上げる。</summary>
    void PlayStaminaFizzle()
    {
        _staminaTired = 1f;
        Vector3 at = currentBoxCenter;
        if (staminaFizzleClip != null && playCastSfx)
            GameSfx.PlayAtPoint(staminaFizzleClip, at, staminaFizzleVolume * skillVolumeMultiplier, 1f, GameSfxBus.NoDuck);
        if (staminaFizzleSmokeMaterial != null)
            StartCoroutine(CoFizzleSmoke(at));
        Log("スタミナが尽きて口がしぼんだ。");
    }

    System.Collections.IEnumerator CoFizzleSmoke(Vector3 mouth)
    {
        var go = new GameObject("DrainFizzleSmoke");
        go.transform.position = mouth;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false; main.playOnAwake = false; main.duration = 5f;
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.8f);
        main.startColor = new Color(0.7f, 0.66f, 0.76f, 0.85f);
        main.gravityModifier = -0.05f;
        main.maxParticles = 120;
        var em = ps.emission; em.enabled = true; em.rateOverTime = 0f;
        var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.35f;
        var col = ps.colorOverLifetime; col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
        var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.6f));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = staminaFizzleSmokeMaterial;
        ps.Play();
        // 口から一度ぶわっと
        ps.Emit(28);
        // 手から細く上がり続ける（休んでいる間）
        float t = 0f, acc = 0f;
        var hand = ps;
        while (t < staminaFizzleHandSmokeSeconds)
        {
            t += Time.unscaledDeltaTime;
            go.transform.position = ResolveHandWorldPosition();
            acc += Time.unscaledDeltaTime * Mathf.Lerp(16f, 4f, t / Mathf.Max(0.01f, staminaFizzleHandSmokeSeconds));
            var ep = new ParticleSystem.EmitParams();
            while (acc >= 1f)
            {
                acc -= 1f;
                ep.position = go.transform.position + UnityEngine.Random.insideUnitSphere * 0.06f;
                ep.velocity = new Vector3(UnityEngine.Random.Range(-0.1f, 0.1f), UnityEngine.Random.Range(0.4f, 0.8f), UnityEngine.Random.Range(-0.1f, 0.1f));
                ep.startSize = UnityEngine.Random.Range(0.22f, 0.38f);
                ep.applyShapeToPosition = false;
                hand.Emit(ep, 1);
            }
            yield return null;
        }
        Destroy(go, 1.5f);
    }

    /// <summary>ギリギリ吸いのときだけ鳴る一音（2026-10-20）。</summary>
    void PlayJustSignature(Vector3 at)
    {
        if (!playCastSfx || AbsorbFeel.Last != AbsorbFeelTier.Just) return;
        var s = AbsorbFeelSettings.Active;
        if (s == null || s.justSignatureClip == null) return;
        GameSfx.PlayAtPoint(s.justSignatureClip, at, s.justSignatureVolume * skillVolumeMultiplier, 1f, GameSfxBus.NoDuck);
    }

    void PlayAbsorbImpact(bool keepOpen)
    {
        // 押しっぱなしで吸い続けているときは、1発ごとに全力で揺らすと画面が落ち着かない。
        // 連射を受け続ける絵は『余裕』に見せたいので、2発目以降は控えめにする。
        float weight = (keepOpen ? 0.55f : 1f) * AbsorbFeel.Weight * _impactWeightMul;
        AbsorbFeelSettings.Tier feel = AbsorbFeel.Current;

        if (absorbShakeAmplitude > 0.0001f)
        {
            GameplayCameraShake.Impulse(
                absorbShakeAmplitude * weight, absorbShakeSeconds,
                frequency: 22f, rotationDegrees: absorbShakeRotationDegrees * weight);
        }

        Camera cam = Camera.main;
        if (absorbPullKickDistance > 0.0001f && cam != null)
        {
            // 口へ向かって斜めに引くと、肩越しに作った横からの構図が崩れて体が画面中央へ戻ってしまう。
            // 向きはカメラの正面にそろえて、構図を保ったまま『画面ごとゴクッと寄る』だけにする。
            GameplayCameraShake.Kick(cam.transform.forward, absorbPullKickDistance * weight, absorbPullKickSeconds);
        }

        GamepadHaptics.Pulse(absorbRumble.x * weight, absorbRumble.y * weight, absorbRumble.z);

        if (absorbShockwave && GulpRichness() >= 2)
        {
            float mouthRadius = Mathf.Max(0.2f, Mathf.Max(currentBoxSize.x, currentBoxSize.y) * 0.5f * vortexVisualRadiusScale);
            Color c = absorbShockwaveColor.maxColorComponent > 0.001f ? absorbShockwaveColor : vortexImpactColor;
            DrainHoleAbsorbShockwave.Spawn(
                absorbShockwaveRingMaterial,
                absorbShockwaveFlashMaterial,
                currentBoxCenter,
                castRotation,
                c,
                mouthRadius * absorbShockwaveRadiusScale * (weight <= 1f ? Mathf.Lerp(0.35f, 1f, weight) : weight),
                absorbShockwaveSeconds,
                mouthRadius * 2f * absorbFlashScale * _flashScaleMul * Mathf.Clamp(weight, 0.3f, 1.4f));
        }

        // 周りを暗く締める。連続吸収中は薄く。
        DrainHoleAbsorbVignette.Play(
            Mathf.Min(0.92f, absorbVignettePeak * weight),
            0.025f,
            feel != null && feel.vignetteHoldSeconds > 0f ? feel.vignetteHoldSeconds : absorbVignetteHoldSeconds,
            absorbVignetteReleaseSeconds);
    }

    /// <summary>
    /// 掴んだものが手元へ戻りきった瞬間 ―― 2拍目。1拍目より必ず弱く、短く、高く。
    /// </summary>
    void PlayAbsorbArrivalBeat()
    {
        if (!absorbArrivalBeat)
            return;

        if (absorbArrivalShake > 0.0001f)
            GameplayCameraShake.Impulse(absorbArrivalShake, 0.14f, frequency: 30f, rotationDegrees: 0.5f);

        // ── 2拍目の音（ここが長いこと無音だった）──
        //
        // 絵は「捕らえた（口）」→ 0.42 秒 →「収まった（手）」の2拍なのに、
        // 音は 0ms の3層だけで終わっていた。<b>目は2拍、耳は1拍</b>。
        // 0ms には既に3層＋揺れ＋衝撃波＋振動＋ヒットストップが乗っていて飽和しているので、
        // ここへさらに足しても団子が大きくなるだけ。空いているのは<b>時間軸の後ろ</b>。
        if (playCastSfx)
        {
            SkillCastSfx.PlayAbsorbArrival(
                ResolveHandWorldPosition(), AbsorbArrivalVolumeScaled * AbsorbFeel.VolumeScale,
                absorbArrivalPitch, absorbArrivalClipOverride);
        }

        GamepadHaptics.Pulse(absorbArrivalRumble.x, absorbArrivalRumble.y, absorbArrivalRumble.z);

        // 光も手元でもう一度だけ跳ねる（TickCastLight が spinBoost を見ている）。
        spinBoost = Mathf.Max(spinBoost, vortexImpactSpinBoost * 0.6f);

        if (absorbShockwave && absorbArrivalRingRadius > 0.001f)
        {
            Color c = absorbShockwaveColor.maxColorComponent > 0.001f ? absorbShockwaveColor : vortexImpactColor;
            Camera cam = Camera.main;
            Quaternion axis = cam != null
                ? Quaternion.LookRotation(cam.transform.forward, Vector3.up)
                : castRotation;
            DrainHoleAbsorbShockwave.Spawn(
                absorbShockwaveRingMaterial,
                absorbShockwaveFlashMaterial,
                ResolveHandWorldPosition(),
                axis,
                c * 0.8f,
                absorbArrivalRingRadius,
                0.26f,
                absorbArrivalRingRadius * 0.9f);
        }
    }

    // ─────────────────────────────────────────────
    // 出している間のループ音
    // ─────────────────────────────────────────────

    void StartSustainLoop()
    {
        if (!playSustainLoop || sustainLoopClip == null)
            return;

        if (sustainLoopSource == null)
        {
            var go = new GameObject("DrainHoleSustainLoop")
            {
                // 再生中にシーンを保存しても .unity へ焼き付かないようにする。
                hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
            };

            sustainLoopSource = go.AddComponent<AudioSource>();
            sustainLoopSource.playOnAwake = false;
            sustainLoopSource.loop = true;
            sustainLoopSource.spatialBlend = 1f;
            sustainLoopSource.rolloffMode = AudioRolloffMode.Logarithmic;
            sustainLoopSource.minDistance = GameSfx.DefaultMinDistance;
            sustainLoopSource.maxDistance = GameSfx.DefaultMaxDistance;

            // 吸収音と同じ NoDuck へ。スローが掛かっている最中に絞られると、
            // 一番聞かせたい「まだ開いている」が消える。
            GameSfx.Route(sustainLoopSource, GameSfxBus.NoDuck);
        }

        sustainLoopSource.clip = sustainLoopClip;
        sustainLoopSource.transform.position = currentBoxCenter;
        sustainLoopGain = 0f;
        sustainLoopDuck = 0f;
        sustainLoopDuckRising = false;
        sustainLoopSource.volume = 0f;
        sustainLoopSource.pitch = 1f;

        if (!sustainLoopSource.isPlaying)
            sustainLoopSource.Play();
    }

    /// <summary>
    /// ループの音量・位置・ピッチを毎フレーム合わせる。
    ///
    /// <b>実時間で動かす。</b>この技は自分でスローを掛けるので、
    /// スケール時間で数えると飲み込んだ瞬間にフェードが止まって、
    /// 引くはずの音が居座る。
    /// </summary>
    void TickSustainLoop()
    {
        if (sustainLoopSource == null)
            return;

        // 畳み始めたら引く。口が閉じたあとも鳴っていると「まだ食える」と嘘をつく。
        bool open = castActive && collapseStartedUnscaled <= 0f;

        float fade = open
            ? Mathf.Max(0.01f, sustainLoopFadeInSeconds)
            : Mathf.Max(0.01f, sustainLoopFadeOutSeconds);

        sustainLoopGain = Mathf.MoveTowards(
            sustainLoopGain, open ? 1f : 0f, Time.unscaledDeltaTime / fade);

        if (!open && sustainLoopGain <= 0.0001f)
        {
            DestroySustainLoop();
            return;
        }

        // 渦そのものから鳴らす。手元に固定すると、3m 先へ押し出したのに
        // 音だけ自分の体から出ていることになる。
        sustainLoopSource.transform.position = currentBoxCenter;

        // ── 飲み込んだ瞬間だけループを引く（サイドチェイン）──
        //
        // このループは NoDuck バスなので、吸収スロー中の全体ダッキング
        // （CombatSlowdownAudioDuck が BGM 0.22 / SFX 0.55 まで落とす）に掛からない。
        // 世界の音が全部引いていく中でこれだけ元の音量のまま、しかも
        // <b>吸収音とまったく同じ 3D 位置</b>で鳴り続けるので、
        // 一番聞かせたい瞬間を自分のループが覆ってしまう。
        //
        // <b>直し方は吸収音を大きくすることではない。</b>
        // 定常音の方を一瞬引く ―― 空いた穴に吸収音が落ちるので、
        // 音量を1ミリも上げずに抜けだけが良くなる。足すより引く方が確実なのは
        // 吸収スローの全体ダッキングと同じ理屈で、これはその渦版。
        //
        // 引きは速く、戻りは遅く。戻りまで速いと「音が途切れた」になって、
        // 渦が一瞬消えたように聞こえる ―― 口は開いたままなので嘘になる。
        if (sustainLoopDuckRising)
        {
            sustainLoopDuck = Mathf.MoveTowards(
                sustainLoopDuck, 1f,
                Time.unscaledDeltaTime / Mathf.Max(0.001f, sustainLoopDuckAttackSeconds));

            if (sustainLoopDuck >= 1f)
                sustainLoopDuckRising = false;
        }
        else
        {
            sustainLoopDuck = Mathf.MoveTowards(
                sustainLoopDuck, 0f,
                Time.unscaledDeltaTime / Mathf.Max(0.01f, sustainLoopDuckReleaseSeconds));
        }

        float absorbDuck = Mathf.Lerp(1f, Mathf.Clamp01(sustainLoopAbsorbDuck), sustainLoopDuck);

        // AudioSource.volume は 0〜1 に丸められる（PlayOneShot と違って
        // 1 を超える値は効かない）ので、全体倍率を掛けたうえで頭打ちにする。
        sustainLoopSource.volume = Mathf.Clamp01(
            sustainLoopGain * sustainLoopVolume * absorbDuck
            * Mathf.Max(0f, skillVolumeMultiplier));

        // 飲み込んだ瞬間の回転の跳ね上がりに合わせて、音も上がる。
        // 同じ spinBoost から引いているので、絵と音が必ず同じ瞬間に動く。
        sustainLoopSource.pitch = (sustainLoopPitchFollowsSpin
            ? 1f + spinBoost * sustainLoopPitchPerSpin
            : 1f) * _staminaPitchMul; // スタミナが減るほど上ずる（2026-10-21）
    }

    void DestroySustainLoop()
    {
        if (sustainLoopSource == null)
            return;

        Destroy(sustainLoopSource.gameObject);
        sustainLoopSource = null;
        sustainLoopGain = 0f;
    }

    /// <summary>
    /// 頭の一撃に使うクリップを決める。優先順は 差し替え > 吸収の成立音 > 手続き生成。
    ///
    /// 吸収の成立音を借りるのは、これが<b>同じ「見切った」瞬間の音</b>だから。
    /// 別素材にすると、囮で受けたときと渦で飲んだときで手応えの質が変わり、
    /// 同じ判定機構を使っている技どうしが別物に聞こえる。
    /// 借りたうえでピッチと音量を変えるのは、役が違うため（弾いた／飲んだ）。
    /// </summary>
    AudioClip ResolveAbsorbSnapClip()
    {
        if (absorbSnapClipOverride != null)
            return absorbSnapClipOverride;

        if (!absorbSnapUsesAbsorbSuccessClip)
            return null;    // null なら SkillCastSfx が手続き生成を使う

        if (absorbFeedback == null)
            return null;

        return absorbFeedback.PickAbsorbSuccessSfxClip();
    }
}
