using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 床・壁は環境血デカール、プレイヤーメッシュは返り血デカールのみ受け取る。
/// 敵メッシュは除外。
/// </summary>
public static class BloodDecalSurfaceSetup
{
    static readonly HashSet<int> TaggedSceneHandles = new HashSet<int>();

    public static void EnsureActiveScenesTagged()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded || TaggedSceneHandles.Contains(scene.handle))
                continue;

            TagReceiversInScene(scene);
            TaggedSceneHandles.Add(scene.handle);
        }
    }

    public static void TagReceiversInScene(Scene scene)
    {
        if (!scene.isLoaded)
            return;

        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            GameObject root = roots[i];
            if (root == null)
                continue;

            TagReceiversUnderRoot(root.transform);
        }
    }

    /// <summary>ランタイム生成オブジェクト（ダンジョンモジュール等）向け。シーン読み込み後に追加された Renderer をタグする。</summary>
    public static void TagReceiversUnderRoot(Transform root)
    {
        if (root == null)
            return;

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int r = 0; r < renderers.Length; r++)
            ApplyEnvironmentReceiverMask(renderers[r]);

        Terrain[] terrains = root.GetComponentsInChildren<Terrain>(true);
        for (int t = 0; t < terrains.Length; t++)
        {
            Terrain terrain = terrains[t];
            if (terrain == null)
                continue;

            terrain.renderingLayerMask |= BloodDecalLayers.ReceiveEnvironmentBloodMask;
        }
    }

    public static void TagPlayerReceivers(GameObject playerRoot)
    {
        if (playerRoot == null)
            return;

        Renderer[] renderers = playerRoot.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || renderer is ParticleSystemRenderer)
                continue;

            if (renderer is not SkinnedMeshRenderer)
                continue;

            uint mask = renderer.renderingLayerMask;
            mask &= ~BloodDecalLayers.ReceiveEnvironmentBloodMask;
            mask |= BloodDecalLayers.ReceivePlayerBloodMask;
            renderer.renderingLayerMask = mask;
        }
    }

    static void ApplyEnvironmentReceiverMask(Renderer renderer)
    {
        if (renderer == null || renderer is ParticleSystemRenderer)
            return;

        uint mask = renderer.renderingLayerMask;
        mask &= ~BloodDecalLayers.AllBloodDecalMask;

        if (ShouldReceiveEnvironmentBlood(renderer))
            mask |= BloodDecalLayers.ReceiveEnvironmentBloodMask;

        renderer.renderingLayerMask = mask;
    }

    static bool ShouldReceiveEnvironmentBlood(Renderer renderer)
    {
        if (renderer == null)
            return false;

        Transform root = renderer.transform.root;
        if (root.CompareTag("Enemy"))
            return false;

        if (root.GetComponent<EnemyCombatVitality>() != null)
            return false;

        if (root.CompareTag("Player"))
            return false;

        Health health = root.GetComponent<Health>();
        if (health != null && health.CompareTag("Player"))
            return false;

        if (renderer is SkinnedMeshRenderer)
        {
            if (health != null)
                return false;

            if (root.GetComponent<CharacterController>() != null)
                return false;
        }

        return true;
    }
}
