using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>スペルイーター（PlayerDrainHoleSkill）の「狙う」部分: 口の向き・手で動かす操作・照準の回転・手の位置・カメラ。フィールドと Unity のイベントは PlayerDrainHoleSkill.cs。</summary>
public sealed partial class PlayerDrainHoleSkill
{
    /// <summary>構えている間だけ 1 未満を返す。それ以外は 1（＝何もしない）。</summary>
    float SustainedMoveSpeedProvider()
    {
        float m = !IsStanceActive ? 1f : steerActive ? steerMoveSpeedMultiplier : moveSpeedMultiplierWhileHeld;
        // 発動中は足を止める／遅くする（2026-11-19 本人「動きが硬い。発動中にプレイヤーは動かない方がいいかな」）。
        // 口が伸びて噛むまでは止まり、吸い寄せて待つ間・締めてゴクンの間は遅く歩ける。回避は別の経路なので効く
        if (EatMoveLimit && SpellEaterMode && SpellEaterMinimalRules.Enabled)
        {
            float target = 1f;
            if (castActive)
                target = Time.unscaledTime - castStartedUnscaled < EatStopSeconds ? EatReachMoveMul : EatChewMoveMul;
            else if (SpellEaterVisual.EatInProgress)
                target = EatChewMoveMul;
            // いきなり 0 にしない（22:50 自分で歩いて撮って確認: 走りから 1 コマで棒立ちになり、かえって硬く見えた）。短く滑って止まり、ゆっくり戻る
            if (Time.frameCount != _eatMoveFrame)
            {
                float dt = Mathf.Min(Time.unscaledTime - _eatMoveLastTime, 0.1f);
                _eatMoveLastTime = Time.unscaledTime;
                _eatMoveFrame = Time.frameCount;
                float rate = target < _eatMoveMul ? 1f / Mathf.Max(0.01f, EatBrakeSeconds) : 1f / Mathf.Max(0.01f, EatReleaseSeconds);
                _eatMoveMul = Mathf.MoveTowards(_eatMoveMul, target, rate * dt);
            }
            m = Mathf.Min(m, _eatMoveMul);
        }
        else _eatMoveMul = 1f;
        return m;
    }

    float _eatMoveMul = 1f, _eatMoveLastTime;
    int _eatMoveFrame = -1;
    /// <summary>止まるまでの滑り（秒）と、速さが戻るまで（秒）。</summary>
    public static float EatBrakeSeconds = 0.16f;
    public static float EatReleaseSeconds = 0.3f;

    /// <summary>ON: 発動中は足を止める／遅くする。OFF: 前のまま（自由に動ける）。</summary>
    public static bool EatMoveLimit = true;
    /// <summary>口が伸びて噛むまでの歩く速さの倍率（0 = 止まる）と、その長さ（秒）。</summary>
    public static float EatReachMoveMul = 0f;
    public static float EatStopSeconds = 0.5f;
    /// <summary>吸い寄せて待つ間・締めてゴクンの間の歩く速さの倍率。</summary>
    public static float EatChewMoveMul = 0.4f;
    /// <summary>ON: 食べている間も体は口の方を向いたまま。</summary>
    public static bool EatKeepFacing = true;
    /// <summary>口が出ている間に向きを変えられる速さ（度/秒）。0 以下で制限なし（前のまま）。</summary>
    public static float EatTurnDegreesPerSecond = 45f;   // 11-20 本人「全部直して」: 150 だとカメラを回し続けた時に体が 150〜230° 回った。出したらほぼ向きは固定
    /// <summary>発動の時に体が口の方へ振り向く速さ（度/秒）。0 以下で前のまま（一気に向く）。</summary>
    public static float EatBodyTurnDegreesPerSecond = 600f;
    /// <summary>腕を出す姿勢へ切り替わる長さ（秒）。設定のほうが長ければそちら。</summary>
    public static float EatCastPoseFadeInSeconds = 0.16f;
    bool _bodyLockEasing;
    Vector3 _bodyLockEased;
    float _bodyLockEaseTime;
    int _bodyLockEaseFrame = -1;

    /// <summary>構え中だけ度/秒の上限を返す。それ以外は 0（＝上限なし）。口を動かしている間は視点を回さないので 0。</summary>
    float SustainedLookSpeedProvider() =>
        IsStanceActive && !steerActive ? lookDegreesPerSecondWhileHeld : 0f;

    Vector3 BodyFacingLockProvider()
    {
        if (!lockBodyFacingWhileSpellEater || !SpellEaterMode || !isActiveAndEnabled)
            return Vector3.zero;
        if (castActive)
        {
            Vector3 f = castRotation * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude > 1e-6f)
            {
                // 発動の瞬間に体が一気に振り向かないよう、今の体の向きから決まった速さで回す
                // （11-19 検証: カメラと逆へ走っていると 1 コマで 90° 振り向いた。体を回す側は 1440°/秒で追うので、ここで行き先をゆっくり動かす）
                if (EatBodyTurnDegreesPerSecond > 0f && SpellEaterMode && SpellEaterMinimalRules.Enabled)
                {
                    if (!_bodyLockEasing)
                    {
                        Vector3 bf = transform.forward; bf.y = 0f;
                        _bodyLockEased = bf.sqrMagnitude > 1e-6f ? bf.normalized : f.normalized;
                        _bodyLockEasing = true;
                        _bodyLockEaseTime = Time.unscaledTime;
                    }
                    if (Time.frameCount != _bodyLockEaseFrame)
                    {
                        float dt = Mathf.Min(Time.unscaledTime - _bodyLockEaseTime, 0.1f);
                        _bodyLockEaseTime = Time.unscaledTime;
                        _bodyLockEaseFrame = Time.frameCount;
                        _bodyLockEased = Vector3.RotateTowards(_bodyLockEased, f.normalized, EatBodyTurnDegreesPerSecond * Mathf.Deg2Rad * dt, 0f);
                    }
                    _bodyFacingLockDir = _bodyLockEased;
                }
                else
                    _bodyFacingLockDir = f.normalized;
            }
            _bodyFacingLockUntil = Time.unscaledTime + bodyFacingLockReleaseSeconds;
            return _bodyFacingLockDir;
        }
        if (!(EatMoveLimit && EatKeepFacing && SpellEaterVisual.EatInProgress))
            _bodyLockEasing = false;   // 次の発動は、その時の体の向きから始める
        // 食べている間も体の向きは口の方のまま（22:50 確認: 食べている途中で歩くと体が進む方へ回り、開いた花が体のまわりを振り回された）。
        // 歩くと横歩き・後ずさりになる
        if (EatMoveLimit && EatKeepFacing && SpellEaterVisual.EatInProgress && _bodyFacingLockDir.sqrMagnitude > 0.5f)
        {
            _bodyFacingLockUntil = Time.unscaledTime + bodyFacingLockReleaseSeconds;
            return _bodyFacingLockDir;
        }
        return Time.unscaledTime < _bodyFacingLockUntil ? _bodyFacingLockDir : Vector3.zero;
    }

    Vector3 SustainedFacingDirectionProvider()
    {
        if (!steerActive || !castActive)
            return Vector3.zero;
        Vector3 f = castRotation * Vector3.forward;
        f.y = 0f;
        return f;
    }

    /// <summary>
    /// 視点の入力をカメラから借りて、口の狙いに足す。Update（カメラの LateUpdate より前）で毎フレーム呼ぶ。
    ///
    /// カメラは止まる。口が画面の端（steerPanStartYaw）を越えたぶんだけ、カメラがゆっくりそちらへ振れる。
    /// </summary>
    void TickMouthSteer()
    {
        // 2026-11-06 本人「スペルイーター発動中は少しスペルイーターを動かせるように。視点は動かさずに」: スペルイーターでも口を手で動かす
        // オートエイムで狙う物がある間は、視点で口を動かさない（カメラは自由・2026-11-19）
        bool want = steerMouthWithLook && (charging || castActive) && isActiveAndEnabled && !_autoAimLocked;
        var follow = want ? ResolveFollowCamera() : null;
        if (follow == null)
        {
            steerActive = false;
            return;
        }

        ThirdPersonFollowCamera.RequestLookCapture();
        Vector2 look = ThirdPersonFollowCamera.ConsumeCapturedLookDegrees();

        if (!steerActive)
        {
            // 入った瞬間は押した時点の狙いから始める。溜まっていた入力は捨てる。
            Quaternion start = castActive ? castRotation : chargeAimRotation;
            Vector3 f = start * Vector3.forward;
            steerYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            steerPitch = Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg;
            steerActive = true;
            return;
        }

        // 溜め中（0.08 秒）は向きを確定させたまま。動かすのは渦が出てから。
        if (!castActive)
            return;

        steerYaw += look.x * steerLookScale;
        steerPitch = Mathf.Clamp(steerPitch + look.y * steerLookScale, steerMinPitch, steerMaxPitch);

        float camYaw = follow.CurrentYawDegrees;
        float rel = Mathf.DeltaAngle(camYaw, steerYaw);
        float start2 = Mathf.Min(steerPanStartYaw, steerMaxYawFromCamera);
        float over = Mathf.Abs(rel) - start2;
        if (over > 0f && steerPanSharpness > 0f)
        {
            float k = 1f - Mathf.Exp(-steerPanSharpness * Time.unscaledDeltaTime);
            ThirdPersonFollowCamera.RequestCapturedYawNudge(Mathf.Sign(rel) * over * k);
        }

        rel = Mathf.Clamp(rel, -steerMaxYawFromCamera, steerMaxYawFromCamera);
        steerYaw = camYaw + rel;
    }

    static ThirdPersonFollowCamera ResolveFollowCamera()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return null;
        var follow = cam.GetComponent<ThirdPersonFollowCamera>();
        if (follow == null || !follow.isActiveAndEnabled || follow.UsesTopDownGameplayCamera)
            return null;
        return follow;
    }

    /// <summary>口の狙い（steerYaw / steerPitch）へ、castRotation を遅れて追いつかせる。</summary>
    Quaternion ResolveSteeredRotation()
    {
        Quaternion target = Quaternion.Euler(-steerPitch, steerYaw, 0f);
        if (steerFollowSharpness <= 0f)
            return target;
        float k = 1f - Mathf.Exp(-steerFollowSharpness * Time.unscaledDeltaTime);
        return Quaternion.Slerp(castRotation, target, k);
    }

    /// <summary>構え中は体もカメラを向く。渦・視点・体を同じ方向に揃えるため。</summary>
    bool SustainedFacingProvider() => IsStanceActive;

    /// <summary>溜め中、体ごとゆっくり狙う向きへ回す。上下は体を傾けず、水平だけ回す。</summary>
    void TurnBodyTowardAim()
    {
        Vector3 flat = chargeAimRotation * Vector3.forward;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f)
            return;

        Quaternion target = Quaternion.LookRotation(flat.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation, target, bodyTurnDegreesPerSecond * Time.unscaledDeltaTime);
    }

    /// <summary>
    /// 押しっぱなしの間、渦の根元を手に、向きをカメラに追従させる。
    ///
    /// 発動時に固定していた castOriginWorld / castRotation を毎フレーム引き直すだけ。
    /// 押し出しの距離計算（reach）はこの原点からの相対なので、
    /// 歩けば口も一緒に付いてくるし、振り向けば口も回る。
    /// </summary>
    void TickFollowAim()
    {
        // オートエイムで狙っている間は、狙った物を追う向きが優先（2026-11-19）
        if (TickAutoAimTrack())
            return;

        Vector3 hand = ResolveHandWorldPosition();

        if (steerActive)
        {
            castRotation = ResolveSteeredRotation();
            castOriginWorld = hand + castRotation * Vector3.forward * handForwardOffset;
            return;
        }

        Quaternion aim = ResolveCastRotation(hand);

        // 発動中にカメラを振り回すと、口と首と体が同じ速さでぐるぐる回った（23:10 検証: 6m の首が 1 コマ 64°・1 回で 367° 回った）。
        // 口が出ている間は、向きはゆっくりしか変えられない
        float turn = sustainTurnDegreesPerSecond;
        if (turn <= 0f && EatMoveLimit && SpellEaterMode && SpellEaterMinimalRules.Enabled) turn = EatTurnDegreesPerSecond;
        castRotation = turn > 0f
            ? Quaternion.RotateTowards(
                castRotation, aim, turn * Time.unscaledDeltaTime)
            : aim;

        castOriginWorld = hand + castRotation * Vector3.forward * handForwardOffset;
    }

    static Vector3 ResolveCameraPoint()
    {
        Camera cam = Camera.main;
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    /// <summary>
    /// カメラの構えを始める。ADS（肩越しに寄る）なら溜め始めから、従来の構えなら発動時から。
    /// 既に ADS で構えているときは、発動時に掛け直さない（寄りが途中で跳ねるため）。
    /// </summary>
    void BeginCastCameraFraming(bool fromCharge)
    {
        if (!castCameraFraming)
            return;

        // ADS は TickAdsCamera が毎フレーム距離を縮めるだけ。ここでは何も掛けない。
        if (castCameraAds && !IsTopDownCamera())
            return;

        if (fromCharge)
            return;

        DrainHoleCastFraming.Begin(
            transform,
            castFramingShoulder,
            castFramingPushIn,
            castFramingYaw,
            castFramingFovDelta,
            castFramingLift,
            castFramingInSeconds,
            castFramingOutSeconds);

        castFramingActive = true;
    }

    static bool IsTopDownCamera()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return false;
        var follow = cam.GetComponent<ThirdPersonFollowCamera>();
        return follow != null && follow.UsesTopDownGameplayCamera;
    }

    /// <summary>
    /// 発動中（溜め〜渦が消えきるまで）だけ、追従カメラを少し寄せる。毎フレーム呼ぶ。
    /// 追従カメラの LateUpdate（実行順 75）より前に要求しておく必要があるので Update から呼ぶ。
    /// </summary>
    void TickAdsCamera()
    {
        if (!castCameraAds || adsPushIn <= 0f)
            return;

        if (!(charging || castActive || returningToHand))
            return;

        Camera cam = Camera.main;
        if (cam == null)
            return;

        var follow = cam.GetComponent<ThirdPersonFollowCamera>();
        if (follow == null || follow.UsesTopDownGameplayCamera)
            return;

        follow.RequestCloserDistance(adsPushIn);
        follow.RequestShoulderOffset(adsShoulder);
    }

    // ─────────────────────────────────────────────
    // 形状
    // ─────────────────────────────────────────────

    /// <summary>
    /// 向きを持った箱を、ワールド軸に沿った <see cref="Bounds"/> へ潰す。
    ///
    /// これは<b>粗い足切り専用</b>。斜めを向くと実際の渦よりかなり大きい箱になる
    /// （yaw 45° で体積 2.8 倍、yaw45°+pitch45° で 5.4 倍）ので、
    /// 当たったかどうかの最終判断には使わない。
    /// そちらは <see cref="PlayerAbsorbGeometry.OrientedBoxIntersectsCollider"/> が
    /// 向き付きの箱で決める。
    /// </summary>
    Bounds BuildWorldAlignedBounds() =>
        PlayerAbsorbState.BuildEnclosingBounds(currentBoxCenter, castRotation, currentBoxSize);

    /// <summary>
    /// 渦を押し出す向き。カーソルが指している点へ、手元から向ける。
    ///
    /// 照準の取り方は <see cref="PlayerAimUtility"/> に任せる。自前で書くと
    ///
    ///   ・カーソルがロックされているか（Move モード）で画面中央かマウス座標かが変わる
    ///   ・Camera.main がタグ未設定で null になる
    ///   ・レイが<b>自分の体に当たる</b>ので狙点が手元に張り付く
    ///
    /// の3つを全部踏む。実際、最初の実装は3つ目を踏んで
    /// 「カーソルではなく今向いている方向へ出る」状態になっていた。
    ///
    /// ただし上下は自前で扱う。<see cref="PlayerAimUtility.TryResolveCursorAimDirection"/> は
    /// 水平に潰してしまうが、こちらは頭上から降ってくる攻撃も受けたいので
    /// ピッチを残す（<see cref="maxPitchDegrees"/> で頭打ちにする）。
    ///
    /// <b>ピッチを残すと視差が出る。</b>レイはカメラ（目の高さ）から、渦は手から出るので、
    /// 狙点が近いほど両者の高さの差が短い水平距離で割られ、仰角が跳ね上がる。
    /// 敵の目の前で撃つと真上へ出るのはこれが原因だった。
    /// 狙点をレイの <see cref="minAimRayDistanceMeters"/> 先に置いて潰してある。
    /// </summary>
    /// <summary>スペルイーターが上へ向ける限界（度・2026-11-14）。手は胸の高さなので、ほぼ水平で敵の体に当たる。</summary>
    public static float SpellEaterMaxUpPitch = 4f;

    Quaternion ResolveCastRotation(Vector3 fromWorld)
    {
        Vector3 fallback = transform.forward;
        fallback.y = 0f;
        if (fallback.sqrMagnitude < 1e-4f)
            fallback = Vector3.forward;
        fallback.Normalize();

        if (!aimWithCrosshair)
            return Quaternion.LookRotation(fallback, Vector3.up);

        Camera cam = PlayerAimUtility.ResolveAimCamera(aimCamera);
        if (cam == null)
        {
            // 黙って正面へ落とすと「カーソルが効いていない」に気づけない。
            Debug.LogWarning(
                $"[{nameof(PlayerDrainHoleSkill)}] {name}: 照準カメラが見つからないので正面へ出す。"
                + " Aim Camera を割り当てるか、カメラに MainCamera タグを付けること。", this);
            return Quaternion.LookRotation(fallback, Vector3.up);
        }

        // 自分の体・武器はレイから除外される。ここが抜けると狙点が手元に張り付く。
        //
        // 近くの物に当たっても狙点はレイの minAimRayDistanceMeters 先に置く。
        // これが無いと、敵が近いほど狙点が手のすぐ前に来て仰角が跳ね上がり、
        // 「目の前の敵に合わせたのに真上へ出る」になる（フィールドの説明を参照）。
        Vector3 aimPoint = PlayerAimUtility.ResolveCursorWorldPoint(
            cam, transform, crosshairAimMaxDistance, crosshairAimMask,
            minAimRayDistanceMeters);

        Vector3 dir = aimPoint - fromWorld;

        // ここまで来て潰れているのは、カメラと手が同じ場所にあるときだけ。
        if (dir.sqrMagnitude < 1e-6f)
            return Quaternion.LookRotation(fallback, Vector3.up);

        dir.Normalize();

        // 上下の限界。真下へ向けられると自分の足元に渦を置けてしまう。
        Vector3 flat = new(dir.x, 0f, dir.z);
        if (flat.sqrMagnitude < 1e-6f)
            flat = fallback;
        flat.Normalize();

        float pitch = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
        float limit = Mathf.Clamp(maxPitchDegrees, 0f, 89f);
        // スペルイーター（最小版・2026-11-14 本人「上を向きすぎてて、全然吸収できない」）:
        // 照準は画面の真ん中＝体より上なので、遠くの照準点へ向けると口が敵の頭の上を通っていた。
        // 上はほぼ水平まで（SpellEaterMaxUpPitch）、下は半分だけ効かせる
        if (SpellEaterMode && SpellEaterMinimalRules.Enabled)
        {
            float p2 = pitch > 0f ? Mathf.Min(pitch, SpellEaterMaxUpPitch) : Mathf.Max(pitch * 0.6f, -limit);
            if (!Mathf.Approximately(p2, pitch))
            {
                float r = p2 * Mathf.Deg2Rad;
                dir = (flat * Mathf.Cos(r) + Vector3.up * Mathf.Sin(r)).normalized;
                pitch = p2;
            }
        }
        if (Mathf.Abs(pitch) > limit)
        {
            float clamped = Mathf.Sign(pitch) * limit * Mathf.Deg2Rad;
            dir = flat * Mathf.Cos(clamped) + Vector3.up * Mathf.Sin(clamped);
            dir.Normalize();
        }

        // 上を向いたときに roll が反転しないよう、up はワールド上方向から作る。
        Vector3 right = Vector3.Cross(Vector3.up, dir);
        if (right.sqrMagnitude < 1e-6f)
            right = Vector3.Cross(transform.forward, dir);
        if (right.sqrMagnitude < 1e-6f)
            return Quaternion.LookRotation(dir, Vector3.up);

        Vector3 up = Vector3.Cross(dir, right.normalized);
        Quaternion result = Quaternion.LookRotation(dir, up.normalized);

        if (logAim)
        {
            float pitchOut = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
            float offFacing = Vector3.Angle(fallback, new Vector3(dir.x, 0f, dir.z));
            Debug.Log(
                $"[{nameof(PlayerDrainHoleSkill)}] 照準: 狙点={aimPoint.ToString("F2")} "
                + $"ピッチ={pitchOut:F1}° 正面とのズレ={offFacing:F1}° "
                + $"カーソル={(Cursor.lockState == CursorLockMode.Locked ? "ロック(画面中央)" : "フリー(マウス座標)")}",
                this);
        }

        return result;
    }

    Vector3 ResolveHandWorldPosition()
    {
        if (handTransform != null)
            return handTransform.position;

        return transform.position + Vector3.up * Mathf.Max(0f, handHeightFallback);
    }

    /// <summary>
    /// 渦を出す手を探す。
    ///
    /// <b>このプロジェクトのリグは Generic（Humanoid ではない）。</b>
    /// なので <see cref="Animator.GetBoneTransform"/> は常に null を返す。
    /// ボーン名で直接探すしかない。見つからないと足元＋固定高さから出るので、
    /// 「手から出ていない」に気づけるよう警告を出す。
    /// </summary>
    void ResolveHandTransform()
    {
        if (handTransform != null)
            return;

        // Humanoid なら素直に取れる（将来リグを差し替えたとき用）。
        if (animator != null && animator.isHuman)
        {
            handTransform = animator.GetBoneTransform(HumanBodyBones.LeftHand)
                ?? animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (handTransform != null)
                return;
        }

        // Generic リグ。左手を優先する ―― 剣は右手（hand.R/WeaponPosition）に持っているので、
        // 右手から出すと武器と場所が競合して、渦が剣に刺さって見える。
        // 名前だけで探すと右手の同名ノード（VfxAnchor は左右にある）を掴むので、
        // 必ず hand.L の下にあることを確かめる。
        string[] candidates = { "LeftHandPosition", "VfxAnchor", "hand.L" };
        Transform[] all = GetComponentsInChildren<Transform>(true);

        for (int c = 0; c < candidates.Length && handTransform == null; c++)
        {
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name != candidates[c])
                    continue;
                if (!IsUnderLeftHand(all[i]))
                    continue;

                handTransform = all[i];
                break;
            }
        }

        // 左手が無いリグのための保険。
        if (handTransform == null)
        {
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name != "Socket_Hand_R" && all[i].name != "hand.R")
                    continue;

                handTransform = all[i];
                break;
            }
        }

        if (handTransform == null)
        {
            Debug.LogWarning(
                $"[{nameof(PlayerDrainHoleSkill)}] {name}: 手のボーンが見つかりません。"
                + $" 足元＋{handHeightFallback:F2}m から渦が出ます。"
                + " Hand Transform に手のボーンを割り当ててください。", this);
        }
    }

    /// <summary>
    /// そのボーンが左手の下にぶら下がっているか。
    /// VfxAnchor は左右どちらの手にもあるので、名前だけでは右手を掴んでしまう。
    /// </summary>
    static bool IsUnderLeftHand(Transform candidate)
    {
        for (Transform t = candidate; t != null; t = t.parent)
        {
            if (t.name == "hand.L")
                return true;
            if (t.name == "hand.R")
                return false;
        }

        return false;
    }
}
