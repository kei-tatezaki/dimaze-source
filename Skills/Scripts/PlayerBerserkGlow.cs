using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// バーサーク中、プレイヤーメッシュを赤く発光（tint）させる。
/// 「守っている」ではなく「昂ぶっている」ことを一目で伝えるための色で、
/// 前身の Banjaシールドが薄い白（＝防御中）だったのを赤へ振り直したもの。
/// 指定秒数だけ有効化し、終了後に元の色へ戻す。VFX プレハブ不要のコード演出。
/// </summary>
[DisallowMultipleComponent]
public class PlayerBerserkGlow : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    [Tooltip("寄せる先の色。彩度の高い赤で怒りを表す。")]
    [SerializeField] Color glowTint = new Color(1f, 0.25f, 0.15f);
    [Tooltip("赤へ寄せる強さ（0=変化なし, 1=真っ赤）。怒りとして読ませたいので白発光より強め。")]
    [SerializeField, Range(0f, 1f)] float tintStrength = 0.40f;
    [Tooltip("明滅の速さ。0 で明滅なし。速いほど荒ぶって見える。")]
    [SerializeField, Min(0f)] float pulseSpeed = 5f;
    [Tooltip("明滅で tintStrength に上乗せする最大量。脈打つ幅。")]
    [SerializeField, Range(0f, 0.5f)] float pulseAmount = 0.18f;
    [SerializeField] bool includeInactiveChildren = true;

    readonly List<Renderer> renderers = new();
    readonly Dictionary<Renderer, Color> baseColors = new();
    MaterialPropertyBlock propertyBlock;
    float endsAtUnscaled;
    bool active;

    void Awake() => propertyBlock = new MaterialPropertyBlock();

    void OnDisable()
    {
        if (active)
            RestoreBaseColors();
        active = false;
    }

    /// <summary>seconds 秒だけ赤発光を有効化する。既存より長い場合のみ延長。</summary>
    public void Activate(float seconds)
    {
        if (seconds <= 0f)
            return;

        propertyBlock ??= new MaterialPropertyBlock();
        CacheRenderers();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"[SkillDiag] バーサーク発光 Activate seconds={seconds} tint対象レンダラー={renderers.Count}");
#endif

        float until = Time.unscaledTime + seconds;
        if (until > endsAtUnscaled)
            endsAtUnscaled = until;
        active = true;
    }

    void Update()
    {
        if (!active)
            return;

        if (Time.unscaledTime >= endsAtUnscaled)
        {
            active = false;
            RestoreBaseColors();
            return;
        }

        float pulse = pulseAmount > 0f && pulseSpeed > 0f
            ? (Mathf.Sin(Time.unscaledTime * pulseSpeed) + 1f) * 0.5f * pulseAmount
            : 0f;
        ApplyTint(Mathf.Clamp01(tintStrength + pulse));
    }

    void CacheRenderers()
    {
        renderers.Clear();
        baseColors.Clear();
        GetComponentsInChildren(includeInactiveChildren, renderers);

        for (int i = renderers.Count - 1; i >= 0; i--)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled)
            {
                renderers.RemoveAt(i);
                continue;
            }

            if (!TryReadBaseColor(renderer, out Color baseColor))
            {
                renderers.RemoveAt(i);
                continue;
            }

            baseColors[renderer] = baseColor;
        }
    }

    void ApplyTint(float strength)
    {
        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !baseColors.TryGetValue(renderer, out Color baseColor))
                continue;

            Color tinted = Color.Lerp(baseColor, glowTint, strength);
            propertyBlock.Clear();
            if (renderer.sharedMaterial != null && renderer.sharedMaterial.HasProperty(BaseColorId))
                propertyBlock.SetColor(BaseColorId, tinted);
            else
                propertyBlock.SetColor(ColorId, tinted);

            renderer.SetPropertyBlock(propertyBlock);
        }
    }

    void RestoreBaseColors()
    {
        foreach (KeyValuePair<Renderer, Color> pair in baseColors)
        {
            if (pair.Key == null)
                continue;

            propertyBlock.Clear();
            if (pair.Key.sharedMaterial != null && pair.Key.sharedMaterial.HasProperty(BaseColorId))
                propertyBlock.SetColor(BaseColorId, pair.Value);
            else
                propertyBlock.SetColor(ColorId, pair.Value);

            pair.Key.SetPropertyBlock(propertyBlock);
        }
    }

    static bool TryReadBaseColor(Renderer renderer, out Color color)
    {
        color = Color.white;
        if (renderer == null)
            return false;

        Material shared = renderer.sharedMaterial;
        if (shared == null)
            return false;

        if (shared.HasProperty(BaseColorId))
        {
            color = shared.GetColor(BaseColorId);
            return true;
        }

        if (shared.HasProperty(ColorId))
        {
            color = shared.GetColor(ColorId);
            return true;
        }

        return false;
    }
}
