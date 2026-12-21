using UnityEngine;

/// <summary>
/// 浮いているものの真下に落とす円い影（ブロブシャドウ）。
/// 設計: design/BeholderWatcher_Design.md §7 ―― <b>高さと位置を3秒で読ませるための唯一の手がかり</b>。
///
/// 高いほど薄く・大きく、低いほど濃く・小さくなる。
/// 影の板は実行時に自分で作る（プレハブ側はこのコンポーネントとマテリアル1つだけでよい）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(120)]
public sealed class FloatingBlobShadow : MonoBehaviour
{
    [Tooltip("影を落とす本体。空なら自分。")]
    [SerializeField] Transform source;
    [Tooltip("影の板に貼るマテリアル。半透明の黒＋丸いグラデーションのテクスチャ。")]
    [SerializeField] Material shadowMaterial;

    [Header("高さと見た目")]
    [Tooltip("これ以上高いと、薄さ・大きさは頭打ち。")]
    [SerializeField, Min(0.1f)] float maxHeight = 6f;
    [SerializeField, Min(0.05f)] float radiusAtGround = 1.4f;
    [SerializeField, Min(0.05f)] float radiusAtMaxHeight = 3.1f;
    [SerializeField, Range(0f, 1f)] float alphaAtGround = 0.55f;
    [SerializeField, Range(0f, 1f)] float alphaAtMaxHeight = 0.1f;
    [Tooltip("床から浮かせる量。Zファイト避け。")]
    [SerializeField, Min(0f)] float groundOffset = 0.04f;
    [Tooltip("本体が縮んだら影も一緒に縮める。")]
    [SerializeField] bool scaleWithSource = true;

    [Header("床を探す")]
    [SerializeField, Min(1f)] float probeDistance = 40f;
    [Tooltip("床の傾きに影を寝かせる。")]
    [SerializeField] bool alignToGroundNormal = true;
    [Header("死んだとき")]
    [Tooltip("本体の Health。死んだら影を階層から切り離して消す（灰化エフェクトに拾われないように）。")]
    [SerializeField] Health health;
    [SerializeField, Min(0.01f)] float deathFadeSeconds = 0.35f;


    Transform _quad;
    MeshRenderer _renderer;
    MaterialPropertyBlock _mpb;
    static readonly RaycastHit[] s_hits = new RaycastHit[12];
    static int s_baseColorId = -1;
    static int s_colorId = -1;    bool _dying;
    float _deathFade;


    void Awake()
    {
        if (source == null) source = transform;
        if (health == null) health = GetComponentInParent<Health>();
        if (s_baseColorId < 0)
        {
            s_baseColorId = Shader.PropertyToID("_BaseColor");
            s_colorId = Shader.PropertyToID("_Color");
        }
        BuildQuad();
    }

    void BuildQuad()
    {
        if (shadowMaterial == null)
        {
            enabled = false;
            return;
        }

        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "BlobShadow(Runtime)";
        Collider col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);

        _renderer = go.GetComponent<MeshRenderer>();
        _renderer.sharedMaterial = shadowMaterial;
        _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _renderer.receiveShadows = false;
        _renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        _renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        _renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

        _quad = go.transform;
        _quad.SetParent(transform, false);
        _mpb = new MaterialPropertyBlock();
    }

    void OnDestroy()
    {
        if (_quad != null)
            Destroy(_quad.gameObject);
    }

    void LateUpdate()
    {
        if (_quad == null || source == null)
            return;

        // 死んだら階層から外して薄れさせる。灰化エフェクトは GetComponentsInChildren で
        // レンダラーを集めるので、繋がったままだと影の板まで溶かされる。
        if (_dying || (health != null && health.IsDead))
        {
            if (!_dying)
            {
                _dying = true;
                _quad.SetParent(null, true);
            }
            _deathFade += Time.deltaTime / Mathf.Max(0.01f, deathFadeSeconds);
            if (_deathFade >= 1f)
            {
                Destroy(_quad.gameObject);
                _quad = null;
                enabled = false;
                return;
            }
            _renderer.GetPropertyBlock(_mpb);
            Color fading = new Color(0f, 0f, 0f, Mathf.Lerp(alphaAtGround, 0f, _deathFade));
            _mpb.SetColor(s_baseColorId, fading);
            _mpb.SetColor(s_colorId, fading);
            _renderer.SetPropertyBlock(_mpb);
            return;
        }

        Vector3 from = source.position + Vector3.up * 0.3f;
        Vector3 point, normal;
        if (!TryFindGround(from, out point, out normal))
        {
            _renderer.enabled = false;
            return;
        }

        _renderer.enabled = true;

        float height = Mathf.Max(0f, source.position.y - point.y);
        float t = Mathf.Clamp01(height / maxHeight);

        float radius = Mathf.Lerp(radiusAtGround, radiusAtMaxHeight, t);
        if (scaleWithSource)
            radius *= Mathf.Max(0.05f, source.lossyScale.x);

        float alpha = Mathf.Lerp(alphaAtGround, alphaAtMaxHeight, t);

        _quad.position = point + normal * groundOffset;
        _quad.rotation = alignToGroundNormal
            ? Quaternion.LookRotation(-normal, Vector3.forward)
            : Quaternion.LookRotation(Vector3.down, Vector3.forward);

        // 親が縮んでも影の実寸は変えない（縮みぶんは radius で入れてある）。
        Vector3 parentScale = transform.lossyScale;
        float px = Mathf.Approximately(parentScale.x, 0f) ? 1f : parentScale.x;
        float py = Mathf.Approximately(parentScale.y, 0f) ? 1f : parentScale.y;
        float diameter = radius * 2f;
        _quad.localScale = new Vector3(diameter / px, diameter / py, 1f);

        _renderer.GetPropertyBlock(_mpb);
        Color c = new Color(0f, 0f, 0f, alpha);
        _mpb.SetColor(s_baseColorId, c);
        _mpb.SetColor(s_colorId, c);
        _renderer.SetPropertyBlock(_mpb);
    }

    bool TryFindGround(Vector3 from, out Vector3 point, out Vector3 normal)
    {
        point = from;
        normal = Vector3.up;

        int n = Physics.RaycastNonAlloc(from, Vector3.down, s_hits, probeDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        bool found = false;

        for (int i = 0; i < n; i++)
        {
            Collider c = s_hits[i].collider;
            if (c == null || c.transform.IsChildOf(transform) || c.attachedRigidbody != null)
                continue;
            if (s_hits[i].distance >= best)
                continue;
            best = s_hits[i].distance;
            point = s_hits[i].point;
            normal = s_hits[i].normal;
            found = true;
        }

        return found;
    }
}
