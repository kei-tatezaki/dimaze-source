using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 自己発光プロップを、カメラからの距離に応じて暗くする。
    ///
    /// フォグは「対象の色をフォグ色へ寄せる」処理なので、フォグ色より明るいものは
    /// 密度をいくら上げても消えない（霧の中でもヘッドライトが見えるのと同じ）。
    /// 結果、天井一面の光る氷柱などが部屋の奥まで全部見えてしまう。
    /// ここで発光そのものを距離で落として、遠くのプロップをフォグに沈める。
    ///
    /// マテリアル資産は書き換えず MaterialPropertyBlock で per-renderer に上書きするので、
    /// プレハブや .mat には一切影響しない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonEmissiveDistanceFade : MonoBehaviour
    {
        [Header("有効化")]
        [SerializeField] bool enableFade = true;

        [Header("距離")]
        [Tooltip("これより近いプロップは元の明るさのまま。")]
        [SerializeField, Min(0f)] float fadeStartMeters = 12f;

        [Tooltip("これより遠いプロップは minEmissionScale まで落ちる。" +
                 "フォグがほぼ効いている距離に合わせると、消えたことに気付かれない。")]
        [SerializeField, Min(1f)] float fadeEndMeters = 30f;

        [Tooltip("遠方での発光の残り具合。0 で完全に消灯。" +
                 "少しだけ残すと『奥に何かある』気配だけが伝わる。")]
        [SerializeField, Range(0f, 1f)] float minEmissionScale = 0.06f;

        [Tooltip("落ち方のカーブ。1 で線形、大きくすると手前で粘って奥で一気に落ちる。")]
        [SerializeField, Range(0.25f, 4f)] float falloffPower = 1.6f;

        [Header("対象の選別")]
        [Tooltip("この輝度を超える発光マテリアルだけを対象にする。")]
        [SerializeField, Min(0f)] float minEmissionLuminance = 0.35f;

        [Tooltip("この文字列を名前に含むマテリアルは対象外。" +
                 "進行に関わる光（鍵・松明）まで消すと、今度は道が分からなくなる。")]
        [SerializeField]
        string[] excludeMaterialNameContains = { "Key", "Fire", "Torch", "Flame", "Gate", "Portal" };

        [Header("負荷")]
        [Tooltip("1フレームあたりに更新する対象数。多いほど追従が速く、重い。")]
        [SerializeField, Min(1)] int updatesPerFrame = 24;

        sealed class Target
        {
            public Renderer renderer;
            public int materialIndex;
            public Color baseEmission;
            public float lastScale;
        }

        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        readonly List<Target> _targets = new List<Target>();
        MaterialPropertyBlock _block;
        Camera _camera;
        int _cursor;

        void OnEnable()
        {
            _block = new MaterialPropertyBlock();
            DungeonRunController.LayoutChanged += Rebuild;
            Rebuild();
        }

        void OnDisable()
        {
            DungeonRunController.LayoutChanged -= Rebuild;
            RestoreAll();
            _targets.Clear();
        }

        [ContextMenu("Rebuild Emissive Targets")]
        public void Rebuild()
        {
            RestoreAll();
            _targets.Clear();
            _cursor = 0;

            if (!enableFade || !isActiveAndEnabled)
                return;

            var rc = DungeonRunController.FindActive();
            if (rc == null)
                return;

            if (!rc.TryGetActiveLayerModules(out IReadOnlyList<DungeonModule> modules) || modules == null)
                return;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                // ボス部屋はミニマップ表示のために DungeonModule を持たせただけ。
                // 松明の灯りを距離で落とすと演出の見え方が変わるので、以前どおり対象外にする。
                if (module.kind == ModuleKind.Boss)
                    continue;

                CollectFrom(module.gameObject);
            }
        }

        void CollectFrom(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r is ParticleSystemRenderer)
                    continue;

                Material[] mats = r.sharedMaterials;
                for (int mi = 0; mi < mats.Length; mi++)
                {
                    Material m = mats[mi];
                    if (m == null || !m.HasProperty(EmissionColorId))
                        continue;

                    if (IsExcluded(m.name))
                        continue;

                    Color e = m.GetColor(EmissionColorId);
                    if (Luminance(e) < minEmissionLuminance)
                        continue;

                    _targets.Add(new Target
                    {
                        renderer = r,
                        materialIndex = mi,
                        baseEmission = e,
                        lastScale = -1f,
                    });
                }
            }
        }

        bool IsExcluded(string materialName)
        {
            if (excludeMaterialNameContains == null || string.IsNullOrEmpty(materialName))
                return false;

            for (int i = 0; i < excludeMaterialNameContains.Length; i++)
            {
                string token = excludeMaterialNameContains[i];
                if (!string.IsNullOrWhiteSpace(token)
                    && materialName.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        static float Luminance(Color c) => c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;

        void LateUpdate()
        {
            if (!enableFade || _targets.Count == 0)
                return;

            if (_camera == null)
            {
                _camera = Camera.main;
                if (_camera == null)
                    return;
            }

            Vector3 eye = _camera.transform.position;
            float start = fadeStartMeters;
            float end = Mathf.Max(start + 0.01f, fadeEndMeters);

            int count = Mathf.Min(updatesPerFrame, _targets.Count);
            for (int n = 0; n < count; n++)
            {
                if (_cursor >= _targets.Count)
                    _cursor = 0;

                Target t = _targets[_cursor++];
                if (t.renderer == null)
                    continue;

                float dist = Vector3.Distance(t.renderer.bounds.center, eye);

                // start より近ければ 1、end より遠ければ 0。
                float k = Mathf.InverseLerp(end, start, dist);
                k = Mathf.Pow(Mathf.Clamp01(k), falloffPower);
                float scale = Mathf.Lerp(minEmissionScale, 1f, k);

                // 細かい変化で毎フレーム書き込むと無駄なので、動いた時だけ更新する。
                if (t.lastScale >= 0f && Mathf.Abs(scale - t.lastScale) < 0.01f)
                    continue;

                t.lastScale = scale;

                t.renderer.GetPropertyBlock(_block, t.materialIndex);
                _block.SetColor(EmissionColorId, t.baseEmission * scale);
                t.renderer.SetPropertyBlock(_block, t.materialIndex);
            }
        }

        void RestoreAll()
        {
            if (_block == null)
                return;

            for (int i = 0; i < _targets.Count; i++)
            {
                Target t = _targets[i];
                if (t.renderer == null)
                    continue;

                t.renderer.GetPropertyBlock(_block, t.materialIndex);
                _block.SetColor(EmissionColorId, t.baseEmission);
                t.renderer.SetPropertyBlock(_block, t.materialIndex);
            }
        }

        /// <summary>いま何個を制御しているか。効いているかの確認用。</summary>
        public int TargetCount => _targets.Count;
    }
}
