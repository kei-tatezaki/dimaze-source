using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 妖怪ウォッチバスターズ風の範囲予兆。
/// 薄い輪郭（攻撃範囲）＋塗りが広がり、完全に重なった瞬間が攻撃タイミング。
/// 形状: 円 / 扇 / 長方形（根棘レーン用）。
/// </summary>
public sealed class EnemyExpandingRangeTelegraph : MonoBehaviour
{
    public enum RectTelegraphFillMode
    {
        NearToFar = 0,
        OutlineOnly = 1,
        FullTintPulse = 2,
    }

    enum TelegraphShape
    {
        Circle,
        Sector,
        Rectangle,
    }

    const int CircleSegments = 64;
    const int SectorArcSegments = 28;
    const float RectFillLiftY = 0.05f;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    LineRenderer _outline;
    Transform _fillRoot;
    MeshFilter _fillFilter;
    MeshRenderer _fillRenderer;
    Mesh _fillMesh;
    Material _outlineMat;
    Material _fillMat;

    /// <summary>最大半径の薄い下地（円のみ）。攻撃範囲を面で見せる担当。</summary>
    Transform _backdropRoot;
    Material _backdropMat;
    float _backdropAlphaScale = 0.4f;

    TelegraphShape _shape;
    float _radius = 1f;
    float _halfAngleDegrees = 180f;
    float _rectLength = 1f;
    float _rectWidth = 1f;
    RectTelegraphFillMode _rectFillMode = RectTelegraphFillMode.NearToFar;
    Color _outlineBaseColor;
    Color _fillBaseColor;
    float _fill01;
    float _groundY;

    public float Fill01 => _fill01;
    public bool IsComplete => _fill01 >= 0.999f;
    public RectTelegraphFillMode RectangleFillMode => _rectFillMode;

    public static EnemyExpandingRangeTelegraph SpawnCircle(
        Vector3 worldCenter,
        float radius,
        Color outlineColor,
        Color fillColor,
        float yOffset = 0.06f)
    {
        var go = new GameObject("ExpandingCircleTelegraph");
        var tel = go.AddComponent<EnemyExpandingRangeTelegraph>();
        tel._shape = TelegraphShape.Circle;
        tel._radius = Mathf.Max(0.05f, radius);
        tel._halfAngleDegrees = 180f;
        tel._groundY = worldCenter.y + yOffset;
        tel.BuildVisuals(outlineColor, fillColor);
        tel.SetWorldCenter(worldCenter);
        tel.SetFill01(0f);
        return tel;
    }

    /// <summary>
    /// 前方扇形。halfAngleDegrees=90 なら前方180°の扇。
    /// </summary>
    public static EnemyExpandingRangeTelegraph SpawnSector(
        Vector3 worldOrigin,
        Vector3 forwardXZ,
        float radius,
        float halfAngleDegrees,
        Color outlineColor,
        Color fillColor,
        float yOffset = 0.06f)
    {
        var go = new GameObject("ExpandingSectorTelegraph");
        var tel = go.AddComponent<EnemyExpandingRangeTelegraph>();
        tel._shape = TelegraphShape.Sector;
        tel._radius = Mathf.Max(0.05f, radius);
        tel._halfAngleDegrees = Mathf.Clamp(halfAngleDegrees, 5f, 180f);
        tel._groundY = worldOrigin.y + yOffset;
        tel.BuildVisuals(outlineColor, fillColor);
        tel.SetWorldPose(worldOrigin, forwardXZ);
        tel.SetFill01(0f);
        return tel;
    }

    /// <summary>
    /// 前方長方形。nearEdgeCenter から forward 方向へ length、横幅 width。
    /// </summary>
    public static EnemyExpandingRangeTelegraph SpawnRectangle(
        Vector3 nearEdgeCenter,
        Vector3 forwardXZ,
        float length,
        float width,
        Color outlineColor,
        Color fillColor,
        RectTelegraphFillMode fillMode = RectTelegraphFillMode.NearToFar,
        float yOffset = 0.06f)
    {
        var go = new GameObject("ExpandingRectangleTelegraph");
        var tel = go.AddComponent<EnemyExpandingRangeTelegraph>();
        tel._shape = TelegraphShape.Rectangle;
        tel._rectLength = Mathf.Max(0.1f, length);
        tel._rectWidth = Mathf.Max(0.1f, width);
        tel._rectFillMode = fillMode;
        tel._groundY = nearEdgeCenter.y + yOffset;
        tel.BuildVisuals(outlineColor, fillColor);
        tel.SetWorldPose(nearEdgeCenter, forwardXZ);
        tel.SetFill01(0f);
        return tel;
    }

    public void SetWorldCenter(Vector3 worldCenter)
    {
        _groundY = worldCenter.y + 0.06f;
        transform.position = new Vector3(worldCenter.x, _groundY, worldCenter.z);
    }

    public void SetWorldPose(Vector3 worldOrigin, Vector3 forwardXZ)
    {
        SetWorldCenter(worldOrigin);
        forwardXZ.y = 0f;
        if (forwardXZ.sqrMagnitude < 1e-6f)
            forwardXZ = Vector3.forward;
        transform.rotation = Quaternion.LookRotation(forwardXZ.normalized, Vector3.up);
    }

    /// <summary>
    /// 長方形の長さを後から変える（長方形のみ）。
    ///
    /// <b>作り直さない。</b>軌道の帯は狙いを追っているあいだ毎フレーム長さが変わるので、
    /// 作り直すと貯まり具合（Fill）が毎フレーム 0 に戻り、帯が点滅しているだけに見える。
    /// </summary>
    public void SetRectangleLength(float length)
    {
        if (_shape != TelegraphShape.Rectangle)
            return;

        float next = Mathf.Max(0.1f, length);
        if (Mathf.Abs(next - _rectLength) < 0.01f)
            return;

        _rectLength = next;
        RebuildOutline();
        SetFill01(_fill01);
    }

    public void SetFill01(float normalized)
    {
        _fill01 = Mathf.Clamp01(normalized);

        switch (_shape)
        {
            case TelegraphShape.Rectangle:
                ApplyRectangleFill(_fill01);
                return;
            case TelegraphShape.Sector:
                if (_fillRoot != null)
                    _fillRoot.gameObject.SetActive(_fill01 > 0.001f);
                RebuildSectorFillMesh(_radius * _fill01);
                return;
            default:
                float fillRadius = _radius * _fill01;
                if (_fillRoot != null)
                    _fillRoot.gameObject.SetActive(_fill01 > 0.001f);
                if (_fillRoot != null)
                {
                    float d = Mathf.Max(0.02f, fillRadius * 2f);
                    _fillRoot.localScale = new Vector3(d, 0.035f, d);
                }
                break;
        }
    }

    /// <summary>
    /// 扇予兆を角度方向に Fill（既定: 右端→左端）。
    /// 半径は最大のまま、塗りが右から左へ広がる。
    /// </summary>
    public void SetSectorAngularFill01(float normalized, bool fromRightEdge = true)
    {
        if (_shape != TelegraphShape.Sector)
        {
            SetFill01(normalized);
            return;
        }

        _fill01 = Mathf.Clamp01(normalized);
        if (_fillRoot != null)
            _fillRoot.gameObject.SetActive(_fill01 > 0.001f);

        RebuildSectorAngularFillMesh(_radius, _fill01, fromRightEdge);
    }

    /// <summary>
    /// 輪と塗りの色を<b>作り直さずに</b>差し替える。
    ///
    /// 作り直すと Fill が 0 に戻る ―― 「だんだん貯まる」予兆で色を切り替えると、
    /// 貯まり具合まで巻き戻って『満ちる寸前だったのに空になった』が起きる。
    /// 溜めの途中で狙いが固まる技（ゴロツキのヘドロ）は必ずこちらを使う。
    /// </summary>
    public void SetColors(Color outlineColor, Color fillColor)
    {
        _outlineBaseColor = outlineColor;
        _fillBaseColor = fillColor;

        if (_outlineMat != null)
            SetMaterialColor(_outlineMat, outlineColor);
        if (_fillMat != null)
            SetMaterialColor(_fillMat, fillColor);
        if (_backdropMat != null)
            SetMaterialColor(_backdropMat, BuildBackdropColor(fillColor));
    }

    /// <summary>
    /// 円の予兆に<b>最大半径の薄い下地</b>を敷く（円のみ）。
    ///
    /// 輪郭の線だけだと「線の内側が範囲」と読むのに一拍かかる。
    /// 下地があると、溜めの最初のフレームから<b>当たる場所が面で見える</b> ――
    /// ウィザード・見張りの地面マーカー（<see cref="EnemyCastTelegraph"/>）と同じ読み方になる。
    ///
    /// 塗り（Fill）はこの下地の上を満たしていくので、
    /// <b>「どこに来るか」は下地、「いつ来るか」は塗り</b>と役割が分かれる。
    /// 片方だけでは足りない ―― 塗りだけだと満ちるまで範囲が分からず、
    /// 下地だけだといつ来るかが分からない。
    /// </summary>
    public void EnableRangeBackdrop(float alphaScale = 0.4f)
    {
        if (_shape != TelegraphShape.Circle || _backdropRoot != null)
            return;

        _backdropAlphaScale = Mathf.Clamp01(alphaScale);

        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = "RangeBackdrop";
        go.transform.SetParent(transform, false);
        Collider col = go.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        _backdropMat = CreateTransparentUnlit(BuildBackdropColor(_fillBaseColor));
        // 塗りより先に描く。同じキューに置くと、薄い下地が塗りを消す順で並ぶ回がある。
        _backdropMat.renderQueue = (int)RenderQueue.Transparent + 5;

        var renderer = go.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.sharedMaterial = _backdropMat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        _backdropRoot = go.transform;
        float d = Mathf.Max(0.02f, _radius * 2f);
        // 塗りより下に置く（Z ファイティングで縞にならないように）。
        _backdropRoot.localPosition = new Vector3(0f, -0.02f, 0f);
        _backdropRoot.localScale = new Vector3(d, 0.02f, d);
    }

    Color BuildBackdropColor(Color from)
    {
        Color c = from;
        c.a = Mathf.Clamp01(from.a * _backdropAlphaScale);
        return c;
    }

    bool _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_fillMesh != null)
            Destroy(_fillMesh);
        if (_outlineMat != null)
            Destroy(_outlineMat);
        if (_fillMat != null)
            Destroy(_fillMat);
        if (_backdropMat != null)
            Destroy(_backdropMat);

        Destroy(gameObject);
    }

    void OnDestroy()
    {
        _disposed = true;
        if (_fillMesh != null)
            Destroy(_fillMesh);
        if (_outlineMat != null)
            Destroy(_outlineMat);
        if (_fillMat != null)
            Destroy(_fillMat);
        if (_backdropMat != null)
            Destroy(_backdropMat);
    }

    void ApplyRectangleFill(float fill01)
    {
        switch (_rectFillMode)
        {
            case RectTelegraphFillMode.NearToFar:
                if (_fillRoot != null)
                    _fillRoot.gameObject.SetActive(fill01 > 0.001f);
                RebuildRectangleFillMesh(_rectLength * fill01);
                ApplyOutlineVisual(fill01, pulse: false, edgeBoost: 0f);
                ApplyFillColorAlpha(Mathf.Lerp(_fillBaseColor.a * 0.35f, _fillBaseColor.a, fill01));
                break;

            case RectTelegraphFillMode.OutlineOnly:
                if (_fillRoot != null)
                    _fillRoot.gameObject.SetActive(false);
                ClearFillMesh();
                ApplyOutlineVisual(fill01, pulse: true, edgeBoost: 0f);
                break;

            case RectTelegraphFillMode.FullTintPulse:
                if (_fillRoot != null)
                    _fillRoot.gameObject.SetActive(true);
                RebuildRectangleFillMesh(_rectLength);
                float innerAlpha = Mathf.Lerp(_fillBaseColor.a * 0.35f, _fillBaseColor.a * 0.55f, fill01);
                ApplyFillColorAlpha(innerAlpha);
                ApplyOutlineVisual(fill01, pulse: false, edgeBoost: fill01);
                break;
        }
    }

    void ApplyOutlineVisual(float fill01, bool pulse, float edgeBoost)
    {
        if (_outline == null || _outlineMat == null)
            return;

        float width = pulse
            ? Mathf.Lerp(0.08f, 0.13f, 0.5f + 0.5f * Mathf.Sin(fill01 * Mathf.PI * 4f))
            : Mathf.Lerp(0.09f, 0.13f, edgeBoost);
        _outline.startWidth = width;
        _outline.endWidth = width;

        Color c = _outlineBaseColor;
        c.a = pulse
            ? Mathf.Lerp(0.45f, 1f, 0.5f + 0.5f * Mathf.Sin(fill01 * Mathf.PI * 3f))
            : Mathf.Lerp(c.a, Mathf.Min(1f, c.a * 1.35f), edgeBoost);
        SetMaterialColor(_outlineMat, c);
    }

    void ApplyFillColorAlpha(float alpha)
    {
        if (_fillMat == null)
            return;

        Color c = _fillBaseColor;
        c.a = alpha;
        SetMaterialColor(_fillMat, c);
    }

    static void SetMaterialColor(Material mat, Color color)
    {
        mat.color = color;
        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, color);
        if (mat.HasProperty(ColorId))
            mat.SetColor(ColorId, color);
    }

    void BuildVisuals(Color outlineColor, Color fillColor)
    {
        _outlineBaseColor = outlineColor;
        _fillBaseColor = fillColor;
        _outlineMat = CreateLineMaterial(outlineColor);
        _fillMat = CreateTransparentUnlit(fillColor);

        var outlineGo = new GameObject("Outline");
        outlineGo.transform.SetParent(transform, false);
        _outline = outlineGo.AddComponent<LineRenderer>();
        _outline.sharedMaterial = _outlineMat;
        _outline.useWorldSpace = false;
        _outline.loop = _shape != TelegraphShape.Sector;
        _outline.widthMultiplier = 1f;
        _outline.startWidth = 0.09f;
        _outline.endWidth = 0.09f;
        _outline.numCornerVertices = 3;
        _outline.numCapVertices = 2;
        _outline.shadowCastingMode = ShadowCastingMode.Off;
        _outline.receiveShadows = false;
        _outline.alignment = LineAlignment.View;
        _outline.textureMode = LineTextureMode.Stretch;
        _outline.sortingOrder = 20;
        RebuildOutline();

        if (_shape == TelegraphShape.Circle)
        {
            var fillGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            fillGo.name = "Fill";
            fillGo.transform.SetParent(transform, false);
            Collider col = fillGo.GetComponent<Collider>();
            if (col != null)
                Destroy(col);
            _fillRoot = fillGo.transform;
            _fillRoot.localPosition = Vector3.zero;
            var renderer = fillGo.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = _fillMat;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }
        else
        {
            var fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(transform, false);
            _fillRoot = fillGo.transform;
            _fillFilter = fillGo.AddComponent<MeshFilter>();
            _fillRenderer = fillGo.AddComponent<MeshRenderer>();
            _fillRenderer.sharedMaterial = _fillMat;
            _fillRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _fillRenderer.receiveShadows = false;
            _fillMesh = new Mesh { name = "TelegraphFill" };
            _fillFilter.sharedMesh = _fillMesh;
        }
    }

    void RebuildOutline()
    {
        if (_outline == null)
            return;

        switch (_shape)
        {
            case TelegraphShape.Rectangle:
                RebuildRectangleOutline();
                break;
            case TelegraphShape.Sector:
                RebuildSectorOutline();
                break;
            default:
                RebuildCircleOutline();
                break;
        }
    }

    void RebuildCircleOutline()
    {
        _outline.loop = true;
        _outline.positionCount = CircleSegments;
        for (int i = 0; i < CircleSegments; i++)
        {
            float ang = (i / (float)CircleSegments) * Mathf.PI * 2f;
            _outline.SetPosition(i, new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * _radius);
        }
    }

    void RebuildSectorOutline()
    {
        int count = SectorArcSegments + 3;
        _outline.loop = false;
        _outline.positionCount = count;
        _outline.SetPosition(0, Vector3.zero);

        float halfRad = _halfAngleDegrees * Mathf.Deg2Rad;
        for (int i = 0; i <= SectorArcSegments; i++)
        {
            float t = i / (float)SectorArcSegments;
            float ang = -halfRad + t * (halfRad * 2f);
            Vector3 p = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * _radius;
            _outline.SetPosition(i + 1, p);
        }

        _outline.SetPosition(count - 1, Vector3.zero);
    }

    void RebuildRectangleOutline()
    {
        float halfW = _rectWidth * 0.5f;
        _outline.loop = true;
        _outline.positionCount = 5;
        _outline.SetPosition(0, new Vector3(-halfW, 0f, 0f));
        _outline.SetPosition(1, new Vector3(halfW, 0f, 0f));
        _outline.SetPosition(2, new Vector3(halfW, 0f, _rectLength));
        _outline.SetPosition(3, new Vector3(-halfW, 0f, _rectLength));
        _outline.SetPosition(4, new Vector3(-halfW, 0f, 0f));
    }

    void ClearFillMesh()
    {
        if (_fillMesh == null)
            return;
        _fillMesh.Clear();
    }

    void RebuildRectangleFillMesh(float filledLength)
    {
        if (_fillMesh == null)
            return;

        if (filledLength <= 0.001f)
        {
            ClearFillMesh();
            return;
        }

        float halfW = _rectWidth * 0.5f;
        float y = RectFillLiftY;
        var verts = new[]
        {
            new Vector3(-halfW, y, 0f),
            new Vector3(halfW, y, 0f),
            new Vector3(halfW, y, filledLength),
            new Vector3(-halfW, y, filledLength),
        };
        var tris = new[] { 0, 1, 2, 0, 2, 3 };
        var norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };

        _fillMesh.Clear();
        _fillMesh.vertices = verts;
        _fillMesh.triangles = tris;
        _fillMesh.normals = norms;
        _fillMesh.RecalculateBounds();
    }

    void RebuildSectorFillMesh(float fillRadius)
    {
        if (_fillMesh == null || fillRadius < 0.01f)
            return;

        int arc = SectorArcSegments;
        int vertCount = arc + 2;
        var verts = new Vector3[vertCount];
        var tris = new int[arc * 3];
        var norms = new Vector3[vertCount];

        verts[0] = Vector3.zero;
        norms[0] = Vector3.up;
        float halfRad = _halfAngleDegrees * Mathf.Deg2Rad;
        for (int i = 0; i <= arc; i++)
        {
            float t = i / (float)arc;
            float ang = -halfRad + t * (halfRad * 2f);
            verts[i + 1] = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * fillRadius;
            norms[i + 1] = Vector3.up;
        }

        for (int i = 0; i < arc; i++)
        {
            int ti = i * 3;
            tris[ti] = 0;
            tris[ti + 1] = i + 1;
            tris[ti + 2] = i + 2;
        }

        _fillMesh.Clear();
        _fillMesh.vertices = verts;
        _fillMesh.triangles = tris;
        _fillMesh.normals = norms;
        _fillMesh.RecalculateBounds();
    }

    void RebuildSectorAngularFillMesh(float radius, float fill01, bool fromRightEdge)
    {
        if (_fillMesh == null)
            return;

        if (fill01 <= 0.001f)
        {
            ClearFillMesh();
            return;
        }

        float halfRad = _halfAngleDegrees * Mathf.Deg2Rad;
        float filledStart = fromRightEdge ? halfRad : -halfRad;
        float filledEnd = fromRightEdge
            ? Mathf.Lerp(halfRad, -halfRad, fill01)
            : Mathf.Lerp(-halfRad, halfRad, fill01);

        float minAng = Mathf.Min(filledStart, filledEnd);
        float maxAng = Mathf.Max(filledStart, filledEnd);
        if (maxAng - minAng < 0.02f)
            maxAng = minAng + 0.02f;

        int arc = Mathf.Max(2, Mathf.RoundToInt(SectorArcSegments * ((maxAng - minAng) / (halfRad * 2f))));
        int vertCount = arc + 2;
        var verts = new Vector3[vertCount];
        var tris = new int[arc * 3];
        var norms = new Vector3[vertCount];

        verts[0] = Vector3.zero;
        norms[0] = Vector3.up;
        for (int i = 0; i <= arc; i++)
        {
            float t = i / (float)arc;
            float ang = Mathf.Lerp(minAng, maxAng, t);
            verts[i + 1] = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * radius;
            norms[i + 1] = Vector3.up;
        }

        for (int i = 0; i < arc; i++)
        {
            int ti = i * 3;
            tris[ti] = 0;
            tris[ti + 1] = i + 1;
            tris[ti + 2] = i + 2;
        }

        _fillMesh.Clear();
        _fillMesh.vertices = verts;
        _fillMesh.triangles = tris;
        _fillMesh.normals = norms;
        _fillMesh.RecalculateBounds();
    }

    static Material CreateLineMaterial(Color color)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        var mat = new Material(shader);
        mat.color = color;
        if (mat.HasProperty(ColorId))
            mat.SetColor(ColorId, color);
        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, color);
        return mat;
    }

    static Material CreateTransparentUnlit(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null || shader.name == "Hidden/InternalErrorShader")
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Standard");

        var mat = new Material(shader);
        mat.SetFloat("_Surface", 1f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.SetInt("_Cull", (int)CullMode.Off);
        mat.renderQueue = (int)RenderQueue.Transparent + 10;

        Color c = color;
        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, c);
        if (mat.HasProperty(ColorId))
            mat.SetColor(ColorId, c);
        mat.color = c;

        return mat;
    }
}
