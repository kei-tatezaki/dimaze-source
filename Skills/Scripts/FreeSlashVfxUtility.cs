using UnityEngine;

/// <summary>
/// Free Slash VFX パックの ParticleSystem 再生ヘルパー。
/// </summary>
public static class FreeSlashVfxUtility
{
#if UNITY_EDITOR
    public const string SlashVfxPrefabPath = "Assets/Free Slash VFX/Prefabs/Slash VFX.prefab";
    public const string ImpactVfxPrefabPath = "Assets/Free Slash VFX/Prefabs/Impact.prefab";
    public const string SlashProjectileWaterPath =
        "Assets/Free Slash VFX/Prefabs/Projectiles/Slash Projectile VFX Water.prefab";
#endif

    static GameObject _impactPrefab;

    /// <summary>Free Slash VFX の Impact プレハブ（エディタはパス、実行中はパリィ側参照も可）。</summary>
    public static GameObject ResolveImpactPrefab(Transform playerFallback = null)
    {
        if (_impactPrefab != null)
            return _impactPrefab;

#if UNITY_EDITOR
        _impactPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(ImpactVfxPrefabPath);
#endif
        if (_impactPrefab == null && playerFallback != null)
        {
            PlayerParryController parry = playerFallback.GetComponentOrNull<PlayerParryController>()
                ?? playerFallback.GetComponentInChildren<PlayerParryController>(true);
            if (parry != null)
                _impactPrefab = parry.ParryHitEffectPrefab;
        }

        return _impactPrefab;
    }

    public static void PlayAllParticleSystems(GameObject root, bool muteAudio = true)
    {
        if (root == null)
            return;

        if (muteAudio)
            MuteAudioSources(root);

        ParticleSystem rootPs = root.GetComponent<ParticleSystem>();
        if (rootPs != null)
        {
            rootPs.Clear(true);
            rootPs.Play(true);
        }

        ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == rootPs)
                continue;

            ps.Clear(true);
            ps.Play(true);
        }
    }

    public static GameObject SpawnSlashEffect(
        Object prefab,
        Vector3 worldPosition,
        Quaternion worldRotation,
        Vector3 localScale,
        float destroyAfterSeconds,
        bool muteAudio = true)
    {
        if (prefab == null)
            return null;

        GameObject instance = VfxPrefabUtility.Instantiate(prefab, worldPosition, worldRotation);
        if (instance == null)
            return null;

        instance.transform.localScale = localScale;
        PlayAllParticleSystems(instance, muteAudio);

        if (destroyAfterSeconds > 0f)
            Object.Destroy(instance, destroyAfterSeconds);

        return instance;
    }

    /// <summary>
    /// 親 Transform に付けて追従させる。Impact 等は既定が World 空間なので Local に切り替えてから再生する。
    /// </summary>
    public static GameObject SpawnSlashEffectAttached(
        Object prefab,
        Transform parent,
        Vector3 localPosition,
        Quaternion localRotation,
        Vector3 localScale,
        float destroyAfterSeconds,
        bool muteAudio = true)
    {
        if (prefab == null || parent == null)
            return null;

        GameObject instance = VfxPrefabUtility.Instantiate(prefab, parent.position, parent.rotation);
        if (instance == null)
            return null;

        Transform t = instance.transform;
        t.SetParent(parent, worldPositionStays: false);
        t.localPosition = localPosition;
        t.localRotation = localRotation;
        t.localScale = localScale;

        ForceParticleSystemsFollowTransform(instance);
        PlayAllParticleSystems(instance, muteAudio);

        if (destroyAfterSeconds > 0f)
            Object.Destroy(instance, destroyAfterSeconds);

        return instance;
    }

    /// <summary>既に出た粒子も含め、親移動に追従するよう Simulation Space を Local にする。</summary>
    public static void ForceParticleSystemsFollowTransform(GameObject root)
    {
        if (root == null)
            return;

        ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == null)
                continue;

            ParticleSystem.MainModule main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            // スロー中も寿命が進むようにする。
            main.useUnscaledTime = true;
        }
    }

    static void MuteAudioSources(GameObject root)
    {
        AudioSource[] sources = root.GetComponentsInChildren<AudioSource>(true);
        for (int i = 0; i < sources.Length; i++)
        {
            sources[i].mute = true;
            sources[i].Stop();
        }
    }
}
