using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 燃焼中にプレイヤーメッシュを赤く点滅させる。
/// </summary>
[DisallowMultipleComponent]
public class PlayerStatusAilmentBurnVisual : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    [SerializeField] PlayerStatusAilmentController ailmentController;
    [SerializeField] Color burnTint = new Color(1f, 0.22f, 0.18f, 1f);
    [SerializeField, Min(0.1f)] float pulseSpeed = 7f;
    [SerializeField, Range(0f, 1f)] float tintStrength = 0.55f;
    [SerializeField] bool includeInactiveChildren = true;

    readonly List<Renderer> renderers = new();
    MaterialPropertyBlock propertyBlock;
    readonly Dictionary<Renderer, Color> baseColors = new();
    bool burnActive;

    void Awake()
    {
        propertyBlock = new MaterialPropertyBlock();

        if (ailmentController == null)
            ailmentController = this.GetComponentOrNull<PlayerStatusAilmentController>()
                ?? GetComponentInParent<PlayerStatusAilmentController>(true);

        CacheRenderers();
    }

    void OnEnable()
    {
        if (ailmentController == null)
            return;

        ailmentController.AilmentApplied += HandleAilmentApplied;
        ailmentController.AilmentRemoved += HandleAilmentRemoved;
        burnActive = ailmentController.IsActive(PlayerStatusAilmentKind.Burn);
    }

    void OnDisable()
    {
        if (ailmentController != null)
        {
            ailmentController.AilmentApplied -= HandleAilmentApplied;
            ailmentController.AilmentRemoved -= HandleAilmentRemoved;
        }

        RestoreBaseColors();
        burnActive = false;
    }

    void Update()
    {
        if (!burnActive)
            return;

        float pulse = (Mathf.Sin(Time.time * pulseSpeed) + 1f) * 0.5f;
        ApplyTint(Mathf.Lerp(0.15f, tintStrength, pulse));
    }

    void HandleAilmentApplied(PlayerStatusAilmentKind kind, int level)
    {
        if (kind != PlayerStatusAilmentKind.Burn)
            return;

        burnActive = true;
    }

    void HandleAilmentRemoved(PlayerStatusAilmentKind kind)
    {
        if (kind != PlayerStatusAilmentKind.Burn)
            return;

        burnActive = false;
        RestoreBaseColors();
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

            Color tinted = Color.Lerp(baseColor, burnTint, strength);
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
