using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;

struct BloodDecalMaterialKey : System.IEquatable<BloodDecalMaterialKey>
{
    public int BaseMaterialId;
    public int SlashTextureId;
    public Color32 Color;

    public bool Equals(BloodDecalMaterialKey other) =>
        BaseMaterialId == other.BaseMaterialId
        && SlashTextureId == other.SlashTextureId
        && Color.r == other.Color.r && Color.g == other.Color.g
        && Color.b == other.Color.b && Color.a == other.Color.a;

    public override bool Equals(object obj) => obj is BloodDecalMaterialKey other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = BaseMaterialId;
            hash = (hash * 397) ^ SlashTextureId;
            hash = (hash * 397) ^ Color.r;
            hash = (hash * 397) ^ Color.g;
            hash = (hash * 397) ^ Color.b;
            hash = (hash * 397) ^ Color.a;
            return hash;
        }
    }
}

sealed class EnvironmentBloodDecal
{
    public DecalProjector Decal;
    public Vector3 Position;
    public bool RenderEnabled = true;
}

sealed class PlayerBloodStainEntry
{
    public DecalProjector Decal;
    public Material Material;
    public float FadeDuration;
    public float Elapsed;
    public Color BaseNeonPink;
    public bool HasNeonPink;
}

/// <summary>
/// 床・壁への URP デカール血痕プール。
/// 環境血痕は削除せず永続。プレイヤー身上も同じデカールで投影し、数秒でフェードアウト。
/// </summary>
[DisallowMultipleComponent]
public sealed class BloodSplatManager : MonoBehaviour
{
    public enum DecalStyle
    {
        Hit,
        Death
    }

    public static BloodSplatManager Instance { get; private set; }

    [Header("Decal")]
    [SerializeField] Material hitDecalMaterial;
    [SerializeField] Material deathDecalMaterial;
    [SerializeField, Min(1)] int poolPrewarmCount = 48;
    [SerializeField, Min(0.05f)] float defaultScale = 0.65f;
    [SerializeField, Min(0.05f)] float projectionDepth = 0.45f;
    [SerializeField, Min(0f)] float surfaceOffset = 0.02f;

    [Header("環境血痕（永続）")]
    [Tooltip("DecalProjector.drawDistance。この距離より先は GPU が描かない。")]
    [SerializeField, Min(5f)] float environmentDecalDrawDistance = 40f;
    [Tooltip("プレイヤーからこの距離より遠い血痕 GameObject を非表示（データは残す）。")]
    [SerializeField, Min(5f)] float environmentCullingDistance = 55f;
    [SerializeField, Min(0.05f)] float cullingUpdateInterval = 0.25f;

    [Header("返り血（プレイヤー身上デカール）")]
    [SerializeField, Min(1)] int playerDecalPrewarmCount = 12;
    [SerializeField, Min(0.05f)] float playerProjectionDepth = 0.52f;

    [Header("Hierarchy")]
    [SerializeField] Transform poolRoot;

    readonly Queue<DecalProjector> available = new Queue<DecalProjector>();
    readonly Queue<DecalProjector> playerDecalAvailable = new Queue<DecalProjector>();
    readonly List<EnvironmentBloodDecal> environmentDecals = new List<EnvironmentBloodDecal>(256);
    readonly List<PlayerBloodStainEntry> activePlayerStains = new List<PlayerBloodStainEntry>(16);
    readonly Dictionary<BloodDecalMaterialKey, Material> coloredDecalMaterials = new Dictionary<BloodDecalMaterialKey, Material>();

    static readonly int NeonPinkShaderId = Shader.PropertyToID("_NeonPink");

    Transform cullingReference;
    float nextCullAt;

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        BloodDecalSurfaceSetup.TagReceiversInScene(scene);
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        TryAssignDefaultDecalMaterials();
        EnsurePoolRoot();
        PrewarmPool();
        PrewarmPlayerDecalPool();
        StartCoroutine(CoTagDecalReceiversNextFrame());
    }

    IEnumerator CoTagDecalReceiversNextFrame()
    {
        yield return null;
        BloodDecalSurfaceSetup.EnsureActiveScenesTagged();
    }

    void Update()
    {
        UpdatePlayerStainFades();

        if (Time.time < nextCullAt)
            return;

        nextCullAt = Time.time + cullingUpdateInterval;
        UpdateEnvironmentDecalCulling();
    }

    void UpdatePlayerStainFades()
    {
        for (int i = activePlayerStains.Count - 1; i >= 0; i--)
        {
            PlayerBloodStainEntry entry = activePlayerStains[i];
            DecalProjector decal = entry.Decal;
            if (decal == null)
            {
                if (entry.Material != null)
                    Destroy(entry.Material);
                activePlayerStains.RemoveAt(i);
                continue;
            }

            entry.Elapsed += Time.deltaTime;
            float remaining = 1f - Mathf.Clamp01(entry.Elapsed / Mathf.Max(0.05f, entry.FadeDuration));
            float alpha = remaining * remaining;

            decal.fadeFactor = alpha;
            if (entry.HasNeonPink && entry.Material != null)
            {
                entry.Material.SetColor(
                    NeonPinkShaderId,
                    new Color(entry.BaseNeonPink.r, entry.BaseNeonPink.g, entry.BaseNeonPink.b, alpha));
            }

            if (entry.Elapsed < entry.FadeDuration)
                continue;

            ReturnPlayerDecal(decal);
        }
    }

    void TryAssignDefaultDecalMaterials()
    {
        BloodSplatterSettings settings = BloodSplatterSettings.LoadDefault();
        if (settings != null)
            ApplySettings(settings);

#if UNITY_EDITOR
        if (hitDecalMaterial == null)
        {
            hitDecalMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/_Project/RogueAI/spratBlood/Material/M_BloodDecal_Slash.mat");
        }

        if (deathDecalMaterial == null)
        {
            deathDecalMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/_Project/RogueAI/spratBlood/Material/M_BloodDecal_NeonPink.mat");
        }
#endif
    }

    public void ApplySettings(BloodSplatterSettings settings)
    {
        if (settings == null)
            return;

        if (settings.hitDecalMaterial != null)
            hitDecalMaterial = settings.hitDecalMaterial;

        if (settings.deathDecalMaterial != null)
            deathDecalMaterial = settings.deathDecalMaterial;
        else if (settings.decalMaterial != null)
            deathDecalMaterial = settings.decalMaterial;
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public bool CanPlaceDecals => ResolveMaterial(DecalStyle.Hit) != null || ResolveMaterial(DecalStyle.Death) != null;

    /// <summary>配置済みの環境血痕・返り血をすべてプールへ返却する。</summary>
    public static void TryClearAll()
    {
        if (Instance != null)
            Instance.ClearAllBlood();
    }

    public void ClearAllBlood()
    {
        for (int i = environmentDecals.Count - 1; i >= 0; i--)
            ReturnEnvironmentDecal(environmentDecals[i].Decal);

        environmentDecals.Clear();

        while (activePlayerStains.Count > 0)
            ReturnPlayerDecal(activePlayerStains[0].Decal);

        foreach (KeyValuePair<BloodDecalMaterialKey, Material> pair in coloredDecalMaterials)
        {
            if (pair.Value != null)
                Destroy(pair.Value);
        }

        coloredDecalMaterials.Clear();
    }

    public void AddBlood(
        Vector3 position,
        Vector3 normal,
        float scaleMultiplier = 1f,
        DecalStyle style = DecalStyle.Hit,
        Color? colorOverride = null)
    {
        BloodDecalSurfaceSetup.EnsureActiveScenesTagged();

        Material baseMaterial = ResolveMaterial(style);
        if (baseMaterial == null)
            return;

        Texture2D slashTexture = style == DecalStyle.Hit ? PickRandomHitSlashTexture() : null;
        Material material = ResolveDecalMaterial(baseMaterial, colorOverride, slashTexture);
        if (material == null)
            return;

        DecalProjector decal = RentEnvironmentDecal();
        if (decal == null)
            return;

        ConfigureEnvironmentDecal(decal, position, normal, scaleMultiplier, material);
        environmentDecals.Add(new EnvironmentBloodDecal
        {
            Decal = decal,
            Position = position,
            RenderEnabled = true
        });
    }

    public void AddPlayerStain(
        Transform playerAnchor,
        Vector3 worldHitPoint,
        Vector3 surfaceOutwardNormal,
        float scale,
        DecalStyle style = DecalStyle.Hit,
        Color? colorOverride = null)
    {
        if (playerAnchor == null)
            return;

        float fadeDurationSeconds = 5f;
        int maxActiveStains = 10;
        float maxSize = 0.85f;
        if (PlayerBloodStainController.TryGet(out PlayerBloodStainController controller))
        {
            fadeDurationSeconds = controller.FadeDurationSeconds;
            maxActiveStains = controller.MaxActiveStains;
            maxSize = controller.MaxStainSize;
        }

        TrimPlayerStains(maxActiveStains);

        Material baseMaterial = ResolveMaterial(style);
        if (baseMaterial == null)
            return;

        Texture2D slashTexture = style == DecalStyle.Hit ? PickRandomHitSlashTexture() : null;
        Material sharedMaterial = ResolveDecalMaterial(baseMaterial, colorOverride, slashTexture);
        if (sharedMaterial == null)
            return;

        Material stainMaterial = new Material(sharedMaterial);

        BloodPlayerStainPlacement.TryResolveSurfacePoint(
            playerAnchor,
            worldHitPoint,
            surfaceOutwardNormal,
            out Vector3 surfacePoint,
            out Vector3 normal);

        float clampedScale = Mathf.Clamp(scale, 0.12f, maxSize);

        DecalProjector decal = RentPlayerDecal();
        if (decal == null)
        {
            Destroy(stainMaterial);
            return;
        }

        ConfigurePlayerDecal(decal, playerAnchor, surfacePoint, normal, clampedScale, stainMaterial);

        activePlayerStains.Add(new PlayerBloodStainEntry
        {
            Decal = decal,
            Material = stainMaterial,
            FadeDuration = fadeDurationSeconds,
            Elapsed = 0f,
            HasNeonPink = stainMaterial.HasProperty(NeonPinkShaderId),
            BaseNeonPink = stainMaterial.HasProperty(NeonPinkShaderId)
                ? stainMaterial.GetColor(NeonPinkShaderId)
                : Color.white
        });
    }

    void TrimPlayerStains(int maxActiveStains)
    {
        for (int i = activePlayerStains.Count - 1; i >= 0; i--)
        {
            if (activePlayerStains[i].Decal == null)
            {
                if (activePlayerStains[i].Material != null)
                    Destroy(activePlayerStains[i].Material);
                activePlayerStains.RemoveAt(i);
            }
        }

        while (activePlayerStains.Count >= maxActiveStains && activePlayerStains.Count > 0)
            ReturnPlayerDecal(activePlayerStains[0].Decal);
    }

    void RemovePlayerStainEntry(DecalProjector decal)
    {
        for (int i = activePlayerStains.Count - 1; i >= 0; i--)
        {
            if (activePlayerStains[i].Decal == decal)
                activePlayerStains.RemoveAt(i);
        }
    }

    void ConfigurePlayerDecal(
        DecalProjector decal,
        Transform anchor,
        Vector3 worldHitPoint,
        Vector3 normal,
        float scaleMultiplier,
        Material material)
    {
        normal = normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.up;
        float scale = Mathf.Max(0.05f, defaultScale * Mathf.Max(0.05f, scaleMultiplier));
        float yaw = Random.Range(0f, 360f);

        Transform t = decal.transform;
        t.SetParent(anchor, true);
        t.SetPositionAndRotation(
            worldHitPoint + normal * surfaceOffset,
            Quaternion.LookRotation(-normal, Vector3.up) * Quaternion.Euler(0f, 0f, yaw));

        decal.drawDistance = environmentDecalDrawDistance;
        decal.renderingLayerMask = BloodDecalLayers.ReceivePlayerBloodMask;
        decal.scaleMode = DecalScaleMode.ScaleInvariant;
        decal.size = new Vector3(scale, scale, playerProjectionDepth);
        decal.pivot = new Vector3(0f, 0f, playerProjectionDepth * 0.5f);
        decal.material = material;
        decal.fadeFactor = 1f;
        decal.gameObject.SetActive(true);
    }

    void ConfigureEnvironmentDecal(
        DecalProjector decal,
        Vector3 position,
        Vector3 normal,
        float scaleMultiplier,
        Material material)
    {
        normal = normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.up;
        float scale = Mathf.Max(0.05f, defaultScale * Mathf.Max(0.05f, scaleMultiplier));
        float yaw = Random.Range(0f, 360f);

        Transform t = decal.transform;
        t.SetPositionAndRotation(
            position + normal * surfaceOffset,
            Quaternion.LookRotation(-normal, Vector3.up) * Quaternion.Euler(0f, 0f, yaw));

        decal.drawDistance = environmentDecalDrawDistance;
        decal.renderingLayerMask = BloodDecalLayers.ReceiveEnvironmentBloodMask;
        decal.scaleMode = DecalScaleMode.ScaleInvariant;
        decal.size = new Vector3(scale, scale, projectionDepth);
        decal.pivot = new Vector3(0f, 0f, projectionDepth * 0.5f);
        decal.material = material;
        decal.fadeFactor = 1f;
        decal.gameObject.SetActive(true);
    }

    void UpdateEnvironmentDecalCulling()
    {
        Transform reference = ResolveCullingReference();
        if (reference == null)
            return;

        Vector3 origin = reference.position;
        float cullDistanceSqr = environmentCullingDistance * environmentCullingDistance;

        for (int i = 0; i < environmentDecals.Count; i++)
        {
            EnvironmentBloodDecal entry = environmentDecals[i];
            DecalProjector decal = entry.Decal;
            if (decal == null)
                continue;

            bool shouldRender = (entry.Position - origin).sqrMagnitude <= cullDistanceSqr;
            if (shouldRender == entry.RenderEnabled)
                continue;

            entry.RenderEnabled = shouldRender;
            decal.gameObject.SetActive(shouldRender);
        }
    }

    Transform ResolveCullingReference()
    {
        if (cullingReference != null)
            return cullingReference;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
            cullingReference = player.transform;

        return cullingReference;
    }

    Material ResolveMaterial(DecalStyle style) =>
        style == DecalStyle.Death
            ? deathDecalMaterial != null ? deathDecalMaterial : hitDecalMaterial
            : hitDecalMaterial;

    Material ResolveDecalMaterial(Material baseMaterial, Color? colorOverride, Texture2D slashTexture = null)
    {
        if (baseMaterial == null)
            return null;

        bool useColor = colorOverride != null;
        bool useSlash = slashTexture != null;
        if (!useColor && !useSlash)
            return baseMaterial;

        Color32 colorKey = useColor ? colorOverride.Value : default;
        int slashTextureId = useSlash ? slashTexture.GetInstanceID() : 0;
        var key = new BloodDecalMaterialKey
        {
            BaseMaterialId = baseMaterial.GetInstanceID(),
            SlashTextureId = slashTextureId,
            Color = colorKey
        };

        if (coloredDecalMaterials.TryGetValue(key, out Material cached))
            return cached;

        Material instance = new Material(baseMaterial);
        if (useSlash && instance.HasProperty("_BloodSplat"))
            instance.SetTexture("_BloodSplat", slashTexture);
        if (useColor && instance.HasProperty("_NeonPink"))
            instance.SetColor("_NeonPink", colorOverride.Value);

        coloredDecalMaterials[key] = instance;
        return instance;
    }

    Texture2D PickRandomHitSlashTexture()
    {
        BloodSplatterSettings settings = BloodSplatterSettings.LoadDefault();
        if (settings == null || settings.hitSlashTextures == null || settings.hitSlashTextures.Length == 0)
            return null;

        Texture2D[] textures = settings.hitSlashTextures;
        for (int attempt = 0; attempt < textures.Length; attempt++)
        {
            Texture2D candidate = textures[Random.Range(0, textures.Length)];
            if (candidate != null)
                return candidate;
        }

        return null;
    }

    void PrewarmPool()
    {
        int existing = available.Count + environmentDecals.Count;
        for (int i = existing; i < poolPrewarmCount; i++)
            available.Enqueue(CreateEnvironmentDecalInstance());
    }

    void PrewarmPlayerDecalPool()
    {
        for (int i = 0; i < playerDecalPrewarmCount; i++)
            playerDecalAvailable.Enqueue(CreatePlayerDecalInstance());
    }

    DecalProjector RentPlayerDecal()
    {
        if (playerDecalAvailable.Count == 0)
            playerDecalAvailable.Enqueue(CreatePlayerDecalInstance());

        return playerDecalAvailable.Count > 0 ? playerDecalAvailable.Dequeue() : null;
    }

    void ReturnPlayerDecal(DecalProjector decal)
    {
        if (decal == null)
            return;

        RemovePlayerStainEntry(decal);

        Material stainMaterial = decal.material;
        decal.material = null;
        if (stainMaterial != null)
            Destroy(stainMaterial);

        decal.fadeFactor = 1f;
        decal.gameObject.SetActive(false);
        decal.transform.SetParent(poolRoot, false);
        playerDecalAvailable.Enqueue(decal);
    }

    DecalProjector CreatePlayerDecalInstance()
    {
        EnsurePoolRoot();

        var go = new GameObject("PlayerBloodDecal");
        go.transform.SetParent(poolRoot, false);
        go.SetActive(false);

        DecalProjector decal = go.AddComponent<DecalProjector>();
        decal.drawDistance = environmentDecalDrawDistance;
        decal.renderingLayerMask = BloodDecalLayers.ReceivePlayerBloodMask;
        return decal;
    }

    DecalProjector RentEnvironmentDecal()
    {
        if (available.Count == 0)
            available.Enqueue(CreateEnvironmentDecalInstance());

        return available.Count > 0 ? available.Dequeue() : null;
    }

    void ReturnEnvironmentDecal(DecalProjector decal)
    {
        if (decal == null)
            return;

        decal.material = null;
        decal.fadeFactor = 1f;
        decal.gameObject.SetActive(false);
        decal.transform.SetParent(poolRoot, false);
        available.Enqueue(decal);
    }

    DecalProjector CreateEnvironmentDecalInstance()
    {
        EnsurePoolRoot();

        var go = new GameObject("BloodDecal");
        go.transform.SetParent(poolRoot, false);
        go.SetActive(false);

        DecalProjector decal = go.AddComponent<DecalProjector>();
        decal.drawDistance = environmentDecalDrawDistance;
        decal.renderingLayerMask = BloodDecalLayers.ReceiveEnvironmentBloodMask;
        return decal;
    }

    void EnsurePoolRoot()
    {
        if (poolRoot != null)
            return;

        var root = new GameObject("BloodDecalPool");
        root.transform.SetParent(transform, false);
        poolRoot = root.transform;
    }
}
