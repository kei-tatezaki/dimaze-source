using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 頭上バーなど「ワールド空間の UI」を、全画面の高さ霧（PC_Renderer の DIMAZE Height Fog）より後に描く。
///
/// <para>
/// 霧は「Before Rendering Post Processing」で、画面全体に深度から霧を掛ける。
/// ワールド空間の UI は深度を書かないので、<b>バーの後ろにある壁や床の距離ぶん</b>霧が乗り、
/// 遠くの壁を背にした敵ほどバーが青白く濁っていた（赤がくすみ、真鍮の縁がぼやける）。
/// </para>
///
/// <para>
/// そこでメインカメラに重ね描き用（Overlay）のカメラを 1 台積み、UI レイヤーだけをそちらで描く。
/// 重ね描きのカメラは霧の無い PC_Renderer_NoFog を使い、深度はメインのものを引き継ぐ（clearDepth = false）。
/// これで壁の向こうのバーは今までどおり隠れ、見えているバーだけが霧の外に出る。
/// HUD（Main Canvas など）はすべて Screen Space Overlay なので、この仕組みの影響を受けない。
/// </para>
/// </summary>
public static class WorldUiAboveFogCamera
{
    const string OverlayName = "WorldUiAboveFogCamera";
    const string NoFogRendererName = "PC_Renderer_NoFog";

    public static int Layer => LayerMask.NameToLayer("UI");

    static Camera s_base;
    static Camera s_overlay;
    static bool s_unavailable;

    /// <summary>メインカメラに重ね描きカメラを用意する。毎フレーム呼んでよい（用意済みなら何もしない）。</summary>
    public static bool Ensure(Camera baseCamera)
    {
        if (s_unavailable || baseCamera == null)
            return false;

        int layer = Layer;
        if (layer < 0)
        {
            s_unavailable = true;
            return false;
        }

        if (s_base == baseCamera && s_overlay != null)
        {
            SyncProjection(baseCamera, s_overlay);
            return true;
        }

        UniversalAdditionalCameraData baseData = baseCamera.GetUniversalAdditionalCameraData();
        if (baseData == null || baseData.renderType != CameraRenderType.Base)
            return false;

        int rendererIndex = FindRendererIndex(NoFogRendererName);
        if (rendererIndex < 0)
        {
            Debug.LogWarning($"[WorldUiAboveFogCamera] {NoFogRendererName} が見つかりません。頭上バーは霧の下に描かれます。");
            s_unavailable = true;
            return false;
        }

        Transform existing = baseCamera.transform.Find(OverlayName);
        Camera overlay = existing != null ? existing.GetComponent<Camera>() : null;
        if (overlay == null)
        {
            var go = new GameObject(OverlayName);
            go.transform.SetParent(baseCamera.transform, false);
            overlay = go.AddComponent<Camera>();
        }

        overlay.cullingMask = 1 << layer;
        overlay.depth = baseCamera.depth + 1f;
        SyncProjection(baseCamera, overlay);

        UniversalAdditionalCameraData data = overlay.GetUniversalAdditionalCameraData();
        data.renderType = CameraRenderType.Overlay;
        data.SetRenderer(rendererIndex);
        data.renderPostProcessing = false;
        data.renderShadows = false;
        // メインの深度を引き継ぐ（壁の向こうのバーを隠すため）。プロパティは読み取り専用なのでフィールドを書く
        typeof(UniversalAdditionalCameraData)
            .GetField("m_ClearDepth", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(data, false);

        if (!baseData.cameraStack.Contains(overlay))
            baseData.cameraStack.Add(overlay);

        // メインからは UI レイヤーを外す（二重に描かない）
        baseCamera.cullingMask &= ~(1 << layer);

        s_base = baseCamera;
        s_overlay = overlay;
        return true;
    }

    /// <summary>頭上バーのルート以下を UI レイヤーへ移す。</summary>
    public static void MoveToLayer(GameObject root)
    {
        int layer = Layer;
        if (root == null || layer < 0)
            return;

        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = layer;
    }

    static void SyncProjection(Camera from, Camera to)
    {
        to.orthographic = from.orthographic;
        to.fieldOfView = from.fieldOfView;
        to.orthographicSize = from.orthographicSize;
        to.nearClipPlane = from.nearClipPlane;
        to.farClipPlane = from.farClipPlane;
        to.rect = from.rect;
    }

    static int FindRendererIndex(string rendererName)
    {
        var asset = UniversalRenderPipeline.asset;
        if (asset == null)
            return -1;

        // rendererDataList は公開されていないので、名前は ScriptableRenderer の生成元から引けない。
        // UniversalRenderPipelineAsset.m_RendererDataList をリフレクションで読む。
        var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (field?.GetValue(asset) is ScriptableRendererData[] list)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i] != null && list[i].name == rendererName)
                    return i;
            }
        }

        return -1;
    }
}
