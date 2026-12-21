using DungeonGen;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 画面に常駐する「鍵の枠」。層に入っている間ずっと出ていて、
/// 鍵を持っていない間は<b>鍵の形の輪郭だけ</b>、
/// 鍵を手に入れるとその中に金の鍵が嵌まる。
///
/// 取得トーストではなくこの形にした理由:
/// トーストは「今もらった」しか伝えられず、数秒で消える。
/// 空の型を最初から出しておけば、鍵持ちに会う前から
/// <b>この層には嵌めるべき鍵がある</b>という目標が伝わり、
/// 手に入れた後は<b>今それを持っている</b>が常に確認できる。
/// 1 つの部品で目標提示と所持表示の両方を兼ねられる。
///
/// この部品は Main Canvas プレハブに<b>あらかじめ置いてある</b>。
/// 実行時生成をやめたのは、位置・大きさ・色をエディタ上で見ながら
/// 決められるようにするため。参照が空でも落ちないようにはしてあるが、
/// その場合は何も表示しない（勝手に作り直すと手で置いた設定を上書きしてしまう）。
///
/// 形は <see cref="DungeonMapKeyIcon"/> と共有する。
/// 地図のマーカー・頭上アイコン・この枠で鍵の形が違うと、同じ物だと結び付かない。
/// </summary>
[DisallowMultipleComponent]
public sealed class DungeonKeySlotUI : MonoBehaviour
{
    [Header("参照（Main Canvas 上に配置済み）")]
    [Tooltip("表示・非表示を切り替える枠のルート。空なら自分の GameObject。")]
    [SerializeField] RectTransform slotRoot;
    [Tooltip("未取得時に出す鍵の輪郭。")]
    [SerializeField] Image emptyKeyImage;
    [Tooltip("取得時に出す金の鍵。")]
    [SerializeField] Image filledKeyImage;

    [Header("飛ばす鍵")]
    [Tooltip("扉へ飛んでいく鍵の絵。空なら filledKeyImage を複製して使う。")]
    [SerializeField] Sprite flyingKeySprite;
    static Color flyingKeyColor => UiTheme.KeyGold;
    [Tooltip("飛んでいる間に縮む先の倍率。")]
    [SerializeField, Range(0.05f, 1f)] float flyEndScale = 0.35f;

    [Header("取得演出")]
    [SerializeField, Min(0.05f)] float popSeconds = 0.45f;
    [SerializeField] float popScale = 1.9f;
    static Color filledKeyColorNormal => UiTheme.KeyGold;
    [SerializeField] Color flashColor = Color.white;

    static DungeonKeySlotUI s_instance;

    RectTransform _filledRect;
    Canvas _canvas;
    RectTransform _canvasRect;

    bool _hasKey;
    bool _layerLocked;
    float _popTimer = -1f;

    // 飛行中の鍵
    RectTransform _flying;
    Image _flyingImage;
    Vector3 _flyTargetWorld;
    float _flyTimer;
    float _flySeconds;
    Vector2 _flyFrom;

    /// <summary>置いてある枠を探す。無ければ null（勝手には作らない）。</summary>
    public static DungeonKeySlotUI Resolve()
    {
        if (s_instance != null)
            return s_instance;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return null;

        s_instance = canvasRoot.GetComponentInChildren<DungeonKeySlotUI>(true);
        return s_instance;
    }

    /// <summary>
    /// その層が施錠されているか（＝鍵持ちと扉が実在するか）を伝える。
    ///
    /// 施錠されていない層でも空の型を出しっぱなしにすると、
    /// 存在しない鍵を探させることになる。最下層や出口階段が無い層は施錠されないので、
    /// 実際に扉を置けたときだけ出す。
    /// </summary>
    public static void NotifyLayerLocked(bool locked)
    {
        DungeonKeySlotUI ui = Resolve();
        if (ui == null)
            return;

        ui._layerLocked = locked;
        ui.Refresh();
    }

    /// <summary>
    /// 枠から鍵を抜いて、指定したワールド位置（＝扉の鍵穴）へ飛ばす。
    /// 飛ばし終わると枠は空に戻る。
    ///
    /// 扉の開錠演出と繋げるためのもの。手持ちの鍵がそのまま鍵穴へ行くのが見えると、
    /// 「持っていた鍵で開いた」という因果が説明なしに伝わる。
    /// </summary>
    public static void LaunchToWorld(Vector3 worldTarget, float seconds)
    {
        DungeonKeySlotUI ui = Resolve();
        if (ui == null)
            return;
        ui.BeginLaunch(worldTarget, Mathf.Max(0.05f, seconds));
    }

    void Awake()
    {
        s_instance = this;

        if (slotRoot == null)
            slotRoot = transform as RectTransform;

        if (filledKeyImage != null)
            _filledRect = filledKeyImage.rectTransform;

        _canvas = GetComponentInParent<Canvas>();
        if (_canvas != null)
            _canvasRect = _canvas.transform as RectTransform;
    }

    void OnEnable()
    {
        FloorKeyState.Changed += Refresh;
        Refresh();
    }

    void OnDisable()
    {
        FloorKeyState.Changed -= Refresh;
    }

    void OnDestroy()
    {
        if (s_instance == this)
            s_instance = null;
    }

    void Refresh()
    {
        bool has = FloorKeyState.HasKey;

        // 層の外（ギルド・タイトル）と、施錠されていない層では出さない。
        bool inLayer = FloorKeyState.CurrentDepth != int.MinValue;
        if (slotRoot != null)
            slotRoot.gameObject.SetActive(inLayer && _layerLocked);

        if (emptyKeyImage != null)
            emptyKeyImage.enabled = true;

        if (has == _hasKey)
            return;

        _hasKey = has;

        if (filledKeyImage != null)
            filledKeyImage.enabled = has;

        // 手に入れた瞬間だけ弾ませる。失う（層移動）ときは静かに消す。
        _popTimer = has ? 0f : -1f;
        if (!has && _filledRect != null)
            _filledRect.localScale = Vector3.one;
    }

    // ---------------------------------------------------------------- 飛ばす
    void BeginLaunch(Vector3 worldTarget, float seconds)
    {
        if (filledKeyImage == null || _canvasRect == null)
            return;

        // 既に飛んでいるなら作り直さない（扉が複数あっても二重に飛ばさない）
        if (_flying != null)
            return;

        _flyTargetWorld = worldTarget;
        _flySeconds = seconds;
        _flyTimer = 0f;

        var go = new GameObject("FlyingKey", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(_canvasRect, false);
        _flying = go.GetComponent<RectTransform>();
        _flying.anchorMin = new Vector2(0.5f, 0.5f);
        _flying.anchorMax = new Vector2(0.5f, 0.5f);
        _flying.pivot = new Vector2(0.5f, 0.5f);
        _flying.sizeDelta = filledKeyImage.rectTransform.rect.size;

        _flyingImage = go.GetComponent<Image>();
        _flyingImage.sprite = flyingKeySprite != null ? flyingKeySprite : filledKeyImage.sprite;
        _flyingImage.color = flyingKeyColor;
        _flyingImage.raycastTarget = false;

        // 出発点は枠そのものの位置。
        // ここでシーンカメラの WorldToScreenPoint を通してはいけない。
        // UI の position は（Overlay なら）既に画面ピクセルであって 3D 座標ではないので、
        // 通すと桁違いの値になって鍵が画面外へ飛ぶ。
        // 同じ Canvas 階層内なので、素直に親のローカル座標へ変換すれば足りる。
        _flyFrom = _canvasRect.InverseTransformPoint(filledKeyImage.rectTransform.position);
        _flying.anchoredPosition = _flyFrom;

        // 枠からは抜いたので、その場で空に戻す
        if (filledKeyImage != null)
            filledKeyImage.enabled = false;
    }

    /// <summary>
    /// 3D のワールド座標を、このキャンバスのローカル座標へ。
    /// <b>3D の点専用</b>。UI 要素の位置をここに渡してはいけない（別経路で変換すること）。
    /// </summary>
    Vector2 CurrentFlyTarget()
    {
        Camera sceneCam = Camera.main;
        if (sceneCam == null || _canvasRect == null)
            return _flyFrom;

        Vector3 sp = sceneCam.WorldToScreenPoint(_flyTargetWorld);

        // 画面の裏に回ったら出発点に留める。
        // 裏面では WorldToScreenPoint が反転して、鍵が画面外へ吹っ飛ぶ。
        if (sp.z <= 0f)
            return _flyFrom;

        Camera uiCam = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? _canvas.worldCamera
            : null;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvasRect, sp, uiCam, out Vector2 local))
            return _flyFrom;

        // 扉が画面の外にあっても、鍵が延々と飛び去らないよう画面内に留める。
        Rect r = _canvasRect.rect;
        local.x = Mathf.Clamp(local.x, r.xMin, r.xMax);
        local.y = Mathf.Clamp(local.y, r.yMin, r.yMax);
        return local;
    }

    void Update()
    {
        TickPop();
        TickFly();
    }

    void TickPop()
    {
        if (_popTimer < 0f || _filledRect == null)
            return;

        _popTimer += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(_popTimer / popSeconds);

        // 大きく出て収まる。枠に「嵌まった」と読ませたいので必ず 1.0 に着地させる。
        float s = Mathf.Lerp(popScale, 1f, Mathf.SmoothStep(0f, 1f, t));
        _filledRect.localScale = new Vector3(s, s, 1f);

        if (filledKeyImage != null)
            filledKeyImage.color = Color.Lerp(flashColor, filledKeyColorNormal, t);

        if (t >= 1f)
            _popTimer = -1f;
    }

    void TickFly()
    {
        if (_flying == null)
            return;

        _flyTimer += Time.deltaTime;
        float t = Mathf.Clamp01(_flyTimer / _flySeconds);
        float e = Mathf.SmoothStep(0f, 1f, t);

        Vector2 to = CurrentFlyTarget();

        // 直線だと事務的なので、中間で少し持ち上げて弧を描かせる。
        Vector2 p = Vector2.Lerp(_flyFrom, to, e);
        p.y += Mathf.Sin(t * Mathf.PI) * 90f;
        _flying.anchoredPosition = p;

        float s = Mathf.Lerp(1f, flyEndScale, e);
        _flying.localScale = new Vector3(s, s, 1f);

        if (_flyingImage != null)
        {
            Color c = flyingKeyColor;
            c.a = Mathf.Lerp(1f, 0f, Mathf.Clamp01((t - 0.75f) / 0.25f));
            _flyingImage.color = c;
        }

        if (t >= 1f)
        {
            Destroy(_flying.gameObject);
            _flying = null;
            _flyingImage = null;
        }
    }
}
