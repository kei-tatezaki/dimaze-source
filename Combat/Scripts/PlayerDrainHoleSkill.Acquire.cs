using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>スペルイーター（PlayerDrainHoleSkill）の「技の取得」部分: 取得演出用の渦（パペット）・待機中に腕へ巻きつく触手・拾った渦が腕へ巻きつく演出。フィールドと Unity のイベントは PlayerDrainHoleSkill.cs。</summary>
public sealed partial class PlayerDrainHoleSkill
{
    /// <summary>いつもの渦と同じ見た目の渦を、演出用に 1 つ出す。作れなければ false。</summary>
    public bool BeginPuppetVortex()
    {
        EndPuppetVortex();

        bool tornado = vortexShape == VortexShape.Tornado;
        if (tornado)
        {
            if (!EnsureTornadoShader())
                return false;
            puppetMesh = DrainHoleTornadoMesh.Create(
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
                return false;
            puppetMesh = DrainHoleMesh.Create(
                vortexTentacles, vortexSegments, vortexTurns,
                vortexInnerRadius, vortexStrokeWidth, 1f,
                seed: 20260903, sides: vortexTubeSides,
                curl: vortexCurl, curlStart: vortexCurlStart,
                widthRootScale: vortexWidthRootScale, widthPeakAt: vortexWidthPeakAt);
        }

        puppetInstance = new GameObject("DrainHole_Ritual");
        puppetInstance.AddComponent<MeshFilter>().sharedMesh = puppetMesh;
        puppetMaterial = tornado
            ? CreateTornadoMaterial("DrainHoleRitualMat")
            : CreateTentacleMaterial("DrainHoleRitualMat");
        var renderer = puppetInstance.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = puppetMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(puppetInstance, this);

        if (spawnMouthDisc && EnsureMouthShader())
        {
            puppetMouthMesh = BuildQuadMesh();
            puppetMouth = new GameObject("DrainHoleMouth");
            puppetMouth.transform.SetParent(puppetInstance.transform, worldPositionStays: false);
            puppetMouth.transform.localPosition = new Vector3(0f, 0f, -0.34f);
            puppetMouth.transform.localRotation = Quaternion.identity;
            puppetMouth.transform.localScale = Vector3.one;
            puppetMouth.AddComponent<MeshFilter>().sharedMesh = puppetMouthMesh;
            puppetMouthMaterial = new Material(s_resolvedMouthShader) { name = "DrainHoleRitualMouthMat" };
            puppetMouthMaterial.SetColor(CoreColorId, vortexCoreColor);
            puppetMouthMaterial.SetColor(RimColorId, vortexRimColor);
            puppetMouthMaterial.SetFloat(GlowIntensityId, vortexGlowIntensity);
            puppetMouthMaterial.SetFloat(RefractionId, mouthRefraction);
            puppetMouthMaterial.SetFloat(SwirlId, mouthSwirl);
            puppetMouthMaterial.SetFloat(ThroatDepthId, mouthThroatLayers);
            puppetMouthMaterial.SetFloat(ThroatFallId, mouthThroatFalloff);
            puppetMouthMaterial.SetFloat(MouthCoreRadiusId, mouthCoreRadius);
            puppetMouthMaterial.SetFloat(OpenId, 0f);
            puppetMouthMaterial.SetFloat(AlphaId, 1f);
            var mr = puppetMouth.AddComponent<MeshRenderer>();
            mr.sharedMaterial = puppetMouthMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        if (spawnCastLight)
        {
            var go = new GameObject("DrainHoleLight");
            go.transform.SetParent(puppetInstance.transform, worldPositionStays: false);
            puppetLight = go.AddComponent<Light>();
            puppetLight.type = LightType.Point;
            puppetLight.color = vortexRimColor;
            puppetLight.range = castLightRange;
            puppetLight.intensity = 0f;
            puppetLight.shadows = LightShadows.None;
        }

        puppetSpinDegrees = 0f;
        puppetSpinBoost = 0f;
        return true;
    }

    /// <summary>
    /// 演出用の渦を置く。<paramref name="root"/> = 根元（手）、<paramref name="forward"/> = 口の向き。
    /// <paramref name="size01"/> は、いつもの渦を開ききった大きさ（End Size）を 1 とした倍率。
    /// 時間は実時間（演出中は世界の時間を止めているため）。
    /// </summary>
    public void SetPuppetVortex(Vector3 root, Vector3 forward, float size01, float open01, float alpha01 = 1f, float reach = 0f)
    {
        if (puppetInstance == null)
            return;

        float dt = GameplayWorldPause.DeltaTime;
        if (puppetSpinBoost > 0f)
            puppetSpinBoost = Mathf.MoveTowards(puppetSpinBoost, 0f, dt * Mathf.Max(0.01f, vortexImpactSpinBoost) / 0.45f);
        float rps = (vortexSpinSpeed + puppetSpinBoost) * Mathf.Lerp(0.4f, 1f, Mathf.Clamp01(open01));
        puppetSpinDegrees = Mathf.Repeat(puppetSpinDegrees + rps * 360f * dt, 360f);

        Vector3 f = forward.sqrMagnitude > 1e-6f ? forward.normalized : transform.forward;
        Quaternion rot = Quaternion.LookRotation(f, Mathf.Abs(Vector3.Dot(f, Vector3.up)) > 0.95f ? transform.forward : Vector3.up);
        float s = Mathf.Max(0.02f, size01);
        float mouthRadius = (endSize.x + endSize.y) * 0.5f * s * vortexVisualRadiusScale * _staminaVisualMul;
        // いつもの V と同じく、口が手から前へ押し出されたぶん漏斗が伸びる（reach = 手から口まで）
        float depth = Mathf.Max(endSize.z * Mathf.Max(1f, vortexVisualDepthScale) * s, reach);
        puppetMouthWorld = root + f * depth;

        Transform tr = puppetInstance.transform;
        tr.SetPositionAndRotation(root + f * (depth * 0.5f), rot);
        tr.localScale = new Vector3(mouthRadius, mouthRadius, depth);

        float spin = puppetSpinDegrees * Mathf.Deg2Rad;
        float open = Mathf.Clamp01(open01);
        float alpha = Mathf.Clamp01(alpha01);
        puppetMaterial.SetFloat(SpinId, spin);
        puppetMaterial.SetFloat(SpinVelocityId, rps);
        puppetMaterial.SetFloat(OpenId, open);
        puppetMaterial.SetFloat(AlphaId, alpha);
        if (puppetMouthMaterial != null)
        {
            puppetMouthMaterial.SetFloat(OpenId, open);
            puppetMouthMaterial.SetFloat(SpinId, spin);
            puppetMouthMaterial.SetFloat(AlphaId, alpha);
        }

        if (puppetLight != null)
        {
            float flash = vortexImpactSpinBoost > 0.0001f
                ? Mathf.Lerp(1f, castLightAbsorbFlash, Mathf.Clamp01(puppetSpinBoost / vortexImpactSpinBoost))
                : 1f;
            puppetLight.intensity = castLightIntensity * open * alpha * flash;
            puppetLight.range = castLightRange * Mathf.Lerp(0.5f, 1f, open);
        }

        TickPuppetLoop(open * alpha);
    }

    /// <summary>何かを飲み込んだ。いつもの渦と同じく、回転と光が一瞬跳ねる。</summary>
    public void PuppetVortexGulp()
    {
        SpellEaten?.Invoke(new Color(1f, 0.42f, 0.40f, 1f));   // 取得演出で食べる回復の妖精（赤い光。DrainFairy.Red）
        puppetSpinBoost = vortexImpactSpinBoost;
        puppetInhale = 0f;
        if (!puppetPlaysVortexSfx || !playCastSfx)
            return;
        // いつもの V で飲み込んだときと同じ 3 層（頭の一撃・吸収音・重低音）を、口の位置で同じフレームに
        Vector3 at = PuppetVortexMouth;
        if (absorbSnap)
            SkillCastSfx.PlayAbsorbSnap(at, AbsorbSnapVolumeScaled, absorbSnapPitch, ResolveAbsorbSnapClip());
        SkillCastSfx.PlayAbsorb(at, AbsorbVolumeScaled, absorbClipOverride);
        if (absorbSubBass)
            SkillCastSfx.PlayAbsorbSub(at, AbsorbSubVolumeScaled, absorbSubClipOverride);
        puppetLoopDuckRising = true;
    }

    /// <summary>演出用の渦: 何かを引き込み始めた。<paramref name="seconds"/> かけてループが強く・高くなっていき、飲み込み（Gulp）で抜ける。</summary>
    public void PuppetVortexInhale(float seconds)
    {
        puppetInhaleSeconds = Mathf.Max(0.05f, seconds);
        puppetInhale = 0.0001f;
    }

    /// <summary>演出用の渦: 閉じて手に収まった「2 拍目」の音（いつもの V の、口が閉じたあとの音）。</summary>
    public void PuppetPlayArrival()
    {
        if (puppetPlaysVortexSfx && puppetPlaysArrival && playCastSfx)
            SkillCastSfx.PlayAbsorbArrival(ResolveHandWorldPosition(), AbsorbArrivalVolumeScaled, absorbArrivalPitch, absorbArrivalClipOverride);
    }

    void TickPuppetLoop(float open01)
    {
        if (!puppetPlaysVortexSfx || !playCastSfx || sustainLoopClip == null)
            return;
        if (puppetLoopSource == null)
        {
            if (open01 <= 0.01f)
                return;
            var go = new GameObject("DrainHoleRitualLoop") { hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy };
            puppetLoopSource = go.AddComponent<AudioSource>();
            puppetLoopSource.playOnAwake = false;
            puppetLoopSource.loop = true;
            puppetLoopSource.spatialBlend = puppetLoopSpatialBlend;
            puppetLoopSource.rolloffMode = AudioRolloffMode.Logarithmic;
            puppetLoopSource.minDistance = GameSfx.DefaultMinDistance;
            puppetLoopSource.maxDistance = GameSfx.DefaultMaxDistance;
            GameSfx.Route(puppetLoopSource, GameSfxBus.NoDuck);
            puppetLoopSource.clip = sustainLoopClip;
            puppetLoopSource.volume = 0f;
            puppetLoopSource.Play();
        }
        float udt = Time.unscaledDeltaTime;
        if (puppetInhale > 0f)
            puppetInhale = Mathf.Min(1f, puppetInhale + udt / puppetInhaleSeconds);
        if (puppetLoopDuckRising)
        {
            puppetLoopDuck = Mathf.MoveTowards(puppetLoopDuck, 1f, udt / Mathf.Max(0.001f, sustainLoopDuckAttackSeconds));
            if (puppetLoopDuck >= 1f) puppetLoopDuckRising = false;
        }
        else
            puppetLoopDuck = Mathf.MoveTowards(puppetLoopDuck, 0f, udt / Mathf.Max(0.01f, sustainLoopDuckReleaseSeconds));
        float duck = Mathf.Lerp(1f, Mathf.Clamp01(sustainLoopAbsorbDuck), puppetLoopDuck);
        float inh = puppetInhale * puppetInhale;
        puppetLoopSource.transform.position = PuppetVortexCenter;
        puppetLoopSource.volume = Mathf.Clamp01(open01 * sustainLoopVolume * puppetLoopVolumeScale * Mathf.Max(0f, skillVolumeMultiplier) * (1f + 0.35f * inh) * duck);
        puppetLoopSource.pitch = 1f + puppetSpinBoost * sustainLoopPitchPerSpin + puppetInhalePitch * inh;
    }

    void DestroyPuppetLoop()
    {
        if (puppetLoopSource != null) Destroy(puppetLoopSource.gameObject);
        puppetLoopSource = null;
        puppetLoopDuck = 0f; puppetInhale = 0f; puppetLoopDuckRising = false;
    }

    /// <summary>演出用の渦: いつもの V の溜めの音（判定・魔力には触らない）。</summary>
    public void PuppetPlayCharge()
    {
        if (playCastSfx)
            SkillCastSfx.PlayCharge(ResolveHandWorldPosition(), ChargeVolumeScaled, chargeClipOverride);
    }

    /// <summary>演出用の渦: いつもの V の発動の音。</summary>
    public void PuppetPlayRelease()
    {
        if (playCastSfx)
            SkillCastSfx.PlayRelease(ResolveHandWorldPosition(), ReleaseVolumeScaled, releaseClipOverride);
    }

    public void EndPuppetVortex()
    {
        DestroyPuppetLoop();
        if (puppetInstance != null) Destroy(puppetInstance);
        if (puppetMaterial != null) Destroy(puppetMaterial);
        if (puppetMouthMaterial != null) Destroy(puppetMouthMaterial);
        if (puppetMesh != null) Destroy(puppetMesh);
        if (puppetMouthMesh != null) Destroy(puppetMouthMesh);
        puppetInstance = null;
        puppetMouth = null;
        puppetMaterial = null;
        puppetMouthMaterial = null;
        puppetMesh = null;
        puppetMouthMesh = null;
        puppetLight = null;
    }

    /// <summary>
    /// 腕の触手を用意して、流れ落ちる量を毎フレーム決める。
    ///
    /// <b>展開量は溜めが直接引く。</b>押した瞬間から溜めきるまでの進みが
    /// そのまま 0→1 になるので、腕の触手が消えていく速さと
    /// 手の中で渦が育つ速さが必ず一致する ―― 二つの時計を別々に持つと、
    /// 腕が空になったのに手には何も無い、という間ができる。
    ///
    /// 戻すときだけ独立した尺（<see cref="coilReturnSecondsUnscaled"/>）で戻す。
    /// 溜めと違って、戻りには「どこまで進んだか」の基準が無いため。
    /// </summary>
    void TickArmCoil()
    {
        // 取得演出中は、まだ拾い終わっていなくても持つ。
        // 「拾い終わってから生やす」だと、渦が胸に入った<b>後</b>で腕に触手が現れる
        // ―― 入った物と生えた物が別々に見えて、繋がらない。
        if (!spawnArmCoil || (!IsGranted && !acquireCoilRequested))
        {
            DestroyArmCoil();
            return;
        }

        // 骨格が作り直された（層移動・リスポーン・演出用の差し替え）なら、
        // 古い骨を握ったままの触手は捨てて生やし直す。
        // 放っておくと、消えた骨格の最後の姿勢のまま空中に貼り付く。
        if (armCoilInstance != null && !armCoilInstance.IsSkeletonAlive())
        {
            Log("腕の触手が古い骨格を握っていたので作り直す。");
            DestroyArmCoil();
            armCoilFailed = false;
        }

        if (armCoilInstance == null && !EnsureArmCoil())
            return;

        // 取得演出中は巻き付きが _Trim を握る。展開量の計算は挟まない。
        if (acquireCoilRequested)
        {
            if (!acquireCoilStarted)
            {
                armCoilInstance.BeginAcquireWrap(acquireCoilPeakGlow);
                acquireCoilStarted = true;
            }
            armCoilInstance.wrapGlowScale = acquireCoilGlowScale;

            armCoilInstance.SetAcquireWrap01(acquireCoilWrap01);
            coilDeploy01 = 0f;
            return;
        }

        float target;
        if (charging)
        {
            // 溜めきる時刻（releaseAt01）で腕が空になるよう割る。
            float releaseAt = Mathf.Max(0.05f, Mathf.Clamp01(releaseAt01));
            target = Mathf.Clamp01(ChargeProgress01 / releaseAt);
        }
        else if (castActive)
        {
            target = 1f;
        }
        else
        {
            target = 0f;
        }

        if (target >= coilDeploy01)
        {
            coilDeploy01 = target;
        }
        else
        {
            coilDeploy01 = Mathf.MoveTowards(
                coilDeploy01, target,
                Time.unscaledDeltaTime / Mathf.Max(0.05f, coilReturnSecondsUnscaled));
        }

        armCoilInstance.SetDeploy01(coilDeploy01);
    }

    // ─────────────────────────────────────────────
    // 取得演出 ―― 拾った渦が腕へ巻きつくところを見せる
    // ─────────────────────────────────────────────

    /// <summary>
    /// 巻き付きを始める。<b>拾い終わる前に呼ぶ。</b>
    ///
    /// 呼んだ時点では何も見えない（触手は全部 <c>_Trim</c> で消えている）。
    /// 進みは <see cref="SetAcquireCoilWrap01"/> を毎フレーム呼んで外から動かす ――
    /// 渦が手から胸へ潜っていく動きと<b>同じ時計</b>で引くことで、
    /// 渦が通った跡に触手が残ったように見える。二つの時計を持たせると必ずずれる。
    ///
    /// 触手はボーンが立ち上がるまで生えないことがあるので、ここでは
    /// 生成を待たず要求だけ立てる（<see cref="TickArmCoil"/> が拾う）。
    /// </summary>
    /// <summary>巻き上がる間の明るさの倍率（取得演出 v9: 太い触手から入れ替わる間は 0.45。1 だと先端が白く飛んだ）。</summary>
    public void SetAcquireCoilGlowScale(float scale)
    {
        acquireCoilGlowScale = Mathf.Max(0f, scale);
        if (armCoilInstance != null) armCoilInstance.wrapGlowScale = acquireCoilGlowScale;
    }

    public void BeginAcquireCoilWrap(float peakGlowScale = 3.2f)
    {
        if (!spawnArmCoil)
            return;
        acquireCoilGlowScale = 1f;

        acquireCoilRequested = true;
        acquireCoilStarted = false;
        acquireCoilPeakGlow = Mathf.Max(1f, peakGlowScale);
        acquireCoilWrap01 = 0f;
    }

    /// <summary>巻き上がった量。0 = 手にも何も無い / 1 = 胸まで届いた。</summary>
    public void SetAcquireCoilWrap01(float wrap01)
    {
        acquireCoilWrap01 = Mathf.Clamp01(wrap01);

        if (acquireCoilRequested && acquireCoilStarted && armCoilInstance != null)
            armCoilInstance.SetAcquireWrap01(acquireCoilWrap01);
    }

    /// <summary>
    /// 胸へ届いた。ここで発光が一度跳ねて、待機の暗さへ落ちていく。
    /// 落ち着き切るまでは触手側が <c>_Trim</c> を握ったままなので、
    /// 展開量の計算に戻しても喧嘩しない。
    /// </summary>
    public void FinishAcquireCoilWrap(float settleSecondsUnscaled)
    {
        if (armCoilInstance != null && acquireCoilStarted)
        {
            armCoilInstance.SetAcquireWrap01(1f);
            armCoilInstance.FinishAcquireWrap(settleSecondsUnscaled);
        }
        else if (acquireCoilRequested)
        {
            // <b>黙って何も出さない、が一番たちが悪い。</b>
            // 巻き付きは取得演出の本体なので、出せなかったなら理由が要る
            // ―― 「演出が地味だ」と「演出が動いていない」を切り分けられないと、
            // 見た目の調整をいくらやっても永遠に届かない。
            Debug.LogWarning(
                $"[{nameof(PlayerDrainHoleSkill)}] 取得演出の巻き付きが一度も出ませんでした。"
                + $" spawnArmCoil={spawnArmCoil} armCoilFailed={armCoilFailed}"
                + $" 触手={(armCoilInstance == null ? "未生成" : "生成済み")}"
                + $" 手ボーン='{ResolveHandBoneForCoil()?.name ?? "null"}'"
                + $" animator={(animator == null ? "null" : animator.isActiveAndEnabled.ToString())}",
                this);
        }

        acquireCoilRequested = false;
        acquireCoilStarted = false;
        acquireCoilWrap01 = 1f;
        coilDeploy01 = 0f;
    }

    /// <summary>
    /// 腕の触手の設定を、コード側の既定値へ戻す。
    ///
    /// <b>これが要る理由。</b>
    /// <c>armCoil</c> は構造体の SerializeField なので、一度プレハブへ保存されると
    /// C# 側の初期化子（<see cref="DrainHoleArmCoil.Settings.Default"/>）を書き換えても
    /// <b>保存済みの値が勝つ</b>。コードでは新しい値に見えるのに、ゲームでは
    /// 昔の値のまま ―― という、一番気づきにくい食い違いが起きる。
    /// 形を code 側で調整したあとは、ここから一度戻すこと。
    /// </summary>
    [ContextMenu("腕の触手の設定を既定値に戻す")]
    void ResetArmCoilSettings()
    {
        armCoil = DrainHoleArmCoil.Settings.Default;

        // 再生中なら、その場で組み直して結果を見せる。
        if (Application.isPlaying)
        {
            DestroyArmCoil();
            armCoilFailed = false;
        }

        Debug.Log($"[{nameof(PlayerDrainHoleSkill)}] 腕の触手の設定を既定値に戻した。"
            + " プレハブなら忘れずに保存すること。", this);
    }

    /// <summary>
    /// 取得演出だけで使う、太くて本数の多い触手を別に生やす（2026-10-18 本人「もっとまとわりつく感じ」）。
    /// いつもの触手と同じ材質。持ち主（演出）が消すこと。
    /// </summary>
    public DrainHoleArmCoil SpawnRitualCoil(DrainHoleArmCoil.Settings s, Transform tipBone = null)
    {
        Transform handBone = tipBone != null ? tipBone : ResolveHandBoneForCoil();
        if (handBone == null || !EnsureTentacleShader())
            return null;
        Material template = CreateTentacleMaterial("DrainHoleRitualCoilTemplate");
        template.SetFloat(SoftFadeId, coilSoftIntersection);
        DrainHoleArmCoil coil = DrainHoleArmCoil.Attach(transform, handBone, template, s);
        Destroy(template);
        return coil;
    }

    bool EnsureArmCoil()
    {
        if (armCoilFailed)
            return false;

        Transform handBone = ResolveHandBoneForCoil();
        if (handBone == null || !EnsureTentacleShader())
        {
            armCoilFailed = true;
            return false;
        }

        // <b>体が立ち上がりきる前に生やさない。</b>
        //
        // 触手は「生えた瞬間のボーン位置」をワールド座標で焼き込み、
        // その姿勢をバインドポーズにする。だから Animator がまだ回っていない
        // （＝ボーンが原点付近のバインドポーズのまま）タイミングで作ると、
        // 体とは無関係な場所に骨格を焼いた触手ができあがる ――
        // これが演出中に空中へ浮いていた原因。
        //
        // ここは<b>諦めずに待つ</b>（armCoilFailed を立てない）。
        // 条件が揃った次のフレームに生やせばいいだけなので。
        if (animator == null || !animator.isActiveAndEnabled || !animator.gameObject.activeInHierarchy)
            return false;

        if (!handBone.gameObject.activeInHierarchy)
            return false;

        // 既存の Player プレハブには armCoil の保存値が無いので、初期化子の既定値が入る。
        // ただし Unity が構造体を丸ごと 0 で埋めてくる経路もあり、そうなると
        // 本数 0・太さ 0 で「作れたのに何も見えない」という一番分かりにくい壊れ方をする。
        // 数値が潰れていたら既定へ戻す。
        if (armCoil.strands <= 0 || armCoil.strokeWidth <= 0.0001f || armCoil.chainDepth <= 0)
        {
            armCoil = DrainHoleArmCoil.Settings.Default;
            Log("腕の触手の設定が空だったので既定値を入れた。");
        }

        // Attach が複製して持つので、こちらの控えはすぐ捨てる。
        Material template = CreateTentacleMaterial("DrainHoleArmCoilTemplate");

        // 腕の触手は体に密着しているので、交差の柔らかさは渦よりずっと小さくする。
        // 渦と同じ値を入れると「常に体に近い＝常に薄い」で消えてしまう。
        template.SetFloat(SoftFadeId, coilSoftIntersection);
        armCoilInstance = DrainHoleArmCoil.Attach(transform, handBone, template, armCoil);
        Destroy(template);

        if (armCoilInstance == null)
        {
            armCoilFailed = true;
            return false;
        }

        coilDeploy01 = 0f;
        Log($"腕の触手を生やした（根元 '{handBone.name}' から胸へ）。");
        return true;
    }

    /// <summary>
    /// 触手の根元になる手の<b>ボーン</b>を返す。
    ///
    /// <see cref="handTransform"/> は VfxAnchor / LeftHandPosition のような
    /// 手の子の空オブジェクトであることが多い。そこから親を数えると
    /// 1 段ぶんずれて、胸まで届かず肩で止まる。必ずボーンまで遡る。
    /// </summary>
    Transform ResolveHandBoneForCoil()
    {
        for (Transform t = handTransform; t != null; t = t.parent)
        {
            if (t.name == "hand.L" || t.name == "hand.R")
                return t;
        }

        return handTransform;
    }

    void DestroyArmCoil()
    {
        if (armCoilInstance == null)
            return;

        Destroy(armCoilInstance.gameObject);
        armCoilInstance = null;
        coilDeploy01 = 0f;

        // 要求そのものは残す。骨格の差し替えで一度捨てられただけなら、
        // 生え直した触手で巻き付きの続きをやらせたい。
        acquireCoilStarted = false;
    }
}
