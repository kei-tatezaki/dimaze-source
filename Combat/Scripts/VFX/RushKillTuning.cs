/// <summary>
/// 突進で倒した敵の「ぶっ飛んで弾ける」演出の調整値（2026-11-19）。
/// const ではなく static フィールドにして、エディタから実行中に書き換えて調整できるようにしている。
/// </summary>
public static class RushKillTuning
{
    /// <summary>全体のスイッチ。OFF なら突進で倒しても今まで通り。</summary>
    public static bool Enabled = true;

    // 生き残った敵への押し
    public static float SurvivorPushMeters = 1.3f;
    public static float SurvivorPushSeconds = 0.2f;

    /// <summary>当たり絵ぜんたいの大きさの倍率。</summary>
    public static float FxScale = 1.1f;
    /// <summary>true: 死体が何に当たって止まったかをログに出す（調整用）。</summary>
    public static bool DebugLog = false;

    // 死体の打ち上げ
    public static bool LaunchEnabled = true;
    /// <summary>飛ぶ速さ（m/s）。プレイヤーの突進が 16 なので、それより速くして追い越して見せる。</summary>
    public static float LaunchSpeed = 26f;
    /// <summary>地面に沿って飛ぶ距離（m）。</summary>
    public static float LaunchDistance = 5f;
    public static float LaunchDistancePerCharge = 0.6f;
    public static float LaunchDistanceMax = 8f;
    /// <summary>弧の頂点の高さ（m）。</summary>
    public static float LaunchApex = 1.6f;
    /// <summary>突進の向きからずらす角度（度・符号はランダム）。</summary>
    public static float LaunchSideAngleMin = 12f;
    public static float LaunchSideAngleMax = 24f;
    public static float LaunchSpinDegPerSec = 900f;
    public static float LaunchStartDelay = 0f;
    /// <summary>着地後の灰化・溶解の時間倍率（小さいほど速く消える）。</summary>
    public static float AshDurationScale = 0.2f;

    // 弾ける破片
    public static int ChunkCountMin = 10;
    public static int ChunkCountMax = 14;
    public static float ChunkSpeedMin = 7f;
    public static float ChunkSpeedMax = 13f;
    public static float ChunkUpMin = 3.5f;
    public static float ChunkUpMax = 6.5f;
    public static float ChunkConeMinDegrees = 20f;
    public static float ChunkConeDegrees = 55f;
    public static float ChunkSizeMin = 0.16f;
    public static float ChunkSizeMax = 0.34f;
    public static float ChunkLife = 1.4f;

    // 殻の欠片
    public static float ShellConeMinDegrees = 18f;
    public static float ShellConeDegrees = 50f;
    public static float ShellSpeedScale = 3.0f;

    /// <summary>左右どちらかへ min〜max 度（真ん中を空けた扇）。</summary>
    public static float SplitYaw(float minDeg, float maxDeg)
    {
        float a = UnityEngine.Random.Range(UnityEngine.Mathf.Min(minDeg, maxDeg), UnityEngine.Mathf.Max(minDeg, maxDeg));
        return UnityEngine.Random.value < 0.5f ? -a : a;
    }

    // 倒した瞬間
    /// <summary>今までの破裂エフェクトの倍率。0 = 出さない（専用の当たり絵に任せる）。</summary>
    public static float DeathBurstScaleMultiplier = 0f;
    public static float DeathKick = 0.2f;
    public static float DeathShake = 0.12f;

    // 飛んでいく死体が他の敵に当たったとき
    public static float BowlingDamageRatio = 0.3f;
    public static float BowlingRadius = 0.9f;
    public static float BowlingPushMeters = 1.5f;
}
