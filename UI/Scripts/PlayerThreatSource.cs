using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// <see cref="PlayerThreatDirectionHud"/> に「敵ではない脅威」を出すための口。
///
/// HUD は既定で <c>EnemyStance</c> しか見ないので、
/// 転がる石球・落下物・進行中の罠のように AI を持たないものは映らない。
/// それらはこのインターフェースを実装して
/// <see cref="PlayerThreatSourceRegistry"/> に登録する。
///
/// この経路を使うと <c>Health</c> も <c>EnemyCombatVitality</c> も要らないので、
/// ロックオン候補にならず、HP バーも出ない。
/// 「殴っても無駄なもの」を実装側から自然に表現できる。
/// </summary>
public interface IPlayerThreatSource
{
    /// <summary>このフレームで HUD に出すか。</summary>
    bool IsThreatActive { get; }

    /// <summary>脅威の位置。null なら無視される。</summary>
    Transform ThreatTransform { get; }

    /// <summary>0〜1 の濃度。負の値なら HUD が距離から自動計算する。</summary>
    float ThreatIntensityOverride { get; }

    /// <summary>この距離より遠いと非表示。0 以下なら HUD 既定の警戒半径を使う。</summary>
    float ThreatWarnRadiusOverride { get; }

    /// <summary>マーカー色。アルファが 0 以下なら HUD 既定色（赤〜橙）を使う。</summary>
    Color ThreatColorOverride { get; }
}

/// <summary>
/// <see cref="IPlayerThreatSource"/> の受け皿。HUD 側はここを読むだけ。
/// 登録・解除は各実装の OnEnable / OnDisable で行うこと。
/// </summary>
public static class PlayerThreatSourceRegistry
{
    static readonly List<IPlayerThreatSource> Sources = new();

    /// <summary>登録中の全脅威。読み取り専用。</summary>
    public static IReadOnlyList<IPlayerThreatSource> Active => Sources;

    public static void Register(IPlayerThreatSource source)
    {
        if (source == null || Sources.Contains(source))
            return;

        Sources.Add(source);
    }

    public static void Unregister(IPlayerThreatSource source)
    {
        if (source == null)
            return;

        Sources.Remove(source);
    }
}
