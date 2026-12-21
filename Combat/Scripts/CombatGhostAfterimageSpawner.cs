using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 吸収・剣攻撃などで使う半透明ゴースト残像の共通生成。
/// </summary>
public static class CombatGhostAfterimageSpawner
{
    static Material ghostMaterialTemplate;

    public static void SpawnFromSkinnedMeshRenderer(
        SkinnedMeshRenderer source,
        Color ghostColor,
        float lifetimeUnscaled,
        MonoBehaviour owner)
    {
        if (source == null || owner == null || !EnsureGhostMaterialTemplate(ghostColor))
            return;

        Bounds sourceBounds = source.bounds;
        Transform sourceTransform = source.transform;

        Mesh baked = Object.Instantiate(source.sharedMesh);
        baked.name = source.sharedMesh.name + "_Ghost";
        source.BakeMesh(baked, false);

        if (baked.vertexCount <= 0)
        {
            Object.Destroy(baked);
            return;
        }

        GameObject anchor = CreateAnchorUnder(sourceTransform);
        MeshRenderer meshRenderer = CreateGhostRenderer(anchor.transform, baked, ghostColor, source.renderingLayerMask);
        FitAnchorScaleWhileParented(anchor, meshRenderer, sourceBounds);
        AlignAnchorCenterWhileParented(anchor, meshRenderer, sourceBounds);
        DetachAnchor(anchor, owner);
        owner.StartCoroutine(CoFadeAndDestroy(anchor, baked, meshRenderer.material, ghostColor, lifetimeUnscaled));
    }

    public static void SpawnFromMeshRenderer(
        MeshRenderer source,
        Color ghostColor,
        float lifetimeUnscaled,
        MonoBehaviour owner)
    {
        if (source == null || owner == null)
            return;

        MeshFilter meshFilter = source.GetComponent<MeshFilter>();
        if (meshFilter == null || meshFilter.sharedMesh == null)
            return;

        if (!EnsureGhostMaterialTemplate(ghostColor))
            return;

        Mesh snapshot = Object.Instantiate(meshFilter.sharedMesh);
        snapshot.name = meshFilter.sharedMesh.name + "_Ghost";

        var anchor = new GameObject("SwingGhostAnchor");
        anchor.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        anchor.transform.localScale = source.transform.lossyScale;

        MeshRenderer meshRenderer = CreateGhostRenderer(anchor.transform, snapshot, ghostColor, source.renderingLayerMask);
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(anchor, owner);
        owner.StartCoroutine(CoFadeAndDestroy(anchor, snapshot, meshRenderer.material, ghostColor, lifetimeUnscaled));
    }

    static GameObject CreateAnchorUnder(Transform parent)
    {
        var anchor = new GameObject("GhostAnchor");
        anchor.transform.SetParent(parent, false);
        anchor.transform.localPosition = Vector3.zero;
        anchor.transform.localRotation = Quaternion.identity;
        anchor.transform.localScale = Vector3.one;
        return anchor;
    }

    static MeshRenderer CreateGhostRenderer(Transform parent, Mesh mesh, Color ghostColor, uint renderingLayerMask)
    {
        var ghostObject = new GameObject("Ghost");
        ghostObject.transform.SetParent(parent, false);
        ghostObject.transform.localPosition = Vector3.zero;
        ghostObject.transform.localRotation = Quaternion.identity;
        ghostObject.transform.localScale = Vector3.one;

        var meshFilter = ghostObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = mesh;

        var meshRenderer = ghostObject.AddComponent<MeshRenderer>();
        Material ghostMaterial = CreateGhostMaterialInstance(ghostColor);
        meshRenderer.sharedMaterial = ghostMaterial;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.renderingLayerMask = renderingLayerMask;
        return meshRenderer;
    }

    static void DetachAnchor(GameObject anchor, MonoBehaviour owner)
    {
        anchor.transform.SetParent(null, true);
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(anchor, owner);
    }

    static float FitAnchorScaleWhileParented(GameObject anchor, MeshRenderer meshRenderer, Bounds sourceBounds)
    {
        float sourceMax = MaxComponent(sourceBounds.size);
        float ghostMax = MaxComponent(meshRenderer.bounds.size);
        if (sourceMax <= 0.01f || ghostMax <= 0.01f)
            return 1f;

        float ratio = sourceMax / ghostMax;
        if (ratio >= 0.8f && ratio <= 1.25f)
            return 1f;

        anchor.transform.localScale = Vector3.one * ratio;
        return ratio;
    }

    static void AlignAnchorCenterWhileParented(GameObject anchor, MeshRenderer meshRenderer, Bounds sourceBounds)
    {
        Vector3 delta = sourceBounds.center - meshRenderer.bounds.center;
        if (delta.sqrMagnitude <= 1e-8f)
            return;

        anchor.transform.position += delta;
    }

    static float MaxComponent(Vector3 value) => Mathf.Max(value.x, Mathf.Max(value.y, value.z));

    static Material CreateGhostMaterialInstance(Color color)
    {
        Material material = new Material(ghostMaterialTemplate);
        ApplyGhostColorToMaterial(material, color, color.a);
        return material;
    }

    static void ApplyGhostColorToMaterial(Material material, Color baseColor, float alpha)
    {
        if (material == null)
            return;

        Color color = baseColor;
        color.a = Mathf.Clamp01(alpha);
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);
    }

    static IEnumerator CoFadeAndDestroy(GameObject ghostRoot, Mesh mesh, Material ghostMaterial, Color ghostColor, float lifetimeUnscaled)
    {
        float duration = Mathf.Max(0.05f, lifetimeUnscaled);
        float peakAlpha = Mathf.Clamp01(ghostColor.a);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += GameplayWorldPause.DeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            ApplyGhostColorToMaterial(ghostMaterial, ghostColor, peakAlpha * (1f - t));
            yield return null;
        }

        if (ghostMaterial != null)
            Object.Destroy(ghostMaterial);
        if (mesh != null)
            Object.Destroy(mesh);
        if (ghostRoot != null)
            Object.Destroy(ghostRoot);
    }

    static bool EnsureGhostMaterialTemplate(Color referenceColor)
    {
        if (ghostMaterialTemplate != null)
            return true;

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            return false;

        ghostMaterialTemplate = new Material(shader) { name = "CombatGhostMatTemplate" };
        ConfigureTransparentGhostMaterial(ghostMaterialTemplate, referenceColor);
        return true;
    }

    static void ConfigureTransparentGhostMaterial(Material material, Color color)
    {
        color.a = Mathf.Clamp01(color.a);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);

        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 0f);
        if (material.HasProperty("_SrcBlend"))
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (material.HasProperty("_DstBlend"))
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (material.HasProperty("_ZWrite"))
            material.SetFloat("_ZWrite", 0f);
        if (material.HasProperty("_AlphaClip"))
            material.SetFloat("_AlphaClip", 0f);
        if (material.HasProperty("_Cull"))
            material.SetFloat("_Cull", (float)CullMode.Off);

        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)RenderQueue.Transparent;
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.DisableKeyword("_EMISSION");
    }
}
