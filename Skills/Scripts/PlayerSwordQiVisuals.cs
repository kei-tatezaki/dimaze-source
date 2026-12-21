using UnityEngine;

/// <summary>
/// 剣気プレハブ内の Free Slash VFX 子オブジェクトを再生する。
/// Trail = Slash Projectile、LaunchBurst = Slash VFX（手振り）を Hierarchy に配置する。
/// </summary>
[DisallowMultipleComponent]
public class PlayerSwordQiVisuals : MonoBehaviour
{
    const string DefaultTrailChildName = "Trail";
    const string DefaultLaunchBurstChildName = "LaunchBurst";

    [Header("プレハブ内 VFX（手配置）")]
    [SerializeField] Transform trailRoot;
    [SerializeField] Transform launchBurstRoot;
    [SerializeField] bool muteVfxAudio = true;

    public Transform TrailRoot => trailRoot;

    public void Play()
    {
        ResolveRoots();
        SetVfxActive(true);

        if (launchBurstRoot != null)
            FreeSlashVfxUtility.PlayAllParticleSystems(launchBurstRoot.gameObject, muteVfxAudio);

        if (trailRoot != null)
            FreeSlashVfxUtility.PlayAllParticleSystems(trailRoot.gameObject, muteVfxAudio);
    }

    public void SetVfxActive(bool active)
    {
        ResolveRoots();

        if (trailRoot != null)
            trailRoot.gameObject.SetActive(active);

        if (launchBurstRoot != null)
            launchBurstRoot.gameObject.SetActive(active);
    }

    public static Transform FindSlashHead(Transform trail)
    {
        if (trail == null)
            return null;

        Transform flying = trail.Find("Flying 2");
        if (flying != null)
            return flying;

        foreach (Transform child in trail.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == "Flying 2")
                return child;
        }

        return null;
    }

    void ResolveRoots()
    {
        if (trailRoot == null)
        {
            Transform visuals = transform.Find("Visuals");
            if (visuals != null)
                trailRoot = visuals.Find(DefaultTrailChildName);
        }

        if (launchBurstRoot == null)
        {
            Transform visuals = transform.Find("Visuals");
            if (visuals != null)
                launchBurstRoot = visuals.Find(DefaultLaunchBurstChildName);
        }
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        ResolveRoots();
    }
#endif
}
