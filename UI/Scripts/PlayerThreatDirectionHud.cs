using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Apex の足音インジケーターのように、プレイヤーへ敵対している敵の「方向」を画面中央のリング上に表示する。
/// ダメージ方向ではなく“近づいてきている敵の位置”を伝えるのが目的。
///
/// ・EnemyStance が敵対＆プレイヤーを認識中（IsAggroActive）の敵だけを対象にする。
/// ・カメラのヨーを基準に相対角を求め、その方向へ弧（チェブロン）を出す。
/// ・近いほど濃く・大きく、遠いほど薄くなる。<see cref="warnRadiusMeters"/> の外は表示しない。
///
/// Canvas・スプライトはすべてランタイム生成なので、プレイヤーかブートストラップの
/// GameObject にこのコンポーネントを1つ付けるだけで動く。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(120)]
public class PlayerThreatDirectionHud : MonoBehaviour
{
    [Header("検知")]
    [Tooltip("この XZ 距離内の敵対中の敵を表示する。")]
    [SerializeField, Min(1f)] float warnRadiusMeters = 20f;
    [Tooltip("これより近い敵は最大濃度で表示する。")]
    [SerializeField, Min(0.5f)] float fullIntensityDistanceMeters = 4f;
    [Tooltip("同時に表示する最大数。")]
    [SerializeField, Range(1, 12)] int maxMarkers = 6;
    [Tooltip("敵に気づかれていなくても（IsAggroActive でなくても）敵対中なら表示する。")]
    [SerializeField] bool showHostileEvenIfUnaware = false;

    [Header("見た目")]
    [Tooltip("画面中央からマーカーまでの距離（画面短辺に対する割合）。")]
    [SerializeField, Range(0.05f, 0.5f)] float ringRadiusRatio = 0.22f;
    [SerializeField, Min(8f)] float markerWidth = 150f;
    [SerializeField, Min(4f)] float markerHeight = 44f;
    [SerializeField] Color nearColor = new Color(1f, 0.16f, 0.16f, 0.92f);
    [SerializeField] Color farColor = new Color(1f, 0.45f, 0.2f, 0.28f);
    [Tooltip("表示・非表示の追従速度。大きいほどキビキビ。")]
    [SerializeField, Min(1f)] float fadeSpeed = 9f;
    [SerializeField] int sortingOrder = 31000;

    [Header("参照")]
    [Tooltip("プレイヤーの Transform。空なら Player タグから探す。")]
    [SerializeField] Transform player;
    [SerializeField] string playerTag = "Player";

    class Marker
    {
        public RectTransform Rotator;
        public RectTransform Body;
        public Image Image;
        public float Alpha;
        public float TargetAlpha;
        public float Angle;
        public bool UsedThisFrame;
        public int OwnerId;
        public bool HasColorOverride;
        public Color ColorOverride;
    }

    struct ThreatEntry
    {
        public float Angle;
        public float Intensity;
        public int OwnerId;
        public bool HasColor;
        public Color Color;
    }

    /// <summary>
    /// 今フレームで一番濃い脅威の強さ（0〜1）。近いほど 1 に近づく。
    /// マーカーの色分けと同じ値なので、カメラや音など他の演出をこれ1つで駆動できる。
    /// </summary>
    public float ThreatLevel01 { get; private set; }

    /// <summary>今フレームで表示対象になっている脅威の数。</summary>
    public int ThreatCount { get; private set; }

    static Sprite _sharedChevronSprite;

    readonly List<Marker> _markers = new();
    readonly List<ThreatEntry> _threats = new();

    Canvas _canvas;
    RectTransform _canvasRect;
    Camera _camera;

    void OnEnable()
    {
        EnsureCanvas();
    }

    void OnDisable()
    {
        for (int i = 0; i < _markers.Count; i++)
        {
            if (_markers[i].Rotator != null)
                _markers[i].Rotator.gameObject.SetActive(false);
        }
    }

    void LateUpdate()
    {
        Transform p = ResolvePlayer();
        if (p == null || _canvasRect == null)
        {
            HideAll();
            return;
        }

        Camera cam = ResolveCamera();
        if (cam == null)
        {
            HideAll();
            return;
        }

        CollectThreats(p.position, cam);
        ApplyMarkers();
    }

    void CollectThreats(Vector3 playerPos, Camera cam)
    {
        _threats.Clear();

        Vector3 camForward = cam.transform.forward;
        camForward.y = 0f;
        if (camForward.sqrMagnitude < 1e-6f)
            camForward = Vector3.forward;
        camForward.Normalize();

        CollectEnemyThreats(playerPos, camForward);
        CollectRegisteredThreats(playerPos, camForward);

        // 近い脅威を優先して残す。
        _threats.Sort((a, b) => b.Intensity.CompareTo(a.Intensity));
        if (_threats.Count > maxMarkers)
            _threats.RemoveRange(maxMarkers, _threats.Count - maxMarkers);

        ThreatCount = _threats.Count;
        ThreatLevel01 = _threats.Count > 0 ? _threats[0].Intensity : 0f;
    }

    void CollectEnemyThreats(Vector3 playerPos, Vector3 camForward)
    {
        IReadOnlyList<EnemyStance> active = EnemyStance.Active;
        if (active == null || active.Count == 0)
            return;

        for (int i = 0; i < active.Count; i++)
        {
            EnemyStance stance = active[i];
            if (stance == null || !stance.isActiveAndEnabled)
                continue;
            if (!stance.IsHostile)
                continue;
            if (!showHostileEvenIfUnaware && !stance.IsAggroActive)
                continue;

            if (TryBuildThreat(playerPos, camForward, stance.transform.position,
                               warnRadiusMeters, -1f, stance.GetInstanceID(),
                               hasColor: false, color: default, out ThreatEntry entry))
            {
                _threats.Add(entry);
            }
        }
    }

    /// <summary>
    /// EnemyStance を持たない脅威（転がる石球・落下物・罠など）。
    /// <see cref="PlayerThreatSourceRegistry"/> に登録されたものだけを見る。
    /// </summary>
    void CollectRegisteredThreats(Vector3 playerPos, Vector3 camForward)
    {
        IReadOnlyList<IPlayerThreatSource> sources = PlayerThreatSourceRegistry.Active;
        if (sources == null || sources.Count == 0)
            return;

        for (int i = 0; i < sources.Count; i++)
        {
            IPlayerThreatSource source = sources[i];
            if (source == null || !source.IsThreatActive)
                continue;

            Transform t = source.ThreatTransform;
            if (t == null)
                continue;

            float radius = source.ThreatWarnRadiusOverride;
            if (radius <= 0f)
                radius = warnRadiusMeters;

            Color color = source.ThreatColorOverride;
            bool hasColor = color.a > 0f;

            if (TryBuildThreat(playerPos, camForward, t.position,
                               radius, source.ThreatIntensityOverride, t.GetInstanceID(),
                               hasColor, color, out ThreatEntry entry))
            {
                _threats.Add(entry);
            }
        }
    }

    bool TryBuildThreat(Vector3 playerPos, Vector3 camForward, Vector3 targetPos,
                        float radius, float intensityOverride, int ownerId,
                        bool hasColor, Color color, out ThreatEntry entry)
    {
        entry = default;

        Vector3 d = targetPos - playerPos;
        d.y = 0f;
        float sqr = d.sqrMagnitude;
        if (sqr > radius * radius || sqr < 1e-6f)
            return false;

        float dist = Mathf.Sqrt(sqr);
        float intensity = intensityOverride >= 0f
            ? Mathf.Clamp01(intensityOverride)
            : Mathf.Clamp01(Mathf.InverseLerp(radius, fullIntensityDistanceMeters, dist));

        // カメラ前方を 0 度として、時計回りの角度を求める。
        Vector3 dir = d / dist;

        entry = new ThreatEntry
        {
            Angle = Vector3.SignedAngle(camForward, dir, Vector3.up),
            Intensity = intensity,
            OwnerId = ownerId,
            HasColor = hasColor,
            Color = color,
        };
        return true;
    }

    void ApplyMarkers()
    {
        for (int i = 0; i < _markers.Count; i++)
            _markers[i].UsedThisFrame = false;

        float ringRadius = Mathf.Min(_canvasRect.rect.width, _canvasRect.rect.height) * ringRadiusRatio;

        for (int i = 0; i < _threats.Count; i++)
        {
            ThreatEntry threat = _threats[i];
            Marker marker = AcquireMarker(threat.OwnerId);
            marker.UsedThisFrame = true;
            marker.OwnerId = threat.OwnerId;
            marker.TargetAlpha = threat.Intensity;
            marker.Angle = threat.Angle;
            marker.HasColorOverride = threat.HasColor;
            marker.ColorOverride = threat.Color;

            // Z 軸回転は反時計回りなので符号を反転する（右にいる敵は画面右に出す）。
            marker.Rotator.localRotation = Quaternion.Euler(0f, 0f, -threat.Angle);
            marker.Body.anchoredPosition = new Vector2(0f, ringRadius);
            marker.Body.sizeDelta = new Vector2(markerWidth, markerHeight);
        }

        for (int i = _markers.Count - 1; i >= 0; i--)
        {
            Marker marker = _markers[i];
            if (!marker.UsedThisFrame)
                marker.TargetAlpha = 0f;

            marker.Alpha = Mathf.Lerp(marker.Alpha, marker.TargetAlpha, 1f - Mathf.Exp(-fadeSpeed * Time.unscaledDeltaTime));

            if (marker.Alpha <= 0.004f && marker.TargetAlpha <= 0f)
            {
                marker.Alpha = 0f;
                marker.OwnerId = 0;
                marker.HasColorOverride = false;
                if (marker.Rotator.gameObject.activeSelf)
                    marker.Rotator.gameObject.SetActive(false);
                continue;
            }

            if (!marker.Rotator.gameObject.activeSelf)
                marker.Rotator.gameObject.SetActive(true);

            Color c;
            if (marker.HasColorOverride)
            {
                // 指定色は RGB だけ使い、濃さの出方は敵マーカーと揃える。
                c = marker.ColorOverride;
                c.a = Mathf.Lerp(farColor.a, nearColor.a, marker.TargetAlpha) * marker.ColorOverride.a;
            }
            else
            {
                c = Color.Lerp(farColor, nearColor, marker.TargetAlpha);
            }

            c.a *= marker.Alpha;
            marker.Image.color = c;

            float scale = Mathf.Lerp(0.82f, 1.12f, marker.TargetAlpha) * Mathf.Lerp(0.85f, 1f, marker.Alpha);
            marker.Body.localScale = new Vector3(scale, scale, 1f);
        }
    }

    Marker AcquireMarker(int ownerId)
    {
        for (int i = 0; i < _markers.Count; i++)
        {
            if (_markers[i].OwnerId == ownerId && !_markers[i].UsedThisFrame)
                return _markers[i];
        }

        for (int i = 0; i < _markers.Count; i++)
        {
            if (!_markers[i].UsedThisFrame && _markers[i].TargetAlpha <= 0.001f)
                return _markers[i];
        }

        if (_markers.Count < maxMarkers)
            return CreateMarker();

        // 全部使用中なら最も薄いものを流用する。
        Marker weakest = _markers[0];
        for (int i = 1; i < _markers.Count; i++)
        {
            if (_markers[i].Alpha < weakest.Alpha)
                weakest = _markers[i];
        }

        return weakest;
    }

    Marker CreateMarker()
    {
        var rotatorGo = new GameObject($"ThreatMarker_{_markers.Count}", typeof(RectTransform));
        var rotator = (RectTransform)rotatorGo.transform;
        rotator.SetParent(_canvasRect, false);
        rotator.anchorMin = rotator.anchorMax = new Vector2(0.5f, 0.5f);
        rotator.pivot = new Vector2(0.5f, 0.5f);
        rotator.anchoredPosition = Vector2.zero;
        rotator.sizeDelta = Vector2.zero;

        var bodyGo = new GameObject("Body", typeof(RectTransform), typeof(Image));
        var body = (RectTransform)bodyGo.transform;
        body.SetParent(rotator, false);
        body.anchorMin = body.anchorMax = new Vector2(0.5f, 0.5f);
        body.pivot = new Vector2(0.5f, 0f);
        body.sizeDelta = new Vector2(markerWidth, markerHeight);

        var image = bodyGo.GetComponent<Image>();
        image.sprite = EnsureChevronSprite();
        image.type = Image.Type.Simple;
        image.raycastTarget = false;
        image.color = Color.clear;

        var marker = new Marker
        {
            Rotator = rotator,
            Body = body,
            Image = image,
            Alpha = 0f,
            TargetAlpha = 0f,
        };
        rotatorGo.SetActive(false);
        _markers.Add(marker);
        return marker;
    }

    void HideAll()
    {
        ThreatLevel01 = 0f;
        ThreatCount = 0;
        for (int i = 0; i < _markers.Count; i++)
        {
            _markers[i].TargetAlpha = 0f;
            _markers[i].Alpha = 0f;
            _markers[i].OwnerId = 0;
            if (_markers[i].Rotator != null && _markers[i].Rotator.gameObject.activeSelf)
                _markers[i].Rotator.gameObject.SetActive(false);
        }
    }

    Transform ResolvePlayer()
    {
        if (player != null)
            return player;
        GameObject p = GameObject.FindGameObjectWithTag(playerTag);
        player = p != null ? p.transform : null;
        return player;
    }

    Camera ResolveCamera()
    {
        if (_camera != null && _camera.isActiveAndEnabled)
            return _camera;
        _camera = Camera.main;
        return _camera;
    }

    void EnsureCanvas()
    {
        if (_canvas != null)
            return;

        var go = new GameObject("ThreatDirectionCanvas", typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);

        _canvas = go.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = sortingOrder;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        _canvasRect = (RectTransform)go.transform;
    }

    /// <summary>
    /// 中央が濃く両端がぼける「弧」風のスプライトをコード生成する（テクスチャアセット不要）。
    /// </summary>
    static Sprite EnsureChevronSprite()
    {
        if (_sharedChevronSprite != null)
            return _sharedChevronSprite;

        const int W = 128;
        const int H = 32;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            name = "ThreatChevron",
        };

        var pixels = new Color32[W * H];
        for (int y = 0; y < H; y++)
        {
            float v = (y + 0.5f) / H;            // 0 = 内側, 1 = 外側
            for (int x = 0; x < W; x++)
            {
                float u = (x + 0.5f) / W;        // 0..1（中央 = 0.5）
                float lateral = Mathf.Abs(u - 0.5f) * 2f;   // 0 = 中央, 1 = 端

                // 中央が外へ膨らむ弧の形。lateral が大きいほど帯が内側へ下がる。
                float arc = 1f - lateral * lateral;
                float band = 1f - Mathf.Abs(v - (0.35f + arc * 0.4f)) / 0.34f;
                float a = Mathf.Clamp01(band) * Mathf.Clamp01(arc);
                a = Mathf.Pow(a, 0.75f);

                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f);
                pixels[y * W + x] = new Color32(255, 255, 255, alpha);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        _sharedChevronSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, W, H),
            new Vector2(0.5f, 0f),
            100f,
            0,
            SpriteMeshType.FullRect);
        _sharedChevronSprite.name = "ThreatChevronSprite";
        return _sharedChevronSprite;
    }
}
