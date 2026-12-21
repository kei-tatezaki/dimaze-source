using System.Collections;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス登場の「ワンカット版」（2026-10-17）。<see cref="BossIntroOneTakeProfile"/> 参照。
    /// カメラは 1 台（<see cref="BossIntroOneTakeRig"/>）を切り替えずに動かし続ける。
    /// </summary>
    public sealed partial class DungeonBossRoomDirector
    {
        /// <summary>v4: 咆哮の山（揺れ・炎・エフェクト）までの秒。負なら従来どおり。</summary>
        float v4PeakDelayOverride = -1f;

        BossIntroOneTakeRig oneTakeRig;
        Vector3 oneTakeGateFull = Vector3.one;

        void LogOneTake(BossIntroOneTakeProfile p, string beat)
        {
            if (p != null && p.log)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] ワンカット {beat} t={Time.time:F2}", this);
        }

        IEnumerator CoPlayOneTakeIntro(BossIntroOneTakeProfile p)
        {
            GameObject player = GameObject.FindGameObjectWithTag(playerTag);
            Transform pt = player != null ? player.transform : null;
            CinematicCameraDirector cameraDirector = CinematicCameraDirector.TryResolve();

            BeginPlayerIntroLock(player);

            // 上空に湧いたボスは、ゲートが開くまで見せない
            if (bossInstance != null)
                HideBossRenderers();

            if (p.litTorchesAtStart && torchSequencer != null)
                torchSequencer.IgniteAllImmediate();

            // ---- 基準の向き（主人公 → 着地点）----
            Vector3 landing = bossLandingPosition;
            Vector3 P = pt != null ? pt.position : landing - bossIntroFrontDirection * 12f;
            Vector3 fwd = landing - P;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f)
                fwd = -bossIntroFrontDirection;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            if (pt != null)
                pt.rotation = Quaternion.LookRotation(fwd, Vector3.up);

            float bossH = encounter != null ? encounter.ScaledBossHeight(3.8f) : 3.8f;
            Vector3 gatePos = landing + Vector3.up * p.gateHeight;

            // 部屋の大きさ（カメラが壁と天井を抜けないように）
            Vector3 roomCenter = ringBarrier != null ? ringBarrier.transform.position : landing;
            float roomRadius = MeasureRoomRadius(roomCenter + Vector3.up * 1.5f);
            float ceiling = MeasureCeiling(landing, gatePos.y + 3f);

            // v2（2026-10-17 午後）。Profile の v2 を OFF にすると午前の版の流れに戻る
            bool v2 = p.v2;
            bool v4 = p.v4SingleClip && bossInstance != null && HasAnimatorStateSafe(bossInstance, p.v4StateName);
            suppressIntroRoarTrigger = v4;
            suppressOldRoarVfx = p.v4RoarFx && p.v4ShockwaveMaterial != null;
            float v4DropStartTime = -1f;
            float loopBoost = v2 ? p.v2TensionLoopBoost : 1f;
            if (v2)
                V2Begin(p, roomCenter, roomRadius);

            // ---- カメラ ----
            bool cameraTaken = false;
            if (cameraDirector != null)
            {
                introCamera = BossIntroCameraMove.Create(this, bossParent != null ? bossParent : transform.parent);
                oneTakeRig = introCamera.gameObject.AddComponent<BossIntroOneTakeRig>();
                Camera main = Camera.main;
                Vector3 startPos = main != null ? main.transform.position : P - fwd * 4f + Vector3.up * 2f;
                Vector3 startLook = main != null ? main.transform.position + main.transform.forward * 10f : P + fwd * 6f;
                oneTakeRig.Init(introCamera.Vcam, startPos, startLook, main != null ? main.fieldOfView : 50f);
                oneTakeRig.SetBounds(new Vector3(roomCenter.x, 0f, roomCenter.z), roomRadius, Mathf.Min(P.y, landing.y), ceiling, p.wallMargin);
                cameraTaken = cameraDirector.BeginProceduralShot(introCamera.Vcam, 0f);
                if (!cameraTaken)
                {
                    Destroy(introCamera.gameObject);
                    introCamera = null;
                    oneTakeRig = null;
                }
            }

            GameObject gate = null;
            Light eye = null;
            GateRevealMask mask = null;
            var hiddenUnmasked = new System.Collections.Generic.List<Renderer>();
            BossIntroBodyAccent body = null;
            Animator bossAnimator = bossInstance != null ? bossInstance.GetComponentInChildren<Animator>(true) : null;
            float bossAnimatorSpeed = bossAnimator != null ? bossAnimator.speed : 1f;

            try
            {
                if (p.log)
                    Debug.Log($"[{nameof(DungeonBossRoomDirector)}] ワンカット開始 P={P} landing={landing} gate={gatePos} room r={roomRadius:F1} ceil={ceiling:F1} cam={cameraTaken}", this);

                // ===== ① 入室・封鎖（肩越し）=====
                LogOneTake(p, "① 封鎖");
                var approach = GetComponent<BossRoomApproachTension>();
                if (approach != null)
                    approach.FadeOut(0.6f);
                oneTakeHeart = MakeLoop("IntroHeart", p.heartbeatLoop != null ? p.heartbeatLoop : (approach != null ? approach.HeartbeatLoop : null));
                oneTakeDrone = MakeLoop("IntroDrone", p.droneLoop != null ? p.droneLoop : (approach != null ? approach.DroneLoop : null));
                StartCoroutine(CoLoopVolume(oneTakeHeart, Mathf.Clamp01(p.heartbeatVolume * loopBoost), 1.0f, 1f));
                StartCoroutine(CoLoopVolume(oneTakeDrone, Mathf.Clamp01(p.droneVolume * loopBoost), 1.5f, 1f));
                StartCoroutine(CoFadeBgm(0f, p.bgmFadeOutSeconds));
                Vector3 shoulderPos = P - fwd * p.shoulderBack + right * p.shoulderSide + Vector3.up * p.shoulderHeight;
                Vector3 shoulderLook = P + fwd * 9f + Vector3.up * 1.6f;
                Rig(r => r.MoveTo(shoulderPos, shoulderLook, p.shoulderFov, p.settleSeconds, p.followSmooth));
                ShakeIntroCamera(0.035f, 0.45f, 18f, 0.35f);
                // 封鎖と同時に松明が一斉に消える（嫌な予感）
                if (p.extinguishOnSeal && torchSequencer != null)
                {
                    yield return new WaitForSeconds(0.35f);
                    torchSequencer.ExtinguishAll();
                    yield return new WaitForSeconds(Mathf.Max(0f, p.settleSeconds - 0.35f));
                }
                else
                {
                    yield return new WaitForSeconds(p.settleSeconds);
                }

                // ===== ② 全景: 後ろへ下がりながら上がる =====
                LogOneTake(p, "② 全景");
                Vector3 cranePos = P - fwd * p.craneBack + right * p.craneSide + Vector3.up * p.craneHeight;
                Vector3 craneLook = landing + Vector3.up * (bossH * 0.9f);
                Rig(r => r.MoveTo(cranePos, craneLook, p.craneFov, p.craneSeconds, p.followSmooth * 1.4f));
                // 引いていく間に、松明が一本ずつ灯って部屋が姿を現す
                if (p.extinguishOnSeal && torchSequencer != null && torchSequencer.RemainingCount > 0)
                    torchSequencer.IgniteRemainingOverTime(Mathf.Max(0.05f, (p.craneSeconds * 0.9f) / torchSequencer.RemainingCount));
                yield return new WaitForSeconds(p.craneSeconds + p.wideHoldSeconds);

                // ===== ③ 頭上のゲートが開く =====
                LogOneTake(p, "③ ゲート");
                Vector3 camForGate = oneTakeRig != null ? oneTakeRig.Position : cranePos;
                gate = SpawnCeilingGate(gatePos, camForGate, p);
                Vector3 gateNormal = gate != null ? gate.transform.forward : Vector3.down;
                if (v2)
                {
                    V2StartGateHum(p);
                    if (p.v2LightColor)
                        StartCoroutine(CoV2RoomTint(p.v2GateRedTint, p.v2GateRedAmount, p.tiltUpSeconds + 0.6f));
                }
                Rig(r => r.MoveTo(cranePos + fwd * 1.2f - Vector3.up * 0.6f, gatePos, p.gateFov, p.tiltUpSeconds, p.followSmooth * 1.3f));
                RumbleIntroCamera(p.rumbleStartAmplitude, p.rumbleEndAmplitude, p.tiltUpSeconds + p.gateHoldSeconds + 0.6f, 24f, 0.35f);
                if (bossIntroAudio != null)
                    bossIntroAudio.OnBossIntroPremonition();
                if (p.gateOpenSfx != null)
                    GameSfx.PlayAtPoint(p.gateOpenSfx, gatePos, p.gateSfxVolume);
                StartCoroutine(CoGateOpen(gate, p.gateOpenSeconds));
                StartCoroutine(CoCeilingDust(gatePos, landing, p.tiltUpSeconds + p.gateHoldSeconds));

                // 落下の準備: ボスはゲートの奥に置いたまま隠しておく（落下の瞬間に吐き出される）
                if (bossInstance != null)
                {
                    bossDropPending = false;
                    SetBossIntroPose(v2 && p.v2CutAtGatePlane
                        ? gatePos + Vector3.up * (bossH * p.v2DropStartAboveGate)
                        : gatePos + Vector3.up * 0.05f);
                    // v4 は骨の上書きをクリップに焼き込み済み。部品はマスクと光の制限のためだけに付ける（強さ 0）
                    body = BossIntroBodyAccent.Attach(bossInstance, bossIntroFrontDirection, v4 ? 0f : (p.bodyAccents ? p.bodyAccentScale : 0f));
                    if (body != null) body.v3 = p.v3Anim;
                }

                StartCoroutine(CoLoopVolume(oneTakeHeart, Mathf.Clamp01(p.heartbeatVolume * 1.25f * loopBoost), p.tiltUpSeconds, p.heartbeatGatePitch));
                if (p.gateBreathSfx != null)
                    GameSfx.PlayAtPoint(p.gateBreathSfx, gatePos, p.gateSfxVolume);
                yield return new WaitForSeconds(p.tiltUpSeconds);

                // ===== ④ ゲートの奥に赤い目 =====
                LogOneTake(p, "④ 赤い目");
                bool eyesKeep = true;
                if (v2 && p.v2Eyes)
                {
                    eye = SpawnEyeLight(gatePos + gateNormal * 0.8f, p);
                    eye.range = p.eyeLightRange * 0.6f;
                    System.Func<Vector3> eyeHead = null;
                    if (p.v5GateContinuity)
                    {
                        Transform headBone = FindBossBone("head");
                        if (headBone != null) eyeHead = () => headBone != null ? headBone.position : gatePos;
                    }
                    StartCoroutine(CoV2Eyes(gate, gatePos, gateNormal, p, null, () => eyesKeep, eyeHead));
                    V2PlayBig(p.v2EyeGrowlSfx, gatePos, p.v2ImpactVolume * 0.8f);
                    // 目を見ているあいだ、ゆっくり寄る
                    Vector3 eyeFrom = oneTakeRig != null ? oneTakeRig.TargetPosition : cranePos;
                    Rig(r => r.MoveTo(eyeFrom + (gatePos - eyeFrom).normalized * 1.6f, gatePos, p.gateFov - 8f, p.v2EyeSeconds + 1f, p.followSmooth * 1.5f));
                    yield return new WaitForSeconds(p.v2EyeSeconds * 0.5f);

                    // 睨んだ瞬間、心音が一拍止まる
                    LogOneTake(p, "④ 睨み");
                    StartCoroutine(CoLoopVolume(oneTakeHeart, 0f, 0.04f, -1f));
                    StartCoroutine(CoLoopVolume(oneTakeDrone, Mathf.Clamp01(p.droneVolume * 0.3f), 0.1f, -1f));
                    if (eye != null) StartCoroutine(CoFlashLight(eye, p.eyeLightIntensity * 1.8f, 0.5f));
                    if (oneTakeRig != null) oneTakeRig.Punch(2.5f);
                    yield return new WaitForSeconds(p.v2GlareSilence);
                    if (p.v2GateBark && p.gateGrowlSfx != null)
                        V2PlayBig(p.gateGrowlSfx, gatePos, p.gateSfxVolume);
                    if (oneTakeHeart != null)
                    {
                        oneTakeHeart.Play();
                        StartCoroutine(CoLoopVolume(oneTakeHeart, Mathf.Clamp01(p.heartbeatVolume * 1.4f * loopBoost), 0.15f, p.heartbeatGatePitch * 1.2f));
                    }
                    StartCoroutine(CoLoopVolume(oneTakeDrone, Mathf.Clamp01(p.droneVolume * loopBoost), 0.4f, -1f));
                    float restEyes = Mathf.Max(0f, p.v2EyeSeconds * 0.5f - p.v2GlareSilence);

                    // 溜め: 刃が縁に掛かる → 石と砂
                    if (p.v2Grip)
                    {
                        LogOneTake(p, "④ 溜め");
                        yield return CoV2Grip(gate, gatePos, gateNormal, p, bossH);
                    }
                    else
                    {
                        yield return new WaitForSeconds(restEyes);
                    }

                    // 落下の直前の無音
                    LogOneTake(p, "④ 無音");
                    StartCoroutine(CoLoopVolume(oneTakeHeart, 0f, 0.25f, -1f));
                    StartCoroutine(CoLoopVolume(oneTakeDrone, 0f, 0.3f, -1f));
                    StartCoroutine(CoLoopVolume(v2Hum, 0f, 0.3f, -1f));
                    yield return new WaitForSeconds(p.v2PreDropSilence);
                }
                else
                {
                    eye = SpawnEyeLight(gatePos + Vector3.up * 0.8f, p);
                    if (p.gateGrowlSfx != null)
                        GameSfx.PlayAtPoint(p.gateGrowlSfx, gatePos, p.gateSfxVolume);
                    yield return new WaitForSeconds(p.gateHoldSeconds);
                }
                eyesKeep = false;

                // ===== ⑤ 落下 =====
                LogOneTake(p, "⑤ 落下");
                bool cutPlane = v2 && p.v2CutAtGatePlane && bossInstance != null;
                Vector3 airStart = cutPlane
                    ? gatePos + Vector3.up * (bossH * p.v2DropStartAboveGate)
                    : gatePos - Vector3.up * (bossH * 0.35f);
                float dropDur = p.dropSeconds;
                float dropPow = p.dropPower;
                if (p.v3Anim)
                {
                    // 本物の重力で落とす: t = √(2h/g)。位置は t² に比例（一定の加速）
                    float h = Mathf.Max(0.5f, airStart.y - landing.y);
                    dropDur = Mathf.Clamp(Mathf.Sqrt(2f * h / Mathf.Max(0.1f, p.v3FallGravity)), p.v3FallMinSeconds, p.v3FallMaxSeconds);
                    dropPow = 2f;
                    if (v4) dropDur = p.v4LandFrame / 30f; // クリップの着地のコマに合わせる
                    if (p.log)
                        Debug.Log($"[{nameof(DungeonBossRoomDirector)}] v3 落下 h={h:F1}m → {dropDur:F2}s（g={p.v3FallGravity}）", this);
                    if (p.v3IdleLife && bossInstance != null)
                    {
                        var life = BossIdleLife.Ensure(bossInstance);
                        life.target = FindPlayerLookTarget(player);
                        life.glare = true; // 落下〜構えのあいだ、顔を突き出して主人公を睨み続ける
                        if (v4) life.jutDeg = 0f; // 首を出す動きはクリップに焼き込み済み。視線だけ実行時に合わせる
                        oneTakeLife = life;
                    }
                }
                if (v4 && bossAnimator != null)
                {
                    bossAnimator.speed = 1f;
                    bossAnimator.Play(p.v4StateName, 0, 0f);
                    v4DropStartTime = Time.time;
                }
                else
                    PlayDropPose();
                if (body != null)
                    body.SetPhase(BossIntroBodyAccent.Phase.Fall);
                if (oneTakeRig != null)
                {
                    // 落ちてくるボスを追って下を向く。位置は少しだけ下がる
                    Vector3 holdPos = oneTakeRig.TargetPosition - Vector3.up * 0.9f + fwd * 0.6f;
                    Transform bossT = bossInstance != null ? bossInstance.transform : null;
                    if (p.v5GateFollowFix)
                        StartCoroutine(CoV5GateHandoff(p, bossT, gatePos, holdPos, landing, bossH, dropDur));
                    else
                    {
                        // 落ちてくるのを追いながら望遠へ寄せる（着地を大きく見せる）
                        oneTakeRig.MoveTo(holdPos, landing + Vector3.up * bossH * 0.5f, p.landFov, dropDur, p.fastFollowSmooth * 1.6f);
                        oneTakeRig.FollowLook(() => bossT != null ? bossT.position + Vector3.up * bossH * 0.45f : landing);
                    }
                }

                // ゲートから吐き出す: 見た目を戻し、ゲートを一瞬光らせる
                bool cut = v2 && p.v2CutAtGatePlane && bossInstance != null;
                if (cut)
                {
                    mask = new GateRevealMask(bossInstance.transform);
                    mask.ShowOnSideOfPlane(gatePos, gateNormal);
                    if (body != null) body.Mask = mask;
                }
                RestoreBossRenderers();
                if (cut)
                {
                    // シェーダで切れない Renderer（炎の髪・URP/Lit）は、面を抜けるまで隠す
                    foreach (Renderer r in bossInstance.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!r.enabled || mask.Contains(r) || r is ParticleSystemRenderer || r is TrailRenderer)
                            continue;
                        r.enabled = false;
                        hiddenUnmasked.Add(r);
                    }
                    if (p.log)
                        Debug.Log($"[{nameof(DungeonBossRoomDirector)}] v2 面で切る: 切れる {mask.Count}、隠す {hiddenUnmasked.Count}", this);
                }
                if (v2)
                {
                    V2ReleaseGrip(p.v5GateContinuity);
                    if (p.v2FallStreaks)
                        V2AddTrails(p, bossH);
                    V2PlayBig(p.v2FallWhooshSfx, gatePos, p.v2ImpactVolume * 0.9f);
                }
                if (eye != null)
                    StartCoroutine(CoFlashLight(eye, p.eyeLightIntensity * 3f, 0.25f));
                ShakeIntroCamera(0.06f, 0.3f, 22f, 0.5f);

                Vector3 airPos = airStart;
                float dur = Mathf.Max(0.05f, dropDur);
                float el = 0f;
                bool slowDone = !(v2 && p.v2PreLandSlowMo);
                while (el < dur)
                {
                    el += Time.deltaTime;
                    float k = Mathf.Pow(Mathf.Clamp01(el / dur), dropPow);
                    Vector3 posNow = Vector3.Lerp(airPos, landing, k);
                    SetBossIntroPose(posNow);
                    if (cut)
                    {
                        mask.Reapply();
                        for (int i = hiddenUnmasked.Count - 1; i >= 0; i--)
                        {
                            Renderer r = hiddenUnmasked[i];
                            if (r == null) { hiddenUnmasked.RemoveAt(i); continue; }
                            if (Vector3.Dot(gateNormal, r.bounds.center - gatePos) > 0f)
                            {
                                r.enabled = true;
                                hiddenUnmasked.RemoveAt(i);
                            }
                        }
                    }
                    // 着地の直前: 一瞬だけ時間を遅くし、音を吸い込む（無音 → 衝撃）
                    if (!slowDone && posNow.y - landing.y < bossH * p.v2SlowMoAtHeight)
                    {
                        slowDone = true;
                        CombatHitStop.Request(p.v2SlowMoSeconds, p.v2SlowMoScale);
                        if (p.v2SuckInSfx != null)
                            GameSfx.Play2D(p.v2SuckInSfx, 0.6f);
                        StartCoroutine(CoV2DuckListener(p.v2DuckLevel, 0.12f, 5f, -1f));
                    }
                    yield return null;
                }

                // ===== ⑥ 着地 =====
                LogOneTake(p, "⑥ 着地");
                if (body != null) body.Mask = null;
                if (mask != null) { mask.Clear(); mask = null; }
                foreach (Renderer r in hiddenUnmasked) if (r != null) r.enabled = true;
                hiddenUnmasked.Clear();

                SetBossIntroPose(landing);
                if (!v4)
                    ExitDropPose();
                if (Mathf.Abs(bossFeetOffsetY) >= 0.005f)
                {
                    bossLandingPosition = landing - (Vector3.up * bossFeetOffsetY);
                    SetBossIntroPose(bossLandingPosition);
                }
                bossFootGroundingActive = true;
                bossFootFloorLift = 0f;

                if (body != null)
                    body.SetPhase(BossIntroBodyAccent.Phase.Impact);
                if (v2)
                {
                    V2RestoreListenerNow();
                }
                PlayLandingImpact(landing);
                if (bossIntroAudio != null)
                    bossIntroAudio.OnBossIntroLanded();
                if (v2)
                {
                    V2RemoveTrails();
                    V2Landing(landing, p, bossH);
                    StartCoroutine(CoLoopVolume(v2Hum, 0f, 2.2f, -1f));
                }
                if (p.landHitStopSeconds > 0.001f)
                    CombatHitStop.Request(p.landHitStopSeconds, p.landHitStopTimeScale);
                if (oneTakeRig != null)
                {
                    oneTakeRig.Punch(p.impactFovPunch);
                    oneTakeRig.MoveTo(oneTakeRig.TargetPosition, landing + Vector3.up * bossH * 0.45f, p.landFov, 0.3f, p.followSmooth);
                }
                if (!(v2 && p.v2BgmOnRoar))
                    StartCoroutine(CoFadeBgm(1f, p.bgmFadeInSeconds));
                // 心音は着地で途切れる（息が止まる）。唸りはゆっくり引く
                StartCoroutine(CoLoopVolume(oneTakeHeart, 0f, 0.15f, -1f));
                StartCoroutine(CoLoopVolume(oneTakeDrone, 0f, 1.6f, -1f));
                if (player != null)
                    StartCoroutine(CoPlayerStagger(player, landing));
                if (eye != null)
                    StartCoroutine(CoFadeLight(eye, 0.4f));
                StartCoroutine(CoGateClose(gate, p.gateCloseDelay, p.gateCloseSeconds));
                gate = null;

                // 着地の姿勢から重く立ち上がる（Animator を遅くする）
                yield return new WaitForSeconds(0.12f);
                if (bossAnimator != null && !v4)
                {
                    if (p.v3Anim)
                        StartCoroutine(CoV3RiseSpeed(bossAnimator, Mathf.Max(0.1f, p.impactHoldSeconds - 0.12f + p.riseSeconds), p.v3RiseSpeed, bossAnimatorSpeed));
                    else
                        bossAnimator.speed = p.riseAnimatorSpeed;
                }
                yield return new WaitForSeconds(Mathf.Max(0f, p.impactHoldSeconds - 0.12f));

                // ===== ⑦ 立ち上がり: 主人公の後ろの低い位置から望遠で見上げる =====
                LogOneTake(p, "⑦ 立ち上がり");
                if (body != null)
                    body.SetPhase(BossIntroBodyAccent.Phase.Rise);
                Vector3 lowPos = P - fwd * p.lowBack + right * p.lowSide + Vector3.up * p.lowHeight;
                Vector3 lowLook = bossLandingPosition + Vector3.up * bossH * 0.7f;
                Rig(r => r.MoveTo(lowPos, lowLook, p.lowFov, p.riseSeconds * 0.85f, p.followSmooth));

                // 咆哮の声は前振りが長い。立ち上がりの途中で合図しておく
                float untilRoar = p.riseSeconds + p.braceSeconds;
                if (v4 && v4DropStartTime >= 0f)
                    untilRoar = Mathf.Max(0f, p.v4RoarFrame / 30f - (Time.time - v4DropStartTime) - p.v5RoarAudioAdvance);
                CueIntroRoarAudio(untilRoar);
                yield return new WaitForSeconds(p.riseSeconds);
                if (bossAnimator != null && !v4)
                    bossAnimator.speed = bossAnimatorSpeed;
                if (v2 && p.v2BladeSparks)
                    V2BladeSparks(p);

                // ===== ⑧ 主人公の構え =====
                LogOneTake(p, "⑧ 構え");
                Vector3 bracePos = P - fwd * p.braceBack + right * p.braceSide + Vector3.up * p.braceHeight;
                Vector3 face = FacePoint(bossH);
                Rig(r => r.MoveTo(bracePos, face - Vector3.up * 0.4f, p.braceFov, p.braceSeconds * 0.9f, p.followSmooth));
                PlayBraceSounds(p, P);
                if (player != null)
                    StartCoroutine(CoPlayerBrace(player, fwd));
                if (v2 && p.v2PreRoarSilence > 0.01f)
                {
                    // 咆哮の直前の無音
                    yield return new WaitForSeconds(Mathf.Max(0f, p.braceSeconds - p.v2PreRoarSilence));
                    StartCoroutine(CoV2DuckListener(p.v2DuckLevel, 0.35f, 0f, -1f));
                    yield return new WaitForSeconds(p.v2PreRoarSilence);
                    StartCoroutine(CoV2RestoreListener(0.04f));
                }
                else
                {
                    yield return new WaitForSeconds(p.braceSeconds);
                }

                // ===== ⑨ 咆哮: 胸を引いて溜める → 顔まで一気に寄る =====
                LogOneTake(p, "⑨ 咆哮");
                if (body != null)
                {
                    body.SetPhase(BossIntroBodyAccent.Phase.Roar);
                    // 顔へ寄るので、頭の炎の光で顔が白く飛ばないよう抑える
                    Transform flame = FindBossBone("FlameLight");
                    body.ClampLight = flame != null ? flame.GetComponent<Light>() : null;
                    body.ClampMax = p.faceFlameLightMax;
                }
                if (v2 && v2FireLight != null)
                    StartCoroutine(CoV2DimFireLight(0.25f, 0.4f));
                if (v4 && v4DropStartTime >= 0f)
                {
                    float wait = p.v4RoarFrame / 30f - (Time.time - v4DropStartTime);
                    if (wait > 0.01f)
                        yield return new WaitForSeconds(wait);
                }
                if (oneTakeLife != null) oneTakeLife.glare = false; // 咆哮はクリップの頭の動きに任せる
                float roarFxDelay = p.v2RoarPeakDelay;
                v4PeakDelayOverride = -1f;
                if (v4 && v4DropStartTime >= 0f)
                {
                    // 段の進みが遅れても、エフェクト・揺れ・炎はクリップの「口が開き切るコマ」に合わせる（声は先に合図済み）
                    float voice = encounter != null && encounter.roarVoicePeakSeconds > 0.001f ? encounter.roarVoicePeakSeconds : p.v2RoarPeakDelay;
                    roarFxDelay = Mathf.Max(0.05f, p.v4RoarFrame / 30f + voice - (Time.time - v4DropStartTime));
                    v4PeakDelayOverride = roarFxDelay;
                    LogOneTake(p, $"v4 咆哮の山まで {roarFxDelay:F2}s（クリップ {p.v4RoarFrame / 30f + voice:F2}s）");
                }
                BeginIntroRoar();
                if (v2 && p.v2RoarPressure && Mk(MakingOfRoarLayer.Pressure))
                    StartCoroutine(CoV2RoarPressure(p, player, fwd, ceiling, roomCenter, roomRadius));
                if (suppressOldRoarVfx)
                    StartCoroutine(CoV4RoarFx(p, player, roarFxDelay));
                if (p.showNamePlate)
                    StartCoroutine(CoNamePlate(p));
                float dollyDelay = p.roarDollyDelay;
                if (v4 && p.v5DollyOnPeak && v4PeakDelayOverride >= 0f)
                {
                    // 寄りを咆哮の山に合わせる（本人 16:58「ズームアップを咆哮と合わせないと一体感がない」）。
                    // 溜めの間はじわっと寄り（息を吸うのに合わせて圧が増す）、山で一気に寄る
                    dollyDelay = Mathf.Max(0f, v4PeakDelayOverride - p.v5DollyLead);
                    if (oneTakeRig != null && p.v5DollyCreep > 0.001f && dollyDelay > 0.1f)
                    {
                        Vector3 f0 = FacePoint(bossH);
                        Vector3 c0 = oneTakeRig.Position;
                        Vector3 cClose = f0 - (f0 - c0).normalized * p.faceDistance;
                        Vector3 creepPos = Vector3.Lerp(c0, cClose, p.v5DollyCreep);
                        oneTakeRig.MoveTo(creepPos, Vector3.Lerp(face - Vector3.up * 0.4f, f0, 0.5f), p.braceFov, dollyDelay, p.followSmooth);
                    }
                }
                yield return new WaitForSeconds(dollyDelay);

                face = FacePoint(bossH);
                Vector3 camNow = oneTakeRig != null ? oneTakeRig.Position : bracePos;
                Vector3 toFace = face - camNow;
                Vector3 closePos = face - toFace.normalized * p.faceDistance;
                if (oneTakeRig != null)
                {
                    oneTakeRig.MoveTo(closePos, face, p.faceFov, p.roarDollySeconds, p.fastFollowSmooth, EaseOutCurve());
                    Transform headT = FindBossBone("head");
                    if (headT != null)
                        oneTakeRig.FollowLook(() => headT.position);
                }
                yield return new WaitForSeconds(p.roarDollySeconds);
                if (oneTakeRig != null)
                    oneTakeRig.Punch(p.impactFovPunch * 0.7f);
                // 寄りを早めた分だけ顔の画を長く見せる（⑩ へ戻る時刻は前と同じ）
                yield return new WaitForSeconds(p.roarHoldSeconds + Mathf.Max(0f, p.roarDollyDelay - dollyDelay));

                // ===== ⑩ 操作カメラへ戻す =====
                LogOneTake(p, "⑩ 戻し");
                if (torchSequencer != null)
                    torchSequencer.IgniteAllImmediate();
                introRoarAlreadyShown = true;

                if (body != null) { body.Release(); body = null; }
                if (v2)
                    StartCoroutine(CoV2FadeFireLight(1.5f));

                if (cameraTaken && cameraDirector != null)
                {
                    cameraTaken = false;
                    Coroutine back = cameraDirector.BlendToGameplay(snapBehindPlayer: true, seconds: p.returnBlendSeconds);
                    if (back != null)
                        yield return back;
                }

                // 体験版はここ（戦闘のカメラに戻ってから）で暗転する
                OnIntroCameraCutToClose?.Invoke();
            }
            finally
            {
                suppressIntroRoarTrigger = false;
                suppressOldRoarVfx = false;
                if (oneTakeLife != null) { oneTakeLife.glare = false; oneTakeLife = null; }
                if (v2)
                {
                    V2ReleaseGrip();
                    V2End();
                }
                if (cameraTaken && cameraDirector != null)
                    cameraDirector.EndProceduralShot(snapBehindPlayer: true);
                EndPlayerIntroLock();
                RestoreBossRenderers();
                if (oneTakePlayerBody != null)
                {
                    oneTakePlayerBody.Release();
                    oneTakePlayerBody = null;
                }
                if (oneTakeStrafeAnimator != null)
                {
                    oneTakeStrafeAnimator.SetBool("IsStrafing", false);
                    oneTakeStrafeAnimator = null;
                }
                if (mask != null) mask.Clear();
                foreach (Renderer r in hiddenUnmasked) if (r != null) r.enabled = true;
                if (bossAnimator != null) bossAnimator.speed = bossAnimatorSpeed;
                if (body != null) body.Release();
                if (gate != null) Destroy(gate);
                if (eye != null) Destroy(eye.gameObject);
                GameBgmController.CinematicDuck01 = 1f;
                if (oneTakeHeart != null) Destroy(oneTakeHeart.gameObject, 2f);
                if (oneTakeDrone != null) Destroy(oneTakeDrone.gameObject, 2f);
                oneTakeHeart = oneTakeDrone = null;
                if (introCamera != null)
                {
                    Destroy(introCamera.gameObject);
                    introCamera = null;
                }
                oneTakeRig = null;
            }
        }

        void Rig(System.Action<BossIntroOneTakeRig> a)
        {
            if (oneTakeRig != null)
                a(oneTakeRig);
        }

        IEnumerator CoV3RiseSpeed(Animator a, float seconds, AnimationCurve curve, float restore)
        {
            float t = 0f;
            while (a != null && t < seconds)
            {
                t += Time.deltaTime;
                a.speed = Mathf.Max(0f, curve.Evaluate(Mathf.Clamp01(t / seconds)));
                yield return null;
            }
            if (a != null) a.speed = restore;
        }

        static Transform FindPlayerLookTarget(GameObject player)
        {
            if (player == null) return null;
            foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                if (t.name == "head" || t.name == "Head" || t.name.EndsWith("Head"))
                    return t;
            return player.transform;
        }

        bool suppressIntroRoarTrigger;
        bool suppressOldRoarVfx;

        static bool HasAnimatorStateSafe(GameObject boss, string state)
        {
            Animator a = boss != null ? boss.GetComponentInChildren<Animator>(true) : null;
            return a != null && a.runtimeAnimatorController != null && !string.IsNullOrEmpty(state)
                && a.HasState(0, Animator.StringToHash(state));
        }

        static AnimationCurve EaseOutCurve()
        {
            // 速く出て、ぴたっと止まる（寄りの勢い）
            return new AnimationCurve(
                new Keyframe(0f, 0f, 3.2f, 3.2f),
                new Keyframe(1f, 1f, 0f, 0f));
        }

        Vector3 FacePoint(float bossH)
        {
            Transform head = FindBossBone("head");
            if (head != null)
                return head.position;
            return bossLandingPosition + Vector3.up * bossH * 0.88f;
        }

        Transform FindBossBone(string boneName)
        {
            if (bossInstance == null)
                return null;
            foreach (Transform t in bossInstance.GetComponentsInChildren<Transform>(true))
                if (t.name == boneName)
                    return t;
            return null;
        }

        float MeasureRoomRadius(Vector3 center)
        {
            float best = 0f;
            int hits = 0;
            for (int i = 0; i < 12; i++)
            {
                Vector3 d = Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward;
                foreach (RaycastHit h in Physics.RaycastAll(center, d, 60f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (h.collider.GetComponentInParent<DungeonModule>() == null)
                        continue;
                    best += h.distance;
                    hits++;
                    break;
                }
            }
            return hits > 0 ? best / hits : 30f;
        }

        float MeasureCeiling(Vector3 from, float fallback)
        {
            // 真上は吹き抜けのことがある。少しずらした数か所の最小を取る
            float best = float.MaxValue;
            for (int i = 0; i < 6; i++)
            {
                Vector3 o = from + Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward * 6f + Vector3.up * 0.5f;
                if (Physics.Raycast(o, Vector3.up, out RaycastHit h, 40f, ~0, QueryTriggerInteraction.Ignore)
                    && h.collider.GetComponentInParent<DungeonModule>() != null)
                    best = Mathf.Min(best, h.point.y);
            }
            return best < float.MaxValue ? best : fallback;
        }

        GameObject SpawnCeilingGate(Vector3 at, Vector3 viewPoint, BossIntroOneTakeProfile p)
        {
            GameObject prefab = ascendGatePrefab != null ? ascendGatePrefab : CinematicGateUtility.ResolveGatePrefab(null);
            if (prefab == null)
                return null;

            // 面の表を下へ向け、カメラの方へ傾ける（真横のままだと線にしか見えない）
            Vector3 toCam = viewPoint - at;
            toCam.y = 0f;
            if (toCam.sqrMagnitude < 1e-4f)
                toCam = -bossIntroFrontDirection;
            toCam.Normalize();
            Vector3 normal = Vector3.Slerp(Vector3.down, toCam, p.gateTiltTowardCamera / 90f).normalized;
            Vector3 upAxis = Vector3.Cross(normal, Vector3.Cross(toCam, Vector3.up)).normalized;
            if (upAxis.sqrMagnitude < 1e-4f)
                upAxis = toCam;

            GameObject g = Instantiate(prefab, at, Quaternion.LookRotation(normal, upAxis));
            g.name = "BossIntroCeilingGate";
            Vector3 full = prefab.transform.localScale * p.gateScale;
            CinematicGateUtility.NeutralizePortalInstance(g);
            g.transform.localScale = full * 0.01f;
            oneTakeGateFull = full;
            return g;
        }

        IEnumerator CoGateOpen(GameObject g, float seconds)
        {
            if (g == null)
                yield break;
            Vector3 full = oneTakeGateFull;
            float t = 0f;
            while (t < seconds && g != null)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / seconds);
                // 少し行き過ぎて戻る（開く勢い）
                float k = 1f + 1.7f * Mathf.Pow(u - 1f, 3f) + 0.7f * Mathf.Pow(u - 1f, 2f);
                g.transform.localScale = full * Mathf.Max(0.01f, k);
                yield return null;
            }
            if (g != null)
                g.transform.localScale = full;
        }

        IEnumerator CoGateClose(GameObject g, float delay, float seconds)
        {
            if (g == null)
                yield break;
            yield return new WaitForSeconds(delay);
            Vector3 full = oneTakeGateFull;
            float t = 0f;
            while (t < seconds && g != null)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / seconds);
                g.transform.localScale = full * Mathf.Max(0.01f, 1f - u * u);
                yield return null;
            }
            if (g != null)
                Destroy(g);
        }

        IEnumerator CoCeilingDust(Vector3 gatePos, Vector3 landing, float seconds)
        {
            if (encounter == null)
                yield break;
            GameObject prefab = encounter.premonitionDustVfxPrefab != null ? encounter.premonitionDustVfxPrefab : encounter.landingVfxPrefab;
            if (prefab == null)
                yield break;
            float t = 0f, next = 0f;
            while (t < seconds)
            {
                if (t >= next)
                {
                    // 着地点の周り（中心は空ける）に小さく。着地の砂煙の邪魔をしない
                    Vector2 disc = Random.insideUnitCircle.normalized * Random.Range(3f, 6f);
                    Vector3 pos = landing + new Vector3(disc.x, 0f, disc.y);
                    GameObject fx = Instantiate(prefab, pos, Quaternion.identity);
                    fx.transform.localScale = Vector3.one * Mathf.Max(0.01f, encounter.premonitionDustScale * 0.55f);
                    Destroy(fx, encounter.premonitionDustLifetimeSeconds);
                    next = t + Mathf.Lerp(0.7f, 0.3f, t / seconds);
                }
                t += Time.deltaTime;
                yield return null;
            }
        }

        Light SpawnEyeLight(Vector3 at, BossIntroOneTakeProfile p)
        {
            var go = new GameObject("BossIntroEyeLight");
            go.transform.position = at;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = p.eyeLightColor;
            l.range = p.eyeLightRange;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            StartCoroutine(CoEyePulse(l, p.eyeLightIntensity));
            return l;
        }

        IEnumerator CoEyePulse(Light l, float peak)
        {
            float t = 0f;
            while (l != null && t < 0.35f)
            {
                t += Time.deltaTime;
                l.intensity = peak * Mathf.SmoothStep(0f, 1f, t / 0.35f);
                yield return null;
            }
        }

        IEnumerator CoFlashLight(Light l, float peak, float seconds)
        {
            float t = 0f;
            float baseI = l != null ? l.intensity : 0f;
            while (l != null && t < seconds)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / seconds);
                l.intensity = Mathf.Lerp(peak, baseI, u * u);
                yield return null;
            }
        }

        IEnumerator CoFadeLight(Light l, float seconds)
        {
            float from = l != null ? l.intensity : 0f;
            float t = 0f;
            while (l != null && t < seconds)
            {
                t += Time.deltaTime;
                l.intensity = Mathf.Lerp(from, 0f, t / seconds);
                yield return null;
            }
            if (l != null)
                Destroy(l.gameObject);
        }

        IEnumerator CoFadeBgm(float to, float seconds)
        {
            float from = GameBgmController.CinematicDuck01;
            float t = 0f;
            while (t < seconds)
            {
                t += Time.unscaledDeltaTime;
                GameBgmController.CinematicDuck01 = Mathf.Lerp(from, to, Mathf.Clamp01(t / Mathf.Max(0.01f, seconds)));
                yield return null;
            }
            GameBgmController.CinematicDuck01 = to;
        }

        IEnumerator CoPlayerStagger(GameObject player, Vector3 from)
        {
            // 着地の衝撃で主人公が半歩よろめく（後ろへ押される）
            yield return new WaitForSeconds(0.05f);
            var cc = player.GetComponent<CharacterController>();
            Vector3 away = player.transform.position - from;
            away.y = 0f;
            if (away.sqrMagnitude < 1e-4f) away = -player.transform.forward;
            away.Normalize();
            TryPlayerTrigger(player, "Flinch");
            oneTakePlayerBody = BossIntroBodyAccent.Attach(player, away * -1f, 1f);
            if (oneTakePlayerBody != null)
                oneTakePlayerBody.SetPhase(BossIntroBodyAccent.Phase.PlayerFlinch);
            float t = 0f, moved = 0f, dist = 0.35f, dur = 0.35f;
            while (t < dur)
            {
                t += Time.deltaTime;
                float target = dist * (1f - (1f - t / dur) * (1f - t / dur));
                float step = target - moved;
                moved = target;
                if (cc != null && cc.enabled)
                    cc.Move(away * step + Vector3.down * 0.02f);
                yield return null;
            }
        }

        IEnumerator CoPlayerBrace(GameObject player, Vector3 fwd)
        {
            // 構え: ボスへ向き直り、戦う姿勢へ
            player.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            if (!TryPlayerTrigger(player, "Brace"))
                TryPlayerTrigger(player, "Guard");
            if (oneTakePlayerBody == null)
                oneTakePlayerBody = BossIntroBodyAccent.Attach(player, fwd, 1f);
            if (oneTakePlayerBody != null)
                oneTakePlayerBody.SetPhase(BossIntroBodyAccent.Phase.PlayerBrace);
            // 専用の構えモーションが無いので、戦闘の足さばき（ストレイフ）の姿勢に入れる
            Animator a = player.GetComponentInChildren<Animator>(true);
            if (a != null && HasBool(a, "IsStrafing"))
            {
                a.SetBool("IsStrafing", true);
                oneTakeStrafeAnimator = a;
            }
            yield break;
        }

        Animator oneTakeStrafeAnimator;
        BossIdleLife oneTakeLife;
        AudioSource oneTakeHeart, oneTakeDrone;

        AudioSource MakeLoop(string n, AudioClip clip)
        {
            if (clip == null)
                return null;
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.clip = clip;
            a.loop = true;
            a.spatialBlend = 0f;
            a.volume = 0f;
            var g = GameAudioMixerService.SfxGroup;
            if (g != null)
                a.outputAudioMixerGroup = g;
            a.Play();
            return a;
        }

        IEnumerator CoLoopVolume(AudioSource a, float to, float seconds, float pitch)
        {
            if (a == null)
                yield break;
            float from = a.volume, fromPitch = a.pitch;
            float t = 0f;
            while (a != null && t < seconds)
            {
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / Mathf.Max(0.01f, seconds));
                a.volume = Mathf.Lerp(from, to, u);
                if (pitch > 0f)
                    a.pitch = Mathf.Lerp(fromPitch, pitch, u);
                yield return null;
            }
            if (a != null)
            {
                a.volume = to;
                if (to <= 0.001f)
                    a.Stop();
            }
        }
        BossIntroBodyAccent oneTakePlayerBody;

        static bool HasBool(Animator a, string n)
        {
            foreach (AnimatorControllerParameter prm in a.parameters)
                if (prm.type == AnimatorControllerParameterType.Bool && prm.name == n)
                    return true;
            return false;
        }

        static bool TryPlayerTrigger(GameObject player, string trig)
        {
            Animator a = player.GetComponentInChildren<Animator>(true);
            if (a == null || a.runtimeAnimatorController == null)
                return false;
            foreach (AnimatorControllerParameter prm in a.parameters)
                if (prm.type == AnimatorControllerParameterType.Trigger && prm.name == trig)
                {
                    a.SetTrigger(trig);
                    return true;
                }
            return false;
        }

        void PlayBraceSounds(BossIntroOneTakeProfile p, Vector3 at)
        {
            if (p.braceClothSfx != null)
                GameSfx.PlayAtPoint(p.braceClothSfx, at, p.braceVolume);
            if (p.braceWeaponSfx != null)
                StartCoroutine(CoSfxAfter(p.braceWeaponSfx, at, p.braceVolume, 0.12f));
            if (p.braceBreathSfx != null)
                StartCoroutine(CoSfxAfter(p.braceBreathSfx, at, p.braceVolume * 0.8f, 0.05f));
        }

        IEnumerator CoSfxAfter(AudioClip c, Vector3 at, float v, float delay)
        {
            yield return new WaitForSeconds(delay);
            GameSfx.PlayAtPoint(c, at, v);
        }

        IEnumerator CoNamePlate(BossIntroOneTakeProfile p)
        {
            yield return new WaitForSeconds(p.namePlateDelay);
            if (bossIsEncore)
            {
                // 強化版は名前だけ差し替える（異名はそのまま）
                BossNamePlate.Show(p.epithetJa, "怒れるマジャーク", p.epithetEn, GameStrings.Latin("MAJAK, ENRAGED", "MAJAK, ENFURECIDA"), p.namePlateSeconds);
                yield break;
            }
            BossNamePlate.Show(p.epithetJa, p.nameJa, p.epithetEn, p.nameEn, p.namePlateSeconds);
        }

        /// <summary>
        /// v5: ゲートから出てくる所のカメラ。落下の頭ではボスはまだゲートの面の奥（上）にいるので、
        /// そこを見に行くと何も無い天井を一瞬見上げてしまう（本人 17:04「急に上がるのでバグかと思う」）。
        /// ゲートを映した位置と向きのまま待ち、体の中心がゲートの中心を抜けたら、
        /// 見る先をゲート → ボスへなめらかに移し、そこから位置と画角も着地へ寄せる。
        /// </summary>
        IEnumerator CoV5GateHandoff(BossIntroOneTakeProfile p, Transform bossT, Vector3 gatePos, Vector3 holdPos, Vector3 landing, float bossH, float dropDur)
        {
            if (oneTakeRig == null) yield break;
            float t0 = Time.time;
            // ボスの体の中心。ただしゲートの中心より上は見上げない（まだ面の奥で見えていない所）
            Vector3 BossPoint()
            {
                Vector3 b = bossT != null ? bossT.position + Vector3.up * bossH * 0.45f : landing;
                b.y = Mathf.Min(b.y, gatePos.y);
                return b;
            }
            float hand = -1f; // 受け渡しを始めた時刻
            System.Func<Vector3> blendLook = () =>
            {
                Vector3 b = BossPoint();
                if (hand < 0f) return gatePos;
                float u = Mathf.Clamp01((Time.time - hand) / p.v5GateHandoffSeconds);
                u = u * u * (3f - 2f * u);
                return Vector3.Lerp(gatePos, b, u);
            };
            oneTakeRig.FollowLook(blendLook);
            // 足がゲートの面を抜けて見え始めるまで待つ（ゲートを映したまま）
            while (oneTakeRig != null && Time.time - t0 < dropDur * 0.7f)
            {
                if (bossT == null || bossT.position.y <= gatePos.y) break;
                yield return null;
            }
            hand = Time.time;
            float rest = Mathf.Max(0.2f, dropDur - (Time.time - t0));
            if (oneTakeRig != null)
            {
                oneTakeRig.MoveTo(holdPos, landing + Vector3.up * bossH * 0.5f, p.landFov, rest, p.fastFollowSmooth * 1.6f);
                oneTakeRig.FollowLook(blendLook); // MoveTo は見る先の関数を外すので、付け直す
            }
            if (p.log)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] v5 ゲート→ボスへ受け渡し（落下から {Time.time - t0:F2}s、残り {rest:F2}s）", this);
            yield return new WaitForSeconds(p.v5GateHandoffSeconds);
            // 受け渡しが終わったら、素直にボスを追う（着地の段がカメラを動かした後は触らない）
            if (oneTakeRig != null && Time.time - t0 < dropDur - 0.02f)
                oneTakeRig.FollowLook(BossPoint);
        }
    }
}
