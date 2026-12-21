using UnityEngine;

/// <summary>
/// 流れ（コンボ）の段ごとの色。HUD だけでなく刀身の軌跡や振りのエフェクトも
/// ここを見るので、色を足すならこの一箇所で足りる。
///
/// <para>
/// 菱形は3つしか無いので、段4以上は色そのものが段の代わりになる。
/// 一番上の段は色相を回して「振り切った」ことを分かるようにする。
/// </para>
/// </summary>
public static class ComboFlowPalette
{
    /// <summary>添字＝段。0 と 1 は白。</summary>
    static readonly Color[] Ladder =
    {
        new Color(1f, 1f, 1f, 1f),       // 段0 白
        new Color(1f, 1f, 1f, 1f),       // 段1 白
        new Color(0.55f, 0.90f, 1f, 1f), // 段2 水色
        new Color(1f, 0.82f, 0.35f, 1f), // 段3 金
        new Color(1f, 0.58f, 0.20f, 1f), // 段4 橙
        new Color(1f, 0.34f, 0.30f, 1f), // 段5 朱
        new Color(0.80f, 0.48f, 1f, 1f), // 段6 紫
        new Color(0.38f, 0.64f, 1f, 1f), // 段7 蒼
        new Color(0.36f, 1f, 0.72f, 1f), // 段8 翠
        new Color(1f, 0.50f, 0.86f, 1f), // 段9 桃
        new Color(1f, 1f, 1f, 1f),       // 段10 虹（下で色相が回る）
    };

    /// <summary>一番上の段だけ色相を流すか。</summary>
    public const bool RainbowTopStage = true;

    /// <summary>虹の回る速さ（1秒あたりの周回数）。</summary>
    public const float RainbowSpeed = 0.45f;

    /// <summary>色が用意されている一番上の段。</summary>
    public static int TopStage => Ladder.Length - 1;

    /// <summary>段から色を出す。上限を超えた段は一番上の色に丸める。</summary>
    public static Color Resolve(int stage)
    {
        return Resolve(stage, Time.unscaledTime);
    }

    /// <summary>時刻を指定して色を出す。虹を HUD の脈と合わせたいとき用。</summary>
    public static Color Resolve(int stage, float time)
    {
        int index = Mathf.Clamp(stage, 0, Ladder.Length - 1);
        if (RainbowTopStage && index >= Ladder.Length - 1)
        {
            return Color.HSVToRGB(Mathf.Repeat(time * RainbowSpeed, 1f), 0.60f, 1f);
        }

        return Ladder[index];
    }
}
