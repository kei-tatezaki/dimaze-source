using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>スペルイーター（PlayerDrainHoleSkill）の「吸う」部分: 飲み込めたときの処理・奪った玉・魔法陣を口へ運ぶ・吸い込みの見せ方。フィールドと Unity のイベントは PlayerDrainHoleSkill.cs。</summary>
public sealed partial class PlayerDrainHoleSkill
{
    /// <summary>吸い込む先: 渦の口から手の方へ circlePeelThroatDepth 入った所（渦の奥）。渦が閉じていたら手。</summary>
    public Vector3 ResolveThroatPoint()
    {
        // スペルイーターが噛みついている間は、その口の奥へ吸わせる。判定（castActive）は噛んで 0.34 秒で畳まれるので、
        // それを見ていると、まだ噛みついているのに粒が手元へ飛んでいた（2026-11-10 本人「プレイヤーの手に吸われてる感じがする」）
        if (SpellEaterVisual.TryGetEatingMouth(out Vector3 eating))
            return eating;
        Vector3 m = castActive ? VisualMouthCenter : ResolveHandWorldPosition();
        Vector3 h = ResolveHandWorldPosition();
        Vector3 d = h - m;
        return m + (d.sqrMagnitude > 1e-4f ? d.normalized * Mathf.Min(circlePeelThroatDepth, d.magnitude * 0.5f) : Vector3.zero);
    }

    /// <summary>0=最小（妖精・早め）/ 1=普通（魔法陣・普通）/ 2=大きい / 3=全部（ジャスト・段分けなし）。</summary>
    int GulpRichness()
    {
        if (!gulpTierGating) return 3;
        switch (AbsorbFeel.Last)
        {
            case AbsorbFeelTier.Fairy:
            case AbsorbFeelTier.Early: return 0;
            case AbsorbFeelTier.Circle:
            case AbsorbFeelTier.Normal: return 1;
            case AbsorbFeelTier.Big: return 2;
            default: return 3;
        }
    }

    /// <summary>吸えた瞬間: 体を光らせ、吸えた物の色の粒を口から手元へ体に沿って流す。</summary>
    void PlayAbsorbBodyFeedback(Transform dealerRoot)
    {
        if (absorbBodyFlash && vortexMaterial != null)
            StartCoroutine(CoAbsorbBodyFlash(vortexMaterial));
        if (absorbBodyFlow && visualInstance != null && vortexMesh != null && absorbDissolveMaterial != null)
        {
            // 色は吸えた物の色。白へ寄せすぎると、明るくしたときに白い煙に見える
            Color c = ResolveHeldMagicColor(dealerRoot);
            Color.RGBToHSV(c, out float hh, out float ss, out float vv);
            c = Color.HSVToRGB(hh, Mathf.Max(ss, 0.75f), 1f);
            c.r *= absorbBodyFlowIntensity; c.g *= absorbBodyFlowIntensity; c.b *= absorbBodyFlowIntensity; c.a = 1f;
            int n = Mathf.RoundToInt(absorbBodyFlowCount * Mathf.Clamp(AbsorbFeel.Weight, 0.8f, 1.5f));
            AbsorbArriveUnscaled = Time.unscaledTime + absorbBodyFlowEmitSeconds + absorbBodyFlowSeconds * 0.85f;
            AbsorbBodyFlowFx.Play(absorbDissolveMaterial, visualInstance.transform, vortexMesh, vortexMaterial, c,
                n, absorbBodyFlowEmitSeconds, absorbBodyFlowSeconds,
                () => visualInstance != null ? visualInstance.transform : null);
        }
    }

    System.Collections.IEnumerator CoAbsorbBodyFlash(Material m)
    {
        m.SetColor(FlashColorId, absorbBodyFlashColor);
        float dur = Mathf.Max(0.05f, absorbBodyFlashSeconds), t = 0f;
        float gain = absorbBodyFlashGain * Mathf.Clamp(AbsorbFeel.Weight, 0.6f, 1.4f);
        while (t < dur && m != null)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / dur);
            float env = Mathf.Min(1f, t / 0.03f) * Mathf.Pow(1f - u, 1.6f); // 一瞬で立ち上がって、ゆっくり引く
            float pu = Mathf.Clamp01(t / Mathf.Max(0.05f, absorbBodyFlowSeconds));
            m.SetFloat(FlashId, gain * env);
            m.SetFloat(FlashPosId, Mathf.Lerp(1.05f, -0.05f, Mathf.Pow(pu, 1.7f)));  // 粒と同じ速さで口→手元
            yield return null;
        }
        if (m != null) m.SetFloat(FlashId, 0f);
    }

    public void PlayAbsorbDissolve(Vector3 center, float radius, Color color, float delay, float emitSeconds)
    {
        if (!AbsorbDissolveOn) return;
        // 芯を白っぽく（紫の渦の上で埋もれないように）
        Color c = Color.Lerp(color, Color.white, 0.12f); c.r *= absorbDissolveIntensity; c.g *= absorbDissolveIntensity; c.b *= absorbDissolveIntensity; c.a = 1f;
        AbsorbDissolveFx.Play(absorbDissolveMaterial, center, radius, c, ResolveThroatPoint, delay, emitSeconds, absorbDissolveFlySeconds, absorbDissolveDensity);
    }
    /// <summary>
    /// 敵の魔力を、先に吸われた魔法陣の位置（via）を通して口へ流す（2026-11-10 本人「魔方陣の後ろに魔力が吸い付いてく感じね」）。
    /// </summary>
    public void PlayAbsorbTrail(System.Func<Vector3> source, float radius, Vector3 via, Color color, float delay, float emitSeconds, float flySeconds)
    {
        if (!AbsorbDissolveOn) return;
        // 粒の色は 0〜1 しか持てない（明るさを掛けると白く飛ぶ）。魔法陣の粒と同じく色合いだけ渡す
        Color c = Color.Lerp(color, Color.white, 0.15f);
        float mx = Mathf.Max(0.001f, Mathf.Max(c.r, Mathf.Max(c.g, c.b)));
        c.r /= mx; c.g /= mx; c.b /= mx; c.a = 1f;
        AbsorbDissolveFx.PlayTrail(absorbDissolveMaterial, source, radius, via, c, ResolveThroatPoint, delay, emitSeconds, flySeconds, absorbDissolveDensity);
    }
    /// <summary>
    /// エフェクトの形のまま粒にして、止めの間その場で光らせてから口の奥へ吸い込む（2026-10-28・ゴロツキの風）。
    /// </summary>
    public void PlayAbsorbDissolveFromPoints(Vector3[] points, Color color, float hold, float stagger)
    {
        if (!AbsorbDissolveOn || points == null || points.Length == 0) return;
        // 粒の色は 0〜1 しか持てない（HDR は材質側で掛ける）。色合いだけ渡す。最も明るい成分を 1 にそろえる
        Color c = Color.Lerp(color, Color.white, 0.15f);
        float mx = Mathf.Max(0.001f, Mathf.Max(c.r, Mathf.Max(c.g, c.b)));
        c.r /= mx; c.g /= mx; c.b /= mx; c.a = 1f;
        AbsorbDissolveFx.PlayFromPoints(absorbDissolveMaterial, points, c, ResolveThroatPoint, hold, stagger, AbsorbDissolveFx.ShatterFlySeconds);
    }

    /// <summary>
    /// 吸えた魔法の絵（溜め球・ゲートなど）を、今の形のまま粒にして口の奥へ吸い込む。元の絵はその場で消す（2026-10-28 本人「全ての魔法に対応」）。
    /// <paramref name="color"/> が透明なら描画物から色を推す。粒にできたら true。
    /// </summary>
    public bool ShatterObjectIntoMouth(GameObject root, Color color, int count = 0)
    {
        if (root == null || !AbsorbDissolveFx.ShatterOnAbsorb || !AbsorbDissolveOn) return false;
        Vector3[] pts = AbsorbShapeSampler.FromRenderers(root, count > 0 ? count : AbsorbDissolveFx.ShatterPointCount);
        if (pts.Length == 0) return false;
        if (color.maxColorComponent < 0.01f) color = AbsorbShapeSampler.GuessColor(root, heldMagicFallbackColor);
        AbsorbShapeSampler.HideVisuals(root);
        PlayAbsorbDissolveFromPoints(pts, color, AbsorbDissolveFx.ShatterHoldSeconds, AbsorbDissolveFx.ShatterStaggerSeconds);
        return true;
    }

    /// <summary>
    /// 照射ビームを口で受け続けている間、毎フレーム呼ばれる（2026-10-28）。
    /// 渦を飲み込みの勢いで回し続け、口を少し膨らませる。音や揺れは出さない（最初の 1 回の吸収で出している）。
    /// </summary>
    public void FeedStream(Vector3 at)
    {
        if (!castActive)
            return;
        spinBoost = Mathf.Max(spinBoost, vortexImpactSpinBoost * 0.45f);
        StreamFedUntilUnscaled = Time.unscaledTime + 0.12f;
    }

    /// <summary>
    /// 回収成立 ―― <b>1キャストで受けられるのはここまで</b>。
    ///
    /// 判定ウィンドウは <see cref="PlayerAbsorbState.NotifyAbsorbSuccess"/> の中で
    /// 既に閉じているので、同時に複数の攻撃が来ても受けられるのは最初の1発だけ。
    /// 残りは本体に届く。それが「複数来たらきつい」の実体。
    ///
    /// 代わりに、成立した瞬間から <see cref="PlayerAbsorbState.AbsorbSlowdownScale"/> の
    /// 世界スローが掛かり、プレイヤーだけ実時間で動ける
    /// （<see cref="PlayerAbsorbState.PlayerMotionDeltaTime"/>）。
    /// 2発目以降はここで回避する、という手順になる。
    /// </summary>
    void HandleAbsorbSuccess(Transform dealerRoot)
    {
        if (castActive || charging)
            _ateThisCast = true;   // 最小版のクールタイム（食べたら 0）
        if (!castActive || collapseStartedUnscaled > 0f)
            return;
        if (PlayerAbsorbState.ActiveCastSource != AbsorbCastSource.DrainHole)
            return;

        AbsorbKind eatenKind = PlayerAbsorbState.LastAbsorbKind;
        // つぼみの数に数えるのは重い物だけ（妖精・魂はいくつでも）
        if (!(LightUnlimited && IsLightEatable(PlayerAbsorbState.LastAbsorbThreatSource as Component)))
            _eatsThisCast++;
        OnAbsorbedForStomach(eatenKind);   // 胃袋・暴食・満腹（2026-11-14）
        Absorbed?.Invoke(currentBoxCenter);
        AnyAbsorbed?.Invoke();
        // 食べた物の色: 魂・妖精は自分の色を先に渡してくる（2026-11-19。前は魔法の色が無いと全部紫だった）
        Color eatColor = NextEatColorOverride ?? ResolveHeldMagicColor(dealerRoot);
        NextEatColorOverride = null;
        if (SpellEaten != null)
            SpellEaten.Invoke(eatColor);
        // 口に入った瞬間の合図: まわりから口へ筋が落ち、白い輪がすぼまる（2026-11-19。前は入った瞬間が絡め取る触手に隠れて見えなかった）
        Vector3 implodeLast = currentBoxCenter;   // this が壊れた後に原点へ飛ばないよう、最後の位置を控える
        SpellEaterSuctionFx.Implode(() => { if (this != null) implodeLast = currentBoxCenter; return implodeLast; }, eatColor);

        // **押しっぱなしなら畳まない。**
        // 畳むと連射してくる敵に対して1発目で口が閉じ、
        // 「吸い続けて最強」の絵が出ない。口は開いたままにして、
        // 判定ウィンドウの開き直しは TickContinuousAbsorbWindow に任せる。
        bool keepOpen = (AllowHold && IsCastHeld()) || StomachKeepsOpen(eatenKind);   // 胃袋 段 2: 弾・妖精を食べても閉じない
        // 続けて食べる（2026-11-16 本人「同時に来た時、先のを吸ったら閉じちゃってうまく吸えない」）:
        // 口の近くにまだ食べられる物が来ていれば閉じずに、少しの間そのまま食べ続ける
        if (!keepOpen && MultiCatch && eatenKind != AbsorbKind.Circle && eatenKind != AbsorbKind.Body
            && HasOtherThreatNear(dealerRoot, currentBoxCenter, MultiCatchRadius))
        {
            keepOpen = true;
            _multiCatchUntilUnscaled = Time.unscaledTime + MultiCatchSeconds;
        }

        // つぼみの数だけ食べる（2026-11-20）: つぼみが残っていて、扇の中に他の物があれば、閉じずに次の物へ向き直る
        if (eatenKind != AbsorbKind.Circle && eatenKind != AbsorbKind.Body && TryRetargetForNextBud(dealerRoot))
        {
            keepOpen = true;
            _multiCatchUntilUnscaled = Mathf.Max(_multiCatchUntilUnscaled, Time.unscaledTime + BudMultiEatSeconds);
        }

        if (!keepOpen)
        {
            collapsedByAbsorb = true;
            collapseStartedUnscaled = Time.unscaledTime;
            collapseCatchPoint = currentBoxCenter;
            collapseStartSize = currentBoxSize;
            collapseStartOpen = currentOpen;
            collapseRollDegrees = 0f;
        }

        // 魔法陣なら、剥がして口へ吸い込ませる（2026-10-20）
        _circlePeelStarted = false;
        if (circlePeel && PlayerAbsorbState.LastAbsorbKind == AbsorbKind.Circle)
            _circlePeelStarted = TryBeginCirclePeel(dealerRoot);

        // 手応えの段（2026-10-19）。null なら前のまま
        AbsorbFeelSettings.Tier feel = AbsorbFeel.Current;
        float feelVol = (feel != null ? Mathf.Max(0f, feel.volume) : 1f) * AbsorbFeel.VolumeScale;   // 妖精は小さく（2026-11-12）
        float feelSub = (feel != null ? Mathf.Max(0f, feel.subVolume) : 1f) * AbsorbFeel.VolumeScale;

        if (playCastSfx && swallowThenGulp && gulpInhaleClip != null)
            GameSfx.PlayAtPoint(gulpInhaleClip, currentBoxCenter, gulpInhaleVolume * skillVolumeMultiplier * feelVol, 1f, GameSfxBus.NoDuck);

        bool layeredNow = !(swallowThenGulp && gulpClips != null && gulpClips.Length > 0);
        if (playCastSfx && layeredNow)
        {
            // ── 飲み込みは3層で1つの音 ──
            //
            // 3つとも<b>同じフレームの同じ位置</b>で鳴らす。1サンプルでもずらすと
            // 「衝撃が1つ」ではなく「音が3つ」に聞こえて、束ねた意味が消える。
            //
            //   頭の一撃 …… いつ起きたか（中域・0.13秒）
            //   吸収音   …… 何が起きたか（上がるピッチ＝得た）
            //   重低音   …… どれだけの物を飲んだか（質量）
            //
            // 役割が違うので、どれか1つを大きくしても他の役は埋まらない。
            // 「もっと圧倒的に」はここの<b>配分</b>で作るもので、音量では作れない。
            if (absorbSnap)
            {
                SkillCastSfx.PlayAbsorbSnap(
                    currentBoxCenter, AbsorbSnapVolumeScaled * feelVol, absorbSnapPitch, ResolveAbsorbSnapClip());
            }

            SkillCastSfx.PlayAbsorb(currentBoxCenter, AbsorbVolumeScaled * feelVol, absorbClipOverride);

            // 重低音は同じ瞬間に、別レイヤーで下へ。
            // 混ぜずに分けてあるので、上のクリップを差し替えても重さは残る。
            if (absorbSubBass && feelSub > 0.001f)
            {
                SkillCastSfx.PlayAbsorbSub(
                    currentBoxCenter, AbsorbSubVolumeScaled * feelSub, absorbSubClipOverride);
            }
        }

        // 渦のループを一瞬引かせる。鳴らす音を増やすのではなく、
        // この瞬間だけ定常音に穴を開けて、上の3層を通す（TickSustainLoop）。
        sustainLoopDuckRising = true;

        // 体が押し返される。上半身だけ（Cast レイヤーのマスク）なので足は滑らない。
        // 吸収スロー中は Animator が実時間で回る（PlayerAbsorbTimeSlowdown）ので、止まらずに見える。
        if (hasAbsorbPushTrigger && animator != null)
            animator.SetTrigger(absorbPushTriggerId);

        // 世界の音を一気に抜く。押しっぱなしで連続して飲むときは浅く ―― 毎発ほぼ無音だと、
        // 連射を受け続ける間ずっと世界が消えて、戦闘の音が聞こえなくなる。
        if (feel == null || feel.worldAudioPunch)
        {
            float punchWeight = keepOpen ? 0.5f : 1f;
            CombatSlowdownAudioDuck.Punch(
                Mathf.Lerp(1f, absorbWorldSfxPunch, punchWeight),
                Mathf.Lerp(1f, absorbWorldBgmPunch, punchWeight),
                absorbWorldPunchHoldSeconds,
                absorbWorldPunchReleaseSeconds);
        }

        // ── 止めてからスロー ──
        //
        // 捕らえた瞬間を1回硬く止めて、そのあと既存のスローで見せる。
        // アクションゲームの定番の2拍で、「捕らえた」→「味わう」になる。
        //
        // ここへ来た時点で PlayerAbsorbState が既にスローを掛けているので、
        // <b>戻す先はスローの値</b>（＝今の timeScale）を渡す。
        // 1 へ戻してしまうと、後から来るスローの復帰処理が自分の保存値を見失って
        // スローが固定される事故になる。
        float hitStopSec = feel != null ? feel.hitStopSeconds : absorbHitStopSeconds;
        if (hitStopSec > 0.001f)
        {
            GameplayHitStop.PlayThenResume(
                hitStopSec, absorbHitStopTimeScale, Time.timeScale);
        }

        if (swallowThenGulp)
        {
            // 飲み込みきった瞬間にまとめて受ける（CoGulp）
            StartCoroutine(CoGulp(keepOpen, feel, feelVol, feelSub, dealerRoot));
        }
        else
        {
            // 大きい魔法・ギリギリ吸い: 口から空気の歪む輪が広がる
            if (feel != null && feel.distortionRing && !keepOpen)
            {
                float r0 = Mathf.Max(0.3f, Mathf.Max(currentBoxSize.x, currentBoxSize.y) * 0.5f * vortexVisualRadiusScale);
                AbsorbDistortionRing.Spawn(currentBoxCenter, r0 * 4.5f * AbsorbFeel.Weight, 0.42f, 0.05f * AbsorbFeel.Weight);
            }

            PlayJustSignature(currentBoxCenter);
            // ── 画面・手・光で「飲んだ」を受ける ──
            PlayAbsorbImpact(keepOpen);
        }

        // 飲んだ物を、口から手元まで引き戻して見せる（飲み込みの順番が ON なら、ゴクンの瞬間に CoGulp から）。
        if (!swallowThenGulp)
            SpawnStolenOrbAndCamera(keepOpen, absorbCollapseSecondsUnscaled);

        // 喉が開いて引き込む勢い。吸った瞬間だけ回転が跳ね上がる。
        // 押しっぱなしで吸い続けるときは、これが1発ごとの手応えになる。
        spinBoost = vortexImpactSpinBoost;

        // 掴んだ瞬間にまとめて吸い込み、火花を弾けさせる。
        // 押しっぱなしなら口は開いたままなので、吸い込みも止めない。
        if (vortexParticles != null && !swallowThenGulp)
            vortexParticles.PlayAbsorbBurst(particleAbsorbBurst, keepOpen);

        Log($"渦が飲んだ → {(keepOpen ? "口は開いたまま継続" : "回収して終了")}。"
            + $"dealer={dealerRoot?.name} "
            + $"stole={PlayerSkillAbsorbSteal.LastDodgeStoleSkill}");
    }

    /// <summary>
    /// 『ゴクン』。弾が口へ巻き込まれて消えきった瞬間に、音・衝撃波・揺れ・光・火の粉をまとめて出す。
    /// 実時間で待つ（掴んだ瞬間はヒットストップ中）。
    /// </summary>
    System.Collections.IEnumerator CoGulp(bool keepOpen, AbsorbFeelSettings.Tier feel, float feelVol, float feelSub, Transform dealerRoot)
    {
        Vector3 at0 = currentBoxCenter;
        float wait = Mathf.Max(0.02f, gulpDelayFollowsProjectile ? EnemyRangedProjectile.VortexSwallowTotalSeconds - 0.01f : gulpDelaySeconds);
        biteStartUnscaled = Time.unscaledTime;
        biteGulpUnscaled = Time.unscaledTime + wait;
        AbsorbKind biteKind = PlayerAbsorbState.LastAbsorbKind;
        bool biteBig = biteKind == AbsorbKind.Circle || biteKind == AbsorbKind.Body || biteKind == AbsorbKind.Melee;
        // 魔法陣が剥がれて飛んでくる間は待ち、中心の層が着いた瞬間にゴクン（2026-10-20）
        if (_circlePeelStarted)
            wait = Mathf.Max(wait, _circlePeelWait > 0f ? _circlePeelWait : circlePeelSeconds);
        _circlePeelStarted = false;
        biteScale = biteBig ? tipBiteCircleScale : 1f;
        if (biteBig)
            biteGulpUnscaled = Time.unscaledTime + Mathf.Max(wait, tipBiteCircleHoldSeconds);
        float t = 0f;
        while (t < wait) { t += Time.unscaledDeltaTime; yield return null; }
        // 運んでいる魔法陣がまだ口の前に着いていなければ、着くまで待ってからゴクン（2026-11-05）
        while (_carryingCircle != null && _carryingCircle.IsCarried && t < wait + 1.5f) { t += Time.unscaledDeltaTime; yield return null; }
        _carryingCircle = null;
        // スペルイーターが敵に噛みついて吸っている間は、まだ飲み込まない。手元の光・体を伝って手元へ流れる粒・ゴクンの音は、
        // 渦が閉じて引き戻す瞬間に出す（2026-11-10 本人「スペルイーターの先に吸われて欲しいのに、なんかプレイヤーの手に吸われてる感じがする」）
        while (SpellEaterVisual.AnyLatched && t < wait + 4f) { t += Time.unscaledDeltaTime; yield return null; }
        Vector3 at = castActive ? currentBoxCenter : at0;

        if (playCastSfx && gulpClips != null && gulpClips.Length > 0)
        {
            AudioClip g = gulpClips[Random.Range(0, gulpClips.Length)];
            if (g != null)
                GameSfx.PlayAtPoint(g, at, gulpVolume * skillVolumeMultiplier * feelVol, Random.Range(0.97f, 1.03f), GameSfxBus.NoDuck);
            if (absorbSubBass && feelSub > 1.05f)
                SkillCastSfx.PlayAbsorbSub(at, AbsorbSubVolumeScaled * (feelSub - 1f), absorbSubClipOverride);
        }

        if (feel != null && feel.distortionRing && !keepOpen)
        {
            float r0 = Mathf.Max(0.3f, Mathf.Max(currentBoxSize.x, currentBoxSize.y) * 0.5f * vortexVisualRadiusScale);
            AbsorbDistortionRing.Spawn(at, r0 * 4.5f * AbsorbFeel.Weight, 0.42f, 0.05f * AbsorbFeel.Weight);
        }

        // ギリギリ吸いだけの印: 高く澄んだ一音をゴクンと同じ瞬間に（2026-10-20）
        PlayJustSignature(at);

        // ゴクンの止めも段で変える（2026-10-20）。毎回同じ止めだと「押しとけば同じ」に見える
        float gulpStop = gulpHitStopSeconds * (feel != null ? Mathf.Max(0f, feel.gulpHitStopScale) : 1f);
        if (gulpStop > 0.001f)
            GameplayHitStop.PlayThenResume(gulpStop, absorbHitStopTimeScale, Time.timeScale);
        _flashScaleMul = gulpFlashScale;
        _impactWeightMul = gulpImpactWeight;
        PlayAbsorbImpact(keepOpen);
        PlayAbsorbBodyFeedback(dealerRoot);
        _impactWeightMul = 1f;
        _flashScaleMul = 1f;

        int rich = GulpRichness();
        SpawnStolenOrbAndCamera(keepOpen, Mathf.Max(0.25f, absorbCollapseSecondsUnscaled - wait), rich);
        if (gulpPeristalsis && rich >= 2)
            StartCoroutine(CoPeristalsis(ResolveHeldMagicColor(dealerRoot)));
        if (vortexParticles != null && rich >= 2)
            vortexParticles.PlayAbsorbBurst(particleAbsorbBurst, keepOpen);

        if (heldMagicGlow)
        {
            Color c = ResolveHeldMagicColor(dealerRoot);
            ResolveHandTransform();
            DrainHeldMagicGlow.Play(handTransform != null ? handTransform : transform, c, heldMagicGlowSeconds, absorbShockwaveFlashMaterial,
                heldMagicLoopClip, heldMagicLoopVolume * skillVolumeMultiplier, heldMagicEmbers);
        }
    }

    /// <summary>飲んだ物を口から手元へ引き戻す光の塊と、それを追うカメラ。</summary>
    void SpawnStolenOrbAndCamera(bool keepOpen, float haulSeconds, int rich = 3)
    {
        // 段分け: 手元へ戻る光の塊はジャストだけ（普通は体を伝う粒が同じ役をする）。カメラ寄りは大きい魔法から
        if (rich < 3 && rich >= 2 && absorbCameraFocus)
        {
            DrainHoleCameraFocus.Play(null, currentBoxCenter,
                (keepOpen ? 0.5f : 1f) * Mathf.Clamp(AbsorbFeel.Weight, 0.25f, 1.4f),
                absorbCameraGrabZoomDegrees, absorbCameraArrivalWidenDegrees, absorbCameraLookFraction, absorbCameraLookMaxDegrees,
                absorbStolenOrbHoldSeconds, Mathf.Max(0.2f, haulSeconds));
        }
        if (rich < 3)
            return;

        if (absorbStolenOrb && absorbShockwaveFlashMaterial != null)
        {
            Color trailColor = absorbShockwaveColor.maxColorComponent > 0.001f ? absorbShockwaveColor : vortexImpactColor;
            DrainHoleStolenOrb orb = DrainHoleStolenOrb.Spawn(
                absorbShockwaveFlashMaterial,
                currentBoxCenter,
                this,
                absorbStolenOrbCoreColor,
                trailColor,
                absorbStolenOrbSize * (keepOpen ? 0.75f : 1f) * Mathf.Clamp(AbsorbFeel.Weight, 0.45f, 1.3f),
                absorbStolenOrbHoldSeconds,
                Mathf.Max(0.2f, haulSeconds),
                absorbStolenOrbArc);

            // カメラは塊を追う。掴む瞬間は口へ寄り、塊が手へ戻るのに合わせて体へ戻る。
            if (absorbCameraFocus)
            {
                DrainHoleCameraFocus.Play(
                    orb != null ? orb.transform : null,
                    currentBoxCenter,
                    (keepOpen ? 0.5f : 1f) * Mathf.Clamp(AbsorbFeel.Weight, 0.25f, 1.4f),
                    absorbCameraGrabZoomDegrees,
                    absorbCameraArrivalWidenDegrees,
                    absorbCameraLookFraction,
                    absorbCameraLookMaxDegrees,
                    absorbStolenOrbHoldSeconds,
                    Mathf.Max(0.2f, haulSeconds));
            }
        }

    }

    /// <summary>次に食べた物の色（口の光・花の色に使う）。食べられる側が、吸収の成立を知らせる直前に入れる。1 回で消える。</summary>
    public static Color? NextEatColorOverride;

    Color ResolveHeldMagicColor(Transform dealerRoot)
    {
        string id = PlayerAbsorbState.LastAbsorbStealAttackId;
        EnemySkillRewardOnDeath reward = dealerRoot != null ? EnemySkillRewardOnDeath.FindOn(dealerRoot) : null;
        if (reward != null && reward.TryResolveStolenSkill(id, out PlayerSkillDefinition skill) && skill != null)
        {
            Color c = skill.chargedCast != null ? skill.chargedCast.chargeColor : Color.clear;
            if (c.maxColorComponent > 0.01f)
                return c * 2.2f;
        }
        // 奪える魔法が無い時: 食べた物そのものの色（弾の光・魔法陣の色）。無ければ紫（2026-11-19。前は火の玉を食べても紫だった）
        Component src = PlayerAbsorbState.LastAbsorbThreatSource;
        if (src != null)
        {
            Light l = src.GetComponentInChildren<Light>();
            if (l != null && l.color.maxColorComponent > 0.01f)
                return l.color * 2.2f;
        }
        if (dealerRoot != null)
        {
            MagicCircleController mc = MagicCircleController.TryGet(dealerRoot);
            if (mc != null && mc.StyleColor.maxColorComponent > 0.01f && mc.StyleColor != Color.white)
                return mc.StyleColor * 2.2f;
        }
        return heldMagicFallbackColor;
    }

    /// <summary>口の前（魔法陣を止めて砕く所）。</summary>
    public Vector3 ResolveCircleCarryPoint()
    {
        Vector3 m = castActive ? VisualMouthCenter : ResolveHandWorldPosition();
        Vector3 f = CastRotation * Vector3.forward;
        return m + f * circleCarryFrontOffset;
    }

    /// <summary>
    /// 魔法陣を敵から外して口の前まで運び、着いたら陣の形のまま粒にして口の奥へ流し込む（2026-11-05）。
    /// スペルイーターの触手が掴んだときも、ここを呼ぶ。運び始められたら true。
    /// </summary>
    public bool CarryCircleToMouth(MagicCircleController circle)
    {
        if (circle == null || !circle.IsVisible || circle.IsCarried)
            return false;
        float dist = Vector3.Distance(circle.CenterWorld, ResolveCircleCarryPoint());
        float seconds = circleCarrySeconds + Mathf.Min(0.35f, dist / 14f);
        bool ok = circle.BeginCarry(ResolveCircleCarryPoint, ResolveCameraPoint, seconds, circleCarryEndRadius,
            (c, n, r, col) =>
            {
                Vector3[] pts = AbsorbShapeSampler.Circle(c, n, r, AbsorbDissolveFx.ShatterPointCount + 80);
                circle.ShatterHide();
                PlayAbsorbDissolveFromPoints(pts, col, circleCarryShatterHold, AbsorbDissolveFx.ShatterStaggerSeconds * 0.6f);
                // 実際に口の前へ着いた時刻から、粒が届く時刻を決め直す（重いコマで運ぶのが遅れても、アイコンが先に出ないように）
                AbsorbArriveUnscaled = Time.unscaledTime + circleCarryShatterHold + AbsorbDissolveFx.ShatterFlySeconds * 0.8f;
            });
        if (ok)
        {
            _carryingCircle = circle;
            _circlePeelWait = seconds + circleCarryShatterHold + AbsorbDissolveFx.ShatterFlySeconds * 0.8f;
            // 着くまでは「まだ届いていない」にしておく（着いた瞬間に上で決め直す）
            AbsorbArriveUnscaled = Time.unscaledTime + 5f;
        }
        return ok;
    }

    bool TryBeginCirclePeel(Transform dealerRoot)
    {
        _circlePeelWait = -1f;
        // 吸ったもの（罠・詠唱の部品）の上にある魔法陣を最優先。持ち主（dealer）は入れ物に丸められていることがあり、
        // その子を探すと別の罠の魔法陣を拾うおそれがある
        MagicCircleController circle = null;
        Component threat = PlayerAbsorbState.LastAbsorbThreatSource;
        if (threat != null)
            circle = threat.GetComponent<MagicCircleController>();
        if (circle == null && dealerRoot != null)
            circle = dealerRoot.GetComponent<MagicCircleController>();
        if (circle == null && threat != null)
            circle = MagicCircleController.TryGet(threat.transform);
        if (circle == null && threat != null)
            circle = threat.GetComponentInParent<MagicCircleController>();
        if (circle == null || !circle.IsVisible)
            return false;
        // もう運ばれている（スペルイーターの触手が掴んで運んでいる）
        if (circle.IsCarried)
        {
            _circlePeelWait = circleCarrySeconds + 0.35f + circleCarryShatterHold + AbsorbDissolveFx.ShatterFlySeconds * 0.8f;
            return true;
        }
        // 口の前まで運んでから砕く（2026-11-05）
        if (AbsorbDissolveFx.ShatterOnAbsorb && AbsorbDissolveOn && circleCarryToMouth && CarryCircleToMouth(circle))
            return true;
        // 止めの瞬間に、魔法陣の形のまま細かい粒になって、すぐ口の奥へ吸い込まれる（2026-10-28 本人「魔法陣も同じ感じで」）
        if (AbsorbDissolveFx.ShatterOnAbsorb && AbsorbDissolveOn)
        {
            Vector3[] pts = AbsorbShapeSampler.Circle(circle.CenterWorld, circle.NormalWorld, circle.RadiusWorld, AbsorbDissolveFx.ShatterPointCount + 80);
            Color cc = circle.StyleColor;
            circle.ShatterHide();
            PlayAbsorbDissolveFromPoints(pts, cc, Mathf.Max(AbsorbDissolveFx.ShatterHoldSeconds, circleShatterHoldSeconds), AbsorbDissolveFx.ShatterStaggerSeconds);
            return true;
        }
        // 行き先は渦の中（本人 10/20「ドレインホールの渦の中」）。口の少し奥（手の方へ）を狙う ――
        // 口そのものだと魔法陣のすぐ前で、飛ぶ距離がほぼ無い
        circle.BeginDrain(ResolveThroatPoint, circlePeelSeconds);
        // 魔法陣も粒にほどける。抵抗（剥がれる前の震え）の後から、層が飛んでいく間に出す
        PlayAbsorbDissolve(circle.CenterWorld, circle.RadiusWorld, circle.StyleColor, circlePeelSeconds * 0.3f, circlePeelSeconds * 0.55f);
        return circle.IsDraining;
    }

    /// <summary>
    /// 押しっぱなしの間、閉じた判定ウィンドウを開き直す。
    ///
    /// ウィンドウは 1) 吸収に成功した瞬間 2) T（AbsorbWindowSeconds）の経過
    /// のどちらでも閉じる。どちらの場合も、指を離していないなら開き直してよい。
    /// 開き直すと PlayerSkillAbsorbSteal 側の「1回だけ」ラッチも解けるので、
    /// 連射に対して吸うたびにスキルを取り直せる。
    ///
    /// 毎フレーム無条件に開き直さないのは、OnAbsorbWindowOpened を購読している
    /// カメラ演出などが毎フレーム発火してしまうため。閉じたときだけ開ける。
    /// </summary>
    /// <summary>同時に来た 2 発目以降も食べる。false で前の動き（1 発食べたら閉じる）。</summary>
    public static bool MultiCatch = true;
    public static float MultiCatchRadius = 5f;
    public static float MultiCatchSeconds = 0.6f;
    float _multiCatchUntilUnscaled;
    static readonly System.Collections.Generic.List<UnityEngine.Object> s_threatScratch = new System.Collections.Generic.List<UnityEngine.Object>();

    /// <summary>今食べた物の他に、口の近くに食べられる物（弾・詠唱中の敵）があるか。</summary>
    static bool HasOtherThreatNear(Transform eaten, Vector3 mouth, float radius)
    {
        if (!AbsorbableThreatSignal.IsActive)
            return false;
        s_threatScratch.Clear();
        AbsorbableThreatSignal.CopySources(s_threatScratch);
        float r2 = radius * radius;
        for (int i = 0; i < s_threatScratch.Count; i++)
        {
            var c = s_threatScratch[i] as Component;
            if (c == null || !c.gameObject.activeInHierarchy)
                continue;
            if (eaten != null && (c.transform == eaten || c.transform.IsChildOf(eaten) || eaten.IsChildOf(c.transform)))
                continue;
            if ((c.transform.position - mouth).sqrMagnitude <= r2)
                return true;
        }
        return false;
    }

    bool MultiCatchHoldsWindow => castActive && collapseStartedUnscaled <= 0f && Time.unscaledTime < _multiCatchUntilUnscaled;

    void TickContinuousAbsorbWindow()
    {
        if ((!AllowHold || !IsCastHeld()) && !StomachHoldsWindow && !MultiCatchHoldsWindow)   // 胃袋 段 2: 押していなくても開き直す
            return;
        if (MultiCatchHoldsWindow && BudMultiEat)
            NotifySuctionPulling();   // 次の物を食べに行く間は、口の寿命で閉じない（上限 1 秒）
        if (PlayerAbsorbState.IsAbsorbWindowActive())
            return;

        PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
            AbsorbCastSource.DrainHole, currentBoxCenter, castRotation, currentBoxSize);
    }
}
