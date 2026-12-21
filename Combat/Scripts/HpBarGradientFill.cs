using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HP 帯ごとの同系色グラデ endpoint 計算。
/// 描画は <see cref="ShapedGradientGaugeImage"/> + UI/ShapedGradientGauge シェーダーが担当。
/// </summary>
public static class HpBarGradientFill
{
    public static void ApplyMagicToneGradient(Image fillImage, Color tone)
    {
        if (fillImage == null)
            return;

        ShapedGradientGaugeImage gauge = fillImage.GetComponent<ShapedGradientGaugeImage>();
        if (gauge == null)
            return;

        gauge.ApplyMagicToneGradient(tone);
    }

    public static void ApplyToneGradient(Image fillImage, Color tone)
    {
        if (fillImage == null)
            return;

        ShapedGradientGaugeImage gauge = fillImage.GetComponent<ShapedGradientGaugeImage>();
        if (gauge == null)
            return;

        gauge.ApplyToneGradient(tone);
    }

    /// <summary>暗い端でも沈まないよう、明度の下限を保証する。</summary>
    const float MinEndpointLuminance = 0.42f;

    /// <summary>右端（満タン側）を寄せる色相。黄。</summary>
    const float WarmHue = 1f / 6f;

    /// <summary>
    /// 右端で許す色相のズレ幅。これ以上動かすと、同系色ではなく別の色に見える。
    /// 青（スタミナ）を黄へ寄せすぎると緑になってしまうので、上限は小さく。
    /// </summary>
    const float MaxWarmHueShift = 0.06f;

    /// <summary>彩度・明度の下限。低いとどの色相でも同じ濁った灰に落ちる。</summary>
    const float MinSaturation = 0.55f;
    const float MinValue = 0.60f;

    /// <summary>
    /// tone から同系色のグラデ両端を作る。
    ///
    /// <para>
    /// 以前はここで tone を「赤系／緑系／青系／その他」の 4 つに<b>分類</b>し、
    /// 分類ごとの決め打ち 2 色を返していた。これが「HP 半分なのに真っ赤」の原因。
    /// HP 半分の tone は橙寄りの黄 (1, 0.78, 0.22) だが r &gt; g * 1.05 を満たすので
    /// 「赤系」に落ち、左端が真っ赤 (0.95, 0.14, 0.18) に差し替わっていた。
    /// しかもシェーダーは左端から _FillRatio までしか描かないため、
    /// HP が減るほど<b>左端の色しか見えない</b>。分類の粗さがそのまま画面に出ていた。
    /// </para>
    ///
    /// <para>
    /// なので分類をやめ、tone の色相をそのまま使う。左端は tone をほぼ素で出し、
    /// 右端だけ少し黄へ寄せて明るくする。緑→黄→赤の変化が連続でつながるので、
    /// 「半分は黄、瀕死で赤」が見たまま出る。
    /// </para>
    /// </summary>
    public static void ResolveGradientEndpoints(Color tone, out Color left, out Color right)
    {
        tone.a = 1f;

        float h, s, v;
        Color.RGBToHSV(tone, out h, out s, out v);

        s = Mathf.Clamp01(Mathf.Max(s, MinSaturation));
        v = Mathf.Clamp01(Mathf.Max(v, MinValue));

        // 左端＝ゲージの根元。HP が減るとここしか見えないので、色相は動かさない。
        left = Color.HSVToRGB(h, Mathf.Clamp01(s * 1.02f), Mathf.Clamp01(v * 0.90f));

        // 右端＝満タン側。同系色のまま「右のほうが元気」に見えれば足りるので、
        // 色相は少しだけ黄へ寄せ、あとは明るさと彩度で差をつける。
        float warmHue = MoveHueToward(h, WarmHue, MaxWarmHueShift);
        right = Color.HSVToRGB(warmHue, Mathf.Clamp01(s * 0.84f), Mathf.Clamp01(v + 0.14f));

        left = Brighten(left);
        right = Brighten(right);
    }

    /// <summary>
    /// 色相環の近いほうへ回して寄せる。0 と 1 をまたぐ赤で逆回りしないため、
    /// 差を -0.5..0.5 に畳んでから動かす。
    /// </summary>
    static float MoveHueToward(float hue, float target, float maxDelta)
    {
        float delta = Mathf.Repeat(target - hue + 0.5f, 1f) - 0.5f;
        return Mathf.Repeat(hue + Mathf.Clamp(delta, -maxDelta, maxDelta), 1f);
    }

    /// <summary>暗すぎる色を白方向ではなく最大チャンネル基準で持ち上げ、彩度を保ったまま明るくする。</summary>
    static Color Brighten(Color c)
    {
        float luma = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
        if (luma >= MinEndpointLuminance)
            return new Color(c.r, c.g, c.b, 1f);

        float peak = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        if (peak <= 0.0001f)
            return new Color(MinEndpointLuminance, MinEndpointLuminance, MinEndpointLuminance, 1f);

        float gain = Mathf.Min(MinEndpointLuminance / Mathf.Max(luma, 0.0001f), 1f / peak);
        return new Color(
            Mathf.Clamp01(c.r * gain),
            Mathf.Clamp01(c.g * gain),
            Mathf.Clamp01(c.b * gain),
            1f);
    }
}
