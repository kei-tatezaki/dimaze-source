using System.Collections.Generic;
using DungeonGen;
using UnityEngine;

/// <summary>
/// ダンジョンシーン上で敵・階層・脅威度を Inspector から上書きする。
/// ScriptableObject アセット本体は書き換えず、実行時クローンに反映する。
/// </summary>
[DisallowMultipleComponent]
public sealed class DungeonSystemSettings : MonoBehaviour
{
    [Header("参照")]
    [SerializeField] DungeonRunController runController;

    [Header("シーン上書き")]
    [Tooltip("ON の項目だけ DungeonRun に反映される。")]
    [SerializeField] bool enableSceneOverrides = true;

    // 開始階層の上書きはここには置かない。
    // 窓口が複数あると「片方を切ったのに効かない」が起きるため、
    // DungeonRunController.debugStartDepthOverride の一本に統一している。

    [Header("マップ Profile")]
    [SerializeField] bool overrideLayerProfileSet;
    [SerializeField] DungeonLayerProfileSet layerProfileSet;
    [Tooltip("ON: 抽選せずこの Profile を常に使う（Set より優先）。")]
    [SerializeField] bool overrideFixedLayerProfile;
    [SerializeField] DungeonLayerProfile fixedLayerProfile;

    [Header("生成 Seed")]
    [SerializeField] bool overrideGeneratorSeed;
    [SerializeField] int generatorSeed = 12345;

    [Header("敵スポーン（Catalog.spawnEntries 上書き）")]
    [SerializeField] bool overrideSpawnEntries;
    [SerializeField] List<EnemySpawnEntry> spawnEntries = new();

    [Header("脅威度（Profile.useProfileThreatTable を ON にして上書き）")]
    [SerializeField] bool overrideThreatTable;
    [SerializeField, Min(0)] int threatDepth0 = 3;
    [SerializeField, Min(0)] int threatDepth1 = 5;
    [SerializeField, Min(0)] int threatDepth2;
    [SerializeField, Min(0)] int threatDepth3;
    [SerializeField, Min(0)] int threatDepth2Plus = 9;

    [Header("Catalog 脅威度（Profile 脅威上書き OFF 時のみ有効）")]
    [SerializeField] bool overrideCatalogThreat;
    [SerializeField, Min(0)] int catalogFloor1DangerLevel = 3;
    [SerializeField, Min(0)] int catalogFloor2DangerLevel = 5;
    [SerializeField, Min(0)] int catalogFloor3PlusDangerLevel = 9;

    readonly List<ScriptableObject> _runtimeClones = new();

    public bool HasActiveOverrides => enableSceneOverrides && isActiveAndEnabled;

    void Awake()
    {
        if (runController == null)
            runController = this.GetComponentOrNull<DungeonRunController>()
                ?? FindFirstObjectByType<DungeonRunController>();
    }

    void OnDestroy() => ReleaseRuntimeClones();

    public bool TryGetLayerProfileSetOverride(out DungeonLayerProfileSet profileSet)
    {
        profileSet = null;
        if (!HasActiveOverrides || !overrideLayerProfileSet || layerProfileSet == null)
            return false;

        profileSet = layerProfileSet;
        return true;
    }

    public bool TryGetFixedLayerProfile(out DungeonLayerProfile profile)
    {
        profile = null;
        if (!HasActiveOverrides || !overrideFixedLayerProfile || fixedLayerProfile == null)
            return false;

        profile = fixedLayerProfile;
        return true;
    }

    public bool TryApplyGeneratorSeedOverride(ModularDungeonGenerator generator)
    {
        if (!HasActiveOverrides || !overrideGeneratorSeed || generator == null)
            return false;

        generator.randomizeSeed = false;
        generator.seed = generatorSeed;
        return true;
    }

    public DungeonLayerProfile PrepareProfileForRun(DungeonLayerProfile source)
    {
        if (!HasActiveOverrides || source == null)
            return source;

        ReleaseRuntimeClones();

        var profileClone = Instantiate(source);
        profileClone.name = source.name + " (SceneOverride)";
        TrackClone(profileClone);

        bool needsCatalog = (overrideSpawnEntries && spawnEntries != null && spawnEntries.Count > 0)
            || overrideCatalogThreat;

        if (needsCatalog)
            EnsureCatalogClone(profileClone);

        if (overrideSpawnEntries && spawnEntries != null && spawnEntries.Count > 0 && profileClone.dangerSpawnCatalog != null)
            profileClone.dangerSpawnCatalog.spawnEntries = CloneSpawnEntries(spawnEntries);

        if (overrideCatalogThreat && profileClone.dangerSpawnCatalog != null)
        {
            profileClone.dangerSpawnCatalog.floor1DangerLevel = catalogFloor1DangerLevel;
            profileClone.dangerSpawnCatalog.floor2DangerLevel = catalogFloor2DangerLevel;
            profileClone.dangerSpawnCatalog.floor3PlusDangerLevel = catalogFloor3PlusDangerLevel;
        }

        if (overrideThreatTable)
        {
            profileClone.useProfileThreatTable = true;
            profileClone.threatDepth0 = threatDepth0;
            profileClone.threatDepth1 = threatDepth1;
            profileClone.threatDepth2 = threatDepth2;
            profileClone.threatDepth3 = threatDepth3;
            profileClone.threatDepth2Plus = threatDepth2Plus;
        }

        return profileClone;
    }

    public void ReleaseRuntimeClones()
    {
        for (int i = 0; i < _runtimeClones.Count; i++)
        {
            if (_runtimeClones[i] != null)
                Destroy(_runtimeClones[i]);
        }

        _runtimeClones.Clear();
    }

    void EnsureCatalogClone(DungeonLayerProfile profile)
    {
        if (profile == null)
            return;

        profile.useDangerBasedSpawn = true;

        if (profile.dangerSpawnCatalog != null)
        {
            var catalogClone = Instantiate(profile.dangerSpawnCatalog);
            catalogClone.name = profile.dangerSpawnCatalog.name + " (SceneOverride)";
            TrackClone(catalogClone);
            profile.dangerSpawnCatalog = catalogClone;
            return;
        }

        var created = ScriptableObject.CreateInstance<DungeonDangerSpawnCatalog>();
        created.name = "SceneOverrideCatalog";
        TrackClone(created);
        profile.dangerSpawnCatalog = created;
    }

    void TrackClone(ScriptableObject clone)
    {
        if (clone != null)
            _runtimeClones.Add(clone);
    }

    static List<EnemySpawnEntry> CloneSpawnEntries(IReadOnlyList<EnemySpawnEntry> source)
    {
        var list = new List<EnemySpawnEntry>(source.Count);
        for (int i = 0; i < source.Count; i++)
        {
            EnemySpawnEntry entry = source[i];
            if (entry == null || entry.prefab == null)
                continue;

            list.Add(new EnemySpawnEntry
            {
                prefab = entry.prefab,
                role = entry.role,
                trashTier = entry.trashTier,
                minDepth = entry.minDepth,
                maxDepth = entry.maxDepth,
                staminaReward = entry.staminaReward,
                weight = entry.weight,
            });
        }

        return list;
    }
}
