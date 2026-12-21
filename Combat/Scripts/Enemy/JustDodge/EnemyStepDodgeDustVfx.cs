using UnityEngine;

/// <summary>
/// ステップ回避の踏み切り位置に出す砂ぼこりリング。
///
/// メッシュ（Blender 製の平たいリング）を「広がりながら薄くなる」だけの単純な演出で動かす。
/// パーティクルは任意。<see cref="EnemyStepDodge"/> から Instantiate 後に <see cref="Play"/> が呼ばれるが、
/// 単体で置いても OnEnable で再生するのでシーンに直接置いて見た目を詰められる。
/// </summary>
[DisallowMultipleComponent]
public class EnemyStepDodgeDustVfx : MonoBehaviour
{
    [Header("リング")]
    [Tooltip("拡大・フェードさせるリングの Transform。未設定なら自分自身。")]
    [SerializeField] Transform ringRoot;
    [Tooltip("色を薄くする対象。未設定なら子から自動収集。")]
    [SerializeField] Renderer[] ringRenderers;

    [Header("タイミング")]
    [SerializeField, Min(0.05f)] float durationSeconds = 0.45f;
    [Tooltip("再生開始を遅らせる秒数。足が地面を蹴ってから出したいとき用。")]
    [SerializeField, Min(0f)] float startDelaySeconds;

    [Header("広がり")]
    [SerializeField, Min(0.01f)] float startScale = 0.35f;
    [SerializeField, Min(0.01f)] float endScale = 1.9f;
    [Tooltip("0→1 の時間に対する広がり方。立ち上がりを速くすると「パッ」と散る。")]
    [SerializeField] AnimationCurve scaleCurve = new AnimationCurve(
        new Keyframe(0f, 0f, 3.2f, 3.2f),
        new Keyframe(1f, 1f, 0f, 0f));

    [Header("フェード")]
    [SerializeField, Range(0f, 1f)] float startAlpha = 0.85f;
    [SerializeField] AnimationCurve alphaCurve = new AnimationCurve(
        new Keyframe(0f, 1f),
        new Keyframe(0.25f, 0.9f),
        new Keyframe(1f, 0f));
    [Tooltip("URP Lit / Unlit は _BaseColor。旧シェーダーなら _Color。")]
    [SerializeField] string colorPropertyName = "_BaseColor";

    [Header("向き")]
    [Tooltip("ON: ステップ方向へ少し倒して、進行方向に流れているように見せる。")]
    [SerializeField] bool tiltTowardStepDirection = true;
    [SerializeField, Range(0f, 45f)] float tiltDegrees = 12f;

    [Header("任意")]
    [Tooltip("同時に鳴らすパーティクル。未設定なら無視。")]
    [SerializeField] ParticleSystem[] particles;

    MaterialPropertyBlock _block;
    int _colorPropertyId;
    float _elapsed;
    bool _playing;
    Color[] _baseColors;

    void Awake()
    {
        if (ringRoot == null)
            ringRoot = transform;

        if (ringRenderers == null || ringRenderers.Length == 0)
            ringRenderers = GetComponentsInChildren<Renderer>(true);

        _colorPropertyId = Shader.PropertyToID(
            string.IsNullOrEmpty(colorPropertyName) ? "_BaseColor" : colorPropertyName);
        _block = new MaterialPropertyBlock();
        CacheBaseColors();
    }

    void CacheBaseColors()
    {
        if (ringRenderers == null)
            return;

        _baseColors = new Color[ringRenderers.Length];
        for (int i = 0; i < ringRenderers.Length; i++)
        {
            Renderer r = ringRenderers[i];
            if (r == null || r.sharedMaterial == null)
            {
                _baseColors[i] = Color.white;
                continue;
            }

            _baseColors[i] = r.sharedMaterial.HasProperty(_colorPropertyId)
                ? r.sharedMaterial.GetColor(_colorPropertyId)
                : Color.white;
        }
    }

    void OnEnable() => Play(transform.forward);

    /// <summary>踏み切り方向を渡して再生する。</summary>
    public void Play(Vector3 stepWorldDirection)
    {
        _elapsed = -Mathf.Max(0f, startDelaySeconds);
        _playing = true;

        if (tiltTowardStepDirection)
        {
            Vector3 flat = stepWorldDirection;
            flat.y = 0f;
            if (flat.sqrMagnitude > 1e-6f)
            {
                // リングは XZ 平面に寝ている前提。進行方向側へ少しだけ起こす。
                Quaternion yaw = Quaternion.LookRotation(flat.normalized, Vector3.up);
                transform.rotation = yaw * Quaternion.Euler(-tiltDegrees, 0f, 0f);
            }
        }

        ApplyFrame(0f);

        if (particles == null)
            return;

        for (int i = 0; i < particles.Length; i++)
        {
            if (particles[i] == null)
                continue;
            particles[i].Clear(true);
            particles[i].Play(true);
        }
    }

    void Update()
    {
        if (!_playing)
            return;

        _elapsed += Time.deltaTime;
        if (_elapsed < 0f)
            return;

        float t = Mathf.Clamp01(_elapsed / Mathf.Max(0.05f, durationSeconds));
        ApplyFrame(t);

        if (t >= 1f)
            _playing = false;
    }

    void ApplyFrame(float t01)
    {
        if (ringRoot != null)
        {
            float s = Mathf.LerpUnclamped(startScale, endScale, scaleCurve.Evaluate(t01));
            ringRoot.localScale = new Vector3(s, s, s);
        }

        if (ringRenderers == null || _block == null)
            return;

        float alpha = Mathf.Clamp01(startAlpha * alphaCurve.Evaluate(t01));
        for (int i = 0; i < ringRenderers.Length; i++)
        {
            Renderer r = ringRenderers[i];
            if (r == null)
                continue;

            Color baseColor = _baseColors != null && i < _baseColors.Length ? _baseColors[i] : Color.white;
            baseColor.a = alpha;

            r.GetPropertyBlock(_block);
            _block.SetColor(_colorPropertyId, baseColor);
            r.SetPropertyBlock(_block);
        }
    }
}
