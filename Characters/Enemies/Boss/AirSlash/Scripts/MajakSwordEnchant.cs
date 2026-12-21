using UnityEngine;

/// <summary>
/// マジャークの魔法剣。右手の剣に加算マテリアルを重ね、柄から切っ先へ魔力を満たしていく。
///
/// 光っている間だけ剣の MeshRenderer にマテリアルを足す ―― 普段は一切コストを払わない。
/// 粒と光は剣の子にしない（骨の非一様スケールが粒の大きさを歪めるため）。
/// ワールドに置いた空の親を、毎フレーム刃の中心へ追従させる。
/// </summary>
[DisallowMultipleComponent]
public sealed class MajakSwordEnchant : MonoBehaviour
{
    [Header("剣")]
    [Tooltip("空なら hand.R の下の MeshRenderer を自動で探す。")]
    [SerializeField] MeshRenderer swordRenderer;

    [Header("マテリアル")]
    [Tooltip("刃の表面に重ねる光 (DIMAZE/FX/MajakSwordEnchant, Inflate 0)。")]
    [SerializeField] Material surfaceMaterial;
    [Tooltip("刃を包む外側の光の殻 (DIMAZE/FX/MajakSwordEnchant)。")]
    [SerializeField] Material shellMaterial;
    [Tooltip("刃から立ち上る火花 (DIMAZE/FX/MajakSoftParticle 加算)。")]
    [SerializeField] Material sparkMaterial;

    [Header("見た目")]
    [SerializeField, ColorUsage(false, true)] Color sparkColor = new(0.35f, 0.85f, 3.2f, 1f);
    [SerializeField, ColorUsage(false, false)] Color lightColor = new(0.35f, 0.65f, 1f, 1f);
    [SerializeField, Min(0f)] float lightIntensity = 7f;
    [SerializeField, Min(0.5f)] float lightRange = 7f;
    [Tooltip("外側の殻をどれだけ膨らませるか（m）。")]
    [SerializeField, Range(0f, 0.4f)] float shellInflate = 0.09f;
    [SerializeField, Range(0f, 2f)] float shellIntensity = 0.55f;
    [SerializeField, Min(0f)] float sparkRate = 110f;

    [Header("時間")]
    [Tooltip("柄から切っ先まで魔力が満ちる秒数。")]
    [SerializeField, Min(0.05f)] float chargeSeconds = 0.6f;
    [SerializeField, Min(0.05f)] float fadeInSeconds = 0.12f;
    [SerializeField, Min(0.05f)] float fadeOutSeconds = 0.4f;

    static readonly int ChargeId = Shader.PropertyToID("_Charge");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int InflateId = Shader.PropertyToID("_Inflate");
    static readonly int AxisId = Shader.PropertyToID("_AxisOS");
    static readonly int AxisRangeId = Shader.PropertyToID("_AxisRange");

    Material[] _baseMaterials;
    bool _applied;
    bool _setup;
    float _level;
    float _target;
    float _charge;
    float _flare;
    MaterialPropertyBlock _mpb;
    Vector3 _axisOS;
    Vector2 _axisRange;
    Vector3 _hiltOS;
    Vector3 _tipOS;
    Transform _fxRoot;
    Light _light;
    ParticleSystem _sparks;

    /// <summary>光り始めてから切っ先まで満ちたか。</summary>
    public bool IsFullyCharged => _target > 0.5f && _charge >= 1f;
    public bool IsLit => _level > 0.01f;
    public float ChargeSeconds => chargeSeconds;
    public MeshRenderer SwordRenderer => swordRenderer;

    /// <summary>刃の切っ先（ワールド）。</summary>
    public Vector3 TipWorld => swordRenderer != null ? swordRenderer.transform.TransformPoint(_tipOS) : transform.position;

    void Awake() => EnsureSetup();

    void OnDisable() => ForceOff();

    void OnDestroy()
    {
        if (_fxRoot != null)
            Destroy(_fxRoot.gameObject);
    }

    /// <summary>剣に魔力を宿す。柄から切っ先へ満ちていく。</summary>
    public void Ignite()
    {
        EnsureSetup();
        if (swordRenderer == null)
            return;

        if (_level < 0.05f)
            _charge = 0f;
        _target = 1f;
        ApplyMaterials(true);
        if (_fxRoot != null)
            _fxRoot.gameObject.SetActive(true);
        if (_sparks != null && !_sparks.isPlaying)
            _sparks.Play(true);
    }

    /// <summary>光を消す（ゆっくり消える）。</summary>
    public void Extinguish()
    {
        _target = 0f;
        if (_sparks != null)
            _sparks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    /// <summary>振った瞬間に一瞬強く光らせる。</summary>
    public void Flare(float amount = 1f) => _flare = Mathf.Max(_flare, amount);

    /// <summary>即座に消す（死亡・中断用）。</summary>
    public void ForceOff()
    {
        _target = 0f;
        _level = 0f;
        _charge = 0f;
        ApplyMaterials(false);
        if (_sparks != null)
            _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (_light != null)
            _light.intensity = 0f;
        if (_fxRoot != null)
            _fxRoot.gameObject.SetActive(false);
    }

    void EnsureSetup()
    {
        if (_setup)
            return;

        if (swordRenderer == null)
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "hand.R")
                    continue;
                swordRenderer = t.GetComponentInChildren<MeshRenderer>(true);
                break;
            }
        }

        if (swordRenderer == null)
            return;

        _setup = true;
        _mpb = new MaterialPropertyBlock();
        _baseMaterials = swordRenderer.sharedMaterials;
        ResolveBladeAxis();
        BuildFx();
        ForceOff();
    }

    /// <summary>
    /// 刃の軸を剣メッシュから求める。一番長い軸を刃とし、原点（握り）から遠い側を切っ先とする。
    /// FBX の軸やスケールが変わっても手で合わせ直さなくて済むように。
    /// </summary>
    void ResolveBladeAxis()
    {
        MeshFilter mf = swordRenderer.GetComponent<MeshFilter>();
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        if (mesh == null)
        {
            _axisOS = Vector3.up;
            _axisRange = new Vector2(0f, 1f);
            return;
        }

        Bounds b = mesh.bounds;
        Vector3 size = b.size;
        Vector3 axis = size.x >= size.y && size.x >= size.z ? Vector3.right
            : size.y >= size.z ? Vector3.up : Vector3.forward;

        float minP = Vector3.Dot(b.min, axis);
        float maxP = Vector3.Dot(b.max, axis);
        // 原点から遠い側が切っ先
        if (Mathf.Abs(minP) > Mathf.Abs(maxP))
        {
            axis = -axis;
            float t = minP;
            minP = -maxP;
            maxP = -t;
        }

        _axisOS = axis;
        _axisRange = new Vector2(minP, maxP);
        Vector3 center = b.center - axis * Vector3.Dot(b.center, axis);
        _hiltOS = center + axis * minP;
        _tipOS = center + axis * maxP;
    }

    void BuildFx()
    {
        var root = new GameObject(name + "_SwordEnchantFx");
        _fxRoot = root.transform;

        var lightGo = new GameObject("Light");
        lightGo.transform.SetParent(_fxRoot, false);
        _light = lightGo.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = lightColor;
        _light.range = lightRange;
        _light.intensity = 0f;
        _light.shadows = LightShadows.None;

        if (sparkMaterial != null)
        {
            _sparks = MajakFx.CreateParticles("Sparks", _fxRoot, sparkMaterial, stretch: true);
            var main = _sparks.main;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.14f);
            main.startColor = sparkColor;
            main.gravityModifier = -0.15f;
            main.maxParticles = 400;

            var emission = _sparks.emission;
            emission.rateOverTime = sparkRate;

            var shape = _sparks.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(0.12f, 1f, 0.12f);

            var noise = _sparks.noise;
            noise.enabled = true;
            noise.strength = 0.9f;
            noise.frequency = 1.4f;

            MajakFx.FadeOverLifetime(_sparks, sparkColor);
            var sizeOverLife = _sparks.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));
        }

        root.SetActive(false);
    }

    void ApplyMaterials(bool on)
    {
        if (swordRenderer == null || _baseMaterials == null)
            return;
        if (on == _applied)
            return;

        _applied = on;
        if (!on)
        {
            swordRenderer.sharedMaterials = _baseMaterials;
            return;
        }

        int extra = (surfaceMaterial != null ? 1 : 0) + (shellMaterial != null ? 1 : 0);
        var mats = new Material[_baseMaterials.Length + extra];
        _baseMaterials.CopyTo(mats, 0);
        int i = _baseMaterials.Length;
        if (surfaceMaterial != null) mats[i++] = surfaceMaterial;
        if (shellMaterial != null) mats[i] = shellMaterial;
        swordRenderer.sharedMaterials = mats;
    }

    void Update()
    {
        if (!_setup)
            return;

        float dt = Time.deltaTime;
        float rate = _target > _level ? 1f / fadeInSeconds : 1f / fadeOutSeconds;
        _level = Mathf.MoveTowards(_level, _target, rate * dt);
        if (_target > 0.5f)
            _charge = Mathf.Min(1.08f, _charge + dt / chargeSeconds);
        _flare = Mathf.MoveTowards(_flare, 0f, dt * 5f);

        if (_level <= 0.001f && _target <= 0f)
        {
            if (_applied)
            {
                ApplyMaterials(false);
                if (_fxRoot != null)
                    _fxRoot.gameObject.SetActive(false);
            }
            return;
        }

        float pulse = 1f + 0.08f * Mathf.Sin(Time.time * 23f) + 0.05f * Mathf.Sin(Time.time * 57f);
        float intensity = _level * pulse * (1f + _flare * 1.6f);
        int baseCount = _baseMaterials.Length;
        int index = baseCount;

        if (surfaceMaterial != null)
            WriteBlock(index++, intensity, 0f);
        if (shellMaterial != null)
            WriteBlock(index, intensity * shellIntensity, shellInflate * (1f + _flare * 0.8f));

        if (_light != null)
            _light.intensity = lightIntensity * intensity * Mathf.Clamp01(_charge);
    }

    void WriteBlock(int materialIndex, float intensity, float inflate)
    {
        swordRenderer.GetPropertyBlock(_mpb, materialIndex);
        _mpb.SetFloat(ChargeId, _charge);
        _mpb.SetFloat(IntensityId, intensity);
        _mpb.SetFloat(InflateId, inflate);
        _mpb.SetVector(AxisId, _axisOS);
        _mpb.SetVector(AxisRangeId, new Vector4(_axisRange.x, _axisRange.y, 0f, 0f));
        swordRenderer.SetPropertyBlock(_mpb, materialIndex);
    }

    void LateUpdate()
    {
        if (!_setup || _fxRoot == null || !_fxRoot.gameObject.activeSelf || swordRenderer == null)
            return;

        Transform s = swordRenderer.transform;
        Vector3 hilt = s.TransformPoint(_hiltOS);
        Vector3 tip = s.TransformPoint(_tipOS);
        Vector3 axis = tip - hilt;
        float len = axis.magnitude;
        if (len < 1e-4f)
            return;

        // 満ちている所までだけ火花を出す
        float filled = Mathf.Clamp01(_charge);
        Vector3 center = hilt + axis * (0.5f * filled + 0.05f);
        _fxRoot.SetPositionAndRotation(center, Quaternion.FromToRotation(Vector3.up, axis / len));

        if (_sparks != null)
        {
            var shape = _sparks.shape;
            shape.scale = new Vector3(0.14f, Mathf.Max(0.05f, len * filled), 0.14f);
        }

        if (_light != null)
            _light.transform.position = hilt + axis * (0.7f * filled);
    }
}
