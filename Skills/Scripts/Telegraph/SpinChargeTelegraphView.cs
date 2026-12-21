using UnityEngine;

/// <summary>
/// 回転突進スキル共通の床予兆（着地点サークル + 進路レーン）。
/// 敵・プレイヤー双方で同じ見た目を使う。
/// </summary>
[DisallowMultipleComponent]
public sealed class SpinChargeTelegraphView : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [SerializeField] Color telegraphColor = new(1f, 0.12f, 0.08f, 1f);
    [SerializeField, Min(0.1f)] float groundMarkerRadius = 0.55f;
    [SerializeField, Min(0.05f)] float dashPathMarkerWidth = 0.7f;
    [SerializeField, Min(0.1f)] float pulseHz = 7f;
    [SerializeField, Range(0f, 1f)] float groundMarkerAlpha = 0.78f;
    [SerializeField, Range(0f, 1f)] float pathMarkerAlpha = 0.55f;

    GameObject _groundMarker;
    GameObject _pathMarker;
    Material _groundMarkerMat;
    Material _pathMarkerMat;
    bool _visible;
    float _laneWidth = -1f;

    public bool IsVisible => _visible;

    public void Show(Vector3 origin, Vector3 direction, float dashDistance, float laneWidth = -1f)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 1e-6f)
            direction = transform.forward;

        direction.Normalize();
        Vector3 end = origin + direction * Mathf.Max(0.5f, dashDistance);

        _laneWidth = laneWidth;
        EnsurePathMarker(origin, end);
        UpdatePathMarker(origin, end);

        _visible = true;
        ApplyPulse();
    }

    public void Hide()
    {
        _visible = false;
        DestroyGroundMarker();
        DestroyPathMarker();
    }

    void Update()
    {
        if (!_visible)
            return;

        ApplyPulse();
    }

    void OnDisable() => Hide();

    void ApplyPulse()
    {
        float pulse = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(Time.time * pulseHz * Mathf.PI * 2f));
        ApplyMarkerPulse(_groundMarkerMat, groundMarkerAlpha, pulse);
        ApplyMarkerPulse(_pathMarkerMat, pathMarkerAlpha, pulse * 0.85f);
    }

    static void ApplyMarkerPulse(Material mat, float baseAlpha, float pulse)
    {
        if (mat == null)
            return;

        Color c = mat.HasProperty(BaseColorId) ? mat.GetColor(BaseColorId) : mat.color;
        c.a = Mathf.Clamp01(baseAlpha * pulse);
        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, c);
        if (mat.HasProperty(ColorId))
            mat.SetColor(ColorId, c);
    }

    void EnsureGroundMarker(Vector3 world)
    {
        if (_groundMarker == null)
        {
            _groundMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _groundMarker.name = "SpinChargeAimMarker";
            Collider col = _groundMarker.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Renderer renderer = _groundMarker.GetComponent<Renderer>();
            if (renderer != null)
            {
                _groundMarkerMat = CreateDangerMarkerMaterial(groundMarkerAlpha);
                renderer.sharedMaterial = _groundMarkerMat;
            }
        }

        _groundMarker.SetActive(true);
        _groundMarker.transform.position = new Vector3(world.x, originY(world) + 0.04f, world.z);
        _groundMarker.transform.localScale = new Vector3(
            groundMarkerRadius * 2f,
            0.04f,
            groundMarkerRadius * 2f);
    }

    void EnsurePathMarker(Vector3 from, Vector3 to)
    {
        if (_pathMarker == null)
        {
            _pathMarker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _pathMarker.name = "SpinChargePathMarker";
            Collider col = _pathMarker.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Renderer renderer = _pathMarker.GetComponent<Renderer>();
            if (renderer != null)
            {
                _pathMarkerMat = CreateDangerMarkerMaterial(pathMarkerAlpha);
                renderer.sharedMaterial = _pathMarkerMat;
            }
        }

        UpdatePathMarker(from, to);
    }

    void UpdatePathMarker(Vector3 from, Vector3 to)
    {
        if (_pathMarker == null)
            return;

        Vector3 a = from;
        Vector3 b = to;
        float y = originY(from) + 0.035f;
        a.y = y;
        b.y = y;

        Vector3 delta = b - a;
        delta.y = 0f;
        float len = delta.magnitude;
        if (len < 0.05f)
        {
            _pathMarker.SetActive(false);
            return;
        }

        _pathMarker.SetActive(true);
        _pathMarker.transform.position = a + delta * 0.5f;
        _pathMarker.transform.rotation = Quaternion.LookRotation(delta / len, Vector3.up);
        _pathMarker.transform.localScale = new Vector3(
            Mathf.Max(0.08f, _laneWidth > 0f ? _laneWidth : dashPathMarkerWidth),
            0.03f,
            len);
    }

    float originY(Vector3 world) => transform.position.y;

    Material CreateDangerMarkerMaterial(float alpha)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null || shader.name == "Hidden/InternalErrorShader")
            shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || shader.name == "Hidden/InternalErrorShader")
            shader = Shader.Find("Standard");

        Material mat = new Material(shader);
        Color c = telegraphColor;
        c.a = Mathf.Clamp01(alpha);
        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, c);
        if (mat.HasProperty(ColorId))
            mat.SetColor(ColorId, c);
        if (mat.HasProperty(EmissionColorId))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor(EmissionColorId, telegraphColor * 1.6f);
        }

        return mat;
    }

    void DestroyGroundMarker()
    {
        if (_groundMarker != null)
        {
            Destroy(_groundMarker);
            _groundMarker = null;
        }

        if (_groundMarkerMat != null)
        {
            Destroy(_groundMarkerMat);
            _groundMarkerMat = null;
        }
    }

    void DestroyPathMarker()
    {
        if (_pathMarker != null)
        {
            Destroy(_pathMarker);
            _pathMarker = null;
        }

        if (_pathMarkerMat != null)
        {
            Destroy(_pathMarkerMat);
            _pathMarkerMat = null;
        }
    }
}
