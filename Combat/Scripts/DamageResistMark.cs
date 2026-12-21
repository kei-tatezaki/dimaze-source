using UnityEngine;

/// <summary>
/// 「この一撃は効いていない（固さで大きく減った）」の印（2026-11-11 本人「大ダメージの時の特別な UI はあるけど、全く入ってない時の UI はないよね」）。
/// 減らした側（例: GorotsukiManaDrainDown）がダメージの計算中に <see cref="Mark"/> し、同じフレームのダメージ数字が灰色・小さく・下へ沈む。
/// </summary>
public static class DamageResistMark
{
    static Health s_health;
    static int s_frame = -1;
    static bool s_sinkNext;

    public static void Mark(Health h)
    {
        s_health = h;
        s_frame = Time.frameCount;
    }

    public static bool IsResisted(Health h) => h != null && h == s_health && s_frame == Time.frameCount;

    /// <summary>次に出すダメージ数字を、上ではなく下へ沈ませる（力なく落ちる）。</summary>
    public static void RequestSink() => s_sinkNext = true;

    public static bool ConsumeSink()
    {
        bool v = s_sinkNext;
        s_sinkNext = false;
        return v;
    }
}
