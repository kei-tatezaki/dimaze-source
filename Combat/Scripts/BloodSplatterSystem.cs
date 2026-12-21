using UnityEngine;

/// <summary>
/// 血 VFX の実行時パラメータ。敵ごとの上書きとグローバル設定の合成結果。
/// </summary>
public struct BloodVfxProfile
{
    public static readonly Color DefaultBloodColor = new Color(1f, 0f, 0.8486862f, 1f);

    public float DeathBurstScale { get; private set; }
    public float HitBurstScale { get; private set; }
    public float DeathDecalScale { get; private set; }
    public float HitDecalScale { get; private set; }
    public bool OverrideColor { get; private set; }
    public Color BloodColor { get; private set; }
    /// <summary>血を出さない敵（<see cref="EnemyBloodProfile"/> の「血を出す」がオフ）。2026-10-11</summary>
    public bool NoBlood { get; private set; }

    public BloodVfxProfile(
        float deathBurstScale,
        float hitBurstScale,
        float deathDecalScale,
        float hitDecalScale,
        bool overrideColor,
        Color bloodColor,
        bool noBlood = false)
    {
        NoBlood = noBlood;
        DeathBurstScale = Mathf.Max(0.05f, deathBurstScale);
        HitBurstScale = Mathf.Max(0.05f, hitBurstScale);
        DeathDecalScale = Mathf.Max(0.05f, deathDecalScale);
        HitDecalScale = Mathf.Max(0.05f, hitDecalScale);
        OverrideColor = overrideColor;
        BloodColor = bloodColor;
    }

    public static BloodVfxProfile Default =>
        new BloodVfxProfile(1f, 1f, 1f, 1f, false, DefaultBloodColor);
}

/// <summary>
/// 攻撃ヒット／敵死亡時の血飛沫 VFX 生成と、死亡時の足元デカール fallback。
/// Prefab／Material は <see cref="BloodSplatterSettings"/>（Project アセット）で設定する。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BloodSplatManager))]
public sealed class BloodSplatterSystem : MonoBehaviour
{
    public static BloodSplatterSystem Instance { get; private set; }

    [Tooltip("空なら spratBlood/BloodSplatterSettings.asset を自動ロード。")]
    [SerializeField] BloodSplatterSettings settings;

    BloodSplatManager splatManager;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        splatManager = GetComponent<BloodSplatManager>();
        ResolveSettings();
        splatManager.ApplySettings(settings);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void ResolveSettings()
    {
        if (settings == null)
            settings = BloodSplatterSettings.LoadDefault();
    }

    public static BloodSplatterSystem EnsureExists()
    {
        if (Instance != null)
            return Instance;

        BloodSplatterSystem existing = FindFirstObjectByType<BloodSplatterSystem>(FindObjectsInactive.Include);
        if (existing != null)
            return existing;

        var go = new GameObject("BloodSplatterSystem");
        go.AddComponent<BloodSplatManager>();
        return go.AddComponent<BloodSplatterSystem>();
    }

    public static void TryPlayDeathBurst(Vector3 worldPosition, Transform source = null)
    {
        BloodSplatterSystem system = EnsureExists();
        if (system == null)
            return;

        BloodVfxProfile profile = ResolveProfile(source);
        if (profile.NoBlood)
            return;
        system.PlayDeathBurst(worldPosition, profile);
    }

    public void PlayHitBurst(
        Vector3 hitPoint,
        Vector3 slashDirection,
        int comboStageIndex,
        Transform victim = null)
    {
        ResolveSettings();
        if (settings == null)
            return;

        BloodVfxProfile profile = NormalizeProfile(ResolveProfile(victim));
        if (profile.NoBlood)
            return;

        GameObject prefab = comboStageIndex >= 2 && settings.hitHeavyBurstPrefab != null
            ? settings.hitHeavyBurstPrefab
            : settings.hitBurstPrefab;

        GameObject burst = SpawnBurst(
            prefab,
            hitPoint,
            slashDirection,
            settings.hitBurstScale * profile.HitBurstScale,
            settings.hitBurstLifetimeSeconds,
            settings.hitBurstSpawnOffset,
            settings.hitBurstEulerOffset,
            settings.hitDecalScaleMultiplier,
            0.35f,
            0.9f,
            alignToDirection: true,
            profile,
            BloodSplatManager.DecalStyle.Hit,
            profile.HitDecalScale);
        VfxFollowTarget.Attach(burst, victim);   // 斬った相手と一緒に動く（2026-10-11）

        PlaceHitGroundDecals(hitPoint, slashDirection, profile);
        
TrySplashBackOnNearbyPlayer(hitPoint, profile, BloodSplatManager.DecalStyle.Hit);
    }

    public void PlayDeathBurst(Vector3 worldPosition, BloodVfxProfile profile = default)
    {
        ResolveSettings();
        if (settings == null)
            return;

        profile = NormalizeProfile(profile);
        if (profile.NoBlood)
            return;

        GameObject prefab = settings.deathBurstPrefab != null
            ? settings.deathBurstPrefab
            : settings.hitBurstPrefab;
        if (prefab == null)
        {
            PlaceDeathFallbackDecals(worldPosition, profile);
            return;
        }

        Vector3 burstOrigin = worldPosition + Vector3.up * settings.deathBurstHeightOffset;
        float deathDecalScale = settings.deathDecalScaleMultiplier * profile.DeathDecalScale;

        SpawnBurst(
            prefab,
            burstOrigin,
            Vector3.up,
            settings.deathBurstScale * profile.DeathBurstScale,
            settings.deathBurstLifetimeSeconds,
            settings.deathBurstSpawnOffset,
            settings.deathBurstEulerOffset,
            deathDecalScale,
            settings.deathParticleMinScale,
            settings.deathParticleMaxScale,
            alignToDirection: false,
            profile,
            BloodSplatManager.DecalStyle.Death,
            profile.DeathDecalScale);

        PlaceDeathFallbackDecals(worldPosition, profile);
        TrySplashBackOnNearbyPlayer(worldPosition, profile, BloodSplatManager.DecalStyle.Death);
    }

    void PlaceDeathFallbackDecals(Vector3 worldPosition, BloodVfxProfile profile)
    {
        if (splatManager == null || !splatManager.CanPlaceDecals || settings.deathFallbackDecalCount <= 0)
            return;

        float decalScale = settings.deathDecalScaleMultiplier * profile.DeathDecalScale;
        Color? colorOverride = profile.OverrideColor ? profile.BloodColor : null;

        TryPlaceDecalAt(worldPosition, decalScale, colorOverride);

        for (int i = 1; i < settings.deathFallbackDecalCount; i++)
        {
            Vector2 offset = Random.insideUnitCircle * settings.deathFallbackRadius;
            Vector3 point = worldPosition + new Vector3(offset.x, 0f, offset.y);
            TryPlaceDecalAt(point, decalScale * Random.Range(0.75f, 0.95f), colorOverride);
        }
    }

void PlaceHitGroundDecals(Vector3 hitPoint, Vector3 slashDirection, BloodVfxProfile profile)
    {
        if (splatManager == null || !splatManager.CanPlaceDecals || settings.hitGroundDecalCount <= 0)
            return;

        float decalScale = settings.hitDecalScaleMultiplier * profile.HitDecalScale;
        Color? colorOverride = profile.OverrideColor ? profile.BloodColor : null;
        Vector3 forward = FlattenDirection(slashDirection);
        float radius = settings.hitGroundDecalRadius;

        for (int i = 0; i < settings.hitGroundDecalCount; i++)
        {
            Vector2 jitter = Random.insideUnitCircle * (radius * 0.35f);
            Vector3 point = hitPoint + forward * Random.Range(0.15f, radius) + new Vector3(jitter.x, 0f, jitter.y);
            Vector3 origin = point + Vector3.up * 0.35f;

            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore))
                continue;
            if (hit.normal.y < 0.5f)
                continue;

            splatManager.AddBlood(
                hit.point,
                hit.normal,
                decalScale * Random.Range(0.35f, 0.9f),
                BloodSplatManager.DecalStyle.Death,
                colorOverride);
        }
    }


    void TryPlaceDecalAt(Vector3 point, float scaleMultiplier, Color? colorOverride)
    {
        Vector3 origin = point + Vector3.up * 0.35f;
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2f, ~0, QueryTriggerInteraction.Ignore))
        {
            splatManager.AddBlood(hit.point, hit.normal, scaleMultiplier, BloodSplatManager.DecalStyle.Death, colorOverride);
            return;
        }

        splatManager.AddBlood(point, Vector3.up, scaleMultiplier, BloodSplatManager.DecalStyle.Death, colorOverride);
    }

    GameObject SpawnBurst(
        GameObject prefab,
        Vector3 origin,
        Vector3 direction,
        float scale,
        float lifetimeSeconds,
        float spawnOffset,
        Vector3 eulerOffset,
        float collisionScaleMultiplier,
        float collisionMinScale,
        float collisionMaxScale,
        bool alignToDirection,
        BloodVfxProfile profile,
        BloodSplatManager.DecalStyle decalStyle,
        float profileDecalScaleMultiplier)
    {
        if (prefab == null)
            return null;

        Quaternion rotation = alignToDirection
            ? Quaternion.LookRotation(FlattenDirection(direction), Vector3.up) * Quaternion.Euler(eulerOffset)
            : Quaternion.Euler(eulerOffset);

        Vector3 spawnPoint = alignToDirection
            ? origin + FlattenDirection(direction) * spawnOffset
            : origin;

        GameObject instance = VfxPrefabUtility.Instantiate(prefab, spawnPoint, rotation);
        if (instance == null)
            return null;

        if (scale > 0f && !Mathf.Approximately(scale, 1f))
            instance.transform.localScale *= scale;

        ApplyBurstColor(instance, profile);
        EnsureParticleCollision(
            instance,
            collisionScaleMultiplier,
            collisionMinScale,
            collisionMaxScale,
            profileDecalScaleMultiplier,
            decalStyle,
            profile);

        if (lifetimeSeconds > 0f)
            Destroy(instance, lifetimeSeconds);
        return instance;
    }

    /// <summary>血の発光倍率。設定アセットが無い場面でも安全な既定値へ落とす。</summary>
    static float ResolveBloodEmissionMultiplier()
    {
        BloodSplatterSettings s = Instance != null ? Instance.settings : null;
        return s != null ? Mathf.Max(0f, s.bloodEmissionMultiplier) : 0.25f;
    }

    static void ApplyBurstColor(GameObject root, BloodVfxProfile profile)
    {
        if (!profile.OverrideColor)
            return;

        Color color = profile.BloodColor;
        ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == null)
                continue;

            ParticleSystem.MainModule main = ps.main;
            main.startColor = color;

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (renderer == null)
                continue;

            MaterialPropertyBlock block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            // 血は光らない。素材（M_BloodParticle_NeonPink）が HDR 2.5 の発光を持っているので、
            // ここで打ち消さないと「光りながら飛び散る」ネオンのままになる。
            block.SetColor("_EmissionColor", color * ResolveBloodEmissionMultiplier());
            renderer.SetPropertyBlock(block);
        }
    }

    static void EnsureParticleCollision(
        GameObject root,
        float scaleMultiplier,
        float minScale,
        float maxScale,
        float profileDecalScaleMultiplier,
        BloodSplatManager.DecalStyle decalStyle,
        BloodVfxProfile profile)
    {
        ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == null)
                continue;

            BloodParticleCollision collision = ps.GetComponent<BloodParticleCollision>();
            if (collision == null)
                collision = ps.gameObject.AddComponent<BloodParticleCollision>();

            collision.Configure(
                scaleMultiplier,
                minScale,
                maxScale,
                profileDecalScaleMultiplier,
                decalStyle,
                profile);
        }
    }

    void TrySplashBackOnNearbyPlayer(
        Vector3 bloodOrigin,
        BloodVfxProfile profile,
        BloodSplatManager.DecalStyle style)
    {
        if (splatManager == null || !PlayerBloodStainController.TryGet(out PlayerBloodStainController controller))
            return;

        const float splashRadius = 2.8f;
        Transform anchor = controller.StainAnchor;
        Vector3 flatOffset = anchor.position - bloodOrigin;
        flatOffset.y = 0f;
        if (flatOffset.sqrMagnitude > splashRadius * splashRadius)
            return;

        Color? colorOverride = profile.OverrideColor ? profile.BloodColor : null;
        int count = style == BloodSplatManager.DecalStyle.Death
            ? Random.Range(3, 6)
            : Random.Range(2, 4);

        for (int i = 0; i < count; i++)
        {
            Vector3 localOffset = new Vector3(
                Random.Range(-0.32f, 0.32f),
                Random.Range(0.85f, 1.65f),
                Random.Range(-0.28f, 0.28f));
            Vector3 hitPoint = anchor.position + anchor.TransformDirection(localOffset);
            Vector3 outward = anchor.TransformDirection(localOffset.normalized);
            if (outward.sqrMagnitude < 1e-4f)
                outward = -flatOffset.normalized;
            outward.Normalize();

            float scale = controller.StainScale * Random.Range(0.85f, 1.25f);
            splatManager.AddPlayerStain(anchor, hitPoint, outward, scale, style, colorOverride);
        }
    }

    static BloodVfxProfile ResolveProfile(Transform source)
    {
        if (source != null)
        {
            EnemyBloodProfile enemyProfile = source.GetComponentInParent<EnemyBloodProfile>();
            if (enemyProfile != null)
                return enemyProfile.BuildProfile();
        }

        return BloodVfxProfile.Default;
    }

    static BloodVfxProfile NormalizeProfile(BloodVfxProfile profile) =>
        profile.DeathBurstScale <= 0f && profile.HitBurstScale <= 0f
            ? BloodVfxProfile.Default
            : profile;

    static Vector3 FlattenDirection(Vector3 direction)
    {
        if (direction.sqrMagnitude < 1e-6f)
            return Vector3.forward;

        direction.y = 0f;
        return direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
    }
}
