using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>突進（EnemyTelegraphedSpinCharge）の「ポーズ」部分: 突進中のアニメーター・見た目の拡大縮小・予兆クリップのスクラブ。フィールドと Unity のイベントは EnemyTelegraphedSpinCharge.cs。</summary>
public partial class EnemyTelegraphedSpinCharge
{
    void DriveDashAnimator()
    {
        if (chargeAnimator == null || !chargeAnimator.isActiveAndEnabled)
            return;
        if (windRush)
        {
            HoldWindDashPose();
            return;
        }
        if (_hasSpeed)
            chargeAnimator.SetFloat(_idSpeed, dashAnimatorSpeedValue);
        if (_hasMove)
            chargeAnimator.SetBool(_idMove, true);
        if (_hasRun)
            chargeAnimator.SetBool(_idRun, true);
        SetSpinChargingAnimator(true);
    }

    void ClearDashAnimator()
    {
        EndWindDashPose(returnToLocomotion: true);
        if (chargeAnimator == null || !chargeAnimator.isActiveAndEnabled)
        {
            SetSpinChargingAnimator(false);
            return;
        }

        if (_hasMove)
            chargeAnimator.SetBool(_idMove, false);
        if (_hasRun)
            chargeAnimator.SetBool(_idRun, false);
        SetSpinChargingAnimator(false);
    }

    void CacheVisualRestScale()
    {
        if (_visualRestScaleCached)
            return;

        Transform visual = ResolveVisualRoot();
        if (visual == null)
            return;

        _visualRestLocalScale = visual.localScale;
        _visualRestScaleCached = true;
    }

    void RestoreVisualScale()
    {
        if (!_visualScaleApplied || !_visualRestScaleCached)
            return;

        Transform visual = ResolveVisualRoot();
        if (visual != null)
            visual.localScale = _visualRestLocalScale;

        _visualScaleApplied = false;
    }

    /// <summary>
    /// ポーズを乗せる Transform。SkinnedMeshRenderer の GameObject を動かしても
    /// 描画は変わらない（スキニングはボーンで決まる）ため、必ずルートボーンを取る。
    /// </summary>
    Transform ResolveVisualRoot()
    {
        if (_resolvedVisualRoot != null)
            return _resolvedVisualRoot;

        if (anticipationVisualRoot != null && anticipationVisualRoot != transform)
        {
            _resolvedVisualRoot = anticipationVisualRoot;
            return _resolvedVisualRoot;
        }

        SkinnedMeshRenderer skinned = GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (skinned != null && skinned.rootBone != null && skinned.rootBone != transform)
        {
            _resolvedVisualRoot = skinned.rootBone;
            return _resolvedVisualRoot;
        }

        // スキンでない敵（MeshRenderer のみ）向けのフォールバック。
        MeshRenderer mesh = GetComponentInChildren<MeshRenderer>(true);
        if (mesh != null && mesh.transform != transform)
        {
            _resolvedVisualRoot = mesh.transform;
            return _resolvedVisualRoot;
        }

        if (!_visualRootWarned)
        {
            _visualRootWarned = true;
            Debug.LogWarning(
                "[EnemyTelegraphedSpinCharge] 予兆ポーズを乗せる Transform が見つかりません。"
                + " anticipationVisualRoot を手動で指定してください。",
                this);
        }

        return null;
    }

    /// <summary>
    /// 溜めクリップは「再生」せず「スクラブ」する。
    /// Animator.speed を 0 にして、こちらが毎フレーム normalizedTime を書き込むことで、
    /// のけぞりの進み具合が溜めの進行度そのものになる。
    /// ＝ ポーズが残り時間のメーターになるので、発射タイミングが形で読める。
    /// </summary>
    bool BeginWindupClip()
    {
        if (!useWindupClip || chargeAnimator == null || !chargeAnimator.isActiveAndEnabled)
            return false;

        if (string.IsNullOrEmpty(windupStateName))
            return false;

        if (_windupStateHash == 0)
            _windupStateHash = Animator.StringToHash(windupStateName);

        if (!chargeAnimator.HasState(0, _windupStateHash))
        {
            Debug.LogWarning(
                "[EnemyTelegraphedSpinCharge] Animator に \"" + windupStateName
                + "\" ステートがありません。予兆クリップを使わず手続きポーズにフォールバックします。",
                this);
            useWindupClip = false;
            return false;
        }

        // 0 を保存してしまうと復帰時に固まったままになる。前回の解除漏れに備えて弾く。
        _windupSavedAnimatorSpeed = chargeAnimator.speed > 0.001f ? chargeAnimator.speed : 1f;
        chargeAnimator.speed = 0f;
        _windupClipActive = true;
        ScrubWindupClip(0f);
        return true;
    }

    /// <summary>progress01: 溜めの進行度 0→1。</summary>
    void ScrubWindupClip(float progress01)
    {
        if (!_windupClipActive || chargeAnimator == null)
            return;

        float from = Mathf.Min(windupClipStartNormalized, windupClipEndNormalized);
        float to = Mathf.Max(windupClipStartNormalized, windupClipEndNormalized);
        float normalized = Mathf.Lerp(from, to, Mathf.Clamp01(progress01));

        chargeAnimator.Play(_windupStateHash, 0, normalized);
        chargeAnimator.Update(0f);
    }

    /// <summary>
    /// スクラブを解除する。
    ///
    /// returnToExitState=false は「直後に別のステートへ自分で飛ばす」場合だけ使うこと
    /// （突進開始時は SetSpinChargingAnimator(true) が AnyState 遷移で SpinCharge を掴む）。
    /// それ以外で false にすると SpinWindup に留まったまま speed だけ戻り、
    /// 溜めクリップを延々ループする。
    /// </summary>
    void EndWindupClip(bool returnToExitState)
    {
        if (!_windupClipActive || chargeAnimator == null)
        {
            _windupClipActive = false;
            return;
        }

        chargeAnimator.speed = _windupSavedAnimatorSpeed > 0.001f ? _windupSavedAnimatorSpeed : 1f;
        _windupClipActive = false;

        // 死亡時は復帰ステートへ戻さない。CrossFade すると死亡モーションを上書きしてしまう。
        if (!returnToExitState || _suppressWindupExitState)
            return;

        if (!string.IsNullOrEmpty(windupExitStateName))
        {
            int exitHash = Animator.StringToHash(windupExitStateName);
            if (chargeAnimator.HasState(0, exitHash))
            {
                chargeAnimator.CrossFadeInFixedTime(exitHash, 0.08f, 0);
                return;
            }

            Debug.LogWarning(
                "[EnemyTelegraphedSpinCharge] 復帰先ステート \"" + windupExitStateName
                + "\" が Animator にありません。SpinWindup から抜けられずループします。",
                this);
        }
    }

    void SetSpinChargingAnimator(bool spinning)
    {
        // 風の突進は転がらない。
        if (windRush)
            spinning = false;
        if (!_hasSpinCharging || chargeAnimator == null || !chargeAnimator.isActiveAndEnabled)
            return;
        chargeAnimator.SetBool(_idSpinCharging, spinning);
    }
}
