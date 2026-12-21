using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>スペルイーター（PlayerDrainHoleSkill）の「見た目」部分: 黒渦の生成と毎フレームの同期・光・口の円盤・手元へ戻る動き・シェーダー。フィールドと Unity のイベントは PlayerDrainHoleSkill.cs。</summary>
public sealed partial class PlayerDrainHoleSkill
{
    void TickTipBite()
    {
        float now = Time.unscaledTime, v = 0f;
        if (tipBiteSwell > 0.001f && biteStartUnscaled > 0f)
        {
            if (now < biteGulpUnscaled)
            {
                float a = Mathf.Clamp01((now - biteStartUnscaled) / tipBiteOpenSeconds);
                float open = 1f - (1f - a) * (1f - a);
                // 開ききった瞬間に少し行き過ぎる
                float over = a < 1f ? 0f : Mathf.Exp(-(now - biteStartUnscaled - tipBiteOpenSeconds) * 18f) * 0.25f;
                float chew = 1f + tipBiteChew * Mathf.Sin((now - biteStartUnscaled) * Mathf.PI * 2f * 8f) * a;
                v = tipBiteSwell * biteScale * (open + over) * chew;
            }
            else
            {
                float c = Mathf.Clamp01((now - biteGulpUnscaled) / tipBiteCloseSeconds);
                v = tipBiteSwell * biteScale * (1f - c * c);
            }
        }
        TipSwell = Mathf.Max(0f, v);
        if (vortexMaterial != null)
            vortexMaterial.SetFloat(TipSwellId, TipSwell);
    }

    void TickBodyBend(Vector3 root, Quaternion rot, float depth, float mouthRadius)
    {
        if (vortexMaterial == null)
            return;
        vortexMaterial.SetFloat(BreathId, vortexBreath);
        vortexMaterial.SetFloat(BreathHzId, vortexBreathHz);
        if (!vortexBodyBend || CalmMaw)   // スペルイーターのときは首振りもしない（2026-11-05）
        {
            bendInit = false;
            vortexMaterial.SetVector(BendAId, Vector4.zero);
            vortexMaterial.SetVector(BendBId, Vector4.zero);
            return;
        }
        Vector3 fwd = rot * Vector3.forward, right = rot * Vector3.right, up = rot * Vector3.up;
        float struggle = CalmMaw ? 0f : EnemyRangedProjectile.VortexStruggle01;
        float tt = Time.unscaledTime;
        float hz = vortexBendSwayHz * Mathf.Lerp(1f, 3f, struggle);
        float sway = CalmMaw ? 0f : vortexBendSway * Mathf.Lerp(1f, 2.5f, struggle);
        float dt = Mathf.Max(1e-4f, Time.unscaledDeltaTime);
        Vector3 tipOffset = Vector3.zero;
        Vector2[] loc = new Vector2[3];
        float inv = 1f / Mathf.Max(0.05f, mouthRadius);
        for (int i = 0; i < 3; i++)
        {
            float st = (i + 1) / 3f;
            Vector3 rest = root + fwd * (depth * st);
            // 先端ほど大きく首を振る（探す）。位相は先へ行くほど遅れる
            float ph = tt * hz * 6.2831f - st * 1.4f;
            Vector3 search = (right * Mathf.Sin(ph) * 0.8f + up * Mathf.Sin(ph * 0.73f + 1.3f) * 0.5f
                + right * (Mathf.PerlinNoise(tt * hz * 1.7f, st * 3f) - 0.5f) * 0.8f) * sway * st * st;
            Vector3 target = rest + search;
            if (!bendInit) { bendPos[i] = target; bendVel[i] = Vector3.zero; }
            float lag = i == 0 ? vortexBendLag.x : (i == 1 ? vortexBendLag.y : vortexBendLag.z);
            bendPos[i] = lag > 0.001f ? Vector3.SmoothDamp(bendPos[i], target, ref bendVel[i], lag, Mathf.Infinity, dt) : target;
            Vector3 off = Vector3.ClampMagnitude(bendPos[i] - rest, vortexBendMax);
            // 軸方向のずれは捨てる（長さは変えない）
            off -= fwd * Vector3.Dot(off, fwd);
            Vector3 l = Quaternion.Inverse(rot) * off;
            loc[i] = new Vector2(l.x * inv, l.y * inv);
            if (i == 2) tipOffset = off;
        }
        bendInit = true;
        vortexMaterial.SetVector(BendAId, new Vector4(loc[0].x, loc[0].y, loc[1].x, loc[1].y));
        vortexMaterial.SetVector(BendBId, new Vector4(loc[2].x, loc[2].y, 0f, 0f));
        visualMouthCenter += tipOffset;
    }

    System.Collections.IEnumerator CoPeristalsis(Color c)
    {
        Material m = vortexMaterial;
        if (m == null) yield break;
        m.SetFloat(GulpWidthId, peristalsisWidth);
        m.SetColor(GulpColorId, c * peristalsisGlow);
        float t = 0f, dur = Mathf.Max(0.05f, peristalsisSeconds);
        while (t < dur && m != null)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / dur);
            m.SetFloat(GulpPosId, Mathf.Lerp(1.05f, -0.05f, u * u * (3f - 2f * u)));
            m.SetFloat(GulpAmpId, peristalsisBulge * Mathf.Min(1f, u * 6f) * (1f - Mathf.SmoothStep(0.8f, 1f, u)));
            yield return null;
        }
        if (m != null) { m.SetFloat(GulpAmpId, 0f); m.SetFloat(GulpPosId, -1f); }
    }

    /// <summary>
    /// 溜め中の渦。手に付いたまま、溜めの進みに合わせて育つ。
    ///
    /// 手のボーンを毎フレーム読み直すので、キャストモーションで手が動けば渦も付いていく。
    /// これが無いと発動の瞬間に前方へ湧き、「手から出た」に見えない。
    /// </summary>
    void TickChargeVisual()
    {
        float k = Mathf.SmoothStep(0f, 1f, ChargeProgress01);

        currentBoxCenter = ResolveHandWorldPosition();
        currentBoxSize = Vector3.Lerp(startSize * ChargeBirthScale, startSize, k);

        // 溜め終わりでも開ききらない。開くのは押し出しが始まってから。
        currentOpen = k * 0.35f;

        // 手の中でも回っている。溜めが進むほど速くなるので、
        // 「今にも出る」が回転の速さだけで読める。
        TickVisualSpin(Mathf.Lerp(0.25f, 0.8f, k));
        SyncVisual();
    }

    // ─────────────────────────────────────────────
    // 見た目（手続き生成の黒渦）
    // ─────────────────────────────────────────────

    /// <summary>
    /// 大きさは transform、開き具合はシェーダーの <c>_Open</c> と役割を分けてある。
    ///
    /// スケールだけで大きくすると渦の模様まで一緒に引き伸ばされて「拡大した絵」になる。
    /// 実際に起きてほしいのは<b>穴が外へ広がる</b>ことなので、メッシュは最初から
    /// 最大の漏斗を持っておいて、シェーダーが芯から外へ半径順に出していく。
    /// </summary>
    void SpawnVisual()
    {
        DestroyVisual();

        if (netVisualPrefab != null)
        {
            visualInstance = Instantiate(netVisualPrefab, currentBoxCenter, castRotation);
            RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(visualInstance, this);
            SyncVisual();
            return;
        }

        if (!spawnProceduralVortex)
            return;

        // ── 渦の作りは2種類。どちらも一長一短があるので選べるようにしてある ──
        //
        // Tentacles … 数本の太い管。立体感とシルエットが強い代わりに、
        //             独立した紐なので繋がって見せるのに太さと巻き数の調整が要る。
        // Tornado   … 1枚の回転体。必ず1つの物に見え、横から見ても形が残る代わりに、
        //             面なので実体感が出にくい。
        //
        // 腕に巻きつく待機中の触手は、どちらを選んでも管のまま ――
        // あちらは「巻きついている数本の紐」なので、独立しているのが正しい。
        bool tornado = vortexShape == VortexShape.Tornado;

        if (tornado)
        {
            if (!EnsureTornadoShader())
                return;

            vortexMesh = DrainHoleTornadoMesh.Create(
                segments: vortexSegments,
                rings: 44,
                rootRadius: vortexTornadoRootRadius,
                flarePower: vortexFunnelPower,
                irregularity: vortexIrregularity,
                lobes: vortexLobes);
        }
        else
        {
            if (!EnsureTentacleShader())
                return;

            vortexMesh = DrainHoleMesh.Create(
                vortexTentacles, vortexSegments, vortexTurns,
                vortexInnerRadius, vortexStrokeWidth, 1f,
                seed: 20260903, sides: vortexTubeSides,
                curl: vortexCurl, curlStart: vortexCurlStart,
                widthRootScale: vortexWidthRootScale, widthPeakAt: vortexWidthPeakAt);
        }

        visualInstance = new GameObject("DrainHole");
        var filter = visualInstance.AddComponent<MeshFilter>();
        filter.sharedMesh = vortexMesh;

        vortexMaterial = tornado
            ? CreateTornadoMaterial("DrainHoleMat")
            : CreateTentacleMaterial("DrainHoleMat");

        var renderer = visualInstance.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = vortexMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(visualInstance, this);
        AttachVisualToHand();
        SpawnCastLight();

        // 口の円盤は触手の子。位置・向き・大きさが自動で付いてくる。
        SpawnMouthDisc();

        // <b>粒子は渦の子にしない。</b>
        // 渦のメッシュの原点は「手と口の中点」なので、子にすると吸い込みの中心が
        // 口から手前へずれる ―― 渦から離れた宙で破片が湧く。
        // 世界に独立して置き、口の位置は SyncVisual から毎フレーム渡す。
        if (spawnParticles && particleRate > 0)
        {
            vortexParticles = DrainHoleParticles.Attach(
                this, particleColor, vortexGlowIntensity, particleRate,
                particleReachMultiplier, vortexImpactColor, particleShardSize);
        }

        SyncVisual();
    }

    /// <summary>
    /// 渦本体（漏斗）の材質。
    ///
    /// <b>腕の触手とは別のシェーダーになった。</b>
    /// 渦は連続した面に筋を描く物、腕のは管を数本巻きつける物で、
    /// 描き方の前提が違う。色（Core / Rim / Impact）と発光の強さだけは
    /// 両方に同じ値を流して、「腕にいたものがそのまま伸びた」という繋がりを保つ。
    /// </summary>
    Material CreateTornadoMaterial(string materialName)
    {
        var mat = new Material(s_resolvedVortexShader) { name = materialName };
        mat.SetColor(CoreColorId, vortexCoreColor);
        mat.SetColor(RimColorId, vortexRimColor);
        mat.SetColor(ImpactColorId, vortexImpactColor);
        mat.SetFloat(AlphaId, 1f);
        mat.SetFloat(OpenId, 0f);
        mat.SetFloat(ImpactId, 0f);
        mat.SetFloat(GlowIntensityId, vortexGlowIntensity);

        // 面そのものの実体感と、手前の壁の透け方。
        mat.SetFloat(BodyOpacityId, vortexBodyOpacity);
        mat.SetFloat(FacingFadeId, vortexFacingFade);
        mat.SetFloat(FacingPowerId, vortexFacingPower);

        // 筋。長らく宣言だけで使われていなかった値が、ここでようやく繋がる。
        mat.SetFloat(ArmsId, vortexArms);
        mat.SetFloat(TwistId, vortexTwist);
        mat.SetFloat(ArmSharpnessId, vortexArmSharpness);
        mat.SetFloat(ArmBrightnessId, vortexArmBrightness);
        mat.SetFloat(StreakVariationId, vortexStreakVariation);
        mat.SetFloat(DetailMixId, vortexDetailMix);

        // 芯の黒。
        mat.SetFloat(CoreRadiusId, vortexCoreRadius);
        mat.SetFloat(CoreSoftnessId, vortexCoreSoftness);

        // 開いていく最前線。
        mat.SetFloat(EdgeWidthId, vortexOpenEdgeWidth);
        mat.SetFloat(EdgeGainId, vortexOpenEdgeGain);

        // 口の破れ。真円で終わらせないための値。
        mat.SetFloat(TipTearId, vortexTipTear);
        mat.SetFloat(TipTearSoftId, vortexTipTearSoftness);

        mat.SetFloat(SpinId, 0f);
        mat.SetFloat(SpinCoreGainId, vortexSpinCoreGain);
        return mat;
    }

    /// <summary>
    /// 腕に巻きつく触手の材質。<b>渦とは別のシェーダー（管を描くほう）。</b>
    ///
    /// 色と発光は渦と同じ値から始める。違うのは描き方だけで、正体は同じものだから。
    /// </summary>
    Material CreateTentacleMaterial(string materialName)
    {
        var mat = new Material(s_resolvedTentacleShader) { name = materialName };
        if (vortexRenderQueueOffset != 0)
            mat.renderQueue = 3000 + vortexRenderQueueOffset;
        mat.SetColor(CoreColorId, vortexCoreColor);
        mat.SetColor(RimColorId, vortexRimColor);
        mat.SetColor(ImpactColorId, vortexImpactColor);
        mat.SetFloat(AlphaId, 1f);
        mat.SetFloat(OpenId, 1f);
        mat.SetFloat(TrimId, 0f);
        mat.SetFloat(EdgeWidthId, vortexOpenEdgeWidth);
        mat.SetFloat(EdgeGainId, vortexOpenEdgeGain);
        mat.SetFloat(EdgeSoftnessId, vortexStrokeSoftness);
        mat.SetFloat(RoughnessId, vortexBrushRoughness);
        mat.SetFloat(RoughScaleId, vortexBrushGrainScale);
        mat.SetFloat(TipFrayId, vortexTipFray);
        mat.SetFloat(GlowIntensityId, vortexGlowIntensity);
        mat.SetFloat(RoundnessId, vortexRoundness);
        mat.SetFloat(SheenId, vortexSheen);
        mat.SetFloat(SheenOffsetId, vortexSheenOffset);
        mat.SetFloat(SegmentDensityId, vortexSegmentDensity);
        mat.SetFloat(SegmentDepthId, vortexSegmentDepth);
        mat.SetFloat(PulseSpeedId, vortexPulseSpeed);
        mat.SetFloat(PulseDepthId, vortexPulseDepth);
        mat.SetFloat(ImpactId, 0f);
        mat.SetFloat(SpinId, 0f);
        mat.SetFloat(SpinVelocityId, 0f);
        mat.SetFloat(SpinCoreGainId, vortexSpinCoreGain);
        mat.SetFloat(TipLagId, vortexTipLag);
        mat.SetFloat(WorldLightMixId, vortexWorldLightMix);

        // 白熱した芯。明度に幅を作るための層。
        mat.SetColor(HotColorId, vortexHotColor);
        mat.SetFloat(HotGainId, vortexHotGain);
        mat.SetFloat(HotSharpnessId, vortexHotSharpness);

        // うねり。形そのものを毎フレーム変えて剛体感を消す。
        mat.SetFloat(WaveAmpId, vortexWaveAmount);
        mat.SetFloat(WaveFreqId, vortexWaveFrequency);
        mat.SetFloat(WaveSpeedId, vortexWaveSpeed);

        // 交差の柔らかさ。渦と腕の触手で値がまったく違うので、
        // 呼び出し側（この材質を誰が使うか）で決める。
        mat.SetFloat(SoftFadeId, vortexSoftIntersection);
        mat.SetFloat(OpacityId, vortexOpacity);
        return mat;
    }

    /// <summary>
    /// 渦を手のボーンの子にする。
    ///
    /// 手が動けば渦も丸ごと動く ―― 座標を毎フレーム計算して置き直すのではなく、
    /// 階層で繋いでしまう。実行順（Animator がボーンを書く前か後か）に左右されないし、
    /// 参照が外れて体の中心へ落ちることもない。
    /// </summary>
    /// <summary>
    /// 渦を手から切り離して、その場に置いていく。
    ///
    /// <b>指を離したら、それはもう手の中の物ではない。</b>
    /// 押している間は口の向きも根元も手とカメラに付いてくるが、離した瞬間に
    /// 追従をやめる ―― 口の位置（castOriginWorld / castRotation）は
    /// TickFollowAim を呼ばなくなった時点で既に止まっているのに、
    /// <b>見た目の根元だけ</b>手の子のまま残っていた。
    /// そのまま歩くと、止まった口と付いてくる根元のあいだで渦が伸びていって
    /// 「手から3m先まで引き伸ばされた紐」になる。
    ///
    /// 切り離す前の手の位置を根元として覚えておく。そこから先は
    /// 世界に置かれた穴として、プレイヤーとは無関係に消えていく。
    /// </summary>
    void FreezeVisualFromHand()
    {
        if (!visualAnchoredToHand)
            return;

        visualAnchoredToHand = false;

        Transform anchor = visualInstance != null ? visualInstance.transform.parent : null;
        visualFrozenRoot = anchor != null ? anchor.position : ResolveHandWorldPosition();

        // 親子を切る。座標を保ったまま外さないと、その瞬間に飛ぶ。
        if (visualInstance != null && visualInstance.transform.parent != null)
        {
            visualInstance.transform.SetParent(null, worldPositionStays: true);
            RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(visualInstance, this);
        }
    }

    void AttachVisualToHand()
    {
        visualAnchoredToHand = true;

        if (visualInstance == null)
            return;

        if (handTransform == null)
        {
            Debug.LogWarning(
                $"[{nameof(PlayerDrainHoleSkill)}] {name}: 手のボーンが無いので、"
                + $" 渦は足元＋{handHeightFallback:F2}m（＝体の中心あたり）から出ます。"
                + " Hand Transform に Socket_Hand_R を割り当ててください。", this);
            return;
        }

        visualInstance.transform.SetParent(handTransform, worldPositionStays: false);

        if (enableDebugLog)
        {
            Vector3 bodyCenter = transform.position + Vector3.up * handHeightFallback;
            Log($"渦の根元を '{handTransform.name}' に接続。"
                + $" 手={handTransform.position.ToString("F2")}"
                + $" 体の中心={bodyCenter.ToString("F2")}"
                + $" 距離={Vector3.Distance(handTransform.position, bodyCenter):F2}m");
        }
    }

    /// <summary>
    /// ボーンを動かし終わった後に、渦を最終的な手の位置へ合わせ直す口。
    ///
    /// <see cref="DrainHoleVisualLateSync"/>（実行順 96）から呼ばれる。
    /// このコンポーネント自身は実行順 60 なので、ここで置いた渦は
    /// そのあと胸（90）と腕（95）が回ったぶん引きずられてしまう ――
    /// 最後にもう一度合わせないと、手から離れて横へ飛ぶ。
    /// </summary>
    public void SyncVisualAfterBones()
    {
        if (visualInstance == null)
            return;

        SyncVisual();
    }

    void SyncVisual()
    {
        if (visualInstance == null)
            return;

        // ── 根元 ──
        //
        // 押している間は手のボーンそのもの。手の子にしてあるので、
        // 手が動けば渦も丸ごと動く（毎フレーム座標を読んで置き直す方式だと、
        // 実行順 ―― Animator がボーンを書くのは Update と LateUpdate の間、
        // さらに DrainHoleUpperBodyAim が後から胸を回す ―― に依存して1フレーム遅れる）。
        //
        // 指を離したら手から切り離して、その場に置いていく。
        // 詳細は FreezeVisualFromHand。
        Transform anchor = visualInstance.transform.parent;
        Vector3 root = visualAnchoredToHand
            ? (anchor != null ? anchor.position : ResolveHandWorldPosition())
            : visualFrozenRoot;

        Vector3 mouth = currentBoxCenter;

        // ── 向きは<b>判定と同じ値</b>を使う ──
        //
        // 以前はここで LookRotation(口 − 手) と、向きを<b>引き直して</b>いた。
        // 判定は castRotation で前へ押し出しているのに、表示だけ
        // 「今の手の位置から口へ向かう向き」で描いていたので、
        // 手が動くと表示だけがそちらへ倒れる ――
        // <b>判定は前に飛んでいるのに、絵は右へ飛ぶ</b>の正体がこれ。
        //
        // 腕を狙いへ向ける DrainHoleArmAim を入れて手が大きく動くようになり、
        // それまで小さかったズレが一気に見えるようになった。
        //
        // 判定と表示で別々に向きを計算している時点で、いつか必ずずれる。
        // 同じ値を使えば、ずれること自体が起こらない。
        Quaternion rot = castRotation;
        float tugStretch = 1f;
        if (vortexTugFollow)
        {
            // スペルイーターのときは綱引きの揺れを止める（2026-11-05 本人「吸うたびに荒ぶるから全然吸ってるように見えない」）
            float struggle = CalmMaw ? 0f : EnemyRangedProjectile.VortexStruggle01;
            float tt = Time.unscaledTime;
            float hz = vortexMouthSwayHz * Mathf.Lerp(1f, 2.5f, struggle);
            float amp = CalmMaw ? 0f : Mathf.Lerp(vortexMouthSway, vortexMouthSwayStruggle, struggle);
            Vector3 right = castRotation * Vector3.right, up = castRotation * Vector3.up;
            Vector3 sway = (right * (Mathf.PerlinNoise(tt * hz, 0.17f) - 0.5f) + up * (Mathf.PerlinNoise(0.53f, tt * hz * 0.83f) - 0.5f)) * 2f * amp;
            // 手が動いたぶんだけ、口は遅れて付いてくる（ホースの重さ）
            Vector3 handOffset = root - castOriginWorld;
            Vector3 target = mouth + sway + handOffset * 0.35f;
            if (!tugMouthInit) { tugMouthSmoothed = target; tugMouthVel = Vector3.zero; tugMouthInit = true; }
            tugMouthSmoothed = vortexMouthLagSeconds > 0.001f
                ? Vector3.SmoothDamp(tugMouthSmoothed, target, ref tugMouthVel, vortexMouthLagSeconds, Mathf.Infinity, Mathf.Max(1e-4f, Time.unscaledDeltaTime))
                : target;
            Vector3 dir = tugMouthSmoothed - root;
            if (dir.sqrMagnitude > 1e-4f)
                rot = Quaternion.LookRotation(dir.normalized, castRotation * Vector3.up);
            tugStretch = 1f + vortexStruggleStretchPulse * struggle * Mathf.Sin(tt * Mathf.PI * 2f * 7f);
        }
        else
            tugMouthInit = false;

        // 長さは<b>押し出し方向の成分だけ</b>を取る。
        // 単純な距離にすると、手が軸から横へずれているぶんまで長さに化けて、
        // 手を横に振るたびに渦が伸び縮みする。
        float reach = Mathf.Max(0f, Vector3.Dot(mouth - root, rot * Vector3.forward));

        // <b>回転は Transform では掛けない。</b>
        //
        // 以前はここで AngleAxis を掛けてメッシュごと回していたが、それだと
        // 全ての点が同じ角速度で動く剛体回転になり、「回されている置物」に見える。
        // 回転はシェーダーの頂点段へ移して、芯ほど速く回るようにした（差動回転）。
        // ここで渡すのは角度と、そのときの速さ（先端の遅れ量の元）だけ。
        float rollDegrees = visualSpinDegrees + collapseRollDegrees;

        // 最低でも箱の奥行きぶんは長さを持たせる。0 にすると潰れて消える。
        float depth = Mathf.Max(currentBoxSize.z * Mathf.Max(1f, vortexVisualDepthScale), reach) * tugStretch;
        visualRotation = rot;
        visualMouthCenter = root + rot * Vector3.forward * (Mathf.Max(0f, Vector3.Dot(currentBoxCenter - root, castRotation * Vector3.forward)) * tugStretch);
        visualMouthValid = true;

        // 向きと大きさはワールドで決める（手の回転・スケールを継がせない）。
        // 手は握りやスケールで回るので、継ぐと渦まで一緒に転がる。
        Transform tr = visualInstance.transform;
        tr.rotation = rot;

        // 絵が実際にどちらを向いたか。判定の向きと食い違ったら即座に分かるようにする。
        if (logAim && castActive && Time.frameCount % 30 == 0)
        {
            float visualVsCast = Vector3.SignedAngle(
                castRotation * Vector3.forward, tr.forward, Vector3.up);
            float visualVsBody = Vector3.SignedAngle(
                transform.forward, tr.forward, Vector3.up);

            Debug.Log(
                $"[DrainHoleDBG] 絵 vs 判定 = {visualVsCast:F1}°  絵 vs 体 = {visualVsBody:F1}°"
                + $"  anchored={visualAnchoredToHand} reach={reach:F2} depth={depth:F2}", this);
        }
        tr.position = root + rot * Vector3.forward * (depth * 0.5f);

        // <b>X と Y は必ず同じ倍率にする。</b>
        // 回転を頂点段（スケールが掛かる前）でやる以上、X/Y が違うと
        // 回るたびに楕円が回って形が脈打つ ―― 剪断が見える。
        // 判定 Box は 2.0 × 1.8 と少し縦長だが、渦の絵は円でよい
        // （判定の形と見た目の形は別物、というのは元からの割り切り）。
        float mouthRadius = (currentBoxSize.x + currentBoxSize.y) * 0.5f * vortexVisualRadiusScale * _staminaVisualMul;

        Vector3 parentScale = anchor != null ? anchor.lossyScale : Vector3.one;
        tr.localScale = new Vector3(
            SafeDiv(mouthRadius, parentScale.x),
            SafeDiv(mouthRadius, parentScale.y),
            SafeDiv(depth, parentScale.z));

        TickBodyBend(root, rot, depth, mouthRadius);
        TickTipBite();

        float spinRadians = rollDegrees * Mathf.Deg2Rad;

        if (vortexMaterial != null)
        {
            // 回転はここで渡す。度→ラジアン。
            vortexMaterial.SetFloat(SpinId, spinRadians);
            vortexMaterial.SetFloat(SpinVelocityId, currentSpinRevolutionsPerSecond);

            // 畳まれている間は TickCollapse が _Open を書くので、ここでは触らない。
            if (collapseStartedUnscaled <= 0f)
                vortexMaterial.SetFloat(OpenId, currentOpen);
        }

        float alphaNow = vortexMaterial != null ? vortexMaterial.GetFloat(AlphaId) : 1f;

        // 口は触手と同じ値で動かす。別々に持つと、開き方と歪み方がずれて
        // 「2つの物が重なっている」に見える。
        SyncMouthDisc(currentOpen, spinRadians, alphaNow);

        // 光も同じ値から引く。渦だけ消えて光が残る、の逆も然り。
        TickCastLight(currentOpen, alphaNow);

        // 粒子も同じ値から引く。
        //
        // <b>粒子は渦の子ではない。</b>渦のメッシュの原点は「手と口の中点」なので、
        // 子にすると吸い込みの中心が口から手前へずれ、渦から離れた宙で破片が湧く。
        // 口の位置（mouth）と口の太さ（mouthRadius）をここから直接渡す ――
        // 判定に使っているのと同じ値なので、絵と当たりがずれようがない。
        //
        // currentOpen を渡すので、口が畳まれれば湧く量も一緒に 0 へ落ちる。
        // これが無いと、渦が消えたあとも同じ量で湧き続けて
        // 「何も無い場所から破片が出ている」になる。
        if (vortexParticles != null)
            vortexParticles.SetAnchor(mouth, rot, mouthRadius, currentOpen);

        // 円盤側のスケール補正は要らない。板は XY 平面（Z 方向に厚みが無い）なので、
        // 親の Z 倍率が幾つでも形は変わらない ―― 効くのは口の直径＝X/Y だけで、
        // そこは親と同じ倍率でよい。
    }

    static float SafeDiv(float value, float divisor) =>
        Mathf.Abs(divisor) < 1e-5f ? value : value / divisor;

    /// <summary>
    /// 渦の位置に点光源を置く。
    ///
    /// <b>光っている物が周りを照らさないのが、貼り付けた絵の一番の証拠。</b>
    /// メッシュの形をどれだけ作り込んでも、3m の発光体が床にも壁にも
    /// 自分の体にも何も落とさないなら、目はそれを「画面に重ねた絵」として扱う。
    /// 逆に言えば、床が紫に染まるだけで一気に世界の中の物になる。
    /// </summary>
    void SpawnCastLight()
    {
        if (!spawnCastLight || visualInstance == null)
            return;

        var go = new GameObject("DrainHoleLight");
        go.transform.SetParent(visualInstance.transform, worldPositionStays: false);
        go.transform.localPosition = Vector3.zero;

        castLight = go.AddComponent<Light>();
        castLight.type = LightType.Point;
        castLight.color = vortexRimColor;
        castLight.range = castLightRange;
        castLight.intensity = 0f;          // 開き具合に合わせて TickCastLight が上げる

        // 影は落とさない。渦は形が複雑なうえ毎フレーム回るので、
        // 影を落とすと格子状のノイズが床を走るだけで、重いわりに何も得しない。
        castLight.shadows = LightShadows.None;
    }

    /// <summary>
    /// 光の強さを渦の状態に合わせる。
    ///
    /// 開き具合に比例させたうえで、飲み込んだ瞬間だけ跳ね上げる ――
    /// 吸えたことが渦の絵ではなく<b>部屋の明るさ</b>で分かるようになる。
    /// 目は自分が見ている物より、周りが変わったことのほうを早く拾う。
    /// </summary>
    void TickCastLight(float open01, float alpha01)
    {
        if (castLight == null)
            return;

        // 飲んだ瞬間の跳ね上がり。spinBoost は 0.45 秒で 0 へ戻るので、
        // 光も同じ時定数で落ちる ―― 絵と光が同じ時計で動く。
        float flash = 1f;
        if (vortexImpactSpinBoost > 0.0001f)
            flash = Mathf.Lerp(1f, castLightAbsorbFlash, Mathf.Clamp01(spinBoost / vortexImpactSpinBoost));

        castLight.intensity = castLightIntensity * Mathf.Clamp01(open01) * Mathf.Clamp01(alpha01) * flash;
        castLight.range = castLightRange * Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(open01));
        castLight.color = Color.Lerp(vortexRimColor, vortexImpactColor, Mathf.Clamp01(flash - 1f));
    }

    // ─────────────────────────────────────────────
    // 口の円盤（歪みと喉）
    // ─────────────────────────────────────────────

    /// <summary>
    /// 触手の内側に円盤を1枚立てる。<b>渦の一番手前の面</b>に置く。
    ///
    /// 触手の子にしているので、位置・向き・大きさは渦に付いてくる。
    /// ただし奥行きは要らない（円盤なので Z は潰す）。
    /// </summary>
    void SpawnMouthDisc()
    {
        DestroyMouthDisc();

        if (!spawnMouthDisc || visualInstance == null || !EnsureMouthShader())
            return;

        mouthMesh = BuildQuadMesh();

        mouthInstance = new GameObject("DrainHoleMouth");
        mouthInstance.transform.SetParent(visualInstance.transform, worldPositionStays: false);

        // 触手の根元（手前）側の面に置く。奥に置くと触手に隠れる。
        // 単位箱の Z は -0.5（手前）〜+0.5（奥）なので、少しだけ手前寄り。
        mouthInstance.transform.localPosition = new Vector3(0f, 0f, -0.34f);
        mouthInstance.transform.localRotation = Quaternion.identity;
        mouthInstance.transform.localScale = Vector3.one;

        var filter = mouthInstance.AddComponent<MeshFilter>();
        filter.sharedMesh = mouthMesh;

        mouthMaterial = new Material(s_resolvedMouthShader) { name = "DrainHoleMouthMat" };
        mouthMaterial.SetColor(CoreColorId, vortexCoreColor);
        mouthMaterial.SetColor(RimColorId, vortexRimColor);
        mouthMaterial.SetFloat(GlowIntensityId, vortexGlowIntensity);
        mouthMaterial.SetFloat(RefractionId, mouthRefraction);
        mouthMaterial.SetFloat(SwirlId, mouthSwirl);
        mouthMaterial.SetFloat(ThroatDepthId, mouthThroatLayers);
        mouthMaterial.SetFloat(ThroatFallId, mouthThroatFalloff);
        mouthMaterial.SetFloat(MouthCoreRadiusId, mouthCoreRadius);
        mouthMaterial.SetFloat(OpenId, 0f);
        mouthMaterial.SetFloat(AlphaId, 1f);

        var renderer = mouthInstance.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = mouthMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    /// <summary>口の開き・回転・薄まりを渦本体と揃える。</summary>
    void SyncMouthDisc(float open01, float spinRadians, float alpha01)
    {
        if (mouthMaterial == null)
            return;

        mouthMaterial.SetFloat(OpenId, open01);
        mouthMaterial.SetFloat(SpinId, spinRadians);
        mouthMaterial.SetFloat(AlphaId, alpha01);
    }

    void DestroyMouthDisc()
    {
        if (mouthInstance != null)
            Destroy(mouthInstance);
        mouthInstance = null;

        if (mouthMaterial != null)
            Destroy(mouthMaterial);
        mouthMaterial = null;

        if (mouthMesh != null)
            Destroy(mouthMesh);
        mouthMesh = null;
    }

    /// <summary>単位箱に収まる 1×1 の板。円は塗り側（フラグメント）で切り抜く。</summary>
    static Mesh BuildQuadMesh()
    {
        var mesh = new Mesh { name = "DrainHoleMouthQuad" };
        mesh.SetVertices(new System.Collections.Generic.List<Vector3>
        {
            new(-0.5f, -0.5f, 0f), new(0.5f, -0.5f, 0f),
            new(-0.5f,  0.5f, 0f), new(0.5f,  0.5f, 0f),
        });
        mesh.SetUVs(0, new System.Collections.Generic.List<Vector2>
        {
            new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f),
        });
        mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    bool EnsureMouthShader()
    {
        if (s_resolvedMouthShader != null)
            return true;

        s_resolvedMouthShader = Shader.Find("DIMAZE/Combat/DrainHoleMouth");
        if (s_resolvedMouthShader != null)
            return true;

        Debug.LogWarning(
            $"[{nameof(PlayerDrainHoleSkill)}] {name}: シェーダー 'DIMAZE/Combat/DrainHoleMouth' が"
            + " 見つかりません。口の歪みと喉は出ません（触手だけになります）。", this);
        return false;
    }

    /// <summary>
    /// 渦を回す。手の中で育っている間から、還って消えるまで、<b>止まらない</b>。
    ///
    /// 速さを段階で分けているのは、回転がそのまま「今どれだけ食える状態か」の
    /// 目盛りになるため。溜め中はまだ遅く、開いたら本気で回り、
    /// 飲み込んだ瞬間だけ跳ね上がって、還るときに落ちていく。
    /// 一定で回すと、絵は動いているのに状態が何も伝わらない。
    /// </summary>
    /// <param name="speedScale">その局面での倍率。1 が展開中の基準。</param>
    void TickVisualSpin(float speedScale)
    {
        float dt = GameplayWorldPause.DeltaTime;

        // 飲み込みの勢いは 0.45 秒かけて基準へ戻る。
        // 即座に戻すと跳ねたことに気づけず、長く残すと常に速い渦になる。
        if (spinBoost > 0f)
            spinBoost = Mathf.MoveTowards(spinBoost, 0f, dt * Mathf.Max(0.01f, vortexImpactSpinBoost) / 0.45f);

        // 角速度のゆらぎ。等速で回り続ける物は自然界に無いので、
        // 完全な等速はそれだけで機械に見える。
        // Sin を2枚重ねて周期をずらす ―― 1枚だと揺れ方が読めて、それも機械になる。
        float wobble = 1f;
        if (vortexSpinWobble > 0.0001f)
        {
            float w = Time.unscaledTime * Mathf.PI * 2f * vortexSpinWobbleHz;
            float n = Mathf.Sin(w) * 0.6f + Mathf.Sin(w * 1.73f + 1.1f) * 0.4f;
            wobble = 1f + n * vortexSpinWobble;
        }

        currentSpinRevolutionsPerSecond = (vortexSpinSpeed + spinBoost) * speedScale * wobble;
        visualSpinDegrees += currentSpinRevolutionsPerSecond * 360f * dt;

        // 角度を溜め込むと、長く維持したとき float の刻みが粗くなって回転がカクつく。
        if (visualSpinDegrees > 360f || visualSpinDegrees < -360f)
            visualSpinDegrees = Mathf.Repeat(visualSpinDegrees, 360f);
    }

    // ─────────────────────────────────────────────
    // 戻り ―― 出したものが手元へ還る
    // ─────────────────────────────────────────────

    /// <summary>
    /// 消すのではなく還す。
    ///
    /// 判定はここに来る前に閉じているので、この尺は完全に見た目だけ。
    /// それでも要るのは、<b>消えるものは道具、還るものは生き物</b>だから。
    /// 出したものが手へ縮んで戻り、腕へ巻き直るところまでが1つの動きになる。
    /// </summary>
    void BeginVisualReturn()
    {
        returningToHand = false;

        if (vortexParticles != null)
            vortexParticles.StopEmitting();

        // 尺が無い、そもそも何も出ていない、コンポーネントが止まっている ――
        // どれも「還る」を見せられないので、従来どおり即座に消す。
        if (visualInstance == null || returnSecondsUnscaled <= 0.001f || !isActiveAndEnabled)
        {
            DestroyVisual();
            return;
        }

        returningToHand = true;
        returnStartedUnscaled = Time.unscaledTime;
        returnFromCenter = currentBoxCenter;
        returnFromSize = currentBoxSize;
        returnFromOpen = currentOpen;
        returnFromRoll = collapseRollDegrees;
        returnFromRoot = visualFrozenRoot;
    }

    void TickVisualReturn()
    {
        if (visualInstance == null)
        {
            returningToHand = false;
            return;
        }

        float t = Mathf.Clamp01(
            (Time.unscaledTime - returnStartedUnscaled) / Mathf.Max(0.02f, returnSecondsUnscaled));

        if (t >= 1f)
        {
            returningToHand = false;
            DestroyVisual();
            return;
        }

        float k = Mathf.SmoothStep(0f, 1f, t);

        currentBoxCenter = Vector3.Lerp(returnFromCenter, ResolveHandWorldPosition(), k);
        currentBoxSize = Vector3.Lerp(returnFromSize, startSize * ChargeBirthScale, k);
        currentOpen = returnFromOpen * (1f - k);

        // 手から切り離してあるなら、根元も一緒に手へ引き寄せる。
        // ここで親子を繋ぎ直すと根元が1フレームで飛ぶので、位置だけ寄せる。
        if (!visualAnchoredToHand)
            visualFrozenRoot = Vector3.Lerp(returnFromRoot, ResolveHandWorldPosition(), k);

        // 戻りながらも<b>同じ向きに</b>巻き続ける。逆に回すと「ほどけた」に見えて、
        // 飲み込んだものを持ち帰っている感じが消える。
        collapseRollDegrees = returnFromRoll + 200f * k;

        // 還りながら回転が落ちていく。急に止めると「電源が切れた」に見える。
        TickVisualSpin(1f - k);

        if (vortexMaterial != null)
        {
            vortexMaterial.SetFloat(OpenId, currentOpen);

            // 散るのは手に入る直前だけ。早くから薄めると「途中で消えた」になる。
            vortexMaterial.SetFloat(
                AlphaId, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 1f, t)));
        }

        SyncVisual();
    }

    void DestroyVisual()
    {
        returningToHand = false;

        // 次のキャストは必ず手の中から始まる。切り離した状態を持ち越さない。
        visualAnchoredToHand = true;

        // 口の円盤も渦の子だが、材質とメッシュは自前なので明示的に片付ける。
        DestroyMouthDisc();

        // 光は渦の子なので一緒に消える。参照だけ落とす。
        castLight = null;

        // <b>粒子は渦の子ではないので、自分で片付ける。</b>
        // ただし即 Destroy はしない ―― 落ちている途中の破片が空中で途切れて
        // 「飲まれた」ではなく「描画が切れた」に見える。
        // 湧きだけ止めて、最後の一粒が落ちきったら自分で畳んでもらう。
        if (vortexParticles != null)
            vortexParticles.StopAndFadeOut();
        vortexParticles = null;

        if (visualInstance != null)
            Destroy(visualInstance);
        visualInstance = null;

        if (vortexMaterial != null)
            Destroy(vortexMaterial);
        vortexMaterial = null;

        if (vortexMesh != null)
            Destroy(vortexMesh);
        vortexMesh = null;
    }

    /// <summary>竜巻（Tornado）のシェーダー。</summary>
    bool EnsureTornadoShader()
    {
        if (s_resolvedVortexShader != null)
            return true;

        if (vortexShader != null)
        {
            s_resolvedVortexShader = vortexShader;
            return true;
        }

        s_resolvedVortexShader = Shader.Find("DIMAZE/Combat/DrainHoleTornado");
        if (s_resolvedVortexShader != null)
            return true;

        Debug.LogError(
            $"[{nameof(PlayerDrainHoleSkill)}] {name}: シェーダー 'DIMAZE/Combat/DrainHoleTornado' が"
            + " 見つかりません。S_DrainHoleTornado.shader が Assets 内にあるか、"
            + " Vortex Shader に直接割り当ててください。",
            this);
        return false;
    }

    /// <summary>
    /// 腕に巻きつく触手のシェーダー（管を描くほう）。
    /// 渦が漏斗になっても、腕のは今までどおり管なので別に解決する。
    /// </summary>
    bool EnsureTentacleShader()
    {
        if (s_resolvedTentacleShader != null)
            return true;

        s_resolvedTentacleShader = Shader.Find("DIMAZE/Combat/DrainHole");
        if (s_resolvedTentacleShader != null)
            return true;

        Debug.LogWarning(
            $"[{nameof(PlayerDrainHoleSkill)}] {name}: シェーダー 'DIMAZE/Combat/DrainHole' が"
            + " 見つかりません。腕の触手は出ません。", this);
        return false;
    }
}
