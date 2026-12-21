using System;
using UnityEngine;

/// <summary>
/// 所持金の「増分」を UI 演出へ配信するだけの薄いハブ。
/// 実際の加算は各所で即時に行い、ここでは見せ方のトリガーだけを流す。
/// </summary>
public static class CoinGainEvents
{
    /// <summary>1回の取得で増えた額。加算そのものは既に完了している。</summary>
    public static event Action<int> GoldGained;

    /// <summary>
    /// 増分が発生した<b>ワールド座標</b>。チップをそこから出すために使う。
    ///
    /// <para>
    /// 以前はチップが常に画面左下の矩形からランダムに湧いて右上の HUD まで
    /// 画面いっぱいの対角線を飛んでいた。+1 のコインにしては移動が長く、
    /// **どのコインを拾った結果なのかも分からなかった**。
    /// 拾った場所から出れば、原因と結果が線で繋がる。
    /// </para>
    ///
    /// <para>座標を持たない増分（売却など）は null。呼び出し側は従来どおりの出し方に落とす。</para>
    /// </summary>
    public static Vector3? LastGainWorldPoint { get; private set; }

    public static void RaiseGoldGained(int amount) => RaiseGoldGained(amount, null);

    public static void RaiseGoldGained(int amount, Vector3? worldPoint)
    {
        if (amount <= 0)
            return;

        LastGainWorldPoint = worldPoint;
        GoldGained?.Invoke(amount);
        LastGainWorldPoint = null;
    }
}
