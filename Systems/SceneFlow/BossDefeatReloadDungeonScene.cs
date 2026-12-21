using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ボス（このオブジェクトまたは親の <see cref="Health"/>）の死亡時にシーンを再読み込みする。
/// 既定は <see cref="LoadSceneMode.Single"/> で <see cref="bootstrapSceneName"/>（既定 TGS_PersistentBootstrap）からやり直し。
/// Additive のダンジョンだけでは掃き切れない static／Singleton 用に <see cref="reloadEntireGameWithFirstBuildScene"/> を ON にする。
/// </summary>
[DefaultExecutionOrder(-440)]
public class BossDefeatReloadDungeonScene : MonoBehaviour
{
    [SerializeField] Health bossHealth;

    [Tooltip("ON: ブートストラップを Single で再読み込み（Persistent ＋ Additive をまとめてリセット）。OFF のときだけアクティブな Additive を入れ替え。")]
    [SerializeField] bool reloadEntireGameWithFirstBuildScene = true;

    [Tooltip("Single で読み直すシーン名（拡張子なし）。空にすると bootstrapSceneBuildIndex のみ使用。ビルド設定で有効かつ含まれている必要があります。")]
    [SerializeField] string bootstrapSceneName = "TGS_PersistentBootstrap";

    [Tooltip("bootstrapSceneName が空のときのみ使用する Build Settings のシーン番号。")]
    [SerializeField, Min(0)] int bootstrapSceneBuildIndex;

    void Awake()
    {
        if (bossHealth == null)
            bossHealth = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        if (bossHealth != null)
            bossHealth.OnDeath.AddListener(OnBossDefeated);
    }

    void OnDestroy()
    {
        if (bossHealth != null)
            bossHealth.OnDeath.RemoveListener(OnBossDefeated);
    }

    void OnBossDefeated()
    {
        PlayerSpawnUtility.ClearPreferredSpawn();

        if (reloadEntireGameWithFirstBuildScene)
        {
            string byName = bootstrapSceneName != null ? bootstrapSceneName.Trim() : string.Empty;
            if (!string.IsNullOrEmpty(byName))
            {
                // ビルドに入っていないシーン名（TGS 用の起動シーンなど）なら読み直さない。
                // 製品版・体験版では、ボスを倒したら上りゲートが出て拠点へ戻る流れに任せる（2026-11-18）
                if (!Application.CanStreamedLevelBeLoaded(byName))
                {
                    Debug.Log("[BossDefeatReloadDungeonScene] 「" + byName + "」はビルドに無いので全体の読み直しをしません。", this);
                    return;
                }
                SceneFlowCoordinator coord = SceneFlowCoordinator.Instance;
                if (coord != null)
                    coord.RequestFullGameRestartFromSceneName(byName);
                else
                    SceneManager.LoadScene(byName, LoadSceneMode.Single);
                return;
            }

            int idx = bootstrapSceneBuildIndex;
            if (idx < 0 || idx >= SceneManager.sceneCountInBuildSettings)
            {
                Debug.LogError($"BossDefeatReloadDungeonScene: bootstrapSceneBuildIndex が範囲外: {idx}", this);
                return;
            }

            var coordinator = SceneFlowCoordinator.Instance;
            if (coordinator != null)
                coordinator.RequestFullGameRestartFromBuildIndex(idx);
            else
                SceneManager.LoadScene(idx, LoadSceneMode.Single);
            return;
        }

        if (SceneFlowCoordinator.Instance != null)
            SceneFlowCoordinator.Instance.RequestReloadActiveContentScene();
        else
            Debug.LogError("BossDefeatReloadDungeonScene: SceneFlowCoordinator が見つかりません。Persistent に配置するか、上の「全体再読み込み」を ON にしてください。", this);
    }
}
