using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// バックパックアイコンの裏に円形（Radial360）の容量ゲージを描画する。
/// 表示するのは「解放済みバックパックスロットの使用率」で、アイテムホットバー（Slot0〜9）は含まない。
///
/// PlayerPanel/backpack にアタッチする。リングは backpack の 1 つ手前の兄弟として
/// 自動生成されるため、アイコンより奥（裏）に描画される。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class BackpackCapacityRingUI : MonoBehaviour
{
    const string RingRootName = "BackpackCapacityRing";
    const int RingTextureResolution = 256;

    [Header("リングの形状")]
    [Tooltip("バックパックアイコンのサイズに対する倍率")]
    [SerializeField] float ringScale = 1.16f;

    [Tooltip("リングの太さ（半径に対する割合）")]
    [Range(0.02f, 0.45f)]
    [SerializeField] float ringThickness = 0.11f;

    [Tooltip("リングの見た目のサイズ微調整（px）")]
    [SerializeField] Vector2 ringOffset = Vector2.zero;

    // 色は UiTheme：余裕＝緑青、残り少＝琥珀、満杯＝赤。溝は墨。
    static Color trackColor => UiTheme.WithAlpha(UiTheme.Ink, 0.8f);
    static Color lowColor => UiTheme.Stamina;
    static Color midColor => UiTheme.Amber;
    static Color highColor => UiTheme.HpCritical;

    [Header("色")]
    [Tooltip("midColor に切り替わり始める使用率")]
    [Range(0f, 1f)]
    [SerializeField] float midThreshold = 0.65f;

    [Tooltip("highColor に切り替わり始める使用率")]
    [Range(0f, 1f)]
    [SerializeField] float highThreshold = 0.9f;

    [Header("演出")]
    [Tooltip("fillAmount の追従速度（大きいほど速い）")]
    [SerializeField] float fillLerpSpeed = 9f;

    [Tooltip("アイテムが増えたときのパンチ演出の強さ")]
    [Range(0f, 0.5f)]
    [SerializeField] float pulseScale = 0.12f;

    [Tooltip("パンチ演出の長さ（秒・unscaled）")]
    [SerializeField] float pulseDuration = 0.28f;

    [Tooltip("満杯のときにリングを明滅させる")]
    [SerializeField] bool blinkWhenFull = true;

    // 拾えなかったときの警告フラッシュの色
    static Color warningColor => UiTheme.DamageFlash;

    [Tooltip("警告フラッシュの長さ（秒・unscaled）")]
    [SerializeField] float warningDuration = 0.65f;

    // ホイールが満杯で、奪った魔法が控え（バックパック）へ入ったときの受け取り光。
    // 奪取でスロットが金に光るのと同じ色にして「同じ出来事」だと分かるようにする（2026-10-25）。
    static Color receiveColor => UiTheme.BrassLight;

    [Tooltip("控えに魔法が入ったときの受け取り光の長さ（秒・unscaled）")]
    [SerializeField] float receiveDuration = 1.1f;

    [Tooltip("受け取り光のときのパンチ倍率（pulseScale に掛ける）")]
    [SerializeField] float receivePunchMultiplier = 2.2f;

    [Header("枚数ラベル（任意）")]
    [Tooltip("リング中央下に「12/30」を表示する")]
    [SerializeField] bool showCountLabel = false;

    [SerializeField] TMP_Text countLabel;

    [Header("更新")]
    [Tooltip("スロット解放などイベントが飛ばない変化を拾うための再チェック間隔（秒）")]
    [SerializeField] float pollIntervalSeconds = 0.5f;

    public static BackpackCapacityRingUI Instance { get; private set; }

    static Sprite s_ringSprite;
    static float s_ringSpriteThickness = -1f;

    float _warningEndTime = -99f;
    float _receiveEndTime = -99f;

    RectTransform _selfRect;

    // プレハブへ焼き込んだリングをそのまま使えるように、参照をシリアライズする。
    // 未設定なら従来どおり実行時に生成するので、他のシーン／プレハブでも動く。
    // 焼き込みは Tools > UI > Bake Backpack Capacity Ring Into Main Canvas から。
    [Header("焼き込み済みリング（空なら実行時に自動生成）")]
    [SerializeField] RectTransform _ringRoot;
    [SerializeField] Image _trackImage;
    [SerializeField] Image _fillImage;

    float _displayedFill;
    int _lastUsed = -1;
    int _lastCapacity = -1;
    float _pollTimer;
    Coroutine _pulseRoutine;

    void Awake()
    {
        Instance = this;
        _selfRect = (RectTransform)transform;
        EnsureRing();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void OnEnable()
    {
        ItemBox.InventoryChanged += HandleInventoryChanged;
        EnsureRing();
        RefreshImmediate();
    }

    void OnDisable()
    {
        ItemBox.InventoryChanged -= HandleInventoryChanged;

        if (_pulseRoutine != null)
        {
            StopCoroutine(_pulseRoutine);
            _pulseRoutine = null;
        }

        if (_ringRoot != null)
            _ringRoot.localScale = Vector3.one;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (!Application.isPlaying || _ringRoot == null)
            return;

        ApplyRingLayout();
    }
#endif

    void Update()
    {
        if (_fillImage == null)
            return;

        _pollTimer += Time.unscaledDeltaTime;
        if (_pollTimer >= pollIntervalSeconds)
        {
            _pollTimer = 0f;
            Refresh(false);
        }

        float target = ResolveTargetFill();
        _displayedFill = Mathf.Lerp(_displayedFill, target, 1f - Mathf.Exp(-fillLerpSpeed * Time.unscaledDeltaTime));
        if (Mathf.Abs(_displayedFill - target) < 0.001f)
            _displayedFill = target;

        _fillImage.fillAmount = _displayedFill;
        _fillImage.color = ResolveFillColor(target);

        // 受け取り光は溝（未使用部分）にも乗せる。空のバックパックだと fill が 0 で何も光らないため。
        if (_trackImage != null)
        {
            float glow = ReceiveGlow01();
            _trackImage.color = glow > 0f
                ? Color.Lerp(trackColor, receiveColor, glow)
                : trackColor;
        }
    }

    /// <summary>受け取り光の現在の強さ（0..1、明滅込み）。</summary>
    float ReceiveGlow01()
    {
        float remain = _receiveEndTime - Time.unscaledTime;
        if (remain <= 0f || receiveDuration <= 0f)
            return 0f;

        float strength = Mathf.Clamp01(remain / receiveDuration);
        // 立ち上がりは一気に、消えるときはゆっくり。明滅はスロットの金光（3.2 回/秒）と同じ速さ。
        float blink = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f * 3.2f);
        return strength * strength * (0.55f + 0.45f * blink);
    }

    // アイコン側を動かすもの（HUD の登場演出など）より後で合わせたいので LateUpdate。
    void LateUpdate() => SyncRingToSelf();

    // ---------------------------------------------------------------- 生成

#if UNITY_EDITOR
    /// <summary>
    /// リング一式をプレハブへ実体として作る（エディタ専用）。
    ///
    /// 実行時に走るのと同じ <see cref="EnsureRing"/> を通すので、手で組むのと違って
    /// 「生成されるものと必ず同一」になる。焼き込んでおけば実行時は生成もせず、
    /// 位置も最初から正しいので、生成タイミングによる座標ズレが起きようがない。
    ///
    /// スプライトだけは実行時に手続き生成する HideAndDontSave のテクスチャなので保存できない。
    /// 参照を消したうえで Image 自体も切っておく（sprite が null の Image はベタ塗りの
    /// 四角になり、エディタ上で HUD に白い四角が乗って見えてしまうため）。
    /// 実行時は <see cref="ApplyRingLayout"/> がスプライトを入れて Image を戻す。
    /// </summary>
    public void EditorBakeRing()
    {
        _selfRect = (RectTransform)transform;
        EnsureRing();

        if (_trackImage != null)
        {
            _trackImage.sprite = null;
            _trackImage.enabled = false;
        }

        if (_fillImage != null)
        {
            _fillImage.sprite = null;
            _fillImage.enabled = false;
        }
    }
#endif

    void EnsureRing()
    {
        if (_selfRect == null)
            _selfRect = (RectTransform)transform;

        Transform parent = _selfRect.parent;
        if (parent == null)
        {
            Debug.LogWarning("[BackpackCapacityRingUI] 親がありません。リングは backpack の兄弟として生成します。", this);
            return;
        }

        if (_ringRoot == null)
        {
            Transform found = parent.Find(RingRootName);
            _ringRoot = found != null ? found as RectTransform : null;
        }

        if (_ringRoot == null)
        {
            var go = new GameObject(RingRootName, typeof(RectTransform));
            go.layer = gameObject.layer;
            _ringRoot = (RectTransform)go.transform;
            _ringRoot.SetParent(parent, false);
        }

        // 焼き込み済みでも毎回通す。EnsureRingImage は既存の子を探してから作るので
        // 二重生成にはならず、Filled/Radial360 などの設定が誰かに壊されても直る。
        _trackImage = EnsureRingImage("Track", false);
        _fillImage = EnsureRingImage("Fill", true);

        ApplyRingLayout();
        EnsureCountLabel();

        // backpack アイコンより前の兄弟に置く（＝描画順は奥＝裏になる）。
        // 既に奥にいる場合は動かさない（動かすと入れ替わって手前に来てしまうため）。
        int ringIndex = _ringRoot.GetSiblingIndex();
        int selfIndex = _selfRect.GetSiblingIndex();
        if (ringIndex > selfIndex)
            _ringRoot.SetSiblingIndex(selfIndex);
    }

    Image EnsureRingImage(string childName, bool filled)
    {
        Transform found = _ringRoot.Find(childName);
        GameObject go = found != null ? found.gameObject : null;

        if (go == null)
        {
            go = new GameObject(childName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = _ringRoot.gameObject.layer;
            go.transform.SetParent(_ringRoot, false);
        }

        var rect = (RectTransform)go.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var image = go.GetComponent<Image>();
        image.raycastTarget = false;
        image.preserveAspect = false;

        if (filled)
        {
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Radial360;
            image.fillOrigin = (int)Image.Origin360.Top;
            image.fillClockwise = true;
            image.fillAmount = 0f;
        }
        else
        {
            image.type = Image.Type.Simple;
            image.color = trackColor;
        }

        return image;
    }

    void EnsureCountLabel()
    {
        if (!showCountLabel)
        {
            if (countLabel != null)
                countLabel.gameObject.SetActive(false);
            return;
        }

        if (countLabel == null)
        {
            Transform found = _ringRoot.Find("CountLabel");
            countLabel = found != null ? found.GetComponent<TMP_Text>() : null;
        }

        if (countLabel == null)
        {
            var go = new GameObject("CountLabel", typeof(RectTransform));
            go.layer = _ringRoot.gameObject.layer;
            go.transform.SetParent(_ringRoot, false);

            var text = go.AddComponent<TextMeshProUGUI>();
            UiTheme.StyleNumeric(text, UiTheme.TextStrong);
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = false;
            text.fontSize = 24f;
            text.raycastTarget = false;
            countLabel = text;

            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(160f, 32f);
            rect.anchoredPosition = new Vector2(0f, -4f);
        }

        countLabel.gameObject.SetActive(true);
    }

    void ApplyRingLayout()
    {
        if (_ringRoot == null || _selfRect == null)
            return;

        SyncRingToSelf();

        Sprite sprite = GetRingSprite(ringThickness);
        if (_trackImage != null)
        {
            _trackImage.sprite = sprite;
            _trackImage.color = trackColor;
            // 焼き込み時は sprite なしのベタ塗り四角になるので Image を切ってある。ここで戻す。
            _trackImage.enabled = true;
        }

        if (_fillImage != null)
        {
            _fillImage.sprite = sprite;
            _fillImage.enabled = true;
        }
    }

    /// <summary>
    /// リングを backpack アイコンに合わせる。
    ///
    /// リングは描画順の都合でアイコンの「子」ではなく「兄弟」として作っているので、
    /// アイコンが動いても自動では付いてこない。生成時に一度だけ位置を写す作りだと、
    /// 生成が早すぎたとき（Canvas のレイアウトがまだ確定していない／HUD の登場演出で
    /// アイコンがずれている最中）のズレがそのまま焼き付いて、以後ずっと直らない。
    /// 毎フレーム追従させることで、いつ生成されても最終的に正しい位置へ収まる。
    /// </summary>
    void SyncRingToSelf()
    {
        if (_ringRoot == null || _selfRect == null)
            return;

        _ringRoot.anchorMin = _selfRect.anchorMin;
        _ringRoot.anchorMax = _selfRect.anchorMax;
        _ringRoot.pivot = _selfRect.pivot;
        _ringRoot.anchoredPosition = _selfRect.anchoredPosition + ringOffset;
        _ringRoot.localRotation = Quaternion.identity;

        Vector2 size = _selfRect.rect.size * Mathf.Max(0.05f, ringScale);
        if (_ringRoot.sizeDelta != size)
            _ringRoot.sizeDelta = size;

        // 拡縮も合わせる。ただしパルス中は PulseRoutine が localScale の持ち主なので触らない。
        if (_pulseRoutine == null && _ringRoot.localScale != _selfRect.localScale)
            _ringRoot.localScale = _selfRect.localScale;
    }

    static Sprite GetRingSprite(float thickness01)
    {
        thickness01 = Mathf.Clamp(thickness01, 0.02f, 0.45f);

        if (s_ringSprite != null && Mathf.Approximately(s_ringSpriteThickness, thickness01))
            return s_ringSprite;

        const int res = RingTextureResolution;
        var tex = new Texture2D(res, res, TextureFormat.RGBA32, false)
        {
            name = "BackpackCapacityRing_Generated",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };

        const float outer = 0.96f;
        float inner = Mathf.Clamp(outer - thickness01, 0.02f, outer - 0.01f);
        float aa = 2f / (res * 0.5f); // 約 2px 分のアンチエイリアス幅

        var pixels = new Color32[res * res];
        for (int y = 0; y < res; y++)
        {
            float ny = (y + 0.5f) / res * 2f - 1f;
            for (int x = 0; x < res; x++)
            {
                float nx = (x + 0.5f) / res * 2f - 1f;
                float d = Mathf.Sqrt(nx * nx + ny * ny);
                float a = Mathf.Clamp01((outer - d) / aa) * Mathf.Clamp01((d - inner) / aa);
                pixels[y * res + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        s_ringSprite = Sprite.Create(tex, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        s_ringSprite.name = "BackpackCapacityRing_Generated";
        s_ringSprite.hideFlags = HideFlags.HideAndDontSave;
        s_ringSpriteThickness = thickness01;
        return s_ringSprite;
    }

    // ---------------------------------------------------------------- 更新

    void HandleInventoryChanged() => Refresh(true);

    void RefreshImmediate()
    {
        Refresh(false);
        _displayedFill = ResolveTargetFill();

        if (_fillImage != null)
        {
            _fillImage.fillAmount = _displayedFill;
            _fillImage.color = ResolveFillColor(_displayedFill);
        }
    }

    void Refresh(bool allowPulse)
    {
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        int used = box != null ? box.GetUsedInventorySlotCount() : 0;
        int capacity = box != null ? box.GetUsableInventoryCapacity() : 0;

        bool gained = allowPulse && _lastUsed >= 0 && used > _lastUsed && capacity == _lastCapacity;
        bool changed = used != _lastUsed || capacity != _lastCapacity;

        _lastUsed = used;
        _lastCapacity = capacity;

        if (changed && countLabel != null && countLabel.gameObject.activeSelf)
            countLabel.text = used + "/" + capacity;

        if (gained)
            PlayPulse();
    }

    float ResolveTargetFill()
    {
        if (_lastCapacity <= 0)
            return 0f;

        return Mathf.Clamp01(_lastUsed / (float)_lastCapacity);
    }

    Color ResolveFillColor(float ratio)
    {
        Color c;

        if (ratio <= midThreshold)
        {
            c = lowColor;
        }
        else if (ratio <= highThreshold)
        {
            float t = Mathf.InverseLerp(midThreshold, highThreshold, ratio);
            c = Color.Lerp(lowColor, midColor, t);
        }
        else
        {
            float t = Mathf.InverseLerp(highThreshold, 1f, ratio);
            c = Color.Lerp(midColor, highColor, t);
        }

        if (blinkWhenFull && _lastCapacity > 0 && _lastUsed >= _lastCapacity)
        {
            float blink = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 7f);
            c.a *= blink;
        }

        // 拾えなかった直後は警告色に寄せて強く明滅させる。
        float remain = _warningEndTime - Time.unscaledTime;
        if (remain > 0f && warningDuration > 0f)
        {
            float strength = Mathf.Clamp01(remain / warningDuration);
            float blink = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 26f);
            c = Color.Lerp(c, warningColor, strength * (0.55f + 0.45f * blink));
            c.a = Mathf.Max(c.a, warningColor.a * strength);
        }

        float receive = ReceiveGlow01();
        if (receive > 0f)
        {
            c = Color.Lerp(c, receiveColor, receive);
            c.a = Mathf.Max(c.a, receive);
        }

        return c;
    }

    /// <summary>所持枠が無くて拾えなかったときの警告フラッシュ。</summary>
    public void FlashWarning()
    {
        if (!isActiveAndEnabled)
            return;

        _warningEndTime = Time.unscaledTime + Mathf.Max(0.05f, warningDuration);
        PlayPulse();
    }

    /// <summary>シーン内のリングを探して警告フラッシュを出す（静的ヘルパー）。</summary>
    public static void FlashWarningIfAvailable() => Instance?.FlashWarning();

    /// <summary>
    /// 奪った魔法が控え（バックパック）へ入った: アイコン飛行の着弾で呼ぶ。
    /// スロットが金に光るのと同じ色でリングを光らせ、強めにパンチする（2026-10-25）。
    /// </summary>
    public void PlayReceiveGlow()
    {
        if (!isActiveAndEnabled)
            return;

        _receiveEndTime = Time.unscaledTime + Mathf.Max(0.05f, receiveDuration);
        PlayPulse(Mathf.Max(1f, receivePunchMultiplier));
    }

    /// <summary>静的ヘルパー。HUD が無ければ何もしない。</summary>
    public static void PlayReceiveGlowIfAvailable() => Instance?.PlayReceiveGlow();

    /// <summary>バックパックアイコン（このオブジェクト）の画面中心。アイコン飛行の着弾点に使う。</summary>
    public bool TryGetIconScreenCenter(out Vector2 screen)
    {
        screen = default;
        if (_selfRect == null)
            _selfRect = transform as RectTransform;
        if (_selfRect == null || !isActiveAndEnabled || !_selfRect.gameObject.activeInHierarchy)
            return false;

        Canvas canvas = GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        Vector3[] corners = new Vector3[4];
        _selfRect.GetWorldCorners(corners);
        Vector3 center = (corners[0] + corners[2]) * 0.5f;
        screen = RectTransformUtility.WorldToScreenPoint(cam, center);
        return true;
    }

    void PlayPulse(float strength = 1f)
    {
        if (!isActiveAndEnabled || _ringRoot == null || pulseScale <= 0f || pulseDuration <= 0f)
            return;

        if (_pulseRoutine != null)
            StopCoroutine(_pulseRoutine);

        _pulseRoutine = StartCoroutine(PulseRoutine(strength));
    }

    IEnumerator PulseRoutine(float strength)
    {
        float elapsed = 0f;
        float duration = pulseDuration * Mathf.Lerp(1f, 1.5f, Mathf.Clamp01(strength - 1f));

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // 立ち上がりが速く、戻りが緩やかなカーブ
            float punch = Mathf.Sin(t * Mathf.PI) * (1f - t * 0.35f);
            // アイコン側が拡縮している最中（HUD の登場演出など）でも合うように、基準はアイコンに合わせる。
            Vector3 baseScale = _selfRect != null ? _selfRect.localScale : Vector3.one;
            _ringRoot.localScale = baseScale * (1f + pulseScale * strength * punch);
            yield return null;
        }

        _ringRoot.localScale = Vector3.one;
        _pulseRoutine = null;
    }
}
