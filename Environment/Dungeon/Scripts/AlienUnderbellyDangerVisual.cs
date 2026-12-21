using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 床下 AlienWrithingCube を BGM 脅威度（層危険度＋近接敵）と同期させる。
    /// 激しいときはうねり・発光が強く出る。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AlienUnderbellyDangerVisual : MonoBehaviour
    {
        const string CubeName = "AlienWrithingCube";

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int DeepColorId = Shader.PropertyToID("_DeepColor");
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int EmissionStrengthId = Shader.PropertyToID("_EmissionStrength");
        static readonly int WobbleSpeedId = Shader.PropertyToID("_WobbleSpeed");
        static readonly int WobbleAmountId = Shader.PropertyToID("_WobbleAmount");
        static readonly int WobbleSecondaryId = Shader.PropertyToID("_WobbleSecondary");

        [SerializeField] Renderer targetRenderer;
        [Tooltip("うねりだけ BGM より強調する指数（2=激しいときかなり暴れる）。")]
        [SerializeField, Min(1f)] float wobbleIntensityPower = 2.35f;

        MaterialPropertyBlock _block;

        void Awake()
        {
            ResolveRenderer();
            ApplyVisual(ResolveBgmShapedIntensity());
        }

        void Update()
        {
            if (targetRenderer == null)
                ResolveRenderer();

            ApplyVisual(ResolveBgmShapedIntensity());
        }

        void ResolveRenderer()
        {
            if (targetRenderer != null)
                return;

            Transform cube = transform.Find(CubeName);
            if (cube != null)
                targetRenderer = cube.GetComponentInChildren<Renderer>(true);
        }

        static float ResolveBgmShapedIntensity()
        {
            GameBgmController bgm = GameBgmController.Instance;
            return bgm != null ? bgm.DungeonArrangementShaped01 : 0f;
        }

        void ApplyVisual(float shaped)
        {
            if (targetRenderer == null)
                return;

            float t = Mathf.Clamp01(shaped);
            float wobbleT = Mathf.Pow(t, wobbleIntensityPower);

            _block ??= new MaterialPropertyBlock();
            targetRenderer.GetPropertyBlock(_block);

            _block.SetColor(BaseColorId, Color.Lerp(
                new Color(0.18f, 0.55f, 0.22f, 1f),
                new Color(0.62f, 0.14f, 0.1f, 1f),
                t));
            _block.SetColor(DeepColorId, Color.Lerp(
                new Color(0.02f, 0.08f, 0.05f, 1f),
                new Color(0.12f, 0.01f, 0.04f, 1f),
                t));
            _block.SetColor(RimColorId, Color.Lerp(
                new Color(0.55f, 1.4f, 0.75f, 1f),
                new Color(1.35f, 0.45f, 0.35f, 1f),
                t));
            _block.SetFloat(EmissionStrengthId, Mathf.Lerp(0.3f, 1.5f, t));
            _block.SetFloat(WobbleSpeedId, Mathf.Lerp(0.85f, 7.2f, wobbleT));
            _block.SetFloat(WobbleAmountId, Mathf.Lerp(0.04f, 0.42f, wobbleT));
            _block.SetFloat(WobbleSecondaryId, Mathf.Lerp(0.35f, 0.92f, wobbleT));

            targetRenderer.SetPropertyBlock(_block);
        }
    }
}
