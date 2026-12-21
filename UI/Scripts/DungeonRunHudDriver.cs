using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Main Canvas ルートに常時 Active で置き、ダンジョン Run 中またはギルド／出撃施設で <see cref="DungeonRunHud"/> パネルを表示する。
/// </summary>
[DisallowMultipleComponent]
public sealed class DungeonRunHudDriver : MonoBehaviour
{
    [SerializeField] string panelObjectName = "DungeonRunHudPanel";

    Transform panelRoot;
    bool lastVisible;
    int sceneHandle = int.MinValue;
    bool sceneIsShop;

    void LateUpdate()
    {
        Transform panel = ResolvePanel();
        if (panel == null)
            return;

        bool wantVisible = ShouldShowMapHud();
        if (wantVisible == lastVisible && panel.gameObject.activeSelf == wantVisible)
            return;

        lastVisible = wantVisible;
        panel.gameObject.SetActive(wantVisible);
    }

    bool ShouldShowMapHud()
    {
        // 毎フレームの scene.name（文字列の確保）と FindFirstObjectByType をやめた（2026-10-17 軽量化）
        Scene active = SceneManager.GetActiveScene();
        if (active.handle != sceneHandle)
        {
            sceneHandle = active.handle;
            sceneIsShop = active.name == GameSessionState.ShopSceneName;
        }
        if (sceneIsShop)
            return true;

        DungeonRunController controller = DungeonRunController.FindActive();
        return controller != null && controller.IsDungeonReady;
    }

    Transform ResolvePanel()
    {
        if (panelRoot != null)
            return panelRoot;

        panelRoot = transform.Find(panelObjectName);
        if (panelRoot == null)
            panelRoot = MainCanvasUtility.FindChild(transform, panelObjectName);

        return panelRoot;
    }
}
