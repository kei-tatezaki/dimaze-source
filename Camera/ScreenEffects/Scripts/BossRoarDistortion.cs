using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RogueAI.ScreenEffects
{
    /// <summary>
    /// ボスの咆哮に合わせて画面全体をヒートヘイズ状に歪ませる。
    /// シェーダー側のグローバル値 _BossRoarIntensity を 0→1→0 と動かすだけなので、
    /// エフェクト(VFX)側の実装とは完全に独立して動く。
    ///
    /// シーンに置き忘れても実行時に自動生成されるので、基本は何もしなくてよい。
    /// 咆哮は DungeonBossRoomDirector から自動で呼ばれる。手動で出したいときは:
    ///   BossRoarDistortion.Instance.Roar();
    /// </summary>
    [DisallowMultipleComponent]
    public class BossRoarDistortion : MonoBehaviour
    {
        private const string FeatureName = "Boss Roar Heat Haze";
        private static readonly int IntensityId = Shader.PropertyToID("_BossRoarIntensity");

        private static BossRoarDistortion instance;

        public static BossRoarDistortion Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = FindAnyObjectByType<BossRoarDistortion>();
                }

                if (instance == null)
                {
                    var go = new GameObject("ScreenEffects_BossRoar (auto)");
                    instance = go.AddComponent<BossRoarDistortion>();
                }

                return instance;
            }
        }

        [Header("Renderer Feature")]
        [Tooltip("未使用時にフルスクリーンパスごと切るための参照。空なら実行時に名前で自動解決する。")]
        [SerializeField] private ScriptableRendererFeature roarFeature;

        [Header("エンベロープ")]
        [Tooltip("立ち上がり時間（秒）。短いほど衝撃的。")]
        [SerializeField, Range(0.01f, 1f)] private float attack = 0.06f;

        [Tooltip("ピークの持続時間（秒）。\n" +
                 "Majak の咆哮は頭を反らしてから顎が開き切るまで 0.3 秒ほど溜めがあるので、\n" +
                 "0.35 秒だと声を上げ切る前に抜けてしまう。")]
        [SerializeField, Range(0f, 3f)] private float sustain = 0.7f;

        [Tooltip("減衰時間（秒）。")]
        [SerializeField, Range(0.05f, 4f)] private float release = 1.3f;

        [Tooltip("ピーク時の強度。1 でマテリアル設定値そのまま。")]
        [SerializeField, Range(0f, 2f)] private float peakIntensity = 1f;

        [Tooltip("持続中の脈動の速さ（0 で脈動なし）。")]
        [SerializeField, Range(0f, 30f)] private float pulseSpeed = 11f;

        [Tooltip("脈動の深さ。")]
        [SerializeField, Range(0f, 0.6f)] private float pulseDepth = 0.22f;

        [Header("減衰カーブ")]
        [SerializeField]
        private AnimationCurve releaseCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);

        [Header("デバッグ")]
        [Tooltip("再生中にキーを押して歪みを確認する。")]
        [SerializeField] private bool debugTriggerKey = true;
        [SerializeField] private KeyCode debugKey = KeyCode.F9;
        [Tooltip("ログに再生状況を出す。")]
        [SerializeField] private bool logPlayback = false;

        private Coroutine routine;
        private float current;

        public float CurrentIntensity => current;

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }

            instance = this;
            ResolveFeature();
            SetIntensity(0f);
            SetFeatureActive(false);
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }

            SetIntensity(0f);
        }

        private void OnDisable()
        {
            SetIntensity(0f);
            SetFeatureActive(false);
        }

        private void Update()
        {
            if (debugTriggerKey && Debug.isDebugBuild && Input.GetKeyDown(debugKey)) // F9 の試し撃ちはエディタ・開発ビルドだけ（2026-10-12）
            {
                Roar();
            }
        }

        /// <summary>咆哮の歪みを一度再生する。</summary>
        public void Roar()
        {
            Roar(1f);
        }

        /// <summary>強度倍率を指定して再生する（小型個体は弱め、など）。</summary>
        public void Roar(float intensityScale)
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            if (routine != null)
            {
                StopCoroutine(routine);
            }

            float peak = Mathf.Max(0f, peakIntensity * intensityScale);
            routine = StartCoroutine(RoarRoutine(peak));

            if (logPlayback)
            {
                Debug.Log($"[{nameof(BossRoarDistortion)}] Roar peak={peak:0.00}", this);
            }
        }

        /// <summary>Animation Event から直接呼ぶ用。</summary>
        public void OnRoarEvent()
        {
            Roar();
        }

        /// <summary>即座に止める（演出キャンセル、シーン遷移など）。</summary>
        public void StopImmediate()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }

            SetIntensity(0f);
            SetFeatureActive(false);
        }

        private IEnumerator RoarRoutine(float peak)
        {
            SetFeatureActive(true);

            for (float t = 0f; t < attack; t += Time.unscaledDeltaTime)
            {
                float k = attack <= 0f ? 1f : t / attack;
                SetIntensity(Mathf.SmoothStep(0f, peak, k));
                yield return null;
            }

            for (float t = 0f; t < sustain; t += Time.unscaledDeltaTime)
            {
                float pulse = pulseDepth <= 0f ? 0f : Mathf.Sin(t * pulseSpeed) * pulseDepth;
                SetIntensity(peak * (1f - pulseDepth * 0.5f + pulse));
                yield return null;
            }

            for (float t = 0f; t < release; t += Time.unscaledDeltaTime)
            {
                float k = release <= 0f ? 1f : t / release;
                SetIntensity(peak * releaseCurve.Evaluate(k));
                yield return null;
            }

            SetIntensity(0f);
            SetFeatureActive(false);
            routine = null;
        }

        private void SetIntensity(float value)
        {
            current = value;
            Shader.SetGlobalFloat(IntensityId, value);
        }

        private void SetFeatureActive(bool active)
        {
            if (roarFeature == null)
            {
                ResolveFeature();
            }

            if (roarFeature != null)
            {
                roarFeature.SetActive(active);
            }
        }

        /// <summary>
        /// インスペクタで割り当てられていない場合、現在の URP アセットから
        /// 名前で Renderer Feature を探す。
        /// </summary>
        private void ResolveFeature()
        {
            if (roarFeature != null)
            {
                return;
            }

            RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline == null)
            {
                return;
            }

            var field = pipeline.GetType().GetField(
                "m_RendererDataList",
                System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic);

            if (field == null)
            {
                return;
            }

            ScriptableRendererData[] dataList = field.GetValue(pipeline) as ScriptableRendererData[];
            if (dataList == null)
            {
                return;
            }

            foreach (ScriptableRendererData data in dataList)
            {
                if (data == null)
                {
                    continue;
                }

                foreach (ScriptableRendererFeature feature in data.rendererFeatures)
                {
                    if (feature != null && feature.name == FeatureName)
                    {
                        roarFeature = feature;
                        return;
                    }
                }
            }

            Debug.LogWarning(
                $"[{nameof(BossRoarDistortion)}] Renderer Feature '{FeatureName}' が見つかりません。"
                + " URP レンダラーに追加されているか確認してください。",
                this);
        }
    }
}
