using System.Collections;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// Grassland 向けの環境演出（フォグ・カメラ背景）。
    /// 壁メッシュやマテリアルは変更しない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonGrasslandEnvironment : MonoBehaviour
    {
        [SerializeField] DungeonRunController runController;
        [SerializeField] Camera targetCamera;
        [SerializeField] string[] enabledProfileIds = { "grassland_dungeon" };

        [Header("Fog")]
        [SerializeField] bool enableFog = true;
        [SerializeField] Color fogColor = new Color(0.04f, 0.07f, 0.05f, 1f);
        [SerializeField] FogMode fogMode = FogMode.Linear;
        [SerializeField, Min(0f)] float fogStart = 3f;
        [SerializeField, Min(0f)] float fogEnd = 16f;
        [SerializeField, Range(0f, 0.15f)] float fogDensity = 0.028f;

        [Header("Camera")]
        [SerializeField] Color cameraBackgroundColor = new Color(0.04f, 0.07f, 0.05f, 1f);

        bool _environmentApplied;
        bool _savedFog;
        Color _savedFogColor;
        FogMode _savedFogMode;
        float _savedFogDensity;
        float _savedFogStart;
        float _savedFogEnd;
        Color _savedCameraBackground;
        Coroutine _waitForDungeonRoutine;

        void Awake()
        {
            if (runController == null)
                runController = this.GetComponentOrNull<DungeonRunController>()
                    ?? DungeonRunController.FindActive();

            if (targetCamera == null)
                targetCamera = Camera.main;
        }

        void OnEnable()
        {
            DungeonRunController.LayoutChanged += RefreshEnvironment;
            RefreshEnvironment();
            _waitForDungeonRoutine = StartCoroutine(CoWaitForDungeonReady());
        }

        void OnDisable()
        {
            DungeonRunController.LayoutChanged -= RefreshEnvironment;

            if (_waitForDungeonRoutine != null)
            {
                StopCoroutine(_waitForDungeonRoutine);
                _waitForDungeonRoutine = null;
            }

            ClearEnvironment();
        }

        void LateUpdate()
        {
            if (!_environmentApplied || !enableFog)
                return;

            ApplyFogSettings();
        }

        IEnumerator CoWaitForDungeonReady()
        {
            while (runController != null && runController.IsBootstrapPending)
                yield return null;

            RefreshEnvironment();
            _waitForDungeonRoutine = null;
        }

        [ContextMenu("Refresh Grassland Environment")]
        public void RefreshEnvironment()
        {
            if (runController == null)
                return;

            if (!runController.TryGetActiveLayerProfile(out DungeonLayerProfile profile)
                || !IsProfileEnabled(profile))
            {
                ClearEnvironment();
                return;
            }

            ApplyEnvironment();
        }

        void ApplyEnvironment()
        {
            if (enableFog && !_environmentApplied)
            {
                _savedFog = RenderSettings.fog;
                _savedFogColor = RenderSettings.fogColor;
                _savedFogMode = RenderSettings.fogMode;
                _savedFogDensity = RenderSettings.fogDensity;
                _savedFogStart = RenderSettings.fogStartDistance;
                _savedFogEnd = RenderSettings.fogEndDistance;
            }

            if (enableFog)
                ApplyFogSettings();

            if (targetCamera != null)
            {
                if (!_environmentApplied)
                    _savedCameraBackground = targetCamera.backgroundColor;

                targetCamera.backgroundColor = cameraBackgroundColor;
            }

            _environmentApplied = true;
        }

        void ApplyFogSettings()
        {
            RenderSettings.fog = true;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogMode = fogMode;

            // ダンジョンの種類ごとの色と距離（2026-11-09。DungeonTheme.overrideLighting）
            var theme = runController != null ? DungeonTheme.ForDepth(runController.CurrentDepth) : null;
            if (theme != null && theme.overrideLighting)
            {
                RenderSettings.fogColor = theme.fogColor;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogStartDistance = theme.fogStart;
                RenderSettings.fogEndDistance = Mathf.Max(theme.fogStart + 0.01f, theme.fogEnd);
                return;
            }

            if (fogMode == FogMode.Linear)
            {
                RenderSettings.fogStartDistance = fogStart;
                RenderSettings.fogEndDistance = Mathf.Max(fogStart + 0.01f, fogEnd);
            }
            else
            {
                RenderSettings.fogDensity = fogDensity;
            }
        }

        void ClearEnvironment()
        {
            if (!_environmentApplied)
                return;

            if (enableFog)
            {
                RenderSettings.fog = _savedFog;
                RenderSettings.fogColor = _savedFogColor;
                RenderSettings.fogMode = _savedFogMode;
                RenderSettings.fogDensity = _savedFogDensity;
                RenderSettings.fogStartDistance = _savedFogStart;
                RenderSettings.fogEndDistance = _savedFogEnd;
            }

            if (targetCamera != null)
                targetCamera.backgroundColor = _savedCameraBackground;

            _environmentApplied = false;
        }

        bool IsProfileEnabled(DungeonLayerProfile profile)
        {
            if (enabledProfileIds == null || enabledProfileIds.Length == 0)
                return true;

            string profileId = profile.profileId;
            if (string.IsNullOrWhiteSpace(profileId))
                return false;

            for (int i = 0; i < enabledProfileIds.Length; i++)
            {
                string enabledId = enabledProfileIds[i];
                if (!string.IsNullOrWhiteSpace(enabledId)
                    && string.Equals(enabledId.Trim(), profileId, System.StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
