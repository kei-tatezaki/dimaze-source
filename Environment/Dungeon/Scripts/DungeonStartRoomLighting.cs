using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// Start（開始）部屋だけを明るく照らす。
    /// ダンジョン全体は暗く、開始部屋が「安全な明かり」に見えるようにするための演出。
    /// 生成のたびに古いライトを捨てて置き直す。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonStartRoomLighting : MonoBehaviour
    {
        [SerializeField] DungeonRunController runController;

        [Header("有効化")]
        [Tooltip("OFF にすると開始部屋のライトを一切置かない。")]
        [SerializeField] bool enableStartRoomLight = true;

        [Header("メインライト")]
        [Tooltip("部屋の中央に置く主光源の明るさ。")]
        [SerializeField, Min(0f)] float mainIntensity = 14f;

        [Tooltip("主光源の色。暖色にすると『焚き火のある安全地帯』に見える。")]
        [SerializeField] Color mainColor = new Color(1f, 0.86f, 0.66f, 1f);

        [Tooltip("主光源の床からの高さ(m)。")]
        [SerializeField, Min(0.1f)] float mainHeight = 3.2f;

        [Tooltip("主光源の届く距離(m)。0 なら部屋サイズから自動。")]
        [SerializeField, Min(0f)] float mainRange = 0f;

        [Tooltip("部屋サイズから range を出すときの倍率。")]
        [SerializeField, Min(0.1f)] float rangeFromRoomScale = 0.85f;

        [Tooltip("主光源に影を落とさせる。重いので既定は OFF。")]
        [SerializeField] bool mainShadows = true;

        [Header("補助ライト")]
        [Tooltip("四隅寄りに置く補助ライトの数(0〜4)。部屋の奥まで光を回す。")]
        [SerializeField, Range(0, 4)] int fillLightCount = 3;

        [Tooltip("補助ライトの明るさ(主光源に対する割合)。")]
        [SerializeField, Range(0f, 1f)] float fillIntensityRatio = 0.4f;

        [Tooltip("補助ライトの高さ(m)。")]
        [SerializeField, Min(0.1f)] float fillHeight = 2.4f;

        [Tooltip("補助ライトを部屋の中心からどれだけ外へ寄せるか(0=中央, 1=壁際)。")]
        [SerializeField, Range(0f, 1f)] float fillSpread = 0.55f;

        [Header("出口へのにじみ")]
        [Tooltip("開始部屋の明かりを部屋の外までどれだけ届かせるか(m)。" +
                 "0 だと部屋の境界でぷつりと切れて不自然になる。")]
        [SerializeField, Min(0f)] float spillDistance = 3f;

        readonly List<Light> _lights = new List<Light>();
        Transform _root;
        Coroutine _waitRoutine;

        void Awake()
        {
            if (runController == null)
                runController = this.GetComponentOrNull<DungeonRunController>()
                    ?? DungeonRunController.FindActive();
        }

        void OnEnable()
        {
            DungeonRunController.LayoutChanged += Rebuild;
            Rebuild();
            _waitRoutine = StartCoroutine(CoWaitForDungeonReady());
        }

        void OnDisable()
        {
            DungeonRunController.LayoutChanged -= Rebuild;

            if (_waitRoutine != null)
            {
                StopCoroutine(_waitRoutine);
                _waitRoutine = null;
            }

            ClearLights();
        }

        IEnumerator CoWaitForDungeonReady()
        {
            while (runController != null && runController.IsBootstrapPending)
                yield return null;

            // 生成直後は床メッシュの bounds がまだ確定していないことがあるので 1 フレーム待つ。
            yield return null;
            Rebuild();
            _waitRoutine = null;
        }

        [ContextMenu("Rebuild Start Room Lighting")]
        public void Rebuild()
        {
            ClearLights();

            if (!enableStartRoomLight || !isActiveAndEnabled)
                return;

            if (runController == null)
                runController = DungeonRunController.FindActive();

            if (runController == null)
                return;

            if (!runController.TryGetActiveLayerModules(out IReadOnlyList<DungeonModule> modules)
                || modules == null)
                return;

            DungeonModule start = FindStartModule(modules);
            if (start == null)
                return;

            Bounds bounds = start.WorldBoundsForOverlap();
            EnsureRoot(start.transform);
            BuildLights(bounds);
        }

        static DungeonModule FindStartModule(IReadOnlyList<DungeonModule> modules)
        {
            DungeonModule fallback = null;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                if (module.kind == ModuleKind.Start)
                    return module;

                // Start が無い層（階段から始まる層）では入口階段を開始部屋とみなす。
                if (fallback == null && module.kind == ModuleKind.Stair)
                    fallback = module;
            }

            return fallback;
        }

        void EnsureRoot(Transform startRoom)
        {
            if (_root != null)
            {
                Destroy(_root.gameObject);
                _root = null;
            }

            var go = new GameObject("StartRoomLighting");
            // 部屋の子にしておくと、層の破棄と一緒に消えて置き忘れが出ない。
            go.transform.SetParent(startRoom, false);
            _root = go.transform;
        }

        void BuildLights(Bounds bounds)
        {
            Vector3 center = bounds.center;
            float floorY = bounds.min.y;

            float halfX = Mathf.Max(0.5f, bounds.extents.x);
            float halfZ = Mathf.Max(0.5f, bounds.extents.z);
            float radius = Mathf.Max(halfX, halfZ);

            float range = mainRange > 0f
                ? mainRange
                : radius * 2f * rangeFromRoomScale + spillDistance;

            CreateLight("StartRoom_Main",
                new Vector3(center.x, floorY + mainHeight, center.z),
                mainIntensity, range, mainShadows);

            if (fillLightCount <= 0)
                return;

            float fillIntensity = mainIntensity * fillIntensityRatio;
            float fillRange = range * 0.7f;

            // 中心から見た四隅方向。手前(奥行き方向)から順に使う。
            Vector2[] dirs =
            {
                new Vector2(-1f, -1f),
                new Vector2(1f, 1f),
                new Vector2(1f, -1f),
                new Vector2(-1f, 1f),
            };

            for (int i = 0; i < fillLightCount && i < dirs.Length; i++)
            {
                Vector3 pos = new Vector3(
                    center.x + dirs[i].x * halfX * fillSpread,
                    floorY + fillHeight,
                    center.z + dirs[i].y * halfZ * fillSpread);

                CreateLight($"StartRoom_Fill{i}", pos, fillIntensity, fillRange, false);
            }
        }

        void CreateLight(string lightName, Vector3 worldPos, float intensity, float range, bool shadows)
        {
            var go = new GameObject(lightName);
            go.transform.SetParent(_root, false);
            go.transform.position = worldPos;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = mainColor;
            light.intensity = intensity;
            light.range = range;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;
            light.bounceIntensity = 0f;

            _lights.Add(light);
        }

        void ClearLights()
        {
            _lights.Clear();

            if (_root == null)
                return;

            if (Application.isPlaying)
                Destroy(_root.gameObject);
            else
                DestroyImmediate(_root.gameObject);

            _root = null;
        }
    }
}
