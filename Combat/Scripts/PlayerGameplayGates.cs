using System;
using UnityEngine;

/// <summary>
/// 移動・攻撃・カメラが共有する静的ゲート。
/// </summary>
public static class PlayerGameplayGates
{
    public static Func<bool> BlockPrimaryAttackInput;

    // ── スキル発動中は動けない（2026-11-04）──────────────────────
    //
    // 本人 11/04「スキルは全部発動中は動けなくしよう。今動けるから低クオリティに感じるのかも」
    // 決めたこと: 詠唱（溜め・構え・置き場所選び）から撃ち終わりまで、歩けない・走れない。体は照準へ回る。回避で中断できるのは今のまま。
    // PlayerSkillLocomotionLock（移動も回転も止める）と違って、こちらは回転を止めない。
    // 技ごとの「今、発動中か」を登録してもらい、どれか 1 つでも true なら止める。

    static readonly System.Collections.Generic.List<Func<bool>> s_skillCastRootProviders = new();

    /// <summary>OFF で前の動き（溜めながら・構えながら歩ける）。</summary>
    public static bool SkillCastRootEnabled = true;

    public static void RegisterSkillCastRoot(Func<bool> provider)
    {
        if (provider != null && !s_skillCastRootProviders.Contains(provider))
            s_skillCastRootProviders.Add(provider);
    }

    public static void UnregisterSkillCastRoot(Func<bool> provider)
    {
        if (provider != null)
            s_skillCastRootProviders.Remove(provider);
    }

    /// <summary>スキルの発動中（詠唱〜撃ち終わり）で、足を止めているか。</summary>
    public static bool SkillCastRooted
    {
        get
        {
            if (!SkillCastRootEnabled)
                return false;
            for (int i = s_skillCastRootProviders.Count - 1; i >= 0; i--)
            {
                Func<bool> p = s_skillCastRootProviders[i];
                try
                {
                    if (p != null && p())
                        return true;
                }
                catch (Exception)
                {
                    s_skillCastRootProviders.RemoveAt(i);
                }
            }
            return false;
        }
    }

    public static bool ShouldBlockPrimaryAttackInput =>
        (BlockPrimaryAttackInput != null && BlockPrimaryAttackInput()) || WeaponSwapCommitPending
        || PlayerHeldStakeVisual.IsHeld;   // 杭を構えている間、攻撃ボタンは杭を投げる（2026-11-09）

    /// <summary>
    /// 持ち替えで手を背中へ回している一瞬（武器が入れ替わる前）。
    /// ここで攻撃が始まると旧武器のモーションで振り出し、途中で武器だけ変わってしまうので止める。
    /// 入れ替わった後は攻撃で持ち替えモーションを打ち切れる。
    /// </summary>
    public static bool WeaponSwapCommitPending;

    public static Func<bool> IsCombatFocusActive;
    public static bool CombatFocusActive => IsCombatFocusActive != null && IsCombatFocusActive();

    public static Func<bool> IsCombatCrosshairFocusActive;
    public static bool CombatCrosshairFocusActive =>
        IsCombatCrosshairFocusActive != null && IsCombatCrosshairFocusActive();

    public static Func<bool> IsParryGuardHeld;
    public static bool ParryGuardHeld => IsParryGuardHeld != null && IsParryGuardHeld();

    public static Func<float> ParryGuardMoveSpeedMultiplier;
    public static float GetParryGuardMoveSpeedMultiplier()
    {
        if (!ParryGuardHeld || ParryGuardMoveSpeedMultiplier == null)
            return 1f;
        return Mathf.Clamp(ParryGuardMoveSpeedMultiplier(), 0.15f, 1f);
    }

    public static Func<float> CombatCrosshairMoveSpeedMultiplier;
    public static float GetCombatCrosshairMoveSpeedMultiplier()
    {
        if (!CombatCrosshairFocusActive || CombatCrosshairMoveSpeedMultiplier == null)
            return 1f;
        return Mathf.Clamp(CombatCrosshairMoveSpeedMultiplier(), 0.15f, 1.25f);
    }

    public static Func<float> CombatFocusMoveSpeedMultiplier;
    public static float GetCombatFocusMoveSpeedMultiplier()
    {
        if (!CombatFocusActive || CombatFocusMoveSpeedMultiplier == null)
            return 1f;
        return Mathf.Clamp(CombatFocusMoveSpeedMultiplier(), 0.15f, 1f);
    }

    // ── 構え続ける技（ドレインホールの押しっぱなし）────────────────
    //
    // 上の3つと違って、これは<b>移動の分岐に関係なく</b>掛かる。
    // 上のものは Strafe 歩き中しか適用されていないので、
    // 走りながら構えられる技には効かない。
    //
    // 視点のほうを別に持っているのが肝。渦の追従を遅らせる作りにすると
    // 「見ている方向と口の向きがズレる」ので、遅くするのは視点そのもの。
    // そうすれば画面の中央が常に口の向きと一致したまま、重さだけが出る。

    public static Func<float> SustainedSkillMoveSpeedMultiplier;
    public static float GetSustainedSkillMoveSpeedMultiplier()
    {
        if (SustainedSkillMoveSpeedMultiplier == null)
            return 1f;
        // 下限 0: ドレインホールの口を手で動かしている間は足を止める（2026-10-27）。
        return Mathf.Clamp(SustainedSkillMoveSpeedMultiplier(), 0f, 1f);
    }

    // ── 杖の詠唱（上半身レイヤー）──────────────────────────────
    //
    // 杖は「歩きながら撃てる代わりに、詠唱が終わるまで身を守れない」武器。
    // 撃つこと自体は歩行を止めないので、リターンではなく<b>詠唱中の無防備さ</b>で
    // 値段を払わせる。詠唱窓は「入力した瞬間 → 弾が出る瞬間」だけで、
    // 撃った後の後隙は取らない（撃ち終えたら即座に動けるほうが、
    // 「歩きながら撃てる」という取り柄と噛み合う）。
    //
    // 上の SustainedSkill と役割は似ているが、あちらは単一 slot を
    // ドレインホールが握っているので相乗りできない。減速を掛ける場所
    // （移動分岐の外）だけ揃えてある。

    public static Func<bool> IsStaffCasting;
    public static bool StaffCasting => IsStaffCasting != null && IsStaffCasting();

    public static Func<float> StaffCastMoveSpeedMultiplier;
    public static float GetStaffCastMoveSpeedMultiplier()
    {
        if (!StaffCasting || StaffCastMoveSpeedMultiplier == null)
            return 1f;
        return Mathf.Clamp(StaffCastMoveSpeedMultiplier(), 0.1f, 1f);
    }

    /// <summary>
    /// 構え中の視点の<b>絶対上限</b>（度/秒）。0 以下で無制限。
    ///
    /// 倍率ではなく上限なのが要点。倍率だと感度設定を上げた人ほど速く回れてしまい、
    /// マウスを速く振れば結局どこへでも向き直れるので、制限として成立しない。
    /// 度/秒で頭を打たせれば、感度も振り幅も関係なく<b>全員が同じ速度</b>になる。
    /// </summary>
    public static Func<float> SustainedSkillLookDegreesPerSecond;
    public static float GetSustainedSkillLookDegreesPerSecond()
    {
        if (SustainedSkillLookDegreesPerSecond == null)
            return 0f;
        return Mathf.Max(0f, SustainedSkillLookDegreesPerSecond());
    }

    /// <summary>
    /// 構え中は体もカメラ（＝技の向き）を向く。
    ///
    /// 技だけが視点を向いて体が別を向いていると、
    /// 「自分の正面ではない所に口が開いている」絵になって気持ち悪い。
    /// 渦・視点・体の3つが常に同じ方向を指しているのが、この技の読みやすさの前提。
    /// </summary>
    public static Func<bool> IsSustainedSkillFacingCamera;
    public static bool SustainedSkillFacingCamera =>
        IsSustainedSkillFacingCamera != null && IsSustainedSkillFacingCamera();

    /// <summary>
    /// 構え中に体が向く水平の向き（カメラの代わり）。ゼロを返すとカメラを向く。
    /// ドレインホールの口を手で動かしている間は、体は口のほうを向く（2026-10-27）。
    /// </summary>
    public static Func<Vector3> SustainedSkillFacingDirectionOverride;

    /// <summary>
    /// 体の向きの固定（2026-11-05）。ゼロ以外を返している間、体は移動方向へ向き直らず、この水平の向きを向いたままになる。
    /// 足は横歩き・後ろ歩きの絵（ストレイフ）にする。スペルイーターを出している間に使う ―― 後ろへ下がると体が後ろを向いて、
    /// 口が体にめり込んでいた（本人「体の向きは W を押したときの向きのままになるようにしたい」）。
    /// </summary>
    public static Func<Vector3> BodyFacingLock;
    public static bool TryGetBodyFacingLock(out Vector3 flatDirection)
    {
        flatDirection = BodyFacingLock != null ? BodyFacingLock() : Vector3.zero;
        flatDirection.y = 0f;
        if (flatDirection.sqrMagnitude < 1e-6f)
            return false;
        flatDirection.Normalize();
        return true;
    }
    public static bool TryGetSustainedSkillFacingOverride(out Vector3 flatDirection)
    {
        flatDirection = SustainedSkillFacingDirectionOverride != null
            ? SustainedSkillFacingDirectionOverride()
            : Vector3.zero;
        flatDirection.y = 0f;
        if (flatDirection.sqrMagnitude < 1e-6f)
            return false;
        flatDirection.Normalize();
        return true;
    }

    /// <summary>
    /// 撃つ間は体を前（カメラ＝照準の向き）へ向ける。杖の詠唱・溜め・一斉射、スキルの詠唱・長押し連射の間、撃ち手が呼び続ける。
    /// 時刻で持つので、複数の撃ち手が同時に頼んでも取り合わない（いちばん遅い期限まで向く）。
    /// </summary>
    public static void RequestCastFacing(float seconds)
    {
        float until = UnityEngine.Time.unscaledTime + UnityEngine.Mathf.Max(0f, seconds);
        if (until > s_castFacingUntilUnscaled)
            s_castFacingUntilUnscaled = until;
    }

    static float s_castFacingUntilUnscaled;

    /// <summary>いま撃っていて、体を前へ向けるべきか。</summary>
    public static bool CastFacingActive => UnityEngine.Time.unscaledTime < s_castFacingUntilUnscaled;

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCastFacing() => s_castFacingUntilUnscaled = 0f;

    public static Func<bool> BlockSprintWhileCombatFocus;
    public static bool ShouldBlockSprintForCombatFocus =>
        BlockSprintWhileCombatFocus != null && BlockSprintWhileCombatFocus();

    public static Func<Transform> CombatFocusCameraTarget;
    public static Func<Vector3> CombatFocusAimWorldPoint;
    public static Func<Vector2> CombatFocusCameraRelativeMoveInput;

    // ロックオン（ターゲット保持）は廃止した。
    // 中クリック／R3 は EnemyViewResetSystem の「敵の方へ視点を向け直す」だけになり、
    // 状態を持たないので移動・攻撃・UI 側から参照するゲートも要らない。

    /// <summary>原神型の近接自動索敵（攻撃時のみ・カメラ非ロック）。</summary>
    public static Func<bool> IsCombatMeleeAutoTargetActive;
    public static bool CombatMeleeAutoTargetActive =>
        IsCombatMeleeAutoTargetActive != null && IsCombatMeleeAutoTargetActive();

    public static Func<Transform> CombatMeleeAutoTarget;
    public static Func<Vector3> CombatMeleeAutoTargetAimPoint;

    /// <summary>ダッシュ中のカメラ引き（0〜1）。Run 加速ブレンドと連動。</summary>
    public static Func<float> LocomotionRunCameraBlend;
    public static float GetLocomotionRunCameraBlend()
    {
        if (LocomotionRunCameraBlend == null)
            return 0f;
        return Mathf.Clamp01(LocomotionRunCameraBlend());
    }

    /// <summary>Shift ブースト中か（カメラ引きはこれだけで判定）。</summary>
    public static Func<bool> LocomotionBoostActive;
    public static bool GetLocomotionBoostActive() =>
        LocomotionBoostActive != null && LocomotionBoostActive();

    /// <summary>スタミナ残量（0〜1）。未接続時は 1。</summary>
    public static Func<float> LocomotionStaminaNormalized;
    public static float GetLocomotionStaminaNormalized()
    {
        if (LocomotionStaminaNormalized == null)
            return 1f;
        return Mathf.Clamp01(LocomotionStaminaNormalized());
    }

    /// <summary>カメラ方向へ走っている度合い（0=無し, 1=手前ダッシュ）。</summary>
    public static Func<float> LocomotionTowardCameraMoveBlend;
    public static float GetLocomotionTowardCameraMoveBlend()
    {
        if (LocomotionTowardCameraMoveBlend == null)
            return 0f;
        return Mathf.Clamp01(LocomotionTowardCameraMoveBlend());
    }

    /// <summary>乗り物に乗っているか（カメラ追従の高速モード）。</summary>
    public static Func<bool> VehicleRidingActive;
    public static bool GetVehicleRidingActive() =>
        VehicleRidingActive != null && VehicleRidingActive();

    /// <summary>乗り物の水平速度（km/h）。</summary>
    public static Func<float> VehicleCameraSpeedKmh;
    public static float GetVehicleCameraSpeedKmh()
    {
        if (VehicleCameraSpeedKmh == null)
            return 0f;
        return Mathf.Max(0f, VehicleCameraSpeedKmh());
    }

    /// <summary>乗り物の水平速度ベクトル（m/s）。</summary>
    public static Func<Vector3> VehicleCameraVelocity;
    public static Vector3 GetVehicleCameraVelocity()
    {
        if (VehicleCameraVelocity == null)
            return Vector3.zero;

        Vector3 v = VehicleCameraVelocity();
        v.y = 0f;
        return v;
    }

    public static bool KnockbackLockActive => PlayerKnockbackController.IsKnockbackLockActive;

    /// <summary>回避中、突進スキル中は移動・攻撃などを止める。</summary>
    public static bool DodgeLockActive =>
        PlayerDodgeController.IsDodging
        || PlayerSpinChargeSkill.IsDashing
        || PlayerSpinChargeSkill.IsAimingLocked // 突風突進の溜めは歩ける（2026-10-15）
        || PlayerSpinChargeSkill.IsHitRecovering // 敵に当てた突進のあとの硬直（2026-10-29）
        || MagicStakeGrapple.IsPulling // 杭に引かれている間（2026-11-09）
        || PlayerLedgeMantle.IsMantling; // 縁をよじ登っている間（2026-11-10）

    /// <summary>スキルモーション中は移動・回転を止める。</summary>
    public static bool SkillLocomotionLockActive => PlayerSkillLocomotionLock.IsActive;

    // ── 割り込み行動（アイテム使用・武器の持ち替え）────────────────
    //
    // 攻撃でも移動でもない「その場で差し込む行動」は、体が空いているときだけ許す。
    // 以前はアイテム使用が「アイテム演出の再生中」しか見ておらず、
    // ダウン中・演出カメラ中・攻撃モーション中でも回復が飲めていた。
    // 条件をここ一か所に寄せておけば、差し込み行動を増やしても判定がばらけない。

    public enum BodyActionBlock
    {
        None,
        /// <summary>演出カメラ・ゲーム案内・ロード明け・ゲームオーバー等。</summary>
        Presentation,
        /// <summary>死亡中・復活の起き上がり中。</summary>
        Dead,
        /// <summary>被弾ののけぞり〜吹っ飛び〜ダウン〜起き上がり。</summary>
        Knockback,
        /// <summary>攻撃・回避・パリィ・スキル・詠唱・アイテム演出の最中。</summary>
        Busy,
    }

    /// <summary>今、割り込み行動を止めている理由。止めていなければ None。</summary>
    public static BodyActionBlock GetBodyActionBlock()
    {
        if (IsPresentationBlockingBody())
            return BodyActionBlock.Presentation;

        ResolvePlayerRefs();

        if (IsPlayerDeadOrReviving())
            return BodyActionBlock.Dead;

        if (KnockbackLockActive || (s_playerCombatGate != null && s_playerCombatGate.IsKnockbackLocked))
            return BodyActionBlock.Knockback;

        if (IsPlayerBodyBusy())
            return BodyActionBlock.Busy;

        return BodyActionBlock.None;
    }

    public static bool CanPerformBodyAction => GetBodyActionBlock() == BodyActionBlock.None;

    /// <summary>
    /// 断った理由として画面に出す文言のキー。演出中は何も出さない
    /// （カメラ演出の上に「使えません」が被ると、演出を邪魔するだけなので）。
    /// </summary>
    public static string GetBodyActionBlockReasonKey(BodyActionBlock block) =>
        block == BodyActionBlock.None || block == BodyActionBlock.Presentation
            ? null
            : "error.cannot_act_now";

    static bool IsPresentationBlockingBody() =>
        PlayerInputModeState.IsCinematicBlockActive
        || PlayerInputModeState.IsGameplayGuideLocked
        || PlayerInputModeState.IsEntryLoadingBlockActive
        || GameOverSequenceController.IsPlaying
        || DemoEndingSequenceController.IsPlaying
        || PlayerDeathDungeonReturn.IsRestartingAfterDeath;

    static bool IsPlayerDeadOrReviving()
    {
        if (s_playerHealth != null && s_playerHealth.IsDead)
            return true;

        return s_playerDeathPresenter != null && s_playerDeathPresenter.IsReviveSequenceRunning;
    }

    static bool IsPlayerBodyBusy()
    {
        if (SimpleSwordAttack.IsAttackMotionActive
            || PlayerPlungeAttack.IsPlungeActive
            || DodgeLockActive
            || SkillLocomotionLockActive
            || StaffCasting
            || SustainedSkillFacingCamera
            || ParryGuardHeld
            || PlayerParryState.IsParryInputLocked()
            || ItemUsePresentationRunner.IsPlaying
            || PlayerWeaponSwapInput.IsSwapMotionActive)
            return true;

        return s_playerCombatGate != null
            && (s_playerCombatGate.IsMeleeActive || s_playerCombatGate.IsSkillCasting);
    }

    // プレイヤー参照はボタンを押したときにだけ引く。シーンをまたぐと
    // 破棄済みになるので、Unity の null 判定で毎回生存を確かめてから使う。
    static GameObject s_player;
    static Health s_playerHealth;
    static PlayerDeathAnimationOnHealthZero s_playerDeathPresenter;
    static UnitCombatActionGate s_playerCombatGate;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetPlayerRefs()
    {
        s_player = null;
        s_playerHealth = null;
        s_playerDeathPresenter = null;
        s_playerCombatGate = null;
    }

    static void ResolvePlayerRefs()
    {
        if (s_player != null)
            return;

        s_player = GameObject.FindGameObjectWithTag("Player");
        if (s_player == null)
        {
            s_playerHealth = null;
            s_playerDeathPresenter = null;
            s_playerCombatGate = null;
            return;
        }

        s_playerHealth = s_player.GetComponentInChildren<Health>(true);
        s_playerDeathPresenter = s_player.GetComponentInChildren<PlayerDeathAnimationOnHealthZero>(true);
        s_playerCombatGate = UnitCombatActionGate.FindFor(s_player.transform);
    }
}

/// <summary>
/// 近接オートターゲット等の注視先。未割り当てでよい。
/// </summary>
public interface IFocusTargetProvider
{
    Transform CurrentFocusTarget { get; }
}
