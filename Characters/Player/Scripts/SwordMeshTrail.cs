using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 毎フレーム Root（柄）〜 Tip（先端）を記録し、スイング軌道に沿って刃長のリボンを繋ぐ。
/// 各断面が先端から柄まで伸び、軌跡を重ねると弧状の刀光になる。
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SwordMeshTrail : MonoBehaviour
{
    [SerializeField] Transform swordRoot;
    [SerializeField] Transform swordTip;
    [Header("軌道記録")]
    [SerializeField, Min(2)] int maxSegments = 36;
    [SerializeField, Min(0.01f)] float trailLifetime = 0.16f;
    [SerializeField, Min(0f)] float minVertexDistance = 0.004f;
    [SerializeField, Min(0.008f)] float maxSampleInterval = 0.016f;
    [Tooltip("剣先マーカーから刃方向へ追加で伸ばす距離。")]
    [SerializeField, Min(0f)] float tipExtension = 0.12f;
    [Header("刃リボン")]
    [SerializeField, Range(1, 4)] int streakCount = 2;
    [SerializeField, Min(0f)] float streakSpread = 0.035f;
    [SerializeField, Range(0.5f, 4f)] float streakCoreSharpness = 2.2f;
    [SerializeField, Range(0.5f, 2.5f)] float freshTipBoost = 1.35f;
    [Header("色")]
    [SerializeField] Color hotCoreColor = new(3.2f, 2.6f, 1.4f, 0.95f);
    [SerializeField] Color streakGoldColor = new(2.2f, 1.35f, 0.12f, 0.55f);
    [SerializeField] Color streakEdgeColor = new(1.4f, 0.55f, 0.02f, 0.08f);
    [Header("3段目強化")]
    [SerializeField] float heavyLifetimeMultiplier = 1.3f;
    [SerializeField] float heavyBrightnessMultiplier = 1.25f;
    [SerializeField] float heavyStreakSpreadMultiplier = 1.2f;
    [SerializeField, Min(0)] int heavyMaxSegmentBonus = 10;

    struct Segment
    {
        public Vector3 root;
        public Vector3 tip;
        public float time;
    }

    readonly Queue<Segment> _segments = new Queue<Segment>();
    Mesh _mesh;
    MeshFilter _meshFilter;
    MeshRenderer _meshRenderer;
    bool _isPlaying;
    bool _meshHasGeometry;
    Vector3 _lastRoot;
    Vector3 _lastTip;
    float _lastSampleTime;
    float _profileLifetimeMultiplier = 1f;
    float _profileBrightnessMultiplier = 1f;
    float _profileStreakSpreadMultiplier = 1f;
    int _profileSegmentBonus;

    Segment[] _scratch;
    Vector3[] _widthDirs;
    Vector3[] _verts;
    Vector2[] _uvs;
    Color[] _colors;
    int[] _tris;

    int EffectiveMaxSegments => Mathf.Max(2, maxSegments + _profileSegmentBonus);
    float EffectiveLifetime => trailLifetime * _profileLifetimeMultiplier;
    float EffectiveStreakSpread => streakSpread * _profileStreakSpreadMultiplier;

    void Awake()
    {
        EnsureInitialized();
    }

    void EnsureInitialized()
    {
        if (_meshFilter == null)
            _meshFilter = GetComponent<MeshFilter>();
        if (_meshRenderer == null)
            _meshRenderer = GetComponent<MeshRenderer>();
        EnsureMesh();
        EnsureBuffers();
        EnsureRendererSettings();
    }

    void EnsureMesh()
    {
        if (_mesh != null)
            return;

        _mesh = new Mesh { name = "SwordTrailMesh" };
        _mesh.MarkDynamic();
        if (_meshFilter != null)
            _meshFilter.mesh = _mesh;
    }

    void EnsureBuffers()
    {
        int cap = EffectiveMaxSegments;
        int streaks = Mathf.Max(1, streakCount);
        _scratch = new Segment[cap];
        _widthDirs = new Vector3[cap];
        _verts = new Vector3[cap * streaks * 2];
        _uvs = new Vector2[cap * streaks * 2];
        _colors = new Color[cap * streaks * 2];
        _tris = new int[(cap - 1) * streaks * 6];
    }

    void EnsureRendererSettings()
    {
        if (_meshRenderer == null)
            return;

        _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _meshRenderer.receiveShadows = false;
        _meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
    }

    public void SetSwingReference(Transform reference) { }

    public void ApplyComboProfile(int comboStageIndex)
    {
        bool heavy = comboStageIndex >= 2;
        _profileLifetimeMultiplier = heavy ? heavyLifetimeMultiplier : 1f;
        _profileBrightnessMultiplier = heavy ? heavyBrightnessMultiplier : 1f;
        _profileStreakSpreadMultiplier = heavy ? heavyStreakSpreadMultiplier : 1f;
        _profileSegmentBonus = heavy ? heavyMaxSegmentBonus : 0;
        EnsureBuffers();
    }

    public void Play()
    {
        EnsureInitialized();
        if (!gameObject.activeSelf)
            gameObject.SetActive(true);

        _segments.Clear();
        _isPlaying = true;
        _meshHasGeometry = false;
        _lastSampleTime = -999f;
        transform.localScale = Vector3.one;

        if (TryResolveBladeEndpoints(out Vector3 root, out Vector3 tip))
        {
            _lastRoot = root;
            _lastTip = tip;
        }

        TryRecordSegment(Time.time, force: true);
    }

    public void Stop()
    {
        _isPlaying = false;
    }

    public void StopAndClear()
    {
        EnsureInitialized();
        _isPlaying = false;
        _segments.Clear();
        ClearMeshGeometry();

        if (!gameObject.activeSelf)
            return;

        gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        if (_meshFilter == null)
            return;

        float now = Time.time;
        float lifetime = EffectiveLifetime;

        while (_segments.Count > 0 && now - _segments.Peek().time > lifetime)
            _segments.Dequeue();

        if (_isPlaying && swordRoot != null && swordTip != null)
            TryRecordSegment(now, force: false);

        int n = _segments.Count;
        if (n < 2)
        {
            if (_meshHasGeometry)
                ClearMeshGeometry();

            if (!_isPlaying && !gameObject.activeSelf)
                return;

            if (!_isPlaying)
                gameObject.SetActive(false);

            return;
        }

        RebuildBladeRibbonMesh(now, n, lifetime);
    }

    bool TryResolveBladeEndpoints(out Vector3 root, out Vector3 tip)
    {
        root = default;
        tip = default;
        if (swordRoot == null || swordTip == null)
            return false;

        root = swordRoot.position;
        tip = swordTip.position;
        if (!IsFinite(root) || !IsFinite(tip))
            return false;

        Vector3 blade = tip - root;
        float bladeLen = blade.magnitude;
        if (bladeLen < 1e-4f)
            return false;

        if (tipExtension > 0f)
            tip += blade / bladeLen * tipExtension;

        return IsFinite(root) && IsFinite(tip);
    }

    void TryRecordSegment(float now, bool force)
    {
        if (!TryResolveBladeEndpoints(out Vector3 root, out Vector3 tip))
            return;

        float moved = Vector3.Distance(root, _lastRoot) + Vector3.Distance(tip, _lastTip);
        bool intervalElapsed = now - _lastSampleTime >= maxSampleInterval;

        if (!force && _segments.Count > 0 && moved < minVertexDistance && !intervalElapsed)
            return;

        int cap = EffectiveMaxSegments;
        if (_segments.Count >= cap)
            _segments.Dequeue();

        _segments.Enqueue(new Segment { root = root, tip = tip, time = now });
        _lastRoot = root;
        _lastTip = tip;
        _lastSampleTime = now;
    }

    void RebuildBladeRibbonMesh(float now, int n, float lifetime)
    {
        int streaks = Mathf.Max(1, streakCount);
        int vertexCount = n * streaks * 2;
        int triangleIndexCount = (n - 1) * streaks * 6;

        if (_scratch == null || _scratch.Length < n
            || _widthDirs == null || _widthDirs.Length < n
            || _verts == null || _verts.Length < vertexCount
            || _tris == null || _tris.Length < triangleIndexCount)
            EnsureBuffers();

        int index = 0;
        foreach (Segment seg in _segments)
            _scratch[index++] = seg;

        ComputeWidthDirections(n);

        transform.localPosition = Vector3.zero;
        transform.localRotation = Quaternion.identity;

        float safeLifetime = Mathf.Max(1e-4f, lifetime);
        float pathInv = 1f / (n - 1);
        float streakInv = streaks <= 1 ? 0f : 1f / (streaks - 1);
        float spread = EffectiveStreakSpread;

        for (int i = 0; i < n; i++)
        {
            float pathT = i * pathInv;
            float age = now - _scratch[i].time;
            float ageFade = Mathf.Clamp01(1f - age / safeLifetime);
            float alpha = ageFade * ComputePathEndFade(pathT);

            Vector3 root = _scratch[i].root;
            Vector3 tip = _scratch[i].tip;
            Vector3 widthDir = _widthDirs[i];

            for (int s = 0; s < streaks; s++)
            {
                float streakT = streaks <= 1 ? 0.5f : s * streakInv;
                Vector3 lateral = widthDir * ((streakT - 0.5f) * 2f * spread);

                int vi = (i * streaks + s) * 2;
                _verts[vi] = WorldToLocal(root + lateral);
                _verts[vi + 1] = WorldToLocal(tip + lateral);

                if (!IsFinite(_verts[vi]) || !IsFinite(_verts[vi + 1]))
                {
                    ClearMeshGeometry();
                    return;
                }

                _uvs[vi] = new Vector2(pathT, streakT);
                _uvs[vi + 1] = new Vector2(pathT, streakT);

                Color rootColor = EvaluateSlashColor(streakT, pathT, 0f, alpha);
                Color tipColor = EvaluateSlashColor(streakT, pathT, 1f, alpha);
                _colors[vi] = rootColor;
                _colors[vi + 1] = tipColor;
            }
        }

        for (int i = 0; i < n - 1; i++)
        {
            for (int s = 0; s < streaks; s++)
            {
                int vi = (i * streaks + s) * 2;
                int ti = (i * streaks + s) * 6;
                int next = vi + streaks * 2;
                _tris[ti] = vi;
                _tris[ti + 1] = next;
                _tris[ti + 2] = vi + 1;
                _tris[ti + 3] = vi + 1;
                _tris[ti + 4] = next;
                _tris[ti + 5] = next + 1;
            }
        }

        _mesh.Clear();
        _mesh.SetVertices(_verts, 0, vertexCount);
        _mesh.SetUVs(0, _uvs, 0, vertexCount);
        _mesh.SetColors(_colors, 0, vertexCount);
        _mesh.SetTriangles(_tris, 0, triangleIndexCount, 0, false);
        _mesh.RecalculateBounds();
        _meshHasGeometry = true;
    }

    void ComputeWidthDirections(int n)
    {
        for (int i = 0; i < n; i++)
        {
            Vector3 blade = _scratch[i].tip - _scratch[i].root;
            if (blade.sqrMagnitude < 1e-6f)
                blade = Vector3.forward;
            else
                blade.Normalize();

            Vector3 pathTangent = ComputePathTangent(i, n);
            Vector3 widthDir = Vector3.Cross(pathTangent, blade);
            if (widthDir.sqrMagnitude < 1e-5f)
                widthDir = Vector3.Cross(pathTangent, Vector3.up);
            if (widthDir.sqrMagnitude < 1e-5f)
                widthDir = Vector3.Cross(pathTangent, Vector3.right);

            _widthDirs[i] = widthDir.sqrMagnitude > 1e-6f ? widthDir.normalized : Vector3.right;
        }
    }

    Vector3 ComputePathTangent(int i, int n)
    {
        Vector3 mid = (_scratch[i].root + _scratch[i].tip) * 0.5f;
        Vector3 tangent = Vector3.zero;

        if (i + 1 < n)
        {
            Vector3 nextMid = (_scratch[i + 1].root + _scratch[i + 1].tip) * 0.5f;
            tangent += nextMid - mid;
        }

        if (i > 0)
        {
            Vector3 prevMid = (_scratch[i - 1].root + _scratch[i - 1].tip) * 0.5f;
            tangent += mid - prevMid;
        }

        if (tangent.sqrMagnitude < 1e-6f)
        {
            Vector3 blade = _scratch[i].tip - _scratch[i].root;
            return blade.sqrMagnitude > 1e-6f ? blade.normalized : Vector3.forward;
        }

        return tangent.normalized;
    }

    static float ComputePathEndFade(float pathT)
    {
        float sin = Mathf.Max(0f, Mathf.Sin(pathT * Mathf.PI));
        return sin <= 1e-6f ? 0f : sin;
    }

    Vector3 WorldToLocal(Vector3 worldPoint)
    {
        if (!IsFinite(worldPoint))
            return Vector3.zero;

        Vector3 local = transform.InverseTransformPoint(worldPoint);
        if (IsFinite(local))
            return local;

        Transform parent = transform.parent;
        if (parent != null)
        {
            local = parent.InverseTransformPoint(worldPoint);
            if (IsFinite(local))
                return local;
        }

        return Vector3.zero;
    }

    Color EvaluateSlashColor(float streakT, float pathT, float bladeCross, float alpha)
    {
        float streakCenter = 1f - Mathf.Abs(streakT - 0.5f) * 2f;
        streakCenter = Mathf.Pow(Mathf.Clamp01(streakCenter), streakCoreSharpness);

        Color rgb = Color.Lerp(streakEdgeColor, streakGoldColor, streakCenter);
        rgb = Color.Lerp(rgb, hotCoreColor, streakCenter * 0.85f);

        float alongBlade = Mathf.Lerp(0.45f, 1f, bladeCross);
        float brightness = Mathf.Lerp(1f, freshTipBoost, pathT) * alongBlade * _profileBrightnessMultiplier;
        rgb.r *= brightness;
        rgb.g *= brightness;
        rgb.b *= brightness;

        float edgeAlpha = streakEdgeColor.a;
        float coreAlpha = hotCoreColor.a;
        rgb.a = alpha * Mathf.Lerp(edgeAlpha, coreAlpha, streakCenter) * alongBlade;
        return rgb;
    }

    void ClearMeshGeometry()
    {
        if (_mesh == null)
            return;

        _mesh.Clear();
        _meshHasGeometry = false;
    }

    static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

#if UNITY_EDITOR
    void OnValidate()
    {
        if (maxSegments < 2)
            maxSegments = 2;
        if (streakCount < 1)
            streakCount = 1;
        EnsureBuffers();
    }
#endif

    void OnDestroy()
    {
        if (_mesh != null)
            Destroy(_mesh);
    }
}
