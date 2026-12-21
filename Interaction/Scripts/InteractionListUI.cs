using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 近接インタラクション候補を画面左下リストに反映する Screen Space UI。
/// Row Slots は Inspector で手動割り当てする（自動収集しない）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-200)]
public class InteractionListUI : MonoBehaviour
{
    const int MaxVisibleRows = 8;

    static InteractionListUI s_instance;

    [Header("Hierarchy 参照（手動配置）")]
    [SerializeField] CanvasGroup canvasGroup;
    [Tooltip("非表示時に alpha を 0 にする対象。空のまま推奨")]
    [SerializeField] GameObject panelRoot;
    [SerializeField] InteractionListRowUI[] rowSlots;
    [Tooltip("ON のとき Content 直下で Row Slots に含まれない行を非表示にする")]
    [SerializeField] bool hideExtraRowsInContent = true;
    [Tooltip("hideExtraRowsInContent 用。未設定なら Scroll View/Viewport/Content")]
    [SerializeField] RectTransform rowContentRoot;

    [Header("見た目（コード側で行へ反映）")]
    [SerializeField] InteractionListTheme theme = new InteractionListTheme();
    [Tooltip("パネル全体の背景 Image。未設定なら自身の Image を使う")]
    [SerializeField] Image panelBackground;
    [Tooltip("パネル背景に角丸スプライトを自動適用する")]
    [SerializeField] bool applyRoundedPanel = true;

    readonly List<IWorldInteractable> displayed = new();
    string selectedKeyHint = "E";

    RectTransform slideTarget;
    Vector2 slideBasePosition;
    bool visibleState;
    float visibleAmount;
    bool visibleSettled = true;

    // 使用時の右スライド退場
    bool dismissing;
    float dismissAmount;
    float reshowLockout;

    // 物のすぐ上に出す（2026-11-17）。出す先が決まっていない物は、今までの場所に出す
    bool followActive;
    Vector3 followWorld;
    Canvas followCanvas;

    public static InteractionListUI Instance
    {
        get
        {
            if (s_instance == null)
                s_instance = FindFirstObjectByType<InteractionListUI>(FindObjectsInactive.Include);
            return s_instance;
        }
    }

    public bool IsConfigured => GetValidRowCount() > 0;

    void Awake()
    {
        if (s_instance != null && s_instance != this)
        {
            Debug.LogWarning("[InteractionListUI] シーン内に複数あります。1つだけ使ってください。", this);
            return;
        }

        s_instance = this;

        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();

        slideTarget = (panelRoot != null ? panelRoot.transform : transform) as RectTransform;
        if (slideTarget != null)
            slideBasePosition = slideTarget.anchoredPosition;

        ApplyPanelTheme();

        CompactRowSlots();
        EnsureRowSlotsPopulated();
        EnsureContentLayout();
        if (hideExtraRowsInContent)
            HideExtraRowsInContent();

        ValidateRowBindings();
        ApplyNonBlockingUiSettings();
        RefreshKeyHint();

        // 初期状態は補間せず即座に隠す
        visibleState = false;
        visibleSettled = true;
        visibleAmount = 0f;
        ApplyVisibilityState();
        if (panelRoot != null)
            panelRoot.SetActive(false);
    }

    void OnEnable()
    {
        GameSettings.InteractionInputDeviceChanged += OnInteractionInputDeviceChanged;
        // キー設定で「調べる」の割り当てが変わったら刻印も変える（Refresh は毎フレーム呼ばれるので次のフレームで反映）。
        InputRebindRow.BindingsChanged += RefreshKeyHint;
        RefreshKeyHint();
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= OnInteractionInputDeviceChanged;
        InputRebindRow.BindingsChanged -= RefreshKeyHint;
    }

    void OnInteractionInputDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        RefreshKeyHint();
    }

    void RefreshKeyHint()
    {
        selectedKeyHint = GameSettings.GetInteractionKeyHint();
    }

    void OnValidate()
    {
        CompactRowSlots();
    }

    void CompactRowSlots()
    {
        if (rowSlots == null || rowSlots.Length == 0)
            return;

        var compact = new List<InteractionListRowUI>();
        for (int i = 0; i < rowSlots.Length; i++)
        {
            if (rowSlots[i] != null)
                compact.Add(rowSlots[i]);
        }

        rowSlots = compact.ToArray();
    }

    int GetValidRowCount()
    {
        if (rowSlots == null)
            return 0;

        int count = 0;
        for (int i = 0; i < rowSlots.Length; i++)
        {
            if (rowSlots[i] != null)
                count++;
        }

        return count;
    }

    void ResolveRowContentRoot()
    {
        if (rowContentRoot != null)
            return;

        Transform content = transform.Find("Scroll View/Viewport/Content");
        if (content != null)
            rowContentRoot = content as RectTransform;
    }

    void EnsureRowSlotsPopulated()
    {
        if (GetValidRowCount() > 0)
            return;

        ResolveRowContentRoot();
        if (rowContentRoot == null)
            return;

        InteractionListRowUI[] discovered =
            rowContentRoot.GetComponentsInChildren<InteractionListRowUI>(true);
        if (discovered == null || discovered.Length == 0)
            return;

        rowSlots = discovered;
        CompactRowSlots();
    }

    void EnsureContentLayout()
    {
        ResolveRowContentRoot();
        if (rowContentRoot == null)
            return;

        VerticalLayoutGroup vertical = rowContentRoot.GetComponent<VerticalLayoutGroup>();
        if (vertical != null)
        {
            vertical.childForceExpandHeight = false;
            vertical.childControlHeight = true;
        }

        ContentSizeFitter fitter = rowContentRoot.GetComponent<ContentSizeFitter>();
        if (fitter != null)
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    void HideExtraRowsInContent()
    {
        if (!hideExtraRowsInContent)
            return;

        ResolveRowContentRoot();
        if (rowContentRoot == null || rowSlots == null)
            return;

        var managed = new HashSet<InteractionListRowUI>();
        for (int i = 0; i < rowSlots.Length; i++)
        {
            if (rowSlots[i] != null)
                managed.Add(rowSlots[i]);
        }

        for (int i = 0; i < rowContentRoot.childCount; i++)
        {
            InteractionListRowUI row = rowContentRoot.GetChild(i).GetComponent<InteractionListRowUI>();
            if (row == null || managed.Contains(row))
                continue;

            row.gameObject.SetActive(false);
        }
    }

    void ValidateRowBindings()
    {
        if (rowSlots == null)
            return;

        for (int i = 0; i < rowSlots.Length; i++)
        {
            InteractionListRowUI row = rowSlots[i];
            if (row == null)
                continue;

            if (!row.HasValidBindings)
            {
                Debug.LogWarning(
                    $"[InteractionListUI] Row Slots[{i}] ({row.name}) の Label 未設定です。Row の Interaction List Row UI で Label に TextMeshProUGUI を割り当ててください。",
                    row);
            }
        }
    }

    void OnDestroy()
    {
        if (s_instance == this)
            s_instance = null;
    }

    public void Refresh(IReadOnlyList<IWorldInteractable> candidates, int selectedIndex)
    {
        if (!IsConfigured)
            return;

        // 退場演出中は中身を触らず、流れていく絵を固定する
        if (dismissing)
            return;

        displayed.Clear();
        if (candidates == null || candidates.Count == 0)
        {
            HideAllRows();
            SetVisible(false);
            return;
        }

        int maxRows = Mathf.Min(rowSlots.Length, MaxVisibleRows);
        int startIndex = 0;
        int visibleCount = candidates.Count;
        if (visibleCount > maxRows)
        {
            startIndex = Mathf.Clamp(selectedIndex - maxRows / 2, 0, visibleCount - maxRows);
            visibleCount = maxRows;
        }

        for (int i = 0; i < visibleCount; i++)
            displayed.Add(candidates[startIndex + i]);

        int relativeSelectedIndex = Mathf.Clamp(selectedIndex - startIndex, 0, Mathf.Max(0, displayed.Count - 1));

        for (int i = 0; i < rowSlots.Length; i++)
        {
            InteractionListRowUI row = rowSlots[i];
            if (row == null)
                continue;

            bool active = i < displayed.Count;
            row.SetActiveRow(active);
            if (!active)
                continue;

            bool selected = i == relativeSelectedIndex;
            IWorldInteractable target = displayed[i];
            row.Apply(
                target.GetDisplayLabel(),
                target.GetDisplayIcon(),
                selected,
                selected ? selectedKeyHint : string.Empty,
                theme);
        }

        EnsureContentLayout();
        if (rowContentRoot != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(rowContentRoot);

        SetVisible(true);
    }

    public void RefreshSubMenu(IWorldInteractableSubMenu menu, int selectedIndex)
    {
        if (dismissing)
            return;

        if (!IsConfigured || menu == null || menu.SubActionCount <= 0)
        {
            HideAllRows();
            SetVisible(false);
            return;
        }

        int count = menu.SubActionCount;
        int maxRows = Mathf.Min(rowSlots.Length, MaxVisibleRows);
        int visibleCount = Mathf.Min(count, maxRows);
        int startIndex = 0;
        if (count > maxRows)
        {
            startIndex = Mathf.Clamp(selectedIndex - maxRows / 2, 0, count - maxRows);
            visibleCount = maxRows;
        }

        int relativeSelectedIndex = Mathf.Clamp(selectedIndex - startIndex, 0, Mathf.Max(0, visibleCount - 1));

        for (int i = 0; i < rowSlots.Length; i++)
        {
            InteractionListRowUI row = rowSlots[i];
            if (row == null)
                continue;

            bool active = i < visibleCount;
            row.SetActiveRow(active);
            if (!active)
                continue;

            int actionIndex = startIndex + i;
            bool selected = i == relativeSelectedIndex;
            row.Apply(
                menu.GetSubActionLabel(actionIndex),
                null,
                selected,
                selected ? selectedKeyHint : string.Empty,
                theme);
        }

        SetVisible(true);
    }

    /// <summary>
    /// インタラクションを実行した瞬間に呼ぶ。リストを右へ流しながら消す。
    /// 演出が終わるまで Refresh / SetVisible では上書きされない。
    /// </summary>
    public void PlayUseDismiss()
    {
        if (dismissing)
            return;

        // そもそも表示されていないなら演出しない
        if (visibleAmount <= 0.001f)
            return;

        dismissing = true;
        dismissAmount = 0f;
        visibleState = false;
        visibleSettled = false;
        ApplyVisibilityState();
    }

    /// <summary>一覧を、この場所（物のすぐ上）に付いて回らせる。毎フレーム呼ぶ。</summary>
    public void SetFollowTarget(Vector3 worldPosition)
    {
        followActive = true;
        followWorld = worldPosition;
    }

    /// <summary>今までの決まった場所に戻す。</summary>
    public void ClearFollowTarget()
    {
        if (!followActive)
            return;
        followActive = false;
        ApplyVisibilityState();
    }

    public void SetVisible(bool visible)
    {
        // 退場演出中と、その直後のロックアウト中は横取りさせない
        if (dismissing)
            return;
        if (visible && reshowLockout > 0f)
            return;

        if (visibleState == visible && visibleSettled)
            return;

        visibleState = visible;
        visibleSettled = false;

        if (visible && panelRoot != null)
            panelRoot.SetActive(true);

        ApplyVisibilityState();
    }

    /// <summary>フェード + 下からの立ち上がり、および使用時の右スライドを進める。</summary>
    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        if (dismissing)
        {
            dismissAmount += dt / Mathf.Max(0.01f, theme.useDismissDuration);
            if (dismissAmount >= 1f)
            {
                dismissAmount = 1f;
                dismissing = false;
                visibleAmount = 0f;
                visibleSettled = true;
                reshowLockout = Mathf.Max(0f, theme.useDismissLockout);
                if (panelRoot != null)
                    panelRoot.SetActive(false);
            }

            ApplyVisibilityState();
            return;
        }

        if (reshowLockout > 0f)
            reshowLockout = Mathf.Max(0f, reshowLockout - dt);

        if (visibleSettled)
        {
            // カメラが動くと画面上の位置が変わるので、付いて回る間は毎フレーム置き直す
            if (followActive && visibleState)
                ApplyVisibilityState();
            return;
        }

        float target = visibleState ? 1f : 0f;
        float duration = Mathf.Max(0.01f, theme.panelFadeDuration);
        visibleAmount = Mathf.MoveTowards(visibleAmount, target, dt / duration);

        if (Mathf.Approximately(visibleAmount, target))
        {
            visibleSettled = true;
            if (!visibleState && panelRoot != null)
                panelRoot.SetActive(false);
        }

        ApplyVisibilityState();
    }

    void ApplyVisibilityState()
    {
        float alpha;
        Vector2 offset;

        if (dismissing)
        {
            float d = Mathf.Clamp01(dismissAmount);
            // 右へ加速しながら抜けていく。透明化は一定ペースで少し先行させる
            offset = new Vector2(theme.useSlideOutX * d * d, 0f);
            alpha = 1f - d;
        }
        else
        {
            float eased = visibleAmount * visibleAmount * (3f - 2f * visibleAmount);
            offset = new Vector2(0f, -theme.panelRiseY * (1f - eased));
            alpha = eased;
        }

        if (canvasGroup != null)
            canvasGroup.alpha = alpha;

        if (slideTarget != null)
        {
            if (followActive && TryGetFollowLocalPosition(out Vector2 local))
                slideTarget.localPosition = new Vector3(local.x + offset.x, local.y + offset.y, slideTarget.localPosition.z);
            else
                slideTarget.anchoredPosition = slideBasePosition + offset;
        }
    }

    /// <summary>出ている行のかたまりの「下辺の真ん中」が、物のすぐ上に来る位置を求める。</summary>
    bool TryGetFollowLocalPosition(out Vector2 local)
    {
        local = default;
        Camera cam = Camera.main;
        var parent = slideTarget.parent as RectTransform;
        if (cam == null || parent == null)
            return false;

        Vector3 screen = cam.WorldToScreenPoint(followWorld);
        if (screen.z <= 0.05f)
            return false;

        if (followCanvas == null)
            followCanvas = GetComponentInParent<Canvas>();
        Camera uiCam = followCanvas != null && followCanvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? followCanvas.worldCamera
            : null;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, uiCam, out Vector2 point))
            return false;

        // 出ている行の範囲（パネルの中での位置）
        bool any = false;
        float minX = 0f, maxX = 0f, minY = 0f, maxY = 0f;
        for (int i = 0; i < rowSlots.Length; i++)
        {
            InteractionListRowUI row = rowSlots[i];
            if (row == null || !row.gameObject.activeInHierarchy)
                continue;
            Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(slideTarget, row.transform);
            if (!any) { minX = b.min.x; maxX = b.max.x; minY = b.min.y; maxY = b.max.y; any = true; }
            else
            {
                minX = Mathf.Min(minX, b.min.x); maxX = Mathf.Max(maxX, b.max.x);
                minY = Mathf.Min(minY, b.min.y); maxY = Mathf.Max(maxY, b.max.y);
            }
        }
        if (!any)
            return false;

        Vector3 scale = slideTarget.localScale;
        minX *= scale.x; maxX *= scale.x; minY *= scale.y; maxY *= scale.y;

        const float gap = 10f;
        const float margin = 16f;
        float x = point.x - (minX + maxX) * 0.5f;
        float y = point.y + gap - minY;

        // 画面の外へ出さない
        Rect pr = parent.rect;
        x = Mathf.Clamp(x, pr.xMin + margin - minX, pr.xMax - margin - maxX);
        y = Mathf.Clamp(y, pr.yMin + margin - minY, pr.yMax - margin - maxY);
        local = new Vector2(x, y);
        return true;
    }

    void ApplyPanelTheme()
    {
        if (panelBackground == null)
            panelBackground = GetComponent<Image>();

        if (panelBackground == null)
            return;

        panelBackground.color = theme.panelBackgroundColor;

        if (applyRoundedPanel)
        {
            panelBackground.sprite = InteractionListSprites.Rounded;
            panelBackground.type = Image.Type.Sliced;
            panelBackground.pixelsPerUnitMultiplier = 2f;
        }
    }

    void HideAllRows()
    {
        if (rowSlots == null)
            return;

        for (int i = 0; i < rowSlots.Length; i++)
        {
            if (rowSlots[i] != null)
                rowSlots[i].SetActiveRow(false);
        }
    }

    void ApplyNonBlockingUiSettings()
    {
        if (canvasGroup != null)
        {
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;
        }
    }
}
