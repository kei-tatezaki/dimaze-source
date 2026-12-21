using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 命中ワールド座標を Overlay Canvas 上へ投影するダメージ数字。
/// インスタンスと桁 Image は破棄せず、DamagePopupSpawner のプールへ戻す。
/// backdropColor を渡すと「爆発演出」になる（妖怪ウォッチのクリティカル風:
/// ギザギザの爆発 + 放射線 + 衝撃リング + 火花、数字がドンと弾ける）。色は本クラスの burst*Color を使う。
/// </summary>
public sealed class DamagePopup : MonoBehaviour
{
    /// <summary>小数点も1文字として並べるため、桁数ではなくグリフ数で確保する。</summary>
    const int MaxDigits = 8;
    const int DecimalPlaces = 1;
    /// <summary>ON: ダメージの数字を整数で出す（2026-11-16）。OFF で前の小数 1 桁。</summary>
    public static bool IntegerNumbers = true;
    const int MaxSparkles = 10;

    [Header("--- プレハブ設定 ---")]
    public Sprite[] outlineSprites;
    public Sprite[] fillSprites;

    [Header("--- 小数点グリフ（未設定なら丸ドットを自動生成） ---")]
    public Sprite decimalPointOutlineSprite;
    public Sprite decimalPointFillSprite;

    [Header("--- 表示設定 ---")]
    [SerializeField, Min(8f)] float digitSizePixels = 84f;
    [SerializeField, Min(1f)] float spacingPixels = 60f;
    [SerializeField] Color outlineColor = new(0.06f, 0.05f, 0.12f, 1f);
    [SerializeField] Color fillColor = Color.white;
    [SerializeField, Min(1f)] float outlineScaleMultiplier = 1.08f;

    [Header("--- 小数点の見た目 ---")]
    [Tooltip("数字1文字ぶんの送り幅に対する、小数点の送り幅の比率。")]
    [SerializeField, Range(0.2f, 1f)] float decimalPointAdvanceRatio = 0.45f;
    [Tooltip("数字の高さに対する、小数点の大きさの比率。")]
    [SerializeField, Range(0.1f, 0.6f)] float decimalPointSizeRatio = 0.26f;
    [Tooltip("数字の高さに対する、小数点を下げる量の比率。")]
    [SerializeField, Range(0f, 0.6f)] float decimalPointBaselineRatio = 0.3f;

    [Header("--- 爆発演出（Play の backdropColor 指定時だけ） ---")]
    [Tooltip("爆発の外側の縁取り（ほぼ黒）。")]
    [SerializeField] Color burstOutlineColor = new(0.14f, 0.02f, 0.02f, 1f);
    [Tooltip("爆発のトゲ（黄）。")]
    [SerializeField] Color burstEdgeColor = new(1f, 0.84f, 0.10f, 1f);
    [Tooltip("爆発の本体（赤）。")]
    [SerializeField] Color burstBodyColor = new(0.93f, 0.10f, 0.06f, 1f);
    [Tooltip("爆発の中心（橙）。")]
    [SerializeField] Color burstCoreColor = new(1f, 0.46f, 0.08f, 1f);
    [SerializeField] Color rayColor = new(1f, 0.95f, 0.65f, 1f);
    [SerializeField] Color ringColor = new(1f, 0.95f, 0.75f, 1f);
    [SerializeField] Color sparkColor = new(1f, 0.93f, 0.5f, 1f);
    [Tooltip("強調時の数字の縁取り色（暗い茶）。")]
    [SerializeField] Color emphasisOutlineColor = new(0.20f, 0.03f, 0.02f, 1f);
    [Tooltip("強調時の数字の縁取りの太さ（通常は outlineScaleMultiplier）。")]
    [SerializeField, Min(1f)] float emphasisOutlineScale = 1.2f;
    [Tooltip("爆発の幅 = 数字の幅 × この値 + 下の加算。")]
    [SerializeField, Min(1f)] float burstWidthPerNumber = 1.0f;
    [SerializeField, Min(0f)] float burstWidthPadding = 80f;
    [Tooltip("爆発の高さ = 数字の高さ × この値。")]
    [SerializeField, Min(1f)] float burstHeightRatio = 1.6f;
    [SerializeField, Range(0, MaxSparkles)] int sparkCount = 9;
    [SerializeField, Min(0f)] float sparkTravelPixels = 85f;
    [SerializeField, Min(0.1f)] float sparkSeconds = 0.5f;
    [Tooltip("強調時は表示時間をこの倍率で伸ばす。")]
    [SerializeField, Min(1f)] float emphasisLifetimeScale = 1.1f;
    [Tooltip("着弾時の最大拡大（ドンと出て戻る）。")]
    [SerializeField, Min(1f)] float emphasisPunchScale = 1.25f;
    [Tooltip("数字全体の傾き（度）。")]
    [SerializeField] float emphasisTiltDegrees = -5f;

    static Sprite _generatedDotSprite;
    static Sprite _burstOuterSprite;
    static Sprite _burstBodySprite;
    static Sprite _burstCoreSprite;
    static Sprite _raysSprite;
    static Sprite _ringSprite;
    static Sprite _starSprite;

    [Header("--- 演出 ---")]
    [SerializeField, Min(0.05f)] float lifetimeSeconds = 0.9f;
    [SerializeField, Min(0f)] float risePixelsPerSecond = 110f;
    [SerializeField, Min(0.1f)] float initialScale = 0.85f;
    [SerializeField, Min(0.1f)] float peakScale = 1.05f;
    [SerializeField, Min(0f)] float scaleUpDuration = 0.1f;

    readonly Image[] _outlines = new Image[MaxDigits];
    readonly Image[] _fills = new Image[MaxDigits];
    readonly Image[] _sparks = new Image[MaxSparkles];
    readonly float[] _sparkAngle = new float[MaxSparkles];
    readonly float[] _sparkSpin = new float[MaxSparkles];
    readonly float[] _sparkSize = new float[MaxSparkles];
    readonly float[] _sparkSpeed = new float[MaxSparkles];
    Image _rays;
    Image _ring;
    Image _burstOutline;
    Image _burstEdge;
    Image _burstBody;
    Image _burstCore;
    bool _emphasis;
    float _numberWidth;
    float _burstW;
    float _burstH;
    float _life;
    float _rise;
    float _spinSeed;
    Vector2 _jitter;
    static bool _jitterFlip;

    RectTransform _rectTransform;
    RectTransform _canvasRect;
    Canvas _canvas;
    Camera _camera;
    Action<DamagePopup> _release;
    Vector3 _worldHitPosition;
    Color _activeFillColor;
    Color _activeOutlineColor;
    float _displayScale;
    float _elapsed;
    bool _playing;
    bool _screenVisible;

    public void Initialize(DamagePopup template, Canvas canvas, Action<DamagePopup> release)
    {
        _rectTransform = (RectTransform)transform;
        _canvas = canvas;
        _canvasRect = canvas != null ? canvas.transform as RectTransform : null;
        _release = release;

        if (template != null)
            CopySettingsFrom(template);

        EnsureDigitImages();
        gameObject.SetActive(false);
    }

    public void Play(float amount, Vector3 worldHitPosition, float displayScale = 1f, Color? fillOverride = null, Color? backdropColor = null)
    {
        if (amount < 0f || outlineSprites == null || fillSprites == null   // 0 も「0」と出す（2026-11-14）
            || outlineSprites.Length < 10 || fillSprites.Length < 10)
        {
            _release?.Invoke(this);
            return;
        }

        _camera = Camera.main;
        _worldHitPosition = worldHitPosition;
        _displayScale = Mathf.Clamp(displayScale * SizeMul, 0.5f, 1.35f * SizeMul);
        _emphasis = backdropColor.HasValue && _burstEdge != null;
        _activeFillColor = fillOverride ?? fillColor;
        _activeOutlineColor = _emphasis ? emphasisOutlineColor : outlineColor;
        _elapsed = 0f;
        _playing = true;

        // 毎回同じ位置に重ならないよう、左右交互に少しずらす（画面上のピクセル単位）
        _jitterFlip = !_jitterFlip;
        float side = _jitterFlip ? 1f : -1f;
        _jitter = new Vector2(
            side * UnityEngine.Random.Range(0.35f, 1f) * (_emphasis ? 75f : 60f),
            UnityEngine.Random.Range(-0.5f, 1f) * (_emphasis ? 40f : 30f));

        SetNumber(amount);
        SetupEmphasis();
        _life = (_emphasis ? lifetimeSeconds * emphasisLifetimeScale : lifetimeSeconds) * LifetimeMul;
        _rise = _emphasis ? risePixelsPerSecond * 0.9f : risePixelsPerSecond;
        // 効いていない一撃（DamageResistMark）: 上がらず、力なく下へ沈む（2026-11-11）
        if (DamageResistMark.ConsumeSink())
            _rise = -risePixelsPerSecond * 0.45f;
        if (!_emphasis)
            _rectTransform.localRotation = Quaternion.identity;
        gameObject.SetActive(true);
        UpdateScreenPosition();
        ApplyVisuals(0f);
    }

    public void StopAndRelease()
    {
        if (!_playing && !gameObject.activeSelf)
            return;

        _playing = false;
        gameObject.SetActive(false);
        _release?.Invoke(this);
    }

    void Update()
    {
        if (!_playing)
            return;

        if (_camera == null)
            _camera = Camera.main;

        _elapsed += Time.unscaledDeltaTime;
        if (_elapsed >= _life)
        {
            StopAndRelease();
            return;
        }

        UpdateScreenPosition();
        ApplyVisuals(_elapsed);
    }

    void CopySettingsFrom(DamagePopup source)
    {
        outlineSprites = source.outlineSprites;
        fillSprites = source.fillSprites;
        decimalPointOutlineSprite = source.decimalPointOutlineSprite;
        decimalPointFillSprite = source.decimalPointFillSprite;
        decimalPointAdvanceRatio = source.decimalPointAdvanceRatio;
        decimalPointSizeRatio = source.decimalPointSizeRatio;
        decimalPointBaselineRatio = source.decimalPointBaselineRatio;
        digitSizePixels = source.digitSizePixels;
        spacingPixels = source.spacingPixels;
        outlineColor = source.outlineColor;
        fillColor = source.fillColor;
        outlineScaleMultiplier = source.outlineScaleMultiplier;
        lifetimeSeconds = source.lifetimeSeconds;
        risePixelsPerSecond = source.risePixelsPerSecond;
        initialScale = source.initialScale;
        peakScale = source.peakScale;
        scaleUpDuration = source.scaleUpDuration;
        burstOutlineColor = source.burstOutlineColor;
        burstEdgeColor = source.burstEdgeColor;
        burstBodyColor = source.burstBodyColor;
        burstCoreColor = source.burstCoreColor;
        rayColor = source.rayColor;
        ringColor = source.ringColor;
        sparkColor = source.sparkColor;
        emphasisOutlineColor = source.emphasisOutlineColor;
        emphasisOutlineScale = source.emphasisOutlineScale;
        burstWidthPerNumber = source.burstWidthPerNumber;
        burstWidthPadding = source.burstWidthPadding;
        burstHeightRatio = source.burstHeightRatio;
        sparkCount = source.sparkCount;
        sparkTravelPixels = source.sparkTravelPixels;
        sparkSeconds = source.sparkSeconds;
        emphasisLifetimeScale = source.emphasisLifetimeScale;
        emphasisPunchScale = source.emphasisPunchScale;
        emphasisTiltDegrees = source.emphasisTiltDegrees;
    }

    static Image MakeLayer(string layerName, Transform parent, Sprite sprite)
    {
        Image img = CreateImage(layerName, parent);
        img.sprite = sprite;
        img.type = Image.Type.Simple;
        img.preserveAspect = false;
        img.gameObject.SetActive(false);
        return img;
    }

    void EnsureDigitImages()
    {
        // 描画順: 放射線 → 衝撃リング → 爆発(縁取り→黄→赤→橙) → 数字 → 火花
        if (_rays == null)
        {
            _rays = MakeLayer("Rays", _rectTransform, ResolveRaysSprite());
            _ring = MakeLayer("Ring", _rectTransform, ResolveRingSprite());
            _burstOutline = MakeLayer("BurstOutline", _rectTransform, ResolveBurstOuterSprite());
            _burstEdge = MakeLayer("BurstEdge", _rectTransform, ResolveBurstOuterSprite());
            _burstBody = MakeLayer("BurstBody", _rectTransform, ResolveBurstBodySprite());
            _burstCore = MakeLayer("BurstCore", _rectTransform, ResolveBurstCoreSprite());
        }

        for (int i = 0; i < MaxDigits; i++)
        {
            if (_outlines[i] != null)
                continue;

            RectTransform slot = CreateRect($"Digit_{i}", _rectTransform);
            Image outline = CreateImage("Outline", slot);
            Image fill = CreateImage("Fill", slot);
            _outlines[i] = outline;
            _fills[i] = fill;
        }

        for (int i = 0; i < MaxSparkles; i++)
        {
            if (_sparks[i] != null)
                continue;
            _sparks[i] = MakeLayer($"Spark_{i}", _rectTransform, ResolveStarSprite());
        }
    }

    void SetNumber(float amount)
    {
        // 小数点も1グリフとして並べるので、送り幅は文字ごとに変える。
        // 2026-11-16 本人「整数にする」: 他のゲームと同じく整数で出す。0 は「0」、0 より大きいのに丸めて 0 になる時は「1」
        string text = IntegerNumbers
            ? (amount <= 0f ? "0" : Mathf.Max(1, Mathf.RoundToInt(amount)).ToString())
            : Mathf.Max(0f, amount).ToString("F" + DecimalPlaces);
        int count = Mathf.Min(text.Length, MaxDigits);
        float outlineScale = _emphasis ? emphasisOutlineScale : outlineScaleMultiplier;

        float totalWidth = 0f;
        for (int i = 0; i < count; i++)
            totalWidth += AdvanceFor(text[i]);

        _numberWidth = totalWidth;
        float cursor = -totalWidth * 0.5f;

        for (int i = 0; i < MaxDigits; i++)
        {
            bool visible = i < count;
            _outlines[i].gameObject.SetActive(visible);
            _fills[i].gameObject.SetActive(visible);
            if (!visible)
                continue;

            char c = text[i];
            bool isPoint = c == '.' || c == ',';
            float advance = AdvanceFor(c);

            RectTransform outlineRect = (RectTransform)_outlines[i].transform;
            RectTransform fillRect = (RectTransform)_fills[i].transform;

            float y = isPoint ? -digitSizePixels * decimalPointBaselineRatio : 0f;
            Vector2 position = new(cursor + advance * 0.5f, y);
            cursor += advance;

            float size = isPoint ? digitSizePixels * decimalPointSizeRatio : digitSizePixels;

            outlineRect.anchoredPosition = position;
            fillRect.anchoredPosition = position;
            outlineRect.sizeDelta = Vector2.one * size * outlineScale;
            fillRect.sizeDelta = Vector2.one * size;

            if (isPoint)
            {
                Sprite dot = ResolveDotSprite();
                _outlines[i].sprite = decimalPointOutlineSprite != null ? decimalPointOutlineSprite : dot;
                _fills[i].sprite = decimalPointFillSprite != null ? decimalPointFillSprite : dot;
            }
            else
            {
                int number = Mathf.Clamp(c - '0', 0, 9);
                _outlines[i].sprite = outlineSprites[number];
                _fills[i].sprite = fillSprites[number];
            }

            _outlines[i].color = _activeOutlineColor;
            _fills[i].color = _activeFillColor;
        }
    }

    void SetupEmphasis()
    {
        SetExtrasActive(_emphasis);
        if (!_emphasis)
            return;

        _burstW = _numberWidth * burstWidthPerNumber + burstWidthPadding;
        _burstH = digitSizePixels * burstHeightRatio;
        _spinSeed = UnityEngine.Random.value;

        Place(_burstOutline, _burstW * 1.10f, _burstH * 1.12f);
        Place(_burstEdge, _burstW, _burstH);
        Place(_burstBody, _burstW * 0.80f, _burstH * 0.78f);
        Place(_burstCore, _burstW * 0.52f, _burstH * 0.52f);
        Place(_rays, _burstW * 1.35f, _burstH * 1.5f);
        Place(_ring, _burstW * 0.9f, _burstH * 0.9f);

        _burstOutline.color = burstOutlineColor;
        _burstEdge.color = burstEdgeColor;
        _burstBody.color = burstBodyColor;
        _burstCore.color = burstCoreColor;
        _rays.color = rayColor;
        _ring.color = ringColor;

        // 火花の飛ぶ向き・大きさ
        int n = Mathf.Clamp(sparkCount, 0, MaxSparkles);
        for (int i = 0; i < n; i++)
        {
            _sparkAngle[i] = (360f / Mathf.Max(1, n)) * i + UnityEngine.Random.Range(-14f, 14f);
            _sparkSpin[i] = UnityEngine.Random.Range(-420f, 420f);
            _sparkSize[i] = UnityEngine.Random.Range(16f, 32f);
            _sparkSpeed[i] = UnityEngine.Random.Range(0.75f, 1.2f);
        }
    }

    void SetExtrasActive(bool on)
    {
        if (_rays == null)
            return;
        _rays.gameObject.SetActive(on);
        _ring.gameObject.SetActive(on);
        _burstOutline.gameObject.SetActive(on);
        _burstEdge.gameObject.SetActive(on);
        _burstBody.gameObject.SetActive(on);
        _burstCore.gameObject.SetActive(on);
        for (int i = 0; i < MaxSparkles; i++)
        {
            if (_sparks[i] != null)
                _sparks[i].gameObject.SetActive(on && i < sparkCount);
        }
    }

    static void Place(Image image, float w, float h)
    {
        if (image == null)
            return;
        RectTransform r = (RectTransform)image.transform;
        r.anchoredPosition = Vector2.zero;
        r.sizeDelta = new Vector2(w, h);
    }

    // ---- 実行時生成スプライト ------------------------------------------

    static Texture2D NewTexture(int size)
    {
        return new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
    }

    static Sprite ToSprite(Texture2D tex, string spriteName)
    {
        tex.Apply(false, true);
        Sprite s = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        s.name = spriteName;
        s.hideFlags = HideFlags.HideAndDontSave;
        return s;
    }

    /// <summary>
    /// ギザギザの爆発（トゲ星）。トゲごとに長さと角度をずらして「爆発っぽい」不揃いさを出す。
    /// 中心が明るく外が少し暗い。色は Image.color で掛ける。
    /// </summary>
    static Sprite MakeBurst(string spriteName, int points, float innerRatio, float tipMin, int seed)
    {
        const int size = 256;
        int n = points * 2;
        var rnd = new System.Random(seed);
        var ang = new float[n];
        var rad = new float[n];
        for (int i = 0; i < n; i++)
        {
            float jitter = ((float)rnd.NextDouble() - 0.5f) * 0.3f;
            ang[i] = Mathf.PI * 2f * (i + 0.5f + jitter) / n;
            bool tip = (i & 1) == 0;
            rad[i] = tip
                ? Mathf.Lerp(tipMin, 1f, (float)rnd.NextDouble())
                : innerRatio * Mathf.Lerp(0.88f, 1.12f, (float)rnd.NextDouble());
        }

        Texture2D tex = NewTexture(size);
        var pixels = new Color32[size * size];
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / c;
                float dy = (y - c) / c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float th = Mathf.Atan2(dy, dx);
                if (th < 0f)
                    th += Mathf.PI * 2f;

                // th を挟む2頂点を探す
                int i1 = -1;
                for (int i = 0; i < n; i++)
                {
                    if (ang[i] > th) { i1 = i; break; }
                }
                int a, b;
                if (i1 == -1) { a = n - 1; b = 0; }
                else if (i1 == 0) { a = n - 1; b = 0; }
                else { a = i1 - 1; b = i1; }
                Vector2 p0 = new Vector2(Mathf.Cos(ang[a]), Mathf.Sin(ang[a])) * rad[a];
                Vector2 p1 = new Vector2(Mathf.Cos(ang[b]), Mathf.Sin(ang[b])) * rad[b];
                Vector2 d = new Vector2(Mathf.Cos(th), Mathf.Sin(th));
                Vector2 e = p1 - p0;
                float denom = d.x * e.y - d.y * e.x;
                float rb = Mathf.Abs(denom) < 1e-5f ? 0f : (p0.x * e.y - p0.y * e.x) / denom;
                if (rb < 0f)
                    rb = 0f;

                float alpha = Mathf.Clamp01((rb - r) * c / 1.6f);
                float shade = 1f - 0.22f * Mathf.Clamp01(r / Mathf.Max(0.001f, rb));
                byte g = (byte)(Mathf.Clamp01(shade) * 255f);
                pixels[y * size + x] = new Color32(g, g, g, (byte)(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        return ToSprite(tex, spriteName);
    }

    static Sprite ResolveBurstOuterSprite() =>
        _burstOuterSprite != null ? _burstOuterSprite : (_burstOuterSprite = MakeBurst("DamageBurstOuter", 14, 0.42f, 0.80f, 7));

    static Sprite ResolveBurstBodySprite() =>
        _burstBodySprite != null ? _burstBodySprite : (_burstBodySprite = MakeBurst("DamageBurstBody", 12, 0.48f, 0.84f, 21));

    static Sprite ResolveBurstCoreSprite() =>
        _burstCoreSprite != null ? _burstCoreSprite : (_burstCoreSprite = MakeBurst("DamageBurstCore", 9, 0.54f, 0.86f, 5));

    /// <summary>放射状の集中線（細いクサビ状）。</summary>
    static Sprite ResolveRaysSprite()
    {
        if (_raysSprite != null)
            return _raysSprite;

        const int size = 256;
        const int rays = 26;
        Texture2D tex = NewTexture(size);
        var pixels = new Color32[size * size];
        float c = (size - 1) * 0.5f;
        var lens = new float[rays];
        var wid = new float[rays];
        var rnd = new System.Random(33);
        for (int i = 0; i < rays; i++)
        {
            lens[i] = Mathf.Lerp(0.55f, 1f, (float)rnd.NextDouble());
            wid[i] = Mathf.Lerp(0.10f, 0.32f, (float)rnd.NextDouble());
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / c;
                float dy = (y - c) / c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float th = Mathf.Atan2(dy, dx);
                if (th < 0f)
                    th += Mathf.PI * 2f;
                float k = th / (Mathf.PI * 2f) * rays;
                int idx = Mathf.Clamp(Mathf.FloorToInt(k), 0, rays - 1);
                float f = k - Mathf.Floor(k);
                float dist = Mathf.Abs(f - 0.5f);
                float half = wid[idx] * 0.5f * Mathf.Clamp01(1.15f - r);
                float inRay = Mathf.Clamp01((half - dist) * 14f);
                float radial = Mathf.SmoothStep(0.22f, 0.42f, r) * (1f - Mathf.SmoothStep(lens[idx] * 0.7f, lens[idx], r));
                float a = inRay * radial;
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
        }
        tex.SetPixels32(pixels);
        _raysSprite = ToSprite(tex, "DamageRays");
        return _raysSprite;
    }

    /// <summary>衝撃波リング。</summary>
    static Sprite ResolveRingSprite()
    {
        if (_ringSprite != null)
            return _ringSprite;

        const int size = 256;
        Texture2D tex = NewTexture(size);
        var pixels = new Color32[size * size];
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / c;
                float dy = (y - c) / c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - Mathf.Abs(r - 0.88f) / 0.09f);
                a *= a;
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        tex.SetPixels32(pixels);
        _ringSprite = ToSprite(tex, "DamageRing");
        return _ringSprite;
    }

    /// <summary>4方向に尖った火花。</summary>
    static Sprite ResolveStarSprite()
    {
        if (_starSprite != null)
            return _starSprite;

        const int size = 64;
        Texture2D tex = NewTexture(size);
        var pixels = new Color32[size * size];
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = Mathf.Abs((x - c) / c);
                float ny = Mathf.Abs((y - c) / c);
                float m = Mathf.Pow(nx, 0.6667f) + Mathf.Pow(ny, 0.6667f);
                float body = Mathf.Clamp01((1f - m) * 5f);
                float core = Mathf.Clamp01(1f - Mathf.Sqrt(nx * nx + ny * ny) * 2.4f);
                float a = Mathf.Clamp01(body + core * 0.6f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        tex.SetPixels32(pixels);
        _starSprite = ToSprite(tex, "DamageSpark");
        return _starSprite;
    }

    float AdvanceFor(char c) =>
        c == '.' || c == ','
            ? spacingPixels * decimalPointAdvanceRatio
            : spacingPixels;

    /// <summary>小数点用スプライトが未設定のときに使う、丸ドットの実行時生成。</summary>
    static Sprite ResolveDotSprite()
    {
        if (_generatedDotSprite != null)
            return _generatedDotSprite;

        const int size = 32;
        Texture2D tex = NewTexture(size);
        float center = (size - 1) * 0.5f;
        float radius = size * 0.5f - 1f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
                // 縁1pxでアルファを落として、拡大してもギザギザを出さない。
                float a = Mathf.Clamp01(radius - d);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        tex.SetPixels32(pixels);
        _generatedDotSprite = ToSprite(tex, "GeneratedDecimalPoint");
        return _generatedDotSprite;
    }

    // 2026-11-14 本人「ダメージが目に入らない。プレイしてて一回もダメージに目がいかない」
    // → 大きく（×1.35）・長く（×1.5）・照準の方へ 35% 寄せる
    public static float SizeMul = 1.35f, LifetimeMul = 1.5f, PullToCrosshair = 0.35f;

    void UpdateScreenPosition()
    {
        if (_camera == null || _canvasRect == null)
            return;

        Vector3 screen = _camera.WorldToScreenPoint(_worldHitPosition);
        // 照準（画面の真ん中）の方へ寄せる（2026-11-14）。敵の頭の上は照準から遠く、戦っている間に目に入らなかった
        if (screen.z > 0f && PullToCrosshair > 0f)
        {
            Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            Vector2 p = Vector2.Lerp(new Vector2(screen.x, screen.y), center, PullToCrosshair);
            screen.x = p.x; screen.y = p.y;
        }
        _screenVisible = screen.z > 0f
            && screen.x >= 0f && screen.x <= Screen.width
            && screen.y >= 0f && screen.y <= Screen.height;

        if (!_screenVisible)
        {
            _rectTransform.localScale = Vector3.zero;
            return;
        }

        Camera canvasCamera = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? _canvas.worldCamera
            : null;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvasRect, screen, canvasCamera, out Vector2 localPoint))
        {
            localPoint += _jitter;
            localPoint.y += _rise * _elapsed;
            _rectTransform.anchoredPosition = localPoint;
        }
    }

    void ApplyVisuals(float elapsed)
    {
        if (_emphasis)
        {
            ApplyEmphasisVisuals(elapsed);
            return;
        }

        float scaleT = scaleUpDuration > 0f ? Mathf.Clamp01(elapsed / scaleUpDuration) : 1f;
        float scale = Mathf.Lerp(initialScale, peakScale, scaleT) * _displayScale;
        float alpha = 1f - Mathf.Clamp01(elapsed / _life);

        _rectTransform.localScale = _screenVisible ? Vector3.one * scale : Vector3.zero;
        ApplyDigitColors(alpha);
    }

    void ApplyDigitColors(float alpha)
    {
        for (int i = 0; i < MaxDigits; i++)
        {
            if (!_outlines[i].gameObject.activeSelf)
                continue;

            Color outline = _activeOutlineColor;
            outline.a *= alpha;
            _outlines[i].color = outline;

            Color fill = _activeFillColor;
            fill.a *= alpha;
            _fills[i].color = fill;
        }
    }

    /// <summary>0→オーバーシュート→1 に弾むスケール（lag 秒遅らせる）。</summary>
    static float Pop(float elapsed, float lag, float peak)
    {
        float e = Mathf.Max(0f, elapsed - lag);
        if (elapsed < lag)
            return 0f;
        if (e < 0.05f)
            return Mathf.Lerp(0.1f, peak, e / 0.05f);
        if (e < 0.2f)
        {
            float k = (e - 0.05f) / 0.15f;
            k = k * k * (3f - 2f * k);
            return Mathf.Lerp(peak, 1f, k);
        }
        return 1f + 0.05f * Mathf.Min(1f, (e - 0.2f) / 0.6f);
    }

    static void SetLayer(Image img, float scaleX, float scaleY, float rotation, Color color, float alpha)
    {
        if (img == null)
            return;
        RectTransform r = (RectTransform)img.transform;
        r.localScale = new Vector3(scaleX, scaleY, 1f);
        r.localRotation = Quaternion.Euler(0f, 0f, rotation);
        color.a *= alpha;
        img.color = color;
    }

    void ApplyEmphasisVisuals(float elapsed)
    {
        // 全体: ドンと弾けて戻る。傾きをつけ、最初は左右にぶるっと揺れる
        float root = Pop(elapsed, 0f, emphasisPunchScale);
        _rectTransform.localScale = _screenVisible ? Vector3.one * (root * _displayScale) : Vector3.zero;
        float wobble = Mathf.Sin(elapsed * 46f) * 8f * Mathf.Exp(-elapsed * 9f);
        _rectTransform.localRotation = Quaternion.Euler(0f, 0f, emphasisTiltDegrees + wobble);

        // 後半だけ消える
        float alpha = 1f - Mathf.Clamp01((elapsed / _life - 0.65f) / 0.35f);

        float dir = _spinSeed > 0.5f ? 1f : -1f;

        // 爆発は最初の0.4秒だけ。そのあとは数字だけが残り、敵を隠さない
        float burstFade = 1f - Mathf.SmoothStep(0.14f, 0.40f, elapsed);
        float burstAlpha = alpha * burstFade;

        // 爆発(縁取り→黄→赤→橙): 少しずつ遅らせて弾き、ゆっくり逆回転させて生きた感じにする
        float pOut = Pop(elapsed, 0.00f, 1.25f);
        float pEdge = Pop(elapsed, 0.01f, 1.22f);
        float pBody = Pop(elapsed, 0.03f, 1.18f);
        float pCore = Pop(elapsed, 0.05f, 1.15f);
        float pulse = 1f + 0.025f * Mathf.Sin(elapsed * 22f);
        SetLayer(_burstOutline, pOut * pulse, pOut * pulse, dir * elapsed * 6f, burstOutlineColor, burstAlpha);
        SetLayer(_burstEdge, pEdge * pulse, pEdge * pulse, dir * elapsed * 6f, burstEdgeColor, burstAlpha);
        SetLayer(_burstBody, pBody, pBody, -dir * elapsed * 14f + 8f, burstBodyColor, burstAlpha);
        SetLayer(_burstCore, pCore, pCore, dir * elapsed * 22f, burstCoreColor, burstAlpha * 0.85f);

        // 放射線: 一瞬で広がって消える
        float rayT = Mathf.Clamp01(elapsed / 0.38f);
        float rayScale = Mathf.Lerp(0.55f, 1.25f, 1f - (1f - rayT) * (1f - rayT));
        SetLayer(_rays, rayScale, rayScale, dir * elapsed * 25f, rayColor, (1f - rayT) * 0.95f * alpha);

        // 衝撃波リング
        float ringT = Mathf.Clamp01(elapsed / 0.34f);
        float ringScale = Mathf.Lerp(0.5f, 1.5f, 1f - (1f - ringT) * (1f - ringT));
        SetLayer(_ring, ringScale, ringScale * 0.95f, 0f, ringColor, (1f - ringT) * 0.9f);

        // 火花: 爆発の縁から外へ飛んで回って消える
        int n = Mathf.Clamp(sparkCount, 0, MaxSparkles);
        for (int i = 0; i < n; i++)
        {
            Image star = _sparks[i];
            if (star == null)
                continue;

            float u = Mathf.Clamp01(elapsed / sparkSeconds);
            float travel = 1f - (1f - u) * (1f - u);
            float rad = _sparkAngle[i] * Mathf.Deg2Rad;
            Vector2 d = new(Mathf.Cos(rad), Mathf.Sin(rad));
            Vector2 edge = new(d.x * _burstW * 0.38f, d.y * _burstH * 0.38f);
            RectTransform sr = (RectTransform)star.transform;
            sr.anchoredPosition = edge + d * (sparkTravelPixels * travel * _sparkSpeed[i]);
            float size = _sparkSize[i] * (1f - u * u) * (elapsed < 0.02f ? 0.3f : 1f);
            sr.sizeDelta = Vector2.one * Mathf.Max(0f, size);
            sr.localRotation = Quaternion.Euler(0f, 0f, _sparkSpin[i] * elapsed);
            Color sc = sparkColor;
            sc.a *= u >= 1f ? 0f : 1f - u * 0.6f;
            star.color = sc;
        }

        ApplyDigitColors(alpha);
    }

    static RectTransform CreateRect(string objectName, Transform parent)
    {
        var go = new GameObject(objectName, typeof(RectTransform));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        return rect;
    }

    static Image CreateImage(string objectName, Transform parent)
    {
        RectTransform rect = CreateRect(objectName, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.preserveAspect = true;
        return image;
    }
}
