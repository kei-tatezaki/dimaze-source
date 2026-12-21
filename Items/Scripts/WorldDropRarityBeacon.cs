using UnityEngine;

/// <summary>
/// 落ちているアイテムの光の柱を、レア度の色にする。
///
/// Common のときは元の色をそのまま使う（既存の見た目を壊さないため）。
/// Uncommon 以上のときだけ <see cref="ItemRarityPalette"/> の色で塗り替える。
/// パーティクルの startColor を差し替えるだけなので描画コストは増えない。
/// </summary>
[DisallowMultipleComponent]
public sealed class WorldDropRarityBeacon : MonoBehaviour
{
    [Tooltip("色を差し替える対象。空なら子の ParticleSystem を全部使う。")]
    [SerializeField] ParticleSystem[] targets;

    [Tooltip("レア度色をどれくらい強く乗せるか。1 で完全に置き換え。")]
    [SerializeField, Range(0f, 1f)] float tintStrength = 1f;

    ParticleSystem[] _resolved;
    ParticleSystem.MinMaxGradient[] _originals;
    bool _captured;

    void Awake() => CaptureOriginals();

    void CaptureOriginals()
    {
        if (_captured)
            return;
        _captured = true;

        _resolved = targets != null && targets.Length > 0
            ? targets
            : GetComponentsInChildren<ParticleSystem>(true);

        _originals = new ParticleSystem.MinMaxGradient[_resolved.Length];
        for (int i = 0; i < _resolved.Length; i++)
        {
            if (_resolved[i] == null)
                continue;
            _originals[i] = _resolved[i].main.startColor;
        }
    }

    /// <summary>レア度に応じて光の色を決める。Common は元の色へ戻す。</summary>
    public void ApplyRarity(ItemRarity rarity)
    {
        CaptureOriginals();

        rarity = WeaponRarityRules.Clamp(rarity);
        Color accent = ItemRarityPalette.GetAccentColor(rarity);

        // Common も含めて必ず塗る。
        // 元の色を残す方式だと、たまたま緑に作り込まれていたドロップが
        // Uncommon に見えるなど、レア度と紛らわしくなるため。
        const bool useRarityColor = true;

        for (int i = 0; i < _resolved.Length; i++)
        {
            ParticleSystem ps = _resolved[i];
            if (ps == null)
                continue;

            ParticleSystem.MainModule main = ps.main;

            if (!useRarityColor)
            {
                main.startColor = _originals[i];
                continue;
            }

            // 元の色のアルファを保ったまま色相だけ置き換える。
            // 演出側で薄く作ってあるパーティクルが急に濃くならないようにするため。
            Color baseColor = ResolveRepresentativeColor(_originals[i]);
            Color tinted = Color.Lerp(baseColor, accent, tintStrength);
            tinted.a = baseColor.a;
            main.startColor = new ParticleSystem.MinMaxGradient(tinted);
        }
    }

    static Color ResolveRepresentativeColor(ParticleSystem.MinMaxGradient g)
    {
        switch (g.mode)
        {
            case ParticleSystemGradientMode.Color:
                return g.color;
            case ParticleSystemGradientMode.TwoColors:
                return Color.Lerp(g.colorMin, g.colorMax, 0.5f);
            case ParticleSystemGradientMode.Gradient:
                return g.gradient != null ? g.gradient.Evaluate(0.5f) : Color.white;
            case ParticleSystemGradientMode.TwoGradients:
                return g.gradientMin != null ? g.gradientMin.Evaluate(0.5f) : Color.white;
            default:
                return Color.white;
        }
    }
}
