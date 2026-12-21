using TMPro;
using UnityEngine;

/// <summary>
/// 番人の頭上の「？」と、気づきの溜まり具合の輪（2026-10-19）。ゼルダの「？」・アサシンクリードの目のように、
/// 怪しんでいる間だけ出て、輪が満ちきると気づかれる（そのとき「！」は EnemyNoticePresenter が出す）。
/// 探している間（見失った・物音を聞いた）は輪を出さず、「？」だけがゆっくり明滅する。
/// </summary>
public sealed class WardenAwarenessMark : MonoBehaviour
{
    Transform _anchor;
    float _height;
    TextMeshPro _text;
    LineRenderer _ringBack, _ringFill;
    float _shown, _fill;
    bool _want, _searching;
    const int Segs = 48;
    const float Radius = 0.42f;

    public static WardenAwarenessMark Create(Transform anchor, float height)
    {
        var go = new GameObject("WardenAwarenessMark");
        var m = go.AddComponent<WardenAwarenessMark>();
        m._anchor = anchor;
        m._height = height;
        m.Build();
        return m;
    }

    void Build()
    {
        var tgo = new GameObject("Q");
        tgo.transform.SetParent(transform, false);
        _text = tgo.AddComponent<TextMeshPro>();
        _text.text = "?";
        _text.fontSize = 6f;
        _text.fontStyle = FontStyles.Bold;
        _text.alignment = TextAlignmentOptions.Center;
        _text.rectTransform.sizeDelta = new Vector2(1.2f, 1.2f);
        _text.outlineWidth = 0.25f;
        _text.outlineColor = new Color32(20, 12, 4, 255);
        _ringBack = MakeRing("RingBack", new Color(0f, 0f, 0f, 0.55f), 0.075f);
        _ringFill = MakeRing("RingFill", Color.white, 0.06f);
        transform.localScale = Vector3.zero;
    }

    LineRenderer MakeRing(string n, Color c, float w)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = false;
        lr.widthMultiplier = w;
        lr.numCapVertices = 2;
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        var mat = new Material(sh);
        if (mat.HasProperty("_Surface")) { mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); mat.SetOverrideTag("RenderType", "Transparent"); mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha); mat.SetInt("_ZWrite", 0); mat.renderQueue = 3100; }
        lr.sharedMaterial = mat;
        lr.startColor = lr.endColor = c;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.positionCount = 0;
        return lr;
    }

    /// <summary>出すか・溜まり具合（0-1）・探している（輪なし・明滅）。</summary>
    public void Set(bool show, float fill01, bool searching)
    {
        _want = show;
        _fill = Mathf.Clamp01(fill01);
        _searching = searching;
    }

    void SetArc(LineRenderer lr, float k)
    {
        int n = Mathf.Max(0, Mathf.RoundToInt(Segs * Mathf.Clamp01(k)));
        if (n < 2) { lr.positionCount = 0; return; }
        lr.positionCount = n + 1;
        for (int i = 0; i <= n; i++)
        {
            float a = Mathf.PI * 0.5f - (i / (float)Segs) * Mathf.PI * 2f; // 12 時から時計回り
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * Radius, Mathf.Sin(a) * Radius, 0f));
        }
    }

    void LateUpdate()
    {
        if (_anchor == null) { Destroy(gameObject); return; }
        transform.position = _anchor.position + Vector3.up * _height;
        Camera cam = Camera.main;
        if (cam != null) transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, Vector3.up);

        _shown = Mathf.MoveTowards(_shown, _want ? 1f : 0f, Time.deltaTime * (_want ? 7f : 3f));
        float pop = _shown < 1f ? 1f - Mathf.Pow(1f - _shown, 3f) : 1f;
        transform.localScale = Vector3.one * pop;
        if (_shown <= 0.001f) return;

        // 色: 白 → 黄 → 橙（満ちるほど危ない）
        Color c = _searching ? new Color(1f, 0.85f, 0.35f) : (_fill < 0.5f ? Color.Lerp(Color.white, new Color(1f, 0.85f, 0.2f), _fill * 2f) : Color.Lerp(new Color(1f, 0.85f, 0.2f), new Color(1f, 0.35f, 0.12f), (_fill - 0.5f) * 2f));
        float a = _searching ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 3.2f)) : 1f;
        _text.color = new Color(c.r, c.g, c.b, a);
        // 満ちかけると「？」が震えて大きくなる
        float shake = !_searching && _fill > 0.7f ? (_fill - 0.7f) * 0.06f : 0f;
        _text.transform.localPosition = new Vector3(Mathf.Sin(Time.time * 47f) * shake, Mathf.Cos(Time.time * 39f) * shake, 0f);
        _text.transform.localScale = Vector3.one * (1f + (_searching ? 0f : _fill * 0.25f));

        if (_searching)
        {
            _ringBack.positionCount = 0;
            _ringFill.positionCount = 0;
        }
        else
        {
            SetArc(_ringBack, 1f);
            SetArc(_ringFill, _fill);
            _ringFill.startColor = _ringFill.endColor = c;
        }
    }
}
