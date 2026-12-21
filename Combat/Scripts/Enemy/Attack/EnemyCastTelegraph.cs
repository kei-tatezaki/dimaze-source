using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 詠唱・溜め攻撃の予兆表示。EnemyTelegraphedSpinCharge（スライムキノコの突進）と同じ見た目を、
/// 突進以外の攻撃からも使えるように切り出したもの。
///
/// 3点セット:
///   1. 本体色を予兆色へ薄く寄せる＋発光を足す（パルス）
///   2. 着弾/狙点の地面マーカー（赤い円盤）
///   3. 射線マーカー（自分 → 狙点の帯）
///
/// 本体色は「薄く寄せるだけ」に留める。主予兆は地面マーカー側。
/// これは元実装のコメントに従っている（濃く染めると被弾時の点滅と区別できなくなるため）。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyCastTelegraph : MonoBehaviour
{
    [Header("色")]
    [SerializeField] Color telegraphColor = new Color(1f, 0.12f, 0.08f, 1f);
    [SerializeField, Min(0.1f)] float pulseHz = 7f;

    [Header("本体ティント")]
    [Tooltip("空なら子階層の Renderer を自動収集する。")]
    [SerializeField] Renderer[] tintRenderers;
    [SerializeField] bool tintBody = true;

    [Header("地面マーカー")]
    [SerializeField] bool showGroundMarker = true;
    [SerializeField, Min(0.1f)] float groundMarkerRadius = 0.9f;
    [Tooltip("詠唱の進行に合わせてマーカーを広げる。0 で固定サイズ。")]
    [SerializeField, Range(0f, 1f)] float groundMarkerGrowth = 0.55f;

    [Header("射線マーカー")]
    [SerializeField] bool showAimLine = true;
    [SerializeField, Min(0.05f)] float aimLineWidth = 0.45f;
    [SerializeField] float groundYOffset = 0.04f;
    [Tooltip("ON: 地面の高さを『狙っている地点』の高さで取る。宙に浮いた敵（見張り）用。\n"+
        "OFF: 従来どおり自分の足元の高さを地面とみなす。")]
    [SerializeField] bool groundFromAimPoint;

    float _aimGroundY;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    readonly List<Renderer> _tintRenderers = new List<Renderer>();
    readonly List<Color> _baseColors = new List<Color>();
    readonly List<Color> _baseEmissions = new List<Color>();
    readonly List<bool> _hadEmission = new List<bool>();

    GameObject _groundMarker;
    GameObject _aimLine;
    Material _groundMat, _aimMat;
    bool _active;

    public bool IsTelegraphing => _active;
    public Color TelegraphColor { get => telegraphColor; set => telegraphColor = value; }

    void OnDisable() => EndTelegraph();

    /// <summary>予兆開始。元の色を記録する。</summary>
    public void BeginTelegraph()
    {
        if (_active)
            return;
        _active = true;
        CacheTintTargets();
    }

    /// <summary>
    /// 毎フレーム呼ぶ。progress01 は詠唱の進行度、aimWorldPos は狙っている地点。
    /// </summary>
    public void TickTelegraph(float progress01, Vector3 aimWorldPos)
    {
        if (!_active)
            return;

        progress01 = Mathf.Clamp01(progress01);
        _aimGroundY = aimWorldPos.y;
        float pulse = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(Time.time * pulseHz * Mathf.PI * 2f));

        if (tintBody)
            ApplyBodyTint(true, pulse);

        if (showGroundMarker)
        {
            EnsureGroundMarker();
            float radius = groundMarkerRadius * Mathf.Lerp(1f, 1f + groundMarkerGrowth, progress01);
            _groundMarker.transform.position = new Vector3(aimWorldPos.x, GroundY(aimWorldPos), aimWorldPos.z);
            _groundMarker.transform.localScale = new Vector3(radius * 2f, 0.04f, radius * 2f);
            SetMarkerAlpha(_groundMat, Mathf.Lerp(0.45f, 0.85f, pulse));
        }

        if (showAimLine)
            UpdateAimLine(transform.position, aimWorldPos, pulse);
    }

    /// <summary>予兆終了。色を元に戻し、マーカーを消す。</summary>
    public void EndTelegraph()
    {
        if (!_active)
            return;
        _active = false;

        ApplyBodyTint(false, 1f);
        DestroyMarker(ref _groundMarker, ref _groundMat);
        DestroyMarker(ref _aimLine, ref _aimMat);
    }

    /// <summary>
    /// 詠唱を満たしたときの地面マーカー半径（m）。
    ///
    /// <b>着弾の範囲判定はこれに合わせる。</b>
    /// 輪を描いておいて中に判定が無いのは、予兆が無いより悪い ――
    /// プレイヤーはその輪を見てどこへ逃げるかを決めるので、
    /// 輪の外で被弾しても、輪の中にいて無傷でも、どちらも約束破りになる。
    ///
    /// 進行度 1 の値を返す（マーカーは詠唱中に広がるので、放つ瞬間が一番大きい）。
    /// </summary>
    public float ResolveFullGroundMarkerRadius() =>
        showGroundMarker ? groundMarkerRadius * (1f + groundMarkerGrowth) : 0f;

    /// <summary>
    /// 今の輪（いちばん広がった大きさ）を、その場に置き去りにする。弾が落ちるまで地面に残す予兆。
    /// 呼んだ側が消す（弾の着弾・吸収・消滅）。消し忘れても <paramref name="maxLifeSeconds"/> で消える。
    /// 2026-10-03: 1 本ごとに狙い直す一斉射で、次の輪が動き出しても前の槍の落ちる場所が見えるように。
    /// </summary>
    public GameObject LeaveGroundMarker(Vector3 aimWorldPos, float maxLifeSeconds = 3f)
    {
        if (!showGroundMarker)
            return null;
        float radius = ResolveFullGroundMarkerRadius();
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = "CastLandingMarker";
        StripCollider(go);
        float groundY = (groundFromAimPoint ? aimWorldPos.y : transform.position.y) + groundYOffset;
        go.transform.position = new Vector3(aimWorldPos.x, groundY, aimWorldPos.z);
        go.transform.localScale = new Vector3(radius * 2f, 0.04f, radius * 2f);
        var rend = go.GetComponent<Renderer>();
        Material mat = CreateDangerMarkerMaterial(0.8f);
        rend.sharedMaterial = mat;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var pulse = go.AddComponent<LingeringCastMarker>();
        pulse.Init(mat, telegraphColor, pulseHz * 1.6f, maxLifeSeconds);
        return go;
    }


    float GroundY(Vector3 world) => (groundFromAimPoint ? _aimGroundY : transform.position.y) + groundYOffset;

    void CacheTintTargets()
    {
        _tintRenderers.Clear();
        _baseColors.Clear();
        _baseEmissions.Clear();
        _hadEmission.Clear();

        IEnumerable<Renderer> source = (tintRenderers != null && tintRenderers.Length > 0)
            ? tintRenderers
            : GetComponentsInChildren<Renderer>(true);

        foreach (Renderer r in source)
        {
            if (r == null || r is ParticleSystemRenderer)
                continue;

            Material mat = Application.isPlaying ? r.material : r.sharedMaterial;
            if (mat == null)
                continue;

            Color baseCol = Color.white;
            if (mat.HasProperty(BaseColorId)) baseCol = mat.GetColor(BaseColorId);
            else if (mat.HasProperty(ColorId)) baseCol = mat.GetColor(ColorId);

            Color baseEmission = Color.black;
            bool hadEmission = false;
            if (mat.HasProperty(EmissionColorId))
            {
                baseEmission = mat.GetColor(EmissionColorId);
                hadEmission = mat.IsKeywordEnabled("_EMISSION");
            }

            _tintRenderers.Add(r);
            _baseColors.Add(baseCol);
            _baseEmissions.Add(baseEmission);
            _hadEmission.Add(hadEmission);
        }
    }

    void ApplyBodyTint(bool active, float intensity01)
    {
        intensity01 = Mathf.Clamp01(intensity01);

        for (int i = 0; i < _tintRenderers.Count; i++)
        {
            Renderer r = _tintRenderers[i];
            if (r == null)
                continue;

            Material mat = Application.isPlaying ? r.material : r.sharedMaterial;
            if (mat == null)
                continue;

            Color mixed = active
                ? Color.Lerp(_baseColors[i], telegraphColor, 0.18f + 0.22f * intensity01)
                : _baseColors[i];

            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, mixed);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, mixed);

            if (!mat.HasProperty(EmissionColorId))
                continue;

            if (active)
            {
                float add = 0.25f + 0.45f * intensity01;
                mat.EnableKeyword("_EMISSION");
                mat.SetColor(EmissionColorId, _baseEmissions[i] + telegraphColor * add);
            }
            else
            {
                mat.SetColor(EmissionColorId, _baseEmissions[i]);
                if (_hadEmission[i]) mat.EnableKeyword("_EMISSION");
                else mat.DisableKeyword("_EMISSION");
            }
        }
    }

    void EnsureGroundMarker()
    {
        if (_groundMarker != null)
            return;

        _groundMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        _groundMarker.name = "CastAimMarker";
        StripCollider(_groundMarker);

        var rend = _groundMarker.GetComponent<Renderer>();
        _groundMat = CreateDangerMarkerMaterial(0.78f);
        rend.sharedMaterial = _groundMat;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void UpdateAimLine(Vector3 from, Vector3 to, float pulse)
    {
        Vector3 a = from; a.y = GroundY(from);
        Vector3 b = to; b.y = a.y;
        Vector3 delta = b - a; delta.y = 0f;
        float len = delta.magnitude;

        if (len < 0.15f)
        {
            DestroyMarker(ref _aimLine, ref _aimMat);
            return;
        }

        if (_aimLine == null)
        {
            _aimLine = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _aimLine.name = "CastAimLine";
            StripCollider(_aimLine);
            var rend = _aimLine.GetComponent<Renderer>();
            _aimMat = CreateDangerMarkerMaterial(0.5f);
            rend.sharedMaterial = _aimMat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        _aimLine.transform.position = a + delta * 0.5f;
        _aimLine.transform.rotation = Quaternion.LookRotation(delta / len, Vector3.up);
        _aimLine.transform.localScale = new Vector3(aimLineWidth, 0.03f, len);
        SetMarkerAlpha(_aimMat, Mathf.Lerp(0.28f, 0.62f, pulse));
    }

    static void StripCollider(GameObject go)
    {
        Collider col = go.GetComponent<Collider>();
        if (col == null)
            return;
        if (Application.isPlaying) Destroy(col);
        else DestroyImmediate(col);
    }

    Material CreateDangerMarkerMaterial(float alpha)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null || shader.name == "Hidden/InternalErrorShader")
            shader = Shader.Find("Universal Render Pipeline/Lit");

        var mat = new Material(shader);
        // 半透明で描く
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHATEST_ON");

        SetMarkerAlpha(mat, alpha);
        if (mat.HasProperty(EmissionColorId))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor(EmissionColorId, telegraphColor * 1.6f);
        }
        return mat;
    }

    void SetMarkerAlpha(Material mat, float alpha)
    {
        if (mat == null)
            return;
        Color c = telegraphColor;
        c.a = Mathf.Clamp01(alpha);
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, c);
        if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, c);
    }

    void DestroyMarker(ref GameObject marker, ref Material mat)
    {
        if (marker != null)
        {
            if (Application.isPlaying) Destroy(marker);
            else DestroyImmediate(marker);
            marker = null;
        }
        if (mat != null)
        {
            if (Application.isPlaying) Destroy(mat);
            else DestroyImmediate(mat);
            mat = null;
        }
    }
}

/// <summary>
/// 置き去りにした予兆の輪。速めに明滅して、消えるときに材質も片付ける。
/// </summary>
public sealed class LingeringCastMarker : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    Material _mat;
    Color _color;
    float _hz;
    float _dieAt;

    public void Init(Material mat, Color color, float hz, float maxLifeSeconds)
    {
        _mat = mat;
        _color = color;
        _hz = Mathf.Max(0.1f, hz);
        _dieAt = Time.time + Mathf.Max(0.2f, maxLifeSeconds);
    }

    void Update()
    {
        if (Time.time >= _dieAt)
        {
            Destroy(gameObject);
            return;
        }
        if (_mat == null)
            return;
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * _hz * Mathf.PI * 2f);
        Color c = _color;
        c.a = Mathf.Lerp(0.5f, 0.9f, pulse);
        if (_mat.HasProperty(BaseColorId)) _mat.SetColor(BaseColorId, c);
        if (_mat.HasProperty(ColorId)) _mat.SetColor(ColorId, c);
    }

    void OnDestroy()
    {
        if (_mat != null)
            Destroy(_mat);
    }
}
