using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

/// <summary>
/// 同一シーン内でボス部屋へ入る前に満たすべき条件（例: Banja 撃破）を共有保持する。
/// ダンジョンシーンを読み直したときは進捗をリセットする。
/// </summary>
public static class SameSceneDungeonBossAccess
{
    static bool _banjaDefeated;
    static Health _subscribedBanjaHealth;
    static UnityAction _banjaDeathAction;
    static float _lastMissingBanjaLogUnscaled = -999f;

    public static bool BanjaDefeated => _banjaDefeated;

    public static bool HasBanjaDeathListener => _subscribedBanjaHealth != null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnDomainReload() => ResetProgress();

    static SameSceneDungeonBossAccess()
    {
        _banjaDeathAction ??= OnBanjaDeath;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (IsDungeonSceneThatResetsGate(scene))
            ResetProgress();
    }

    static bool IsDungeonSceneThatResetsGate(Scene scene)
    {
        if (!scene.IsValid())
            return false;
        string n = scene.name;
        return n == "DungeonScene";
    }

    public static void ResetProgress()
    {
        if (_subscribedBanjaHealth != null)
        {
            _subscribedBanjaHealth.OnDeath.RemoveListener(_banjaDeathAction);
            _subscribedBanjaHealth = null;
        }

        _banjaDefeated = false;
    }

    static void OnBanjaDeath()
    {
        _banjaDefeated = true;
        if (_subscribedBanjaHealth != null)
        {
            _subscribedBanjaHealth.OnDeath.RemoveListener(_banjaDeathAction);
            _subscribedBanjaHealth = null;
        }
    }

    /// <summary>
    /// Banja の <see cref="Health.OnDeath"/> を一度だけ購読する（ゲートが複数あっても二重登録しない）。
    /// </summary>
    public static void EnsureBanjaDeathListener(Scene scene, Health banjaHealthOverride, string banjaObjectName)
    {
        if (_banjaDefeated)
            return;
        if (!scene.IsValid())
            return;
        _banjaDeathAction ??= OnBanjaDeath;

        Health target = banjaHealthOverride;
        if (target == null)
        {
            if (_subscribedBanjaHealth != null
                && _subscribedBanjaHealth
                && _subscribedBanjaHealth.gameObject.scene == scene)
                return;

            if (_subscribedBanjaHealth != null)
            {
                _subscribedBanjaHealth.OnDeath.RemoveListener(_banjaDeathAction);
                _subscribedBanjaHealth = null;
            }

            target = FindBanjaHealthInScene(scene, banjaObjectName);
            if (target == null)
            {
                if (Time.unscaledTime - _lastMissingBanjaLogUnscaled > 4f)
                {
                    _lastMissingBanjaLogUnscaled = Time.unscaledTime;
                    Debug.LogWarning(
                        $"SameSceneDungeonBossAccess: シーン「{scene.name}」に Health を持つ「{banjaObjectName}」が見つかりません。ボス部屋条件が常に未達のままになる可能性があります。");
                }

                return;
            }
        }
        else
        {
            if (_subscribedBanjaHealth == target)
                return;
            if (_subscribedBanjaHealth != null)
            {
                _subscribedBanjaHealth.OnDeath.RemoveListener(_banjaDeathAction);
                _subscribedBanjaHealth = null;
            }
        }

        _subscribedBanjaHealth = target;
        _subscribedBanjaHealth.OnDeath.AddListener(_banjaDeathAction);
    }

    static Health FindBanjaHealthInScene(Scene scene, string banjaObjectName)
    {
        if (string.IsNullOrEmpty(banjaObjectName))
            return null;

        foreach (Health h in UnityEngine.Object.FindObjectsByType<Health>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (h == null || h.gameObject.scene != scene)
                continue;
            if (GatekeeperNameMatches(h.gameObject.name, banjaObjectName)
                || GatekeeperNameMatches(h.transform.root.name, banjaObjectName))
                return h;
        }

        return null;
    }

    static bool GatekeeperNameMatches(string objectName, string gatekeeperName)
    {
        if (string.IsNullOrEmpty(objectName) || string.IsNullOrEmpty(gatekeeperName))
            return false;
        if (objectName == gatekeeperName)
            return true;
        return objectName.StartsWith(gatekeeperName + " (", StringComparison.Ordinal);
    }
}
