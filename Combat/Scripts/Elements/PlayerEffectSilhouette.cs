using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 見やすさ C（2026-10-12）: 属性の演出が出ている間、エフェクトに隠れたプレイヤーの輪郭を上に描く。
/// <para>
/// 半透明（エフェクト）を描いた後（AfterRenderingTransparents）に、プレイヤーの体（SkinnedMeshRenderer）を
/// 輪郭の材質（DIMAZE/EffectSilhouette: 縁ほど濃いフレネル＋うっすら塗り）でもう一度描く。
/// 深度は「以下なら描く」なので壁の向こうには出ない。エフェクトは深度を書かないので、その上に輪郭が乗る。
/// 壁越しにキャラを見せる定番の作り（URP の Render Objects でキャラを後から描く）と同じ考え方を、
/// レンダラー設定を触らずにこの部品だけで行う（カメラごとにパスを差し込む）。
/// </para>
/// 演出が出ていないときは描かない（<see cref="ElementSlashFx.EffectsActiveUntil"/>、0.3 秒でフェード）。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerEffectSilhouette : MonoBehaviour
{
    sealed class SilhouettePass : ScriptableRenderPass
    {
        public readonly List<Renderer> Renderers = new List<Renderer>();
        public Material Mat;

        sealed class PassData
        {
            public List<Renderer> Renderers;
            public Material Mat;
        }

        public SilhouettePass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (Mat == null || Renderers.Count == 0)
                return;
            UniversalResourceData res = frameData.Get<UniversalResourceData>();
            using (IRasterRenderGraphBuilder b = renderGraph.AddRasterRenderPass<PassData>("Player Effect Silhouette", out PassData d))
            {
                d.Renderers = Renderers;
                d.Mat = Mat;
                b.SetRenderAttachment(res.activeColorTexture, 0, AccessFlags.Write);
                b.SetRenderAttachmentDepth(res.activeDepthTexture, AccessFlags.Read);
                b.AllowPassCulling(false);
                b.SetRenderFunc((PassData data, RasterGraphContext ctx) =>
                {
                    for (int i = 0; i < data.Renderers.Count; i++)
                    {
                        Renderer r = data.Renderers[i];
                        if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                            continue;
                        int n = r.sharedMaterials.Length;
                        for (int s = 0; s < n; s++)
                            ctx.cmd.DrawRenderer(r, data.Mat, s, 0);
                    }
                });
            }
        }
    }

    SilhouettePass _pass;
    Material _mat;
    float _strength;
    float _nextRefresh;
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int FillId = Shader.PropertyToID("_Fill");
    static readonly int StrengthId = Shader.PropertyToID("_Strength");

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
    }

    void OnDestroy()
    {
        if (_mat != null) Destroy(_mat);
    }

    void LateUpdate()
    {
        ElementCatalog cat = ElementCatalog.Instance;
        bool on = cat != null && cat.silhouette && Time.time < ElementSlashFx.EffectsActiveUntil;
        _strength = Mathf.MoveTowards(_strength, on ? 1f : 0f, Time.deltaTime / 0.3f);
        if (_strength <= 0f || cat == null)
            return;

        if (_mat == null)
        {
            Shader sh = cat.silhouetteShader != null ? cat.silhouetteShader : Shader.Find("DIMAZE/EffectSilhouette");
            if (sh == null) return;
            _mat = new Material(sh) { hideFlags = HideFlags.DontSave };
            _pass = new SilhouettePass { Mat = _mat };
        }
        _mat.SetColor(ColorId, cat.silhouetteColor);
        _mat.SetFloat(FillId, cat.silhouetteFill);
        _mat.SetFloat(StrengthId, _strength);

        // 体のメッシュ（装備の付け替えで変わるので、ときどき拾い直す）。武器は入れない
        if (Time.time >= _nextRefresh)
        {
            _nextRefresh = Time.time + 1f;
            _pass.Renderers.Clear();
            foreach (SkinnedMeshRenderer r in transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                _pass.Renderers.Add(r);
        }
    }

    void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
    {
        if (_pass == null || _strength <= 0f || cam != Camera.main)
            return;
        UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
        if (data != null && data.scriptableRenderer != null)
            data.scriptableRenderer.EnqueuePass(_pass);
    }
}
