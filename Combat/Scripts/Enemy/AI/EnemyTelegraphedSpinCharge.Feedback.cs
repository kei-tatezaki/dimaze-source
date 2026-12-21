using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>突進（EnemyTelegraphedSpinCharge）の「手応え」部分: 発進と着地・壁激突の反応と気絶ポーズ・カメラの揺れ・残像・回転音と溜め音。フィールドと Unity のイベントは EnemyTelegraphedSpinCharge.cs。</summary>
public partial class EnemyTelegraphedSpinCharge
{
    /// <summary>
    /// 突進が発射された瞬間のカメラ。
    ///
    /// 「自分に向かって撃ち出された」ときだけ鳴らす。3つの条件を全部満たす必要がある。
    ///   1. 近い          … 遠くの敵の突進は画面に関係ない
    ///   2. こっちを向いている … 明後日の方向へ走った敵に画面を揺らされる筋合いはない
    ///   3. 直前に鳴っていない … カメラは1つなので、揺らす権利も敵全体で1つ
    ///
    /// 3 が無いと、敵が増えたときに鳴る回数が増えて「常に揺れている」状態になり、
    /// 一撃ぶんの意味が消える。
    /// </summary>
    void TryPlayLaunchCameraFeedback()
    {
        if (!cameraFeedback)
            return;

        Transform player = ResolvePlayerTransform();

        float near01 = ResolveCameraProximity01(player);
        if (near01 <= 0f)
            return;

        if (!IsDashAimedAt(player))
            return;

        if (Time.unscaledTime - _lastCameraFeedbackTimeUnscaled < cameraFeedbackCooldownSeconds)
            return;

        _lastCameraFeedbackTimeUnscaled = Time.unscaledTime;

        GameplayCameraShake.Impulse(
            launchShakeAmplitude * near01,
            launchShakeSeconds,
            30f,
            launchShakeRotationDegrees * near01);

        // 突進の向きへカメラを引っぱる。「こっちへ来る」が方向として読める。
        GameplayCameraShake.Kick(_dashDir, launchCameraKickDistance * near01, launchShakeSeconds);
    }

    /// <summary>
    /// プレイヤーからの近さ（1 = 密着、0 = 演出しない距離）。
    ///
    /// 遠くの敵が溜めるたびに画面が揺れると、何が自分に向いているのか分からなくなる。
    /// 「自分に来ているものだけが画面を揺らす」ようにするための減衰。
    /// </summary>
    float ResolveCameraProximity01(Transform player)
    {
        if (player == null)
            return 0f;

        float dist = PlanarDistance(player.position);
        if (dist >= cameraFeedbackFarDistance)
            return 0f;

        if (dist <= cameraFeedbackNearDistance)
            return 1f;

        float span = Mathf.Max(0.01f, cameraFeedbackFarDistance - cameraFeedbackNearDistance);
        return 1f - Mathf.Clamp01((dist - cameraFeedbackNearDistance) / span);
    }

    /// <summary>
    /// 突進を撃ち終えた瞬間の着地。姿勢と VFX だけで、当たり判定は<b>作らない</b>。
    ///
    /// <para>
    /// 呼ぶのは硬直に入る直前の1回だけ。突進が止まったことを伝えるのが役目で、
    /// これが無いと走り抜けたあと棒立ちに戻り、いま反撃していい時間なのかが読めない。
    /// </para>
    /// </summary>
    void PlayLandingImpact()
    {
        if (!string.IsNullOrEmpty(impactStateName) && chargeAnimator != null
            && chargeAnimator.isActiveAndEnabled && chargeAnimator.runtimeAnimatorController != null)
        {
            int hash = Animator.StringToHash(impactStateName);
            if (chargeAnimator.HasState(0, hash))
            {
                // 溜めのスクラブで speed=0 のまま来ることがある。戻さないと着地で固まる。
                chargeAnimator.speed = 1f;
                chargeAnimator.CrossFadeInFixedTime(hash, Mathf.Max(0.01f, impactCrossFadeSeconds), 0);
            }
            else if (logChargeDiagnostics)
            {
                Debug.LogWarning(
                    "[EnemyTelegraphedSpinCharge] 着地ステート \"" + impactStateName
                    + "\" が Animator に無いので姿勢は変えない。", this);
            }
        }

        if (landingVfxPrefab == null)
            return;

        Vector3 pos = transform.position + Vector3.up * landingVfxYOffset;
        GameObject fx = VfxPrefabUtility.Instantiate(landingVfxPrefab, pos, Quaternion.identity);
        if (fx == null)
            return;

        fx.transform.localScale = Vector3.one * Mathf.Max(0.01f, landingVfxScale);
        Destroy(fx, Mathf.Max(0.1f, landingVfxLifetimeSeconds));
    }

    void SpawnWallHitVfx(Vector3 hitPoint, Vector3 hitNormal)
    {
        if (wallHitVfxPrefab == null)
            return;

        Vector3 pos = hitPoint;
        if (pos.sqrMagnitude < 1e-6f)
            pos = transform.position + Vector3.up * 0.6f;
        else
            pos += hitNormal.normalized * 0.08f;

        Quaternion rot = hitNormal.sqrMagnitude > 1e-6f
            ? Quaternion.LookRotation(hitNormal)
            : Quaternion.identity;

        GameObject fx = VfxPrefabUtility.Instantiate(wallHitVfxPrefab, pos, rot);
        if (fx == null)
            return;

        fx.transform.localScale = Vector3.one * Mathf.Max(0.1f, wallHitVfxScale);
        Destroy(fx, wallHitVfxLifetimeSeconds);
    }

    /// <summary>
    /// 壁にぶつかった直後の一連。<b>土煙・カメラ・潰れ・跳ね返り</b>をここでまとめて出す。
    ///
    /// 順番に意味がある。カメラと潰れは<b>接触したフレームに出す</b>
    /// （1 フレームでも遅れると、ぶつかったのではなく勝手に止まったように見える）。
    /// 跳ね返りはそのあと、減速カーブで短く。長いと『押し戻された』ではなく『後退した』になる。
    /// </summary>
    IEnumerator CoWallImpactReaction()
    {
        SpawnWallImpactDust();
        TryPlayWallImpactCameraFeedback();

        if (wallImpactSquash > 0.0001f || wallImpactLeanDegrees > 0.0001f)
            _wallSquashTimer = Mathf.Max(0.01f, wallImpactSquashSeconds);

        if (!wallImpactRecoil || wallRecoilDistance <= 0.001f)
            yield break;

        Vector3 back = -_dashDir;
        back.y = 0f;
        if (back.sqrMagnitude < 1e-6f)
            yield break;
        back.Normalize();

        float duration = Mathf.Max(0.02f, wallRecoilSeconds);
        float power = Mathf.Max(1f, wallRecoilDecelPower);
        float elapsed = 0f;
        float moved = 0f;

        while (elapsed < duration)
        {
            if (vitality != null && vitality.IsDead)
                yield break;

            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // 1-(1-t)^p ＝ 出だしが速く、終わりで詰まる。弾かれてすぐ止まる減速。
            float target = wallRecoilDistance * (1f - Mathf.Pow(1f - t, power));
            float step = target - moved;

            if (step > 1e-5f)
            {
                // 戻る先にも壁がありうる（狭い通路で挟まれる）。そこへめり込ませない。
                if (ProbeWallHit(back, step, out float allowed, out _))
                    step = Mathf.Max(0f, allowed);
                if (step > 1e-5f)
                    ApplyDashStep(back * step);
                moved = target;
            }

            yield return null;
        }
    }

    /// <summary>足元の土煙。壁 VFX は接触点（胸の高さ）に出るので、地面の埃はここで別に立てる。</summary>
    void SpawnWallImpactDust()
    {
        if (wallImpactDustPrefab == null)
            return;

        Vector3 forward = _dashDir;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f)
            forward = transform.forward;
        forward.Normalize();

        Vector3 pos = transform.position + forward * wallImpactDustForwardOffset;
        GameObject dust = VfxPrefabUtility.Instantiate(wallImpactDustPrefab, pos, Quaternion.identity);
        if (dust == null)
            return;

        dust.transform.localScale = Vector3.one * Mathf.Max(0.01f, wallImpactDustScale);
        Destroy(dust, Mathf.Max(0.1f, wallImpactDustLifetimeSeconds));
    }

    /// <summary>
    /// 壁激突のカメラ。発射時と同じ距離減衰を通す（遠くの激突で画面が揺れないように）が、
    /// <b>クールダウンは通さない</b>。発射の 0.5〜0.8 秒後に必ず来るので、
    /// クールダウンで潰すと激突側だけが毎回消える ―― 一番見せたい瞬間が消える。
    /// </summary>
    void TryPlayWallImpactCameraFeedback()
    {
        if (!wallImpactCameraFeedback)
            return;

        Transform player = ResolvePlayerTransform();
        float near01 = ResolveCameraProximity01(player);
        if (near01 <= 0.001f)
            return;

        _lastCameraFeedbackTimeUnscaled = Time.unscaledTime;

        GameplayCameraShake.Impulse(
            wallImpactShakeAmplitude * near01,
            wallImpactShakeSeconds,
            26f,
            wallImpactShakeRotationDegrees * near01);

        // 突進していた向きへ引く。『その方向へ突っ込んで止まった』が読める。
        if (wallImpactCameraKick > 0.0001f && _dashDir.sqrMagnitude > 1e-6f)
            GameplayCameraShake.Kick(
                _dashDir.normalized,
                wallImpactCameraKick * near01,
                wallImpactShakeSeconds * 0.6f);
    }

    /// <summary>
    /// 壁スタンのあいだ姿勢を保つ。
    ///
    /// <c>TryBeginForcedTimedStun</c> は HitStun トリガを 1 回投げるだけで、
    /// のけぞりクリップ（約 0.9 秒）が終わると Animator は Idle へ抜ける。
    /// 3 秒のスタンなら<b>残り約 2 秒は棒立ち</b>になり、隙を晒している絵にならない。
    /// Bool を立てっぱなしにして専用ステートへ留めることで、スタン時間と見た目を一致させる。
    /// </summary>
    void BeginWallStunPose(float seconds)
    {
        if (!_hasWallStun || !isActiveAndEnabled)
            return;

        if (_wallStunPoseRoutine != null)
            StopCoroutine(_wallStunPoseRoutine);

        _wallStunPoseRoutine = StartCoroutine(CoHoldWallStunPose(seconds));
    }

    IEnumerator CoHoldWallStunPose(float seconds)
    {
        SetWallStunAnimator(true);

        float end = Time.time + Mathf.Max(0.05f, seconds);
        while (Time.time < end)
        {
            // 死亡が割り込んだら即やめる。姿勢を握り続けると死亡モーションを潰す。
            if (vitality != null && vitality.IsDead)
                break;
            yield return null;
        }

        SetWallStunAnimator(false);
        _wallStunPoseRoutine = null;
    }

    void SetWallStunAnimator(bool stunned)
    {
        if (!_hasWallStun || chargeAnimator == null
            || !chargeAnimator.isActiveAndEnabled
            || chargeAnimator.runtimeAnimatorController == null)
            return;

        chargeAnimator.SetBool(_idWallStun, stunned);
    }

    void ClearWallImpactState()
    {
        _wallSquashTimer = 0f;
        if (_wallStunPoseRoutine != null)
        {
            StopCoroutine(_wallStunPoseRoutine);
            _wallStunPoseRoutine = null;
        }
        SetWallStunAnimator(false);
    }

    void CacheAfterimageSource()
    {
        if (_afterimageSource != null)
            return;
        _afterimageSource = GetComponentInChildren<SkinnedMeshRenderer>(true);
    }

    void TrySpawnDashAfterimage()
    {
        if (!spawnDashAfterimages || !isActiveAndEnabled)
            return;
        if (Time.time < _nextAfterimageTime)
            return;

        CacheAfterimageSource();
        if (_afterimageSource == null)
            return;

        _nextAfterimageTime = Time.time + dashAfterimageIntervalSeconds;
        CombatGhostAfterimageSpawner.SpawnFromSkinnedMeshRenderer(
            _afterimageSource,
            dashAfterimageColor,
            dashAfterimageLifetimeSeconds,
            this);
    }

    void PlayDashSpinSfx()
    {
        AudioClip clip = CombatOneShotAudio.PickRandom(dashSpinSfxClip, dashSpinSfxVariants);
        if (clip == null || dashSpinSfxVolume <= 0.0001f)
            return;

        EnsureDashSpinSfxSource();
        AudioSourceFader.Cancel(_dashSpinSfxSource);
        _dashSpinSfxSource.transform.localPosition = dashSpinSfxWorldOffset;
        _dashSpinSfxSource.clip = clip;
        _dashSpinSfxSource.volume = dashSpinSfxVolume;
        _dashSpinSfxSource.pitch = dashSpinSfxPitchMin >= dashSpinSfxPitchMax
            ? dashSpinSfxPitchMin
            : Random.Range(dashSpinSfxPitchMin, dashSpinSfxPitchMax);
        _dashSpinSfxSource.Play();
        AudioSourceFader.FadeIn(_dashSpinSfxSource, sfxFadeInSeconds, dashSpinSfxVolume);
    }

    void StopDashSpinSfx()
    {
        // 中断・死亡・スタンの経路は全部ここを通るので、溜め音もここで確実に止める。
        // 止め忘れるとエンジン音だけ鳴り続ける。
        StopRevSfx();

        if (_dashSpinSfxSource == null)
            return;

        // Stop() で即切りすると波形の途中に段差ができて「ブツッ」と鳴る。
        // clip = null もしない（フェード中に音源を抜くと結局そこで切れる）。
        AudioSourceFader.FadeOutAndStop(_dashSpinSfxSource, sfxFadeOutSeconds);
    }

    void PlayDashImpactSfx(Vector3 worldPosition)
    {
        AudioClip clip = CombatOneShotAudio.PickRandom(dashImpactSfxClip, dashImpactSfxVariants);
        if (clip == null || dashImpactSfxVolume <= 0.0001f)
            return;

        CombatOneShotAudio.PlayAtPoint(
            clip,
            worldPosition + dashImpactSfxWorldOffset,
            dashImpactSfxVolume,
            dashImpactSfxPitchMin,
            dashImpactSfxPitchMax);
    }

    void EnsureDashSpinSfxSource()
    {
        if (_dashSpinSfxSource != null)
            return;

        var sourceGo = new GameObject("SpinChargeSfx");
        sourceGo.transform.SetParent(transform, false);
        _dashSpinSfxSource = sourceGo.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(_dashSpinSfxSource);
        _dashSpinSfxSource.playOnAwake = false;
        _dashSpinSfxSource.loop = false;
        _dashSpinSfxSource.spatialBlend = 1f;
        _dashSpinSfxSource.dopplerLevel = 0.15f;
        _dashSpinSfxSource.minDistance = 1f;
        _dashSpinSfxSource.maxDistance = 28f;
        _dashSpinSfxSource.rolloffMode = AudioRolloffMode.Linear;
    }

    // ------------------------------------------------------ 溜め SE（エンジン）

    /// <summary>溜め開始。以降 <see cref="UpdateRevSfx"/> でピッチを上げていく。</summary>
    void BeginRevSfx()
    {
        if (revSfxClip == null || revSfxVolume <= 0.0001f)
            return;

        EnsureRevSfxSource();
        // 前回のフェードアウトが残っていると、この後の音量制御と取り合う。
        AudioSourceFader.Cancel(_revSfxSource);
        _revSfxSource.transform.localPosition = revSfxWorldOffset;
        _revSfxSource.clip = revSfxClip;
        _revSfxSource.pitch = revSfxPitchStart;
        _revSfxSource.volume = 0f;
        _revSfxSource.time = Mathf.Clamp(revSfxStartTime, 0f, Mathf.Max(0f, revSfxClip.length - 0.05f));
        _revSfxSource.Play();
        // 立ち上げは UpdateRevSfx 側で掛ける（毎フレーム音量を書き換えるので、
        // フェーダーに任せると取り合いになる）。
        _revSfxElapsed = 0f;
    }

    /// <summary>
    /// 溜めの進行に合わせてピッチと音量を上げる。
    ///
    /// 既定の 0.55 乗は回転クリップの角速度カーブとほぼ同じなので、
    /// 「見えている回転が速くなる＝音も高くなる」が一致する。
    /// ここがズレると、音だけ先に吹け上がって発射タイミングを誤認させる。
    /// </summary>
    void UpdateRevSfx(float progress01)
    {
        if (_revSfxSource == null || !_revSfxSource.isPlaying)
            return;

        _revSfxElapsed += Time.deltaTime;
        float fadeIn = sfxFadeInSeconds > 0.001f
            ? Mathf.Clamp01(_revSfxElapsed / sfxFadeInSeconds)
            : 1f;

        float t = Mathf.Pow(Mathf.Clamp01(progress01), Mathf.Max(0.05f, revSfxCurvePower));
        _revSfxSource.pitch = Mathf.Lerp(revSfxPitchStart, revSfxPitchEnd, t);
        _revSfxSource.volume = revSfxVolume
            * Mathf.Lerp(Mathf.Clamp01(revSfxVolumeAtStart), 1f, t)
            * fadeIn;
    }

    void StopRevSfx()
    {
        if (_revSfxSource == null)
            return;

        // 発進の瞬間にエンジン音を即切りすると、そこだけ「ブツッ」と鳴って
        // せっかく吹け上がった溜めが台無しになる。短く落としてから止める。
        AudioSourceFader.FadeOutAndStop(_revSfxSource, sfxFadeOutSeconds);
    }

    void EnsureRevSfxSource()
    {
        if (_revSfxSource != null)
            return;

        var sourceGo = new GameObject("SpinChargeRevSfx");
        sourceGo.transform.SetParent(transform, false);
        _revSfxSource = sourceGo.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(_revSfxSource);
        _revSfxSource.playOnAwake = false;
        // 溜めより短いクリップを差されても途切れないようにループさせる。
        _revSfxSource.loop = true;
        _revSfxSource.spatialBlend = 1f;
        _revSfxSource.dopplerLevel = 0.15f;
        _revSfxSource.minDistance = 1f;
        _revSfxSource.maxDistance = 28f;
        _revSfxSource.rolloffMode = AudioRolloffMode.Linear;
    }
}
