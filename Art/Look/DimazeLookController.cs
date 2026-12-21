using UnityEngine;

namespace Dimaze.Look
{
    /// <summary>
    /// ルックの共有パラメータを Shader.SetGlobal* で全シェーダーへ配信する。
    /// 各シーンに1個だけ置く。以降追加するシェーダーも同じグローバル値を読めば自動的に馴染む。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("DIMAZE/Look Controller")]
    public class DimazeLookController : MonoBehaviour
    {
        static readonly int IdColorNear = Shader.PropertyToID("_DZFog_ColorNear");
        static readonly int IdColorFar = Shader.PropertyToID("_DZFog_ColorFar");
        static readonly int IdColorSun = Shader.PropertyToID("_DZFog_ColorSun");
        static readonly int IdSunDir = Shader.PropertyToID("_DZFog_SunDir");
        static readonly int IdParams = Shader.PropertyToID("_DZFog_Params");
        static readonly int IdParams2 = Shader.PropertyToID("_DZFog_Params2");

        /// <summary>
        /// 層の性質「霧」（2026-11-14 DungeonGen.FloorTraits）。Play 中に true の間、高さ霧を白っぽく濃くして、高さに関係なく掛ける。
        /// RenderSettings.fog はこのゲームの霧（全画面の DIMAZE Height Fog）には効かないので、ここで値を差し替える。
        /// </summary>
        public static bool TraitFog;
        public static float TraitFogDensity = 0.12f, TraitFogStart = 1.2f, TraitFogFalloff = 0.03f;
        public static Color TraitFogNear = new Color(0.22f, 0.23f, 0.27f, 1f), TraitFogFar = new Color(0.16f, 0.17f, 0.21f, 1f);

        [SerializeField] DimazeLookProfile profile;
        [SerializeField] Light sunLight;
        [Range(0f, 1f)][SerializeField] float fogWeight = 1f;

        public DimazeLookProfile Profile
        {
            get { return profile; }
            set { profile = value; _sceneLightingAppliedFor = null; Apply(); }
        }

        /// <summary>演出用の一時的なフォグ減衰 (0で無効化)。</summary>
        public float FogWeight
        {
            get { return fogWeight; }
            set { fogWeight = Mathf.Clamp01(value); }
        }

        void OnEnable() { _sceneLightingAppliedFor = null; Apply(); }
        void OnValidate() { _sceneLightingAppliedFor = null; Apply(); }
        void LateUpdate()
        {
            Apply();
            if (Application.isPlaying) ApplyRuntime();
        }

        void OnDisable()
        {
            if (!Application.isPlaying) return;
            DungeonGen.DungeonTorchFlicker.GlobalIntensityScale = 1f;
            DungeonGen.DungeonTorchFlicker.GlobalRangeScale = 1f;
            if (_playerLight != null) Destroy(_playerLight.gameObject);
            _playerLight = null;
            _sceneLightingAppliedFor = null;
        }

        // ---- Play 中だけ: 環境光・月明かり・松明・プレイヤーの明かり（2026-10-12 追加）

        DimazeLookProfile _sceneLightingAppliedFor;
        int _sceneLightingAppliedScene;
        Light _playerLight;
        Transform _player;
        float _nextPlayerSearch;

        void ApplyRuntime()
        {
            if (profile == null) return;

            DungeonGen.DungeonTorchFlicker.GlobalIntensityScale = profile.torchIntensityScale;
            DungeonGen.DungeonTorchFlicker.GlobalRangeScale = profile.torchRangeScale;

            // 環境光は「アクティブなシーン」の設定が使われるので、アクティブが切り替わったら掛け直す
            int activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (_sceneLightingAppliedFor != profile || _sceneLightingAppliedScene != activeScene)
            {
                _sceneLightingAppliedFor = profile;
                _sceneLightingAppliedScene = activeScene;
                if (profile.overrideAmbient)
                {
                    RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                    RenderSettings.ambientSkyColor = profile.ambientSky;
                    RenderSettings.ambientEquatorColor = profile.ambientEquator;
                    RenderSettings.ambientGroundColor = profile.ambientGround;
                }
                if (profile.overrideMainLight)
                {
                    Light main = sunLight != null ? sunLight : RenderSettings.sun;
                    if (main != null)
                    {
                        main.color = profile.mainLightColor;
                        main.intensity = profile.mainLightIntensity;
                        main.transform.rotation = Quaternion.Euler(profile.mainLightEuler);
                    }
                }
            }

            UpdatePlayerLight();
        }

        void UpdatePlayerLight()
        {
            if (!profile.playerLight)
            {
                if (_playerLight != null) Destroy(_playerLight.gameObject);
                _playerLight = null;
                return;
            }

            if (_player == null && Time.unscaledTime >= _nextPlayerSearch)
            {
                _nextPlayerSearch = Time.unscaledTime + 0.5f;
                GameObject go = GameObject.FindWithTag("Player");
                if (go != null) _player = go.transform;
            }
            if (_player == null) return;

            if (_playerLight == null || _playerLight.transform.parent != _player)
            {
                if (_playerLight != null) Destroy(_playerLight.gameObject);
                var lightGo = new GameObject("DimazePlayerLightPool");
                lightGo.transform.SetParent(_player, false);
                _playerLight = lightGo.AddComponent<Light>();
                _playerLight.type = LightType.Point;
            }

            _playerLight.transform.localPosition = profile.playerLightOffset;
            _playerLight.color = profile.playerLightColor;
            _playerLight.intensity = profile.playerLightIntensity;
            _playerLight.range = profile.playerLightRange;
            var shadows = profile.playerLightShadows ? LightShadows.Soft : LightShadows.None;
            if (_playerLight.shadows != shadows) { _playerLight.shadows = shadows; _playerLight.shadowStrength = 0.65f; }
        }

        void Apply()
        {
            if (profile == null) return;

            Vector3 sunDir = sunLight != null
                ? sunLight.transform.forward
                : (RenderSettings.sun != null ? RenderSettings.sun.transform.forward : Vector3.down);

            bool trait = TraitFog && Application.isPlaying;
            Shader.SetGlobalColor(IdColorNear, trait ? TraitFogNear : profile.fogColorNear);
            Shader.SetGlobalColor(IdColorFar, trait ? TraitFogFar : profile.fogColorFar);
            Shader.SetGlobalColor(IdColorSun, profile.fogColorSun);
            Shader.SetGlobalVector(IdSunDir, new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));

            Shader.SetGlobalVector(IdParams, new Vector4(
                (trait ? TraitFogDensity : profile.density) * fogWeight,
                profile.baseHeight,
                trait ? TraitFogFalloff : profile.heightFalloff,
                trait ? TraitFogStart : profile.startDistance));

            Shader.SetGlobalVector(IdParams2, new Vector4(
                profile.maxDistance,
                profile.skyAmount,
                profile.sunIntensity,
                profile.sunExponent));
        }
    }
}
