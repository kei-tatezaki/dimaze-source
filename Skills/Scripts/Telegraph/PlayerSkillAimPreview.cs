using UnityEngine;

/// <summary>弾道の種類。予兆の線をどう引くかが変わる。</summary>
public enum PlayerSkillAimPreviewKind
{
    /// <summary>直進。銃口から着弾点まで一直線。</summary>
    Straight = 0,
    /// <summary>山なり。重力で落ちる放物線。</summary>
    Ballistic = 1,
}

/// <summary>
/// 「この瞬間に撃ったらどこへ飛ぶか」の1件分。
///
/// <b>予兆はここから描き、実弾も同じ値で撃つ。</b>
/// 予兆用に別の計算を書くと、必ずいつか実弾とズレる ――
/// そしてズレた予兆は、何も出さないより悪い（プレイヤーは信じて避けるので）。
/// </summary>
public readonly struct PlayerSkillAimPreview
{
    public readonly PlayerSkillAimPreviewKind kind;
    public readonly Vector3 muzzle;
    public readonly Vector3 impactPoint;
    /// <summary>発射初速（m/s）。直進なら向き×弾速、山なりなら解いた初速ベクトル。</summary>
    public readonly Vector3 launchVelocity;
    /// <summary>山なりのときの重力加速度（正の値）。直進では 0。</summary>
    public readonly float gravity;
    /// <summary>着弾までの秒数。予兆の輪が満ちる速さに使う。</summary>
    public readonly float flightSeconds;
    /// <summary>着弾サークルの半径（m）。</summary>
    public readonly float impactRadius;

    public PlayerSkillAimPreview(
        PlayerSkillAimPreviewKind kind,
        Vector3 muzzle,
        Vector3 impactPoint,
        Vector3 launchVelocity,
        float gravity,
        float flightSeconds,
        float impactRadius)
    {
        this.kind = kind;
        this.muzzle = muzzle;
        this.impactPoint = impactPoint;
        this.launchVelocity = launchVelocity;
        this.gravity = gravity;
        this.flightSeconds = Mathf.Max(0.05f, flightSeconds);
        this.impactRadius = Mathf.Max(0.15f, impactRadius);
    }

    /// <summary>飛行開始から t 秒後の位置。予兆の線はこれを刻んで引く。</summary>
    public Vector3 SamplePosition(float t)
    {
        if (kind == PlayerSkillAimPreviewKind.Straight)
            return muzzle + launchVelocity * t;

        return muzzle + launchVelocity * t - 0.5f * gravity * t * t * Vector3.up;
    }
}

/// <summary>
/// 予兆を解くのに要る最小限。<b>撃ち手が誰であるかは含めない。</b>
///
/// 以前は <see cref="PlayerSkillEffectContext"/>（スキル効果の実行文脈）をそのまま
/// 予兆にも渡していた。あれはスキル枠専用の型で、<c>PlayerSwordQiSkill</c> と
/// <c>PlayerSkillDefinition</c> を抱えている ―― 杖の通常攻撃はそのどちらも持たない。
/// 予兆に本当に要るのは「どこから・どのカメラで・向きが取れなければ何へ」の3点だけなので、
/// そこだけ切り出した。おかげでスキルと杖が<b>同じ予兆の道</b>を通れる。
/// </summary>
public readonly struct PlayerAimPreviewContext
{
    public readonly Transform casterTransform;
    public readonly Transform launchAnchor;
    public readonly Camera aimCamera;
    /// <summary>カメラが取れないときに使う向き。零ベクトルなら体の前。</summary>
    public readonly Vector3 fallbackDirection;

    public PlayerAimPreviewContext(
        Transform casterTransform,
        Transform launchAnchor,
        Camera aimCamera,
        Vector3 fallbackDirection)
    {
        this.casterTransform = casterTransform;
        this.launchAnchor = launchAnchor;
        this.aimCamera = aimCamera;
        this.fallbackDirection = fallbackDirection;
    }

    /// <summary>照準を解くときの逃げ道。カメラが死んでいる場面でも向きは必ず1つ返る。</summary>
    public Vector3 ResolveFallbackDirection()
    {
        if (fallbackDirection.sqrMagnitude > 1e-6f)
            return fallbackDirection;

        return casterTransform != null ? casterTransform.forward : Vector3.forward;
    }
}

/// <summary>
/// 予兆を描ける撃ち手（スキル効果・杖の呪文）。溜め中の毎フレーム、撃ち手がこれを問い合わせる。
/// </summary>
public interface IPlayerSkillAimPreviewSource
{
    bool TryBuildAimPreview(in PlayerAimPreviewContext context, out PlayerSkillAimPreview preview);
}
