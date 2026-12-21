using UnityEngine;

/// <summary>
/// ドレインホールが<b>飲み込んだ瞬間</b>の衝撃波。
///
/// 3枚の板でできている。
/// ・<b>軸リング</b> …… 渦の軸に直交して広がる輪。横から見ると楕円になり、
///   「渦の口で何かが弾けた」が<b>立体の出来事</b>として読める（真後ろからだと円で平面的）。
/// ・<b>正面リング</b> …… カメラを向いて広がる細い輪。どの角度からでも必ず見える保険。
/// ・<b>閃光</b> …… 芯の白い光。最初の 2〜3 フレームだけ強く、すぐ消える。
///
/// 時間は実時間で進める。飲み込んだ瞬間はヒットストップと世界スローの最中なので、
/// ゲーム時間で進めると広がらずに固まる。
/// </summary>
[DisallowMultipleComponent]
public sealed class DrainHoleAbsorbShockwave : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorLegacyId = Shader.PropertyToID("_Color");
    static Mesh s_quad;

    MeshRenderer _axisRing;
    MeshRenderer _faceRing;
    MeshRenderer _flash;
    MaterialPropertyBlock _mpb;

    Color _color;
    float _radius;
    float _seconds;
    float _flashSize;
    float _started;

    /// <summary>
    /// 出す。マテリアルが無ければ何もしない（見た目が抜けるだけでゲームは壊れない）。
    /// </summary>
    /// <param name="axis">渦の向き（前方が軸）。</param>
    /// <param name="radius">広がりきったときの半径（m）。</param>
    /// <param name="seconds">広がりきるまでの秒数（実時間）。</param>
    /// <param name="flashSize">閃光の直径（m）。0 で閃光なし。</param>
    public static DrainHoleAbsorbShockwave Spawn(
        Material ringMaterial, Material flashMaterial,
        Vector3 position, Quaternion axis, Color color,
        float radius, float seconds, float flashSize)
    {
        if (ringMaterial == null && flashMaterial == null)
            return null;

        var go = new GameObject("DrainHoleAbsorbShockwave");
        go.transform.SetPositionAndRotation(position, axis);
        var sw = go.AddComponent<DrainHoleAbsorbShockwave>();
        sw.Init(ringMaterial, flashMaterial, color, radius, seconds, flashSize);
        return sw;
    }

    void Init(Material ringMaterial, Material flashMaterial, Color color,
        float radius, float seconds, float flashSize)
    {
        _mpb = new MaterialPropertyBlock();
        _color = color;
        _radius = Mathf.Max(0.05f, radius);
        _seconds = Mathf.Max(0.05f, seconds);
        _flashSize = Mathf.Max(0f, flashSize);
        _started = Time.unscaledTime;

        if (ringMaterial != null)
        {
            _axisRing = CreateQuad("AxisRing", ringMaterial);
            _faceRing = CreateQuad("FaceRing", ringMaterial);
        }

        if (flashMaterial != null && _flashSize > 0.001f)
            _flash = CreateQuad("Flash", flashMaterial);

        Tick();
    }

    MeshRenderer CreateQuad(string name, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = ResolveQuad();
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        return mr;
    }

    void LateUpdate() => Tick();

    void Tick()
    {
        float t = (Time.unscaledTime - _started) / _seconds;
        if (t >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        Camera cam = Camera.main;
        Quaternion faceCam = cam != null
            ? Quaternion.LookRotation(transform.position - cam.transform.position, cam.transform.up)
            : transform.rotation;

        // 立ち上がりは一気に、終わりはゆっくり。等速だと「広がった」ではなく「拡大した」に見える。
        float inv = 1f - t;
        float expand = 1f - inv * inv * inv;

        if (_axisRing != null)
        {
            float d = _radius * 2f * Mathf.Lerp(0.12f, 1f, expand);
            _axisRing.transform.localRotation = Quaternion.identity;
            _axisRing.transform.localScale = new Vector3(d, d, 1f);
            SetColor(_axisRing, _color, Mathf.Pow(inv, 1.6f) * 1.6f);
        }

        if (_faceRing != null)
        {
            // 正面リングは少し遅れて、少し小さく ―― 2枚が重なると1枚に見えるので、ずらして「波が2つ」にする。
            float t2 = Mathf.Clamp01((t - 0.08f) / 0.92f);
            float inv2 = 1f - t2;
            float e2 = 1f - inv2 * inv2 * inv2;
            float d = _radius * 1.5f * Mathf.Lerp(0.1f, 1f, e2);
            _faceRing.transform.rotation = faceCam;
            _faceRing.transform.localScale = new Vector3(d, d, 1f);
            SetColor(_faceRing, _color, t < 0.08f ? 0f : Mathf.Pow(inv2, 2f) * 0.9f);
        }

        if (_flash != null)
        {
            // 閃光は尺の前半 35% だけ。長く残ると「光った」ではなく「光っている」になる。
            float f = Mathf.Clamp01(t / 0.35f);
            float fi = 1f - f;
            float size = _flashSize * Mathf.Lerp(0.55f, 1.25f, 1f - fi * fi);
            _flash.transform.rotation = faceCam;
            _flash.transform.localScale = new Vector3(size, size, 1f);
            Color white = Color.Lerp(_color, Color.white, 0.65f);
            SetColor(_flash, white, fi * fi * 2.2f);
        }
    }

    void SetColor(Renderer r, Color c, float intensity)
    {
        intensity = Mathf.Max(0f, intensity);
        // 加算合成なので、明るさはアルファではなく色で持つ（HDR でブルームに乗る）。
        var col = new Color(c.r * intensity, c.g * intensity, c.b * intensity, Mathf.Clamp01(intensity));
        r.GetPropertyBlock(_mpb);
        _mpb.SetColor(BaseColorId, col);
        _mpb.SetColor(ColorLegacyId, col);
        r.SetPropertyBlock(_mpb);
    }

    static Mesh ResolveQuad()
    {
        if (s_quad != null)
            return s_quad;

        s_quad = new Mesh { name = "DrainHoleAbsorbShockwaveQuad" };
        s_quad.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
        };
        s_quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        s_quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        s_quad.RecalculateNormals();
        s_quad.RecalculateBounds();
        return s_quad;
    }
}
