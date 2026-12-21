using LineworkLite.FreeOutline;
using UnityEngine;

/// <summary>
/// Linework Lite Free Outline 対象メッシュへ Rendering Layer を割り当て、
/// <see cref="FreeOutlineSettings"/> の色・太さを反映する共通ベース。
/// </summary>
[DisallowMultipleComponent]
public abstract class CharacterMeshOutline : MonoBehaviour
{
    protected const uint OutlineRenderingLayerMask = 2u;
    protected const uint DefaultRenderingLayerMask = 1u;
    /// <summary>通常ライト（Layer1）＋アウトライン用（Layer2）。Layer2 のみだと Directional Light が当たらず暗くなる。</summary>
    protected const uint RendererLayerMask = DefaultRenderingLayerMask | OutlineRenderingLayerMask;

#if UNITY_EDITOR
    protected const string DefaultSettingsAssetPath =
        "Assets/_Project/RogueAI/Characters/Player/Settings/PlayerFreeOutlineSettings.asset";
#endif

    static FreeOutlineSettings cachedDefaultSettings;

    [SerializeField] protected FreeOutlineSettings outlineSettings;
    [SerializeField] protected bool outlineEnabled = true;
    [SerializeField] protected Color outlineColor = Color.black;
    [SerializeField, Range(0f, 100f)] protected float outlineWidth = 12f;
    [SerializeField] protected bool includeInactiveChildren = true;

    Outline _outlineEntry;
    Renderer[] _renderers = System.Array.Empty<Renderer>();

    public FreeOutlineSettings OutlineSettings => outlineSettings;

    public Color OutlineColor
    {
        get => outlineColor;
        set
        {
            outlineColor = value;
            ApplyOutlineStyle();
        }
    }

    public float OutlineWidth
    {
        get => outlineWidth;
        set
        {
            outlineWidth = Mathf.Clamp(value, 0f, 100f);
            ApplyOutlineStyle();
        }
    }

    protected virtual void Awake()
    {
        EnsureDefaultSettingsAssigned();
        Refresh();
    }

    protected virtual void OnEnable() => Refresh();

    protected virtual void OnDisable() => ClearOutline();

    void OnTransformChildrenChanged() => Refresh();

    void OnValidate()
    {
#if UNITY_EDITOR
        if (outlineSettings == null)
            outlineSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<FreeOutlineSettings>(DefaultSettingsAssetPath);
#endif
        Refresh();
    }

    protected virtual bool ShouldIncludeRenderer(Renderer renderer) => renderer != null;

    protected virtual bool ManagesSharedOutlineStyle => true;

    /// <summary>
    /// 自分が消えるときに共有エントリ自体を OFF にしてよいか。
    ///
    /// 1つのエントリを複数のオブジェクトで共有する派生（敵のレア度など）では、
    /// 1体が消えただけで OFF にすると生き残っている他の個体の縁取りまで消えてしまう。
    /// そういう派生はここを override して「最後の1体のときだけ true」を返す。
    /// </summary>
    protected virtual bool ShouldDeactivateSharedEntry => ManagesSharedOutlineStyle;

    protected virtual int OutlineEntryIndex => 0;

    protected virtual uint ActiveRendererLayerMask => RendererLayerMask;

    protected bool ShouldShowOutline() => isActiveAndEnabled && outlineEnabled;

    public void CopyStyleFrom(CharacterMeshOutline source)
    {
        if (source == null)
            return;

        outlineSettings = source.outlineSettings;
        outlineEnabled = source.outlineEnabled;
        outlineColor = source.outlineColor;
        outlineWidth = source.outlineWidth;
        includeInactiveChildren = source.includeInactiveChildren;
    }

    public void ApplyStyleFrom(CharacterMeshOutline source)
    {
        if (source != null)
            CopyStyleFrom(source);
        else
            EnsureDefaultSettingsAssigned();

        Refresh();
    }

    public void Refresh()
    {
        EnsureDefaultSettingsAssigned();
        CacheRenderers();
        BindOutlineEntry();

        if (!ShouldShowOutline())
        {
            ClearOutline();
            return;
        }

        ApplyRenderingLayer();
        if (ManagesSharedOutlineStyle)
            ApplyOutlineStyle();
    }

    public void ClearOutline()
    {
        CacheRenderers();
        BindOutlineEntry();
        RestoreDefaultRenderingLayer();

        if (_outlineEntry != null && ShouldDeactivateSharedEntry)
        {
            _outlineEntry.SetActive(false);
            outlineSettings?.Changed();
        }
    }

    protected void EnsureDefaultSettingsAssigned()
    {
        if (outlineSettings != null)
            return;

        outlineSettings = ResolveDefaultSettings();
    }

    static FreeOutlineSettings ResolveDefaultSettings()
    {
        if (cachedDefaultSettings != null)
            return cachedDefaultSettings;

#if UNITY_EDITOR
        cachedDefaultSettings =
            UnityEditor.AssetDatabase.LoadAssetAtPath<FreeOutlineSettings>(DefaultSettingsAssetPath);
#endif
        if (cachedDefaultSettings != null)
            return cachedDefaultSettings;

        PlayerCharacterOutline playerOutline =
            Object.FindFirstObjectByType<PlayerCharacterOutline>(FindObjectsInactive.Include);
        if (playerOutline != null && playerOutline.OutlineSettings != null)
        {
            cachedDefaultSettings = playerOutline.OutlineSettings;
            return cachedDefaultSettings;
        }

        return null;
    }

    void CacheRenderers()
    {
        var found = GetComponentsInChildren<Renderer>(includeInactiveChildren);
        int count = 0;
        for (int i = 0; i < found.Length; i++)
        {
            Renderer renderer = found[i];
            if (renderer is not (MeshRenderer or SkinnedMeshRenderer))
                continue;
            if (!ShouldIncludeRenderer(renderer))
                continue;

            count++;
        }

        if (count == 0)
        {
            _renderers = System.Array.Empty<Renderer>();
            return;
        }

        var filtered = new Renderer[count];
        int index = 0;
        for (int i = 0; i < found.Length; i++)
        {
            Renderer renderer = found[i];
            if (renderer is not (MeshRenderer or SkinnedMeshRenderer))
                continue;
            if (!ShouldIncludeRenderer(renderer))
                continue;

            filtered[index++] = renderer;
        }

        _renderers = filtered;
    }

    void BindOutlineEntry()
    {
        _outlineEntry = null;
        if (outlineSettings == null || outlineSettings.Outlines == null || outlineSettings.Outlines.Count == 0)
            return;

        int index = Mathf.Clamp(OutlineEntryIndex, 0, outlineSettings.Outlines.Count - 1);
        _outlineEntry = outlineSettings.Outlines[index];
    }

    void ApplyRenderingLayer()
    {
        for (int i = 0; i < _renderers.Length; i++)
        {
            Renderer renderer = _renderers[i];
            if (renderer == null)
                continue;

            uint mask = ActiveRendererLayerMask & ~BloodDecalLayers.ReceiveEnvironmentBloodMask;
            if (renderer is SkinnedMeshRenderer)
                mask |= BloodDecalLayers.ReceivePlayerBloodMask;
            renderer.renderingLayerMask = mask;
        }
    }

    void RestoreDefaultRenderingLayer()
    {
        for (int i = 0; i < _renderers.Length; i++)
        {
            Renderer renderer = _renderers[i];
            if (renderer == null)
                continue;

            uint mask = DefaultRenderingLayerMask & ~BloodDecalLayers.ReceiveEnvironmentBloodMask;
            if (renderer is SkinnedMeshRenderer)
                mask |= BloodDecalLayers.ReceivePlayerBloodMask;
            renderer.renderingLayerMask = mask;
        }
    }

    void ApplyOutlineStyle()
    {
        if (_outlineEntry == null)
            BindOutlineEntry();
        if (_outlineEntry == null)
            return;

        _outlineEntry.color = outlineColor;
        _outlineEntry.width = outlineWidth;
        _outlineEntry.SetActive(true);
        outlineSettings.Changed();
    }
}
