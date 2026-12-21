using UnityEngine;

/// <summary>
/// プレイヤーが魔法を撃った瞬間の反動（カメラを撃った向きと逆へ小さく押し戻す）。
///
/// 弾が出ただけだと「撃った」の重さが手に返ってこない。撃つたびに画面がわずかに押し戻されると、撃った手応えになる。
///
/// <b>連射では 1 発ごとを弱める。</b>ガトリング（最速 0.07 秒おき）で毎発全力に押すと画面が震え続けて酔う。
/// 撃つ間隔を自分で測り、間隔が詰まるほど弱くする（最速で 3 割）。
/// 重い弾（融合した大槍・育った火球）ほど強く押し、ごく小さな揺れも足す。
///
/// 強さは設定の「構えカメラの強さ」（<see cref="GameSettings.CastStanceCameraStrength"/>）に合わせる ――
/// カメラが動く演出が苦手な人は、まとめて弱められる。
/// </summary>
public static class PlayerCastRecoil
{
    /// <summary>軽い弾の押し戻し（m）。</summary>
    const float LightKickMeters = 0.07f;

    /// <summary>重い弾の押し戻し（m）。</summary>
    const float HeavyKickMeters = 0.2f;

    /// <summary>軽い弾の跳ね上げ（度）。反動の主役。</summary>
    const float LightPitchDegrees = 0.7f;

    /// <summary>重い弾の跳ね上げ（度）。</summary>
    const float HeavyPitchDegrees = 2.0f;

    /// <summary>連射が最速のときに残す強さ。</summary>
    const float RapidFloor = 0.45f;

    static float s_lastFireAtUnscaled = -10f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_lastFireAtUnscaled = -10f;

    /// <summary>撃った。</summary>
    /// <param name="shotDirection">弾の飛ぶ向き。カメラはこの逆へ押される。</param>
    /// <param name="power01">弾の重さ（0 = 小さな弾、1 = 大槍・育った火球）。</param>
    public static void Fire(Vector3 shotDirection, float power01)
    {
        if (shotDirection.sqrMagnitude < 1e-6f)
            return;

        float strength = GameSettings.CastStanceCameraStrength;
        if (strength <= 0f)
            return;

        float now = Time.unscaledTime;
        float since = now - s_lastFireAtUnscaled;
        s_lastFireAtUnscaled = now;

        // 0.06 秒以下の間隔で最弱、0.36 秒以上空けば全力。
        float rate = Mathf.Lerp(RapidFloor, 1f, Mathf.Clamp01((since - 0.06f) / 0.3f));
        float power = Mathf.Clamp01(power01);

        float distance = Mathf.Lerp(LightKickMeters, HeavyKickMeters, power) * rate * strength;
        float duration = Mathf.Lerp(0.10f, 0.16f, power);
        GameplayCameraShake.Kick(-shotDirection, distance, duration);

        // 反動の主役: 一瞬で上へ跳ねて、なめらかに戻す。横へも少しだけ散らす（毎回同じだと機械的に見える）。
        float pitch = Mathf.Lerp(LightPitchDegrees, HeavyPitchDegrees, power) * rate * strength;
        float yaw = Random.Range(-0.25f, 0.25f) * pitch;
        GameplayCameraShake.Recoil(pitch, yaw, 0.035f, Mathf.Lerp(0.16f, 0.28f, power));

        // 重い弾は、押し戻しに加えてごく小さく揺らす（撃ち出した重さ）。
        if (power > 0.6f)
            GameplayCameraShake.Impulse(0.03f * power * rate * strength, 0.12f, 26f, 0.4f);
    }
}
