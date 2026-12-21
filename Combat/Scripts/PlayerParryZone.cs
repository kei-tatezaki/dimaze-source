using UnityEngine;

/// <summary>
/// パリィ判定用の前方ボックス。プレイヤー正面の <see cref="BoxCollider"/> bounds を基準にする。
/// </summary>
[DisallowMultipleComponent]
public class PlayerParryZone : MonoBehaviour
{
    [SerializeField]
    [Tooltip("未設定なら子の ParryGuardAnchor を自動生成する。")]
    BoxCollider parryZoneBox;

    [SerializeField] Vector3 autoLocalCenter = new Vector3(0f, 1.05f, 0.55f);
    [SerializeField] Vector3 autoLocalSize = new Vector3(1.35f, 1.45f, 0.75f);

    [Header("範囲表示")]
    [Tooltip("Game ビュー（実画面）にパリィ範囲をワイヤー枠で表示する。")]
    [SerializeField] bool showParryRangeInGameView = true;
    [SerializeField, Min(0.001f)] float parryRangeLineWidth = 0.035f;
    [SerializeField] Color parryRangeLineColor = new Color(0.45f, 0.75f, 1f, 1f);

    static PlayerParryZone s_playerZone;

    static readonly Vector3[] s_boxLinePoints = new Vector3[16];

    LineRenderer _rangeLine;
    Material _rangeLineMaterial;

    public static PlayerParryZone PlayerZone => s_playerZone;

    public bool IsConfigured => parryZoneBox != null;

    void Awake()
    {
        EnsureParryBox();
    }

    void OnEnable()
    {
        if (HasPlayerContext())
            s_playerZone = this;
    }

    void OnDisable()
    {
        if (s_playerZone == this)
            s_playerZone = null;

        if (_rangeLine != null)
            _rangeLine.enabled = false;
    }

    void LateUpdate()
    {
        if (showParryRangeInGameView
            && (PlayerParryState.IsParryGuardHeld || PlayerParryState.IsParryWindowActive()))
        {
            Vector3 forward = transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude > 1e-6f)
                AlignToFacing(forward.normalized);
        }

        UpdateParryRangeGameViewLine();
    }

    bool HasPlayerContext() =>
        GetComponent<Health>() != null
        || GetComponent<CharacterController>() != null
        || GetComponent<PlayerParryController>() != null
        || GetComponentInParent<Health>(true) != null;

    public void EnsureParryBox()
    {
        if (parryZoneBox != null)
            return;

        Transform anchor = transform.Find("ParryGuardAnchor");
        if (anchor == null)
        {
            var go = new GameObject("ParryGuardAnchor");
            anchor = go.transform;
            anchor.SetParent(transform, false);
            anchor.localPosition = Vector3.zero;
            anchor.localRotation = Quaternion.identity;
        }

        parryZoneBox = anchor.GetComponent<BoxCollider>();
        if (parryZoneBox == null)
            parryZoneBox = anchor.gameObject.AddComponent<BoxCollider>();

        parryZoneBox.isTrigger = true;
        parryZoneBox.center = autoLocalCenter;
        parryZoneBox.size = autoLocalSize;
    }

    public void AlignToFacing(Vector3 flatForward)
    {
        if (parryZoneBox == null)
            return;

        if (flatForward.sqrMagnitude < 1e-6f)
            flatForward = transform.forward;

        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f)
            return;

        Transform anchor = parryZoneBox.transform;
        anchor.rotation = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
    }

    public bool TryGetParryBoxBounds(out Bounds bounds)
    {
        bounds = default;
        if (parryZoneBox == null || !parryZoneBox.enabled)
            return false;

        bounds = parryZoneBox.bounds;
        return bounds.size.sqrMagnitude > 0f;
    }

    public bool TryGetOrientedParryBox(out Vector3 center, out Vector3 halfExtents, out Quaternion rotation)
    {
        center = default;
        halfExtents = default;
        rotation = Quaternion.identity;

        if (parryZoneBox == null || !parryZoneBox.enabled)
            return false;

        Transform boxTransform = parryZoneBox.transform;
        center = boxTransform.TransformPoint(parryZoneBox.center);
        rotation = boxTransform.rotation;
        halfExtents = Vector3.Scale(parryZoneBox.size * 0.5f, boxTransform.lossyScale);
        return halfExtents.sqrMagnitude > 0f;
    }

    public static bool TryResolveFromHealth(Health health, out PlayerParryZone zone)
    {
        zone = null;
        if (health == null)
            return false;

        zone = health.GetComponentOrNull<PlayerParryZone>()
            ?? health.GetComponentInParent<PlayerParryZone>(true);
        if (zone == null)
            return false;

        zone.EnsureParryBox();
        return zone.IsConfigured;
    }

    void UpdateParryRangeGameViewLine()
    {
        bool shouldShow = showParryRangeInGameView
            && (PlayerParryState.IsParryGuardHeld || PlayerParryState.IsParryWindowActive());

        if (!shouldShow || !TryGetOrientedParryBox(out Vector3 center, out Vector3 halfExtents, out Quaternion rotation))
        {
            if (_rangeLine != null && _rangeLine.enabled)
                _rangeLine.enabled = false;
            return;
        }

        EnsureParryRangeLine();
        if (_rangeLine == null)
            return;

        BuildBoxWireStrip(center, halfExtents, rotation, s_boxLinePoints);

        _rangeLine.enabled = true;
        _rangeLine.widthMultiplier = parryRangeLineWidth;
        _rangeLine.positionCount = s_boxLinePoints.Length;
        _rangeLine.SetPositions(s_boxLinePoints);
        _rangeLine.startColor = parryRangeLineColor;
        _rangeLine.endColor = parryRangeLineColor;
    }

    void EnsureParryRangeLine()
    {
        if (_rangeLine != null)
            return;

        var go = new GameObject("ParryRangeGizmo");
        go.transform.SetParent(transform, false);
        go.hideFlags = HideFlags.DontSave;

        _rangeLine = go.AddComponent<LineRenderer>();
        _rangeLine.useWorldSpace = true;
        _rangeLine.loop = false;
        _rangeLine.numCapVertices = 0;
        _rangeLine.numCornerVertices = 0;
        _rangeLine.textureMode = LineTextureMode.Stretch;
        _rangeLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _rangeLine.receiveShadows = false;
        _rangeLine.alignment = LineAlignment.View;

        Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
        if (shader != null)
        {
            _rangeLineMaterial = new Material(shader) { name = "ParryRangeLine" };
            _rangeLine.material = _rangeLineMaterial;
        }
    }

    static void BuildBoxWireStrip(Vector3 center, Vector3 halfExtents, Quaternion rotation, Vector3[] outPoints)
    {
        Vector3 he = halfExtents;
        Vector3 c0 = center + rotation * new Vector3(-he.x, -he.y, -he.z);
        Vector3 c1 = center + rotation * new Vector3(he.x, -he.y, -he.z);
        Vector3 c2 = center + rotation * new Vector3(he.x, -he.y, he.z);
        Vector3 c3 = center + rotation * new Vector3(-he.x, -he.y, he.z);
        Vector3 c4 = center + rotation * new Vector3(-he.x, he.y, -he.z);
        Vector3 c5 = center + rotation * new Vector3(he.x, he.y, -he.z);
        Vector3 c6 = center + rotation * new Vector3(he.x, he.y, he.z);
        Vector3 c7 = center + rotation * new Vector3(-he.x, he.y, he.z);

        outPoints[0] = c0;
        outPoints[1] = c1;
        outPoints[2] = c2;
        outPoints[3] = c3;
        outPoints[4] = c0;
        outPoints[5] = c4;
        outPoints[6] = c5;
        outPoints[7] = c6;
        outPoints[8] = c7;
        outPoints[9] = c4;
        outPoints[10] = c5;
        outPoints[11] = c1;
        outPoints[12] = c2;
        outPoints[13] = c6;
        outPoints[14] = c7;
        outPoints[15] = c3;
    }
}
