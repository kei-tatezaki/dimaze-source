using System;
using UnityEngine;

/// <summary>
/// 裂け目の見た目（RogueAI/DimensionalRiftTear シェーダー）を状態に応じて駆動する。
/// マテリアルは複製せず MaterialPropertyBlock で書き換えるため、Prefab 間で共有して問題ない。
/// </summary>
[DisallowMultipleComponent]
public class DimensionalRiftVisual : MonoBehaviour
{
    /// <summary>裂け目の「機嫌」。演出のプリセット切り替えに使う。</summary>
    public enum RiftMood
    {
        /// <summary>遠くにいる。ほぼ閉じてかすかに息をしている。</summary>
        Dormant,

        /// <summary>プレイヤーが近い。開き始め、脈が速くなる＝「何か起こりますよ」。</summary>
        Stirring,

        /// <summary>起動した瞬間の閃光。</summary>
        Awakening,

        /// <summary>戦闘中。全開でざわついている。</summary>
        Raging,

        /// <summary>戦闘クリア後の収束。</summary>
        Collapsing,

        /// <summary>完全に閉じた。</summary>
        Sealed,
    }

    [Serializable]
    public struct MoodPreset
    {
        [Range(0f, 1f)] public float openAmount;
        [Range(0f, 1f)] public float charge;
        [Min(0f)] public float intensity;
        [Min(0f)] public float lightIntensity;
        [Min(0f)] public float lightRange;
        [Tooltip("この状態へ寄っていく速さ（1/秒）。大きいほど瞬間的。")]
        [Min(0.05f)] public float blendSpeed;

        public static MoodPreset Make(
            float open, float charge, float intensity, float lightIntensity, float lightRange, float blend)
        {
            return new MoodPreset
            {
                openAmount = open,
                charge = charge,
                intensity = intensity,
                lightIntensity = lightIntensity,
                lightRange = lightRange,
                blendSpeed = blend,
            };
        }
    }

    [Header("参照（空なら子から自動検索）")]
    [SerializeField] Renderer riftRenderer;
    [SerializeField] Light riftLight;
    [SerializeField] ParticleSystem[] ambientParticles = Array.Empty<ParticleSystem>();

    [Header("向き")]
    [Tooltip("ON なら Y 軸だけカメラへ向く。板ポリの裂け目が横から薄くならない。")]
    [SerializeField] bool billboardAroundY = true;

    [Header("状態プリセット")]
    [SerializeField] MoodPreset dormant = MoodPreset.Make(0.22f, 0.02f, 1.5f, 1.4f, 4.5f, 1.6f);
    [SerializeField] MoodPreset stirring = MoodPreset.Make(0.55f, 0.42f, 2.6f, 4.0f, 7.5f, 2.6f);
    [SerializeField] MoodPreset awakening = MoodPreset.Make(1.0f, 1.0f, 7.5f, 16f, 14f, 14f);
    [SerializeField] MoodPreset raging = MoodPreset.Make(1.0f, 0.72f, 3.6f, 6.5f, 10f, 3.0f);
    [SerializeField] MoodPreset collapsing = MoodPreset.Make(0.0f, 0.25f, 1.2f, 0f, 3f, 1.1f);

    [Header("起動フラッシュ")]
    [Tooltip("Awakening を維持する秒数。過ぎると自動で Raging へ落ちる。")]
    [SerializeField, Min(0f)] float awakenFlashDuration = 0.5f;

    static readonly int OpenAmountId = Shader.PropertyToID("_OpenAmount");
    static readonly int ChargeId = Shader.PropertyToID("_Charge");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");

    MaterialPropertyBlock _block;
    Transform _cameraTransform;

    RiftMood _mood = RiftMood.Dormant;
    float _awakenTimer;

    float _open;
    float _charge;
    float _intensity;
    float _lightIntensity;
    float _lightRange;

    public RiftMood Mood => _mood;

    /// <summary>Collapsing が完全に閉じ切ったら true。</summary>
    public bool IsFullyClosed => _mood == RiftMood.Sealed || (_mood == RiftMood.Collapsing && _open <= 0.01f);

    void Reset()
    {
        riftRenderer = GetComponentInChildren<Renderer>(true);
        riftLight = GetComponentInChildren<Light>(true);
    }

    void Awake()
    {
        if (riftRenderer == null)
            riftRenderer = GetComponentInChildren<Renderer>(true);
        if (riftLight == null)
            riftLight = GetComponentInChildren<Light>(true);
        if (ambientParticles == null || ambientParticles.Length == 0)
            ambientParticles = GetComponentsInChildren<ParticleSystem>(true);

        _block = new MaterialPropertyBlock();

        MoodPreset start = ResolvePreset(RiftMood.Dormant);
        _open = start.openAmount;
        _charge = start.charge;
        _intensity = start.intensity;
        _lightIntensity = start.lightIntensity;
        _lightRange = start.lightRange;
        Apply();
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;

        if (_mood == RiftMood.Awakening)
        {
            _awakenTimer -= dt;
            if (_awakenTimer <= 0f)
                SetMood(RiftMood.Raging);
        }

        MoodPreset target = ResolvePreset(_mood);
        float k = 1f - Mathf.Exp(-target.blendSpeed * dt);

        _open = Mathf.Lerp(_open, target.openAmount, k);
        _charge = Mathf.Lerp(_charge, target.charge, k);
        _intensity = Mathf.Lerp(_intensity, target.intensity, k);
        _lightIntensity = Mathf.Lerp(_lightIntensity, target.lightIntensity, k);
        _lightRange = Mathf.Lerp(_lightRange, target.lightRange, k);

        if (_mood == RiftMood.Collapsing && _open <= 0.005f)
            _mood = RiftMood.Sealed;

        FaceCamera();
        Apply();
    }

    /// <summary>状態を切り替える。同じ状態への再指定は無視される。</summary>
    public void SetMood(RiftMood mood)
    {
        if (_mood == mood)
            return;

        _mood = mood;

        if (mood == RiftMood.Awakening)
            _awakenTimer = awakenFlashDuration;

        bool particlesOn = mood != RiftMood.Sealed && mood != RiftMood.Collapsing;
        for (int i = 0; i < ambientParticles.Length; i++)
        {
            ParticleSystem ps = ambientParticles[i];
            if (ps == null)
                continue;

            if (particlesOn)
            {
                if (!ps.isPlaying)
                    ps.Play(true);
            }
            else
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }

    MoodPreset ResolvePreset(RiftMood mood)
    {
        switch (mood)
        {
            case RiftMood.Stirring: return stirring;
            case RiftMood.Awakening: return awakening;
            case RiftMood.Raging: return raging;
            case RiftMood.Collapsing:
            case RiftMood.Sealed: return collapsing;
            default: return dormant;
        }
    }

    void FaceCamera()
    {
        if (!billboardAroundY || riftRenderer == null)
            return;

        if (_cameraTransform == null)
        {
            Camera cam = Camera.main;
            if (cam == null)
                return;
            _cameraTransform = cam.transform;
        }

        Vector3 toCam = _cameraTransform.position - riftRenderer.transform.position;
        toCam.y = 0f;
        if (toCam.sqrMagnitude < 1e-4f)
            return;

        riftRenderer.transform.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
    }

    void Apply()
    {
        if (riftRenderer != null)
        {
            riftRenderer.GetPropertyBlock(_block);
            _block.SetFloat(OpenAmountId, _open);
            _block.SetFloat(ChargeId, _charge);
            _block.SetFloat(IntensityId, _intensity);
            _block.SetFloat(PulseId, 1f);
            riftRenderer.SetPropertyBlock(_block);

            bool visible = _open > 0.004f;
            if (riftRenderer.enabled != visible)
                riftRenderer.enabled = visible;
        }

        if (riftLight != null)
        {
            riftLight.intensity = _lightIntensity;
            riftLight.range = Mathf.Max(_lightRange, 0.01f);

            bool lightOn = _lightIntensity > 0.01f;
            if (riftLight.enabled != lightOn)
                riftLight.enabled = lightOn;
        }
    }
}
