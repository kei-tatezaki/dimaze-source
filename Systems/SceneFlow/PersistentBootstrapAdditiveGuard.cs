using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// PersistentBootstrap を Additive で後から読み込んだとき、
/// 既に開いているコンテンツシーンのアクティブ状態（環境光・ライトマップの適用元）を維持する。
/// </summary>
[DefaultExecutionOrder(-500)]
[DisallowMultipleComponent]
public class PersistentBootstrapAdditiveGuard : MonoBehaviour
{
    void Awake()
    {
        if (SceneManager.sceneCount <= 1)
            return;

        Scene bootstrapScene = gameObject.scene;
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid() || active == bootstrapScene)
            return;

        SceneManager.SetActiveScene(active);
    }
}
