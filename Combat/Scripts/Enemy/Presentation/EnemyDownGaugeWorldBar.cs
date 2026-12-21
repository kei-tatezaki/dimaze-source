using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 手動で置いた <see cref="Slider"/> に <see cref="EnemyDownGauge"/> の値を反映する。
/// バー自体は生成しない（シーン／プレハブで自分で配置して割り当てる）。
/// </summary>
[DefaultExecutionOrder(20)]
public class EnemyDownGaugeWorldBar : MonoBehaviour
{
    [Header("参照（必須）")]
    [SerializeField] EnemyDownGauge gauge;
    [Tooltip("未設定なら子の「DownSlider」を探す（HPSlider と取り違えない）。")]
    [SerializeField] Slider slider;
    [Tooltip("表示の ON/OFF に使うルート。空なら Slider の GameObject。")]
    [SerializeField] GameObject barRoot;

    [Header("表示")]
    [Tooltip("ON: ゲージ 0 のときバーを非表示（Play 開始直後は見えない）。")]
    [SerializeField] bool hideWhenEmpty;
    [SerializeField] bool hideWhenDowned;
    [Tooltip("Fill の Image に毎回適用する色（Slider の色乗算で薄く見えるのを防ぐ）。")]
    [SerializeField] Color fillColor = new Color(1f, 0.78f, 0f, 1f);
    [SerializeField] Color backgroundColor = new Color(0.12f, 0.1f, 0.02f, 0.92f);
    [Tooltip("空のときもトラック背景を表示する。")]
    [SerializeField] bool alwaysShowTrack = true;

    Image _fillImage;
    Image _backgroundImage;
    Transform _syncRoot;

    void Awake()
    {
        ResolveReferences();
        CollapseDuplicateDownSliders();
        SubscribeAndSync();
    }

    void OnEnable()
    {
        ResolveReferences();
        CollapseDuplicateDownSliders();
        SyncFromGauge();
    }

    void Start()
    {
        TryResolveSliderIfMissing();
        EnsureWorldCanvasCamera();
        CollapseDuplicateDownSliders();
        SyncFromGauge();
    }

    void LateUpdate()
    {
        // 生成タイミングずれ・二重 DownSlider・HP 誤バインドで見た目だけ満タンが残るのを毎フレーム潰す
        SyncFromGauge();
    }

    /// <summary>HP バー生成後に <see cref="EnemyWorldHealthBar"/> から DownSlider を渡す。</summary>
    public void BindSlider(Slider downSlider, GameObject root = null)
    {
        if (downSlider == null)
            return;

        slider = downSlider;
        if (root != null)
            barRoot = root;
        else if (barRoot == null)
            barRoot = downSlider.gameObject;

        CacheSliderImages();
        CollapseDuplicateDownSliders();
        SyncFromGauge();
    }

    /// <summary>
    /// 帯とトラックの色を差し替える（<see cref="EnemyHpBarSkin"/> から）。
    /// ここの色は毎フレーム Image に塗り直されるので、Image を直接塗っても戻されてしまうため。
    /// </summary>
    public void SetPalette(Color fill, Color background)
    {
        fillColor = fill;
        backgroundColor = background;
        if (_fillImage != null)
            _fillImage.color = fillColor;
        if (_backgroundImage != null)
            _backgroundImage.color = backgroundColor;
    }

    /// <summary>同一バー配下の DownSlider をすべて同じ fill に揃える（二重配置対策）。</summary>
    public void SyncAllDownSlidersUnder(Transform root)
    {
        if (root == null)
            return;

        _syncRoot = root;
        float ratio = gauge != null ? gauge.FillRatio : 0f;
        Slider[] sliders = root.GetComponentsInChildren<Slider>(true);
        for (int i = 0; i < sliders.Length; i++)
        {
            Slider s = sliders[i];
            if (s == null || s.gameObject.name != "DownSlider")
                continue;
            ApplyRatioToSlider(s, ratio);
        }
    }

    void OnDestroy()
    {
        if (gauge != null)
            gauge.GaugeChanged -= OnGaugeChanged;
    }

    void ResolveReferences()
    {
        // Health / DownGauge と同じ GameObject に置く前提
        if (gauge == null)
            gauge = GetComponent<EnemyDownGauge>();

        if (slider == null)
            slider = ResolveDownSlider();

        if (barRoot == null && slider != null)
            barRoot = slider.gameObject;

        if (_syncRoot == null && slider != null)
        {
            Canvas canvas = slider.GetComponentInParent<Canvas>(true);
            _syncRoot = canvas != null ? canvas.transform : slider.transform.parent;
        }

        CacheSliderImages();
    }

    void SubscribeAndSync()
    {
        if (gauge != null)
        {
            gauge.GaugeChanged -= OnGaugeChanged;
            gauge.GaugeChanged += OnGaugeChanged;
            SyncFromGauge();
        }
        else if (slider != null)
            Debug.LogWarning("[EnemyDownGaugeWorldBar] EnemyDownGauge が未設定です。", this);
        else
            Debug.LogWarning("[EnemyDownGaugeWorldBar] Slider が未設定です。", this);
    }

    void TryResolveSliderIfMissing()
    {
        if (slider != null)
            return;

        slider = ResolveDownSlider();
        if (slider == null)
            return;

        if (barRoot == null)
            barRoot = slider.gameObject;
        CacheSliderImages();
    }

    void EnsureWorldCanvasCamera()
    {
        if (slider == null)
            return;
        Canvas canvas = slider.GetComponentInParent<Canvas>(true);
        if (canvas == null || canvas.renderMode != RenderMode.WorldSpace)
            return;
        Camera cam = Camera.main;
        if (cam != null)
            canvas.worldCamera = cam;
    }

    Slider ResolveDownSlider()
    {
        Slider[] sliders = GetComponentsInChildren<Slider>(true);
        for (int i = 0; i < sliders.Length; i++)
        {
            Slider s = sliders[i];
            if (s != null && s.gameObject.name == "DownSlider")
                return s;
        }

        return null;
    }

    /// <summary>
    /// Banja のように DownSlider が二重だと、片方だけ同期されて見た目満タンが残る。
    /// 使う1本以外は無効化する。
    /// </summary>
    void CollapseDuplicateDownSliders()
    {
        Transform root = _syncRoot;
        if (root == null && slider != null)
        {
            Canvas canvas = slider.GetComponentInParent<Canvas>(true);
            root = canvas != null ? canvas.transform : transform;
        }

        if (root == null)
            return;

        if (slider == null)
            slider = ResolveDownSliderUnder(root);

        Slider[] sliders = root.GetComponentsInChildren<Slider>(true);
        for (int i = 0; i < sliders.Length; i++)
        {
            Slider s = sliders[i];
            if (s == null || s.gameObject.name != "DownSlider")
                continue;

            if (slider == null)
                slider = s;

            bool keep = s == slider;
            if (s.gameObject.activeSelf != keep)
                s.gameObject.SetActive(keep);
        }

        if (slider != null && barRoot == null)
            barRoot = slider.gameObject;
    }

    static Slider ResolveDownSliderUnder(Transform root)
    {
        if (root == null)
            return null;
        Slider[] sliders = root.GetComponentsInChildren<Slider>(true);
        for (int i = 0; i < sliders.Length; i++)
        {
            Slider s = sliders[i];
            if (s != null && s.gameObject.name == "DownSlider")
                return s;
        }

        return null;
    }

    void CacheSliderImages()
    {
        if (slider == null)
        {
            _fillImage = null;
            _backgroundImage = null;
            return;
        }

        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.wholeNumbers = false;
        slider.interactable = false;
        slider.transition = Selectable.Transition.None;
        _fillImage = slider.fillRect != null ? slider.fillRect.GetComponent<Image>() : null;
        _backgroundImage = ResolveBackgroundImage();
    }

    Image ResolveBackgroundImage()
    {
        if (slider == null)
            return null;

        Transform bg = slider.transform.Find("Background");
        if (bg != null)
            return bg.GetComponent<Image>();

        Image[] images = slider.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < images.Length; i++)
        {
            Image img = images[i];
            if (img == null || img.transform == slider.fillRect)
                continue;
            return img;
        }

        return null;
    }

    void OnGaugeChanged(float ratio) => ApplyVisual(ratio);

    void SyncFromGauge()
    {
        float ratio = gauge != null ? gauge.FillRatio : 0f;
        ApplyVisual(ratio);

        Transform root = _syncRoot;
        if (root == null && slider != null)
        {
            Canvas canvas = slider.GetComponentInParent<Canvas>(true);
            root = canvas != null ? canvas.transform : null;
        }

        if (root != null)
            SyncAllDownSlidersUnder(root);
    }

    void ApplyVisual(float ratio)
    {
        ratio = Mathf.Clamp01(ratio);

        if (slider != null)
            ApplyRatioToSlider(slider, ratio);

        if (_fillImage != null)
            _fillImage.color = fillColor;

        if (_backgroundImage != null)
            _backgroundImage.color = backgroundColor;

        if (barRoot == null)
            return;

        bool show = true;
        if (hideWhenEmpty && ratio <= 0.001f && !alwaysShowTrack)
            show = false;
        if (hideWhenDowned && gauge != null && EnemyDownStateController.IsHierarchyDowned(gauge.transform))
            show = false;

        if (barRoot.activeSelf != show)
            barRoot.SetActive(show);
    }

    static void ApplyRatioToSlider(Slider target, float ratio)
    {
        if (target == null)
            return;

        ratio = Mathf.Clamp01(ratio);

        // maxValue 変更前に value を正規化域へ落とさないと、HP 誤バインド後に value=100→clamp で一瞬／恒常満タンになる
        if (target.value > 1.001f || target.maxValue > 1.001f)
            target.SetValueWithoutNotify(0f);

        target.minValue = 0f;
        target.maxValue = 1f;
        target.wholeNumbers = false;
        target.interactable = false;
        target.SetValueWithoutNotify(ratio);
        target.value = ratio;

        // 空のときは Fill 自体を消す（アンカー残骸で黄色い帯が残るのを防ぐ）
        if (target.fillRect != null)
        {
            bool showFill = ratio > 0.001f;
            if (target.fillRect.gameObject.activeSelf != showFill)
                target.fillRect.gameObject.SetActive(showFill);

            if (showFill)
            {
                RectTransform fill = target.fillRect;
                fill.anchorMin = new Vector2(0f, 0f);
                fill.anchorMax = new Vector2(ratio, 1f);
                fill.offsetMin = Vector2.zero;
                fill.offsetMax = Vector2.zero;
            }
        }
    }
}
