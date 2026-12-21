using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>突進（EnemyTelegraphedSpinCharge）の「風の突進」部分（2026-10-15）: 風を集める魔法陣・吸われたときの処理・発射・風の突進ポーズ。フィールドと Unity のイベントは EnemyTelegraphedSpinCharge.cs。</summary>
public partial class EnemyTelegraphedSpinCharge
{
    // ------------------------------------------------------ 風の突進（2026-10-15）

    Vector3 WindDirection()
    {
        Vector3 dir = _dashDir.sqrMagnitude > 1e-4f ? _dashDir : transform.forward;
        dir.y = 0f;
        return dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
    }

    /// <summary>溜め始め。体のまわりに風を集め、背中に魔法陣を出す。</summary>
    void BeginWindGather(Transform target)
    {
        if (!windRush)
            return;
        _windTarget = target;
        Vector3 dir = WindDirection();
        if (_windFx != null)
            _windFx.BeginGather(dir);
        if (windMagicCircle != null)
        {
            _windCircle = MagicCircleController.For(transform);
            _windCircle.FadeNearCrosshair = false;
            MagicCircleStyle circle = rushElement == RushElement.White ? PlayerSpinChargeSkill.WhiteRushCircle(windMagicCircle) : windMagicCircle;
            _windCircle.Show(circle, null, null, charging: true, minVisibleSeconds: 0.3f);
            PoseWindCircle(dir, 0f);
            // 魔法陣が先に「ぱっ」と現れる（力はこのあと陣へ集まり始める）
            if (gatherIntoCircle)
                _windCircle.Pulse(0.35f);
        }
        _windFullPulsed = false;
        AnchorGatherToCircle(dir);
    }

    void TickWindGather(float t01)
    {
        if (!windRush)
            return;
        Vector3 dir = WindDirection();
        if (_windFx != null)
            _windFx.TickGather(t01, dir);
        PoseWindCircle(dir, t01);
        AnchorGatherToCircle(dir);
        // 満ちきった瞬間、陣がひと呼吸強く光る（放つ合図）
        if (!_windFullPulsed && t01 >= 0.97f && _windCircle != null)
        {
            _windFullPulsed = true;
            _windCircle.Pulse(0.45f);
        }
    }

    /// <summary>
    /// 溜めの力（巻き・吸い込まれる線・属性の粒）を体ではなく魔法陣へ集める（2026-10-28 本人「魔方陣を先に出して、魔方陣に力が溜まってるように」）。
    /// 魔法陣が無いときは今まで通り体のまわり。
    /// </summary>
    void AnchorGatherToCircle(Vector3 dir)
    {
        if (_windFx == null || _windCircle == null || !gatherIntoCircle)
            return;
        Vector3 c = _windCircle.IsVisible ? _windCircle.CenterWorld : WindCircleCenter(dir);
        _windFx.SetGatherAnchor(c, dir, _windCircle.RadiusWorld);
    }

    Vector3 WindCircleCenter(Vector3 dir)
    {
        float along = windCircleFrontOffset;
        if (windCircleOnLane && _windTarget != null)
        {
            Vector3 d = _windTarget.position - transform.position;
            d.y = 0f;
            float dist = d.magnitude;
            along = Mathf.Max(windCircleFrontOffset, Mathf.Min(dist - windCircleDistanceFromPlayer, dist * windCircleMaxLaneFraction));
        }
        return transform.position + Vector3.up * windCircleHeight + dir * along;
    }

    /// <summary>
    /// 前に立てた魔法陣がドレインホールの口に入ったら吸わせる（ウィザードの詠唱を吸うのと同じ道）。
    /// 奪取は PlayerSkillAbsorbSteal が受け持つ。吸えたら true。
    /// </summary>
    bool TryAbsorbWindCircle()
    {
        if (!windRush || !windCircleAbsorbable || _windCircle == null)
            return false;

        PlayerDrainHoleSkill hole = ResolveDrainHole();
        if (hole == null || !hole.IsNetActive)
            return false;

        Vector3 center = WindCircleCenter(WindDirection());
        Vector3 local = Quaternion.Inverse(hole.CastRotation) * (center - hole.CurrentBoxCenter);
        Vector3 half = hole.CurrentBoxSize * 0.5f;
        float r = windCatchRadius;
        // 口の手前（体と口のあいだ）も吸える範囲に入れる（2026-10-16）。
        // 近くで突進されると魔法陣が体のすぐ前に立ち、口の箱（体から約 2.8m 先）より手前になって吸えなかった。
        Vector3 boxForward = hole.CastRotation * Vector3.forward;
        float boxAhead = Mathf.Max(0f, Vector3.Dot(hole.CurrentBoxCenter - hole.transform.position, boxForward));
        float nearLimit = -(boxAhead + 0.3f);
        if (Mathf.Abs(local.x) > half.x + r || Mathf.Abs(local.y) > half.y + r
            || local.z > half.z + r || local.z < Mathf.Min(-(half.z + r), nearLimit))
            return false;

        EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(transform);
        if (reward == null)
            return false;
        PlayerSkillDefinition skill;
        if (!reward.TryResolveStolenSkill(windStealAttackId, out skill) || skill == null)
            return false;

        if (!PlayerAbsorbState.IsAbsorbWindowActive())
        {
            PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
        }

        Debug.Log("[WindRush] 溜め中の魔法陣を吸われた: " + name + " → " + skill.displayName, this);
        // 風の形は、その場で細かい粒になって口へ吸い込まれる（2026-10-28）。
        // 吸収の通知より先に拾う ―― 通知で攻撃が畳まれると、風の絵も先に消えて拾えなかった
        // 食いついた瞬間の止め（ドレインホールの吸えた瞬間の止め・魔法陣は 0.16 秒＋囮の止め 0.15 秒）の間は、
        // 粒になった魔法陣を形のまま光らせて止めておき、止めが解けてから口へ流す。
        // 前は 0.12 秒で飛び始め、止めの最中に吸い込みが進んで「吸ってから止めている」ように見えた（本人 14:17）
        // 粒にするのは魔法陣のまわりだけ（2026-11-10 本人「なんで関係ないとこからも魔力飛んできてるの？」）。
        // 溜めの間に周りから吸い寄せられてくる風の筋は、遠くまで伸びているので粒にしない
        Vector3 keepC = _windCircle.IsVisible ? _windCircle.CenterWorld : center;
        float keepR = Mathf.Max(1.2f, _windCircle.RadiusWorld * WindCircleShatterKeepMul);
        bool dissolved = _windFx != null && _windFx.DissolveIntoDrain(hole, BiteHoldSecondsUnscaled, keepC, keepR);
        // 魔法陣を吸った（覚える＋魔力 2 倍 = 突風突進 1 回ぶん）
        PlayerAbsorbState.NotifyAbsorbSuccess(transform, windStealAttackId, this, AbsorbKind.Circle);
        RaiseManaDrained();

        _windCircle.EndCharge(fadeNow: true);
        _windCircle = null;
        if (_windFx != null && !dissolved)
            _windFx.CancelGather();
        return true;
    }

    static PlayerDrainHoleSkill ResolveDrainHole()
    {
        if (s_drainHole != null && s_drainHole.isActiveAndEnabled)
            return s_drainHole;
        if (Time.unscaledTime < s_nextDrainHoleLookup)
            return null;
        s_nextDrainHoleLookup = Time.unscaledTime + 1f;
        s_drainHole = FindFirstObjectByType<PlayerDrainHoleSkill>();
        return s_drainHole;
    }

    /// <summary>魔法陣は体の前（プレイヤーとの間）に立て、プレイヤーを向ける。</summary>
    void PoseWindCircle(Vector3 dir, float charge01)
    {
        if (_windCircle == null)
            return;
        Vector3 pos = WindCircleCenter(dir);
        _windCircle.SetFixedPose(pos, dir);
        _windCircle.SetCharge(charge01);
    }

    /// <summary>発進。背中側へ風を弾けさせ、風の鞘をまとう。魔法陣は強く光ってから消える。</summary>
    void LaunchWind()
    {
        if (!windRush)
            return;
        Vector3 dir = WindDirection();
        if (_windFx != null)
        {
            _windFx.Launch(dir);
            _windFx.BeginDash(dir);
        }
        if (_windCircle != null)
        {
            PoseWindCircle(dir, 1f);
            _windCircle.Pulse(1f);
            if (!windCircleDuringDash)
            {
                _windCircle.EndCharge();
                _windCircle = null;
            }
        }
        BeginWindDashPose();
    }

    void EndWindFx(bool immediate)
    {
        if (_windFx != null)
        {
            if (immediate)
                _windFx.StopAll();
            else
            {
                _windFx.CancelGather();
                _windFx.EndDash();
            }
        }
        if (_windCircle != null)
        {
            _windCircle.EndCharge(fadeNow: true);
            _windCircle = null;
        }
        EndWindDashPose(returnToLocomotion: !immediate);
    }

    /// <summary>突進中は噛みつきの構え（口を開けて前へ乗り出した形）で止めて、風に乗って滑らせる。</summary>
    void BeginWindDashPose()
    {
        if (chargeAnimator == null || !chargeAnimator.isActiveAndEnabled || string.IsNullOrEmpty(windDashStateName))
            return;
        int hash = Animator.StringToHash(windDashStateName);
        if (!chargeAnimator.HasState(0, hash))
            return;
        if (!_windPoseActive)
            _windPoseSavedSpeed = chargeAnimator.speed > 0.001f ? chargeAnimator.speed : 1f;
        _windPoseActive = true;
        chargeAnimator.speed = 0f;
        HoldWindDashPose();
    }

    void HoldWindDashPose()
    {
        if (!_windPoseActive || chargeAnimator == null)
            return;
        chargeAnimator.Play(Animator.StringToHash(windDashStateName), 0, windDashPoseNormalized);
        chargeAnimator.Update(0f);
    }

    void EndWindDashPose(bool returnToLocomotion)
    {
        if (!_windPoseActive)
            return;
        _windPoseActive = false;
        if (chargeAnimator == null)
            return;
        chargeAnimator.speed = _windPoseSavedSpeed > 0.001f ? _windPoseSavedSpeed : 1f;
        if (!returnToLocomotion || _suppressWindupExitState || string.IsNullOrEmpty(windupExitStateName))
            return;
        int exitHash = Animator.StringToHash(windupExitStateName);
        if (chargeAnimator.isActiveAndEnabled && chargeAnimator.HasState(0, exitHash))
            chargeAnimator.CrossFadeInFixedTime(exitHash, 0.12f, 0);
    }
}
