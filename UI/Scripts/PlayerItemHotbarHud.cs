using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 10スロットのアイテムホットバー（既定の配置は画面中央下。解放数に合わせて中央揃え、<see cref="alignLeft"/>）。1〜9・0で選択、C / 十字右で使用。パッドは L1 / R1 で切替。
/// 見た目・サイズは Prefab 手置き。実行時は解放数に応じた X 位置の再センターのみ行う。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerItemHotbarHud : MonoBehaviour
{
    const float BindTimeoutSeconds = 12f;

    [System.Serializable]
    sealed class SlotView
    {
        public RectTransform root;
        public Image frameImage;
        public Image iconImage;
        public TextMeshProUGUI keyLabel;
        public TextMeshProUGUI countLabel;
        public TextMeshProUGUI useHintLabel;
        [NonSerialized] public float baseAnchoredX;
        [NonSerialized] public float targetLocalY;
        [NonSerialized] public float currentLocalY;
        [NonSerialized] public bool hasItem;
    }

    [Header("スロット")]
    [SerializeField] SlotView[] slotViews = new SlotView[ItemHotbarRules.SlotCount];

    // 枠は UiTheme のスロット絵（真鍮・暗の縁＋墨の地、選択中は明るい真鍮）を差し替えて表す。
    // 絵が読めなかったときだけ、この色で素の枠を塗る。
    static Color frameColor => UiTheme.HudPanel;
    static Color selectedFrameColor => UiTheme.WithAlpha(UiTheme.SurfaceLight, 0.95f);
    static Color emptyIconColor => new(1f, 1f, 1f, 0.12f);
    static Color assignedIconColor => Color.white;

    [Header("見た目")]
    [SerializeField] float selectedRaiseY = 38f;
    [SerializeField] float bumpRaiseY = 50f;
    [SerializeField] float slotAnimSpeed = 16f;

    [Header("使えなかったとき")]
    [Tooltip("使えなかった枠を一瞬この色に染める。文字の通知は出さないので、ここが唯一の目に見える返事。")]
    [SerializeField] Color useFailFlashColor = new(1f, 0.22f, 0.18f, 1f);
    [Tooltip("赤から元の色へ戻りきるまでの秒数（実時間）。")]
    [SerializeField, Min(0.05f)] float useFailFlashSeconds = 0.35f;
    [Tooltip("ON: 使えなかったときに失敗音を鳴らす（拠点の『買えない』音と同じ）。")]
    [SerializeField] bool playUseFailSound = true;
    readonly Coroutine[] _failFlashRoutines = new Coroutine[ItemHotbarRules.SlotCount];

    [Header("並び")]
    [Tooltip("ON: 先頭の枠（1）を基準に右へ並べる。画面の左下に置くとき用。\n"
        + "解放数が増えても 1 番の位置は動かず、右へ伸びていく（左端から画面外へはみ出さない）。\n"
        + "OFF: 解放数に合わせて中央揃え（画面の中央下に置くとき用）。")]
    [SerializeField] bool alignLeft;

    [Header("左右の HUD とぶつけない")]
    [Tooltip("画面左端からこの幅（Canvas 座標）は空けておく。左下の持ち物・武器枠の領域。")]
    [SerializeField, Min(0f)] float reservedLeft = 500f;
    [Tooltip("画面右端からこの幅（Canvas 座標）は空けておく。右下のスキルホイールの領域。")]
    [SerializeField, Min(0f)] float reservedRight = 540f;
    [Tooltip("入りきらないときに縮める下限。")]
    [SerializeField, Range(0.3f, 1f)] float minFitScale = 0.6f;
    [Tooltip("ホットバー全体の大きさ（倍率）。1 で前のまま。2026-10-19 本人「アイテムホットバーを小さくする」。")]
    [SerializeField, Range(0.3f, 1.5f)] float baseScale = 1f;

    [Header("パッドの切替ヒント")]
    [Tooltip("端のスロットの外枠とチップの隙間。スロット間隔に対する比。")]
    [SerializeField] float sideHintGap = 0.14f;
    [SerializeField] float sideHintHeight = 34f;

    ItemBox _box;
    int _selectedIndex = 0;
    int _lastCenteredUnlocked = -1;
    float _lastFitParentWidth = -1f;
    float _slotStep = 126f;
    float _bindDeadline;
    bool _missingSlotWarned;
    readonly bool[] _bumpActive = new bool[ItemHotbarRules.SlotCount];
    RectTransform _prevSideHint;
    RectTransform _nextSideHint;

    public static PlayerItemHotbarHud Instance { get; private set; }
    public static int SelectedIndex => Instance != null ? Instance._selectedIndex : -1;
    public static event Action SelectionChanged;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        EnsureSlotViewArray();
        ResolveSlotRefsIfMissing();
        ValidateSlotRefs();
        CaptureLayoutFromPrefab();
        if (GetComponent<HotbarContextPrompt>() == null)
            gameObject.AddComponent<HotbarContextPrompt>();   // 状況に合わせたボタンの指示（2026-11-10）
        _bindDeadline = Time.unscaledTime + BindTimeoutSeconds;
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void OnEnable()
    {
        ItemBox.InventoryChanged += RefreshAll;
        GameSettings.InteractionInputDeviceChanged += OnDeviceChanged;
        InputRebindRow.BindingsChanged += OnBindingsChanged;
        RefreshAll();
    }

    void OnDisable()
    {
        ItemBox.InventoryChanged -= RefreshAll;
        GameSettings.InteractionInputDeviceChanged -= OnDeviceChanged;
        InputRebindRow.BindingsChanged -= OnBindingsChanged;
    }
    
    void OnDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        ApplySelectionVisuals();
        ApplySideHints(_lastCenteredUnlocked);
        if (_lastCenteredUnlocked > 0)
            ApplyFitScale(_lastCenteredUnlocked);
    }

    /// <summary>キー設定で「前／次のアイテム」「アイテムを使う」の割り当てが変わったら刻印を置き直す。</summary>
    void OnBindingsChanged()
    {
        ApplySelectionVisuals();
        ApplySideHints(_lastCenteredUnlocked);
    }

    void Update()
    {
        if (_box == null && Time.unscaledTime <= _bindDeadline)
            _box = ItemBox.ResolveInstance();

        int unlocked = GetUnlockedCount();
        if (unlocked != _lastCenteredUnlocked)
            ApplyUnlockedCentering(unlocked);
        else
            ApplyFitScaleIfParentResized();

        AnimateSlots();
        if (!CanAcceptHotbarInput())
            return;

        HandleHotbarKeys();
        HandleUseKey();
    }

    void EnsureSlotViewArray()
    {
        if (slotViews != null && slotViews.Length == ItemHotbarRules.SlotCount)
        {
            for (int i = 0; i < slotViews.Length; i++)
            {
                if (slotViews[i] == null)
                    slotViews[i] = new SlotView();
            }

            return;
        }

        var next = new SlotView[ItemHotbarRules.SlotCount];
        if (slotViews != null)
        {
            for (int i = 0; i < Mathf.Min(slotViews.Length, next.Length); i++)
                next[i] = slotViews[i];
        }

        for (int i = 0; i < next.Length; i++)
        {
            if (next[i] == null)
                next[i] = new SlotView();
        }

        slotViews = next;
    }

    int GetUnlockedCount()
    {
        return _box != null ? _box.GetUnlockedHotbarSlotCount() : ItemHotbarRules.SlotCount;
    }

    bool CanAcceptHotbarInput()
    {
        // 演出・ゲーム案内・ロード明け・会話・メニュー中は受けない。
        // 以前は演出カメラと持ち物しか見ておらず、会話中やゲーム案内中に
        // 数字キーの二度押しでアイテムが使えてしまっていた。
        if (!PlayerInputModeState.AllowsCombatInput)
            return false;

        if (ItemBoxUI.IsInventoryOpen)
            return false;

        return true;
    }

    void HandleHotbarKeys()
    {
#if ENABLE_INPUT_SYSTEM
        // 入れ替え UI（1〜4 で選ぶ）が出ている間は、数字キーでアイテム枠を動かさない（両方に効いていた・2026-11-13 見回り）
        if (MinimalSkillSwapPrompt.IsOpen) return;
        Keyboard keyboard = Keyboard.current;

        int unlocked = GetUnlockedCount();
        if (unlocked <= 0) return;

        if (keyboard != null)
        {
            for (int i = 0; i < unlocked && i < ItemHotbarRules.SlotCount; i++)
            {
                Key key = i < 9 ? Key.Digit1 + i : Key.Digit0;
                if (keyboard[key].wasPressedThisFrame)
                {
                    SelectSlot(i);
                }
            }
        }

        // 十字左右＝アイテム枠切替（上下はスキルホイール）。
        // 直読みではなく InputAction 経由にしてキーコンフィグで変更できるようにしてある。
        if (ProjectInputActions.WasPressedThisFrame(ProjectInputActions.ItemSlotNext))
            CycleSelectedSlot(+1);
        else if (ProjectInputActions.WasPressedThisFrame(ProjectInputActions.ItemSlotPrev))
            CycleSelectedSlot(-1);
#endif
    }

    void CycleSelectedSlot(int delta)
    {
        int unlocked = GetUnlockedCount();
        if (unlocked <= 0)
            return;

        int current = _selectedIndex < 0 ? 0 : _selectedIndex;
        int next = ((current + delta) % unlocked + unlocked) % unlocked;
        SetSelectedSlot(next, allowUseOnReselect: false);
    }

    void HandleUseKey()
    {
#if ENABLE_INPUT_SYSTEM
        // RT はドレインホール、LT は持ち物。アイテム使用は RB（キーボードは C）。
        // 以前は RT を直読みしていて、ドレインホールと同じボタンを奪い合っていた。
        InputAction useItem = ProjectInputActions.UseItem;
        bool usePressed = ProjectInputActions.WasPressedThisFrame(useItem);

        // キーマウは数字キーの二度押しで使う。キー設定からも外してあるので、
        // 古い上書き（E など）が残っていても「調べる」と一緒に暴発しないよう、パッド以外は通さない。
        if (usePressed && useItem != null && !(useItem.activeControl?.device is Gamepad))
            usePressed = false;

        // アクションが解決できない環境向けの保険。二重発火しないよう action が無いときだけ読む。
        if (!usePressed && useItem == null)
        {
            Keyboard keyboard = Keyboard.current;
            Gamepad gamepad = Gamepad.current;
            if (keyboard != null && keyboard.cKey.wasPressedThisFrame) usePressed = true;
            if (gamepad != null && gamepad.rightShoulder.wasPressedThisFrame) usePressed = true;
        }

        if (!usePressed)
            return;

        TryUseSelectedSlot();
#endif
    }

    void SelectSlot(int index) => SetSelectedSlot(index, allowUseOnReselect: true);

    void SetSelectedSlot(int index, bool allowUseOnReselect)
    {
        if (index < 0 || index >= ItemHotbarRules.SlotCount)
            return;

        if (_box != null && index >= _box.GetUnlockedHotbarSlotCount())
            return;

        if (_selectedIndex == index)
        {
            if (allowUseOnReselect)
                TryUseSelectedSlot();
            return;
        }

        _selectedIndex = index;
        // 数字キーで杭の枠を選んだら右手に構える（パッドの切り替えでは構えない。RB で構える）
        PlayerHeldStakeVisual.NotifySlotSelected(index, allowUseOnReselect);
        ApplySelectionVisuals();
        PlaySlotBump(index);
        SelectionChanged?.Invoke();
    }

    void TryUseSelectedSlot()
    {
        if (_selectedIndex < 0 || _box == null)
            return;

        // 杭は「使う」の代わりに、構える／しまうを切り替える（投げるのは攻撃ボタン。2026-11-09）
        if (PlayerHeldStakeVisual.TryToggleFromHotbar(_selectedIndex))
        {
            RefreshAll();
            return;
        }

        // 使えなかった理由は文字で出さない（プレイを遮る大きな通知になっていたため 2026-09-24 撤去）。
        // 代わりに失敗音と、枠の赤い点滅だけで返す。
        if (!ItemUseService.TryUseFromHotbarSlot(_selectedIndex, out _))
        {
            PlayUseFailFeedback(_selectedIndex);
            return;
        }

        RefreshAll();
    }

    /// <summary>使えなかったことを、音と枠の赤い点滅で返す。</summary>
    public void PlayUseFailFeedback(int index)
    {
        if (playUseFailSound)
            HubAudio.PlayDenied();

        if (index < 0 || index >= slotViews.Length || slotViews[index]?.frameImage == null)
            return;

        if (_failFlashRoutines[index] != null)
            StopCoroutine(_failFlashRoutines[index]);
        _failFlashRoutines[index] = StartCoroutine(FailFlashRoutine(index));
    }

    IEnumerator FailFlashRoutine(int index)
    {
        SlotView slot = slotViews[index];

        // 戻り先は『今この枠が本来あるべき色』。点滅中に選択が変わっても最後に正しい見た目へ戻す。
        ApplyFrameVisual(slot, index == _selectedIndex);
        Color restColor = slot.frameImage.color;

        float duration = Mathf.Max(0.05f, useFailFlashSeconds);
        float elapsed = 0f;
        while (elapsed < duration && slot.frameImage != null)
        {
            // 最初の 3 割は赤で止め、そこから元の色へ抜く。一瞬で消えると気づけない。
            float u = Mathf.Clamp01((elapsed / duration - 0.3f) / 0.7f);
            slot.frameImage.color = Color.Lerp(useFailFlashColor, restColor, u * u);
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        ApplyFrameVisual(slot, index == _selectedIndex);
        _failFlashRoutines[index] = null;
    }


    void EnsureDefaultSelection(int unlocked)
    {
        if (unlocked <= 0)
        {
            if (_selectedIndex != -1)
            {
                _selectedIndex = -1;
                SelectionChanged?.Invoke();
            }

            return;
        }

        if (_selectedIndex < 0 || _selectedIndex >= unlocked)
        {
            _selectedIndex = 0;
            SelectionChanged?.Invoke();
        }
    }

    public static void RefreshIfActive()
    {
        if (Instance != null)
            Instance.RefreshAll();
    }

    public static void PlaySlotPulseIfActive(int hotbarIndex)
    {
        if (Instance != null)
            Instance.PlaySlotBump(hotbarIndex);
    }

    public void PlaySlotBump(int index)
    {
        if (index < 0 || index >= slotViews.Length || _bumpActive[index])
            return;

        StartCoroutine(BumpSlotRoutine(index));
    }

    IEnumerator BumpSlotRoutine(int index)
    {
        _bumpActive[index] = true;
        SlotView slot = slotViews[index];
        if (slot?.root == null)
        {
            _bumpActive[index] = false;
            yield break;
        }

        float restY = _selectedIndex == index ? selectedRaiseY : 0f;
        float elapsed = 0f;
        const float upDuration = 0.08f;
        while (elapsed < upDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            slot.targetLocalY = Mathf.Lerp(restY, bumpRaiseY, elapsed / upDuration);
            yield return null;
        }

        elapsed = 0f;
        const float downDuration = 0.12f;
        float settleY = _selectedIndex == index ? selectedRaiseY : 0f;
        while (elapsed < downDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            slot.targetLocalY = Mathf.Lerp(bumpRaiseY, settleY, elapsed / downDuration);
            yield return null;
        }

        slot.targetLocalY = settleY;
        _bumpActive[index] = false;
    }

    void CaptureLayoutFromPrefab()
    {
        if (slotViews.Length < 2
            || slotViews[0]?.root == null
            || slotViews[1]?.root == null)
        {
            return;
        }

        _slotStep = slotViews[1].root.anchoredPosition.x - slotViews[0].root.anchoredPosition.x;
        if (Mathf.Approximately(_slotStep, 0f))
            _slotStep = 126f;

        for (int i = 0; i < slotViews.Length; i++)
        {
            SlotView slot = slotViews[i];
            if (slot?.root == null)
                continue;

            slot.baseAnchoredX = slot.root.anchoredPosition.x;
            slot.currentLocalY = slot.root.anchoredPosition.y;
            slot.targetLocalY = slot.currentLocalY;

            if (slot.keyLabel != null)
            {
                slot.keyLabel.fontSize = 15f;
                UiTheme.StyleNumeric(slot.keyLabel, UiTheme.TextSub);
            }
        }
    }

    void ApplyUnlockedCentering(int unlocked)
    {
        unlocked = Mathf.Clamp(unlocked, 1, ItemHotbarRules.SlotCount);
        _lastCenteredUnlocked = unlocked;

        float centerIndex = ResolveCenterIndex(unlocked);
        for (int i = 0; i < slotViews.Length; i++)
        {
            SlotView slot = slotViews[i];
            if (slot?.root == null)
                continue;

            slot.baseAnchoredX = (i - centerIndex) * _slotStep;
        }

        ApplySideHints(unlocked);
        ApplyFitScale(unlocked);
    }

    void ApplyFitScaleIfParentResized()
    {
        var parent = transform.parent as RectTransform;
        if (parent != null && !Mathf.Approximately(parent.rect.width, _lastFitParentWidth) && _lastCenteredUnlocked > 0)
            ApplyFitScale(_lastCenteredUnlocked);
    }

    /// <summary>
    /// 解放数が増えて左下の武器枠や右下のスキルホイールに届くときは、バー全体を縮めて間に収める。
    /// 中央揃えのときだけ。縮めるのは root の localScale（枠の配置計算はそのまま）。
    /// </summary>
    void ApplyFitScale(int unlocked)
    {
        var parent = transform.parent as RectTransform;
        if (parent == null)
            return;

        float parentWidth = parent.rect.width;
        _lastFitParentWidth = parentWidth;
        if (alignLeft || parentWidth <= 1f)
        {
            transform.localScale = new Vector3(baseScale, baseScale, 1f);
            return;
        }

        int clamped = Mathf.Clamp(unlocked, 1, ItemHotbarRules.SlotCount);
        float slotHalf = ResolveSlotHalfWidth();
        float halfBar = ((clamped - 1) * 0.5f * Mathf.Abs(_slotStep) + slotHalf) * baseScale;

        // パッドのときは両端の L1 / R1 チップも幅に含める。
        bool pad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
        if (pad)
            halfBar += Mathf.Abs(_slotStep) * (sideHintGap + 0.5f) * baseScale;

        var rt = (RectTransform)transform;
        float center = parentWidth * rt.anchorMin.x + rt.anchoredPosition.x;
        float halfAvail = Mathf.Min(center - reservedLeft, parentWidth - reservedRight - center);
        float scale = halfBar > 1f && halfAvail > 0f ? Mathf.Clamp(halfAvail / halfBar, minFitScale, 1f) : 1f;
        scale *= baseScale;
        transform.localScale = new Vector3(scale, scale, 1f);
    }

    /// <summary>
    /// 両端の外側に L1 / R1 を出す。パッドのときだけ。
    ///
    /// 切替はキーボードには無い操作（1〜9 で直接選ぶ）なので、キーマウでは何も出さない。
    /// 解放数で端の位置が動くので、再センターのたびに置き直す。
    /// </summary>
    void ApplySideHints(int unlocked)
    {
        _prevSideHint = EnsureSideHint(_prevSideHint, "SideHintPrev");
        _nextSideHint = EnsureSideHint(_nextSideHint, "SideHintNext");
        if (_prevSideHint == null || _nextSideHint == null)
            return;

        bool pad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
        _prevSideHint.gameObject.SetActive(pad);
        _nextSideHint.gameObject.SetActive(pad);
        if (!pad)
            return;

        int clamped = Mathf.Clamp(unlocked, 1, ItemHotbarRules.SlotCount);
        float centerIndex = ResolveCenterIndex(clamped);
        float margin = _slotStep * sideHintGap;

        // 端のスロットの「外枠」を基準にする。間隔だけで置くと、枠幅ぶん食い込む。
        float slotHalf = ResolveSlotHalfWidth();
        float leftEdge = -centerIndex * _slotStep - slotHalf;
        float rightEdge = (clamped - 1 - centerIndex) * _slotStep + slotHalf;

        PlaceSideHint(_prevSideHint, ActionGlyph.ResolveGlyphKey("Player/Previous", true, "LB"), leftEdge - margin, extendLeft: true);
        PlaceSideHint(_nextSideHint, ActionGlyph.ResolveGlyphKey("Player/Next", true, "RB"), rightEdge + margin, extendLeft: false);
    }

    /// <summary>
    /// どの枠番号を root の中心（x = 0）に置くか。
    /// 中央揃えなら真ん中の枠、左揃えなら常に 1 番の枠。
    /// </summary>
    float ResolveCenterIndex(int unlocked) =>
        alignLeft ? 0f : (Mathf.Clamp(unlocked, 1, ItemHotbarRules.SlotCount) - 1) * 0.5f;

    RectTransform EnsureSideHint(RectTransform current, string name)
    {
        if (current != null)
            return current;

        Transform found = transform.Find(name);
        if (found != null)
            return found as RectTransform;

        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = Vector2.zero;
        return rt;
    }

    /// <summary>
    /// チップを 1 個組んで、<paramref name="edgeX"/> に接するように置く。
    /// <see cref="InputGlyphChip"/> は親の右端から左へ伸びるので、左側はそのまま、
    /// 右側は幅だけ足せば内側の縁が edgeX に合う。幅は文字数で変わるので置いたあとに決める。
    /// </summary>
    void PlaceSideHint(RectTransform host, string glyphKey, float edgeX, bool extendLeft)
    {
        ClearChildren(host);
        InputGlyphChip.Build(host, glyphKey, pad: true, sideHintHeight, ResolveHintFont(), out float width);
        host.anchoredPosition = new Vector2(extendLeft ? edgeX : edgeX + width, 0f);
    }

    /// <summary>スロット枠の半幅。取れないときは間隔から見積もる。</summary>
    float ResolveSlotHalfWidth()
    {
        for (int i = 0; i < slotViews.Length; i++)
        {
            RectTransform slotRoot = slotViews[i]?.root;
            if (slotRoot != null && slotRoot.rect.width > 1f)
                return slotRoot.rect.width * 0.5f;
        }

        return _slotStep * 0.45f;
    }

    TMP_FontAsset ResolveHintFont()
    {
        for (int i = 0; i < slotViews.Length; i++)
        {
            TextMeshProUGUI label = slotViews[i]?.keyLabel;
            if (label != null && label.font != null)
                return label.font;
        }

        return TMP_Settings.defaultFontAsset;
    }

    static void ClearChildren(Transform host)
    {
        for (int i = host.childCount - 1; i >= 0; i--)
        {
            GameObject child = host.GetChild(i).gameObject;
            // エディタでは Destroy が遅延して二重に積まれる。
            if (Application.isPlaying)
                Destroy(child);
            else
                DestroyImmediate(child);
        }
    }

    void RefreshAll()
    {
        if (_box == null)
            _box = ItemBox.ResolveInstance();

        int unlocked = GetUnlockedCount();
        ApplyUnlockedCentering(unlocked);

        for (int i = 0; i < slotViews.Length; i++)
        {
            bool visible = i < unlocked;
            if (slotViews[i]?.root != null)
                slotViews[i].root.gameObject.SetActive(visible);
            if (visible)
                ApplySlotContent(i);
        }

        EnsureDefaultSelection(unlocked);
        ApplySelectionVisuals();
    }

    void ApplySlotContent(int index)
    {
        if (index < 0 || index >= slotViews.Length)
            return;

        SlotView slot = slotViews[index];
        if (slot?.iconImage == null)
            return;

        string itemId = _box != null ? _box.GetHotbarItemId(index) : "";
        Sprite sprite = _box != null && !string.IsNullOrEmpty(itemId)
            ? _box.GetItemIconSprite(itemId)
            : null;

        bool hasItem = !string.IsNullOrEmpty(itemId);
        bool showIcon = hasItem && sprite != null;
        slot.hasItem = hasItem;
        ApplyFrameVisual(slot, index == _selectedIndex);
        slot.iconImage.sprite = sprite;
        slot.iconImage.enabled = showIcon;
        slot.iconImage.color = showIcon ? assignedIconColor : emptyIconColor;
        slot.iconImage.preserveAspect = true;

        EnsureCountLabel(slot);
        if (slot.countLabel != null)
        {
            int stackCount = _box != null && !string.IsNullOrEmpty(itemId)
                ? _box.GetHotbarStackCount(index)
                : 0;
            bool showCount = stackCount > 1;
            slot.countLabel.gameObject.SetActive(showCount);
            slot.countLabel.text = showCount ? stackCount.ToString() : string.Empty;
        }
    }

    void EnsureCountLabel(SlotView slot)
    {
        if (slot?.root == null || slot.countLabel != null)
            return;

        Transform found = slot.root.Find("CountLabel");
        if (found != null)
        {
            slot.countLabel = found.GetComponent<TextMeshProUGUI>();
            return;
        }

        var countGo = new GameObject("CountLabel", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        countGo.transform.SetParent(slot.root, false);
        var countRect = countGo.GetComponent<RectTransform>();
        countRect.anchorMin = new Vector2(1f, 0f);
        countRect.anchorMax = new Vector2(1f, 0f);
        countRect.pivot = new Vector2(1f, 0f);
        countRect.anchoredPosition = new Vector2(-4f, 4f);
        countRect.sizeDelta = new Vector2(36f, 24f);
        var countLabel = countGo.GetComponent<TextMeshProUGUI>();
        countLabel.fontSize = 21f;
        countLabel.alignment = TextAlignmentOptions.BottomRight;
        countLabel.raycastTarget = false;
        UiTheme.StyleNumeric(countLabel, UiTheme.TextStrong);
        slot.countLabel = countLabel;
    }

    void ApplySelectionVisuals()
    {
        for (int i = 0; i < slotViews.Length; i++)
        {
            SlotView slot = slotViews[i];
            if (slot?.root == null)
                continue;

            bool selected = i == _selectedIndex;
            slot.targetLocalY = selected ? selectedRaiseY : 0f;
            ApplyFrameVisual(slot, selected);

            ApplyUseHint(i, selected);
        }
    }

    static void ApplyFrameVisual(SlotView slot, bool selected)
    {
        if (slot?.frameImage == null)
            return;

        Sprite sprite = selected
            ? UiTheme.SlotSelected
            : slot.hasItem ? UiTheme.Slot : UiTheme.SlotEmpty;
        if (sprite == null)
        {
            slot.frameImage.color = selected ? selectedFrameColor : frameColor;
            return;
        }

        slot.frameImage.sprite = sprite;
        slot.frameImage.type = Image.Type.Sliced;
        slot.frameImage.pixelsPerUnitMultiplier = 1f;
        slot.frameImage.color = Color.white;
    }

    /// <summary>枠の根（状況の指示を載せる場所）。範囲外は null。</summary>
    public RectTransform GetSlotRoot(int index)
    {
        if (index < 0 || index >= slotViews.Length)
            return null;
        return slotViews[index]?.root;
    }

    void ApplyUseHint(int index, bool selected)
    {
        SlotView slot = slotViews[index];
        if (slot?.root == null)
            return;

        EnsureUseHintLabel(slot);
        if (slot.useHintLabel == null)
            return;

        bool show = false;
        if (selected && _box != null)
        {
            string itemId = _box.GetHotbarItemId(index);
            ItemData data = _box.GetItemData(itemId);
            show = !string.IsNullOrEmpty(itemId)
                   && data != null
                   && ItemUseService.HasUsePipeline(data);
        }

        bool isGamepad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;
        show = show && isGamepad && !HotbarContextPrompt.Enabled;   // 指示は HotbarContextPrompt が出す（2026-11-10）

        // 文字は出さない。使うボタンは十字右で、"→" だけだと切替と紛らわしい。
        // 十字の図の右だけを光らせたチップを置く（一覧やカードと同じ絵）。
        slot.useHintLabel.gameObject.SetActive(false);

        RectTransform hintHost = slot.useHintLabel.rectTransform;
        ClearChildren(hintHost);
        hintHost.gameObject.SetActive(show);
        if (show)
        {
            slot.useHintLabel.gameObject.SetActive(true);
            slot.useHintLabel.text = string.Empty;
            InputGlyphChip.Build(hintHost, ActionGlyph.ResolveGlyphKey("Player/UseItem", true, "DpadRight"), pad: true, sideHintHeight, ResolveHintFont(), out float width);
            hintHost.anchoredPosition = new Vector2(width * 0.5f, hintHost.anchoredPosition.y);
        }
    }

    void EnsureUseHintLabel(SlotView slot)
    {
        if (slot?.root == null || slot.useHintLabel != null)
            return;

        Transform found = slot.root.Find("UseHintLabel");
        if (found != null)
        {
            slot.useHintLabel = found.GetComponent<TextMeshProUGUI>();
            return;
        }

        var hintGo = new GameObject("UseHintLabel", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        hintGo.transform.SetParent(slot.root, false);
        var hintRect = hintGo.GetComponent<RectTransform>();
        hintRect.anchorMin = new Vector2(0.5f, 1f);
        hintRect.anchorMax = new Vector2(0.5f, 1f);
        hintRect.pivot = new Vector2(0.5f, 0f);
        hintRect.anchoredPosition = new Vector2(0f, 6f);
        hintRect.sizeDelta = new Vector2(56f, 30f);

        var hintLabel = hintGo.GetComponent<TextMeshProUGUI>();
        hintLabel.fontSize = 20f;
        hintLabel.alignment = TextAlignmentOptions.Center;
        hintLabel.raycastTarget = false;
        UiTheme.StyleBody(hintLabel, UiTheme.BrassLight, bold: true);

        slot.useHintLabel = hintLabel;
    }

    void AnimateSlots()
    {
        for (int i = 0; i < slotViews.Length; i++)
        {
            SlotView slot = slotViews[i];
            if (slot?.root == null)
                continue;

            slot.currentLocalY = Mathf.Lerp(slot.currentLocalY, slot.targetLocalY, Time.unscaledDeltaTime * slotAnimSpeed);
            slot.root.anchoredPosition = new Vector2(slot.baseAnchoredX, slot.currentLocalY);
        }
    }

    void ResolveSlotRefsIfMissing()
    {
        for (int i = 0; i < slotViews.Length; i++)
        {
            if (slotViews[i].root != null)
                continue;

            Transform found = transform.Find($"HotbarSlot{i}");
            if (found == null)
                continue;

            slotViews[i].root = found as RectTransform;
            slotViews[i].frameImage = found.Find("Frame")?.GetComponent<Image>();
            slotViews[i].iconImage = found.Find("Icon")?.GetComponent<Image>();
            slotViews[i].keyLabel = found.Find("KeyLabel")?.GetComponent<TextMeshProUGUI>();
        }
    }

    void ValidateSlotRefs()
    {
        if (_missingSlotWarned)
            return;

        for (int i = 0; i < slotViews.Length; i++)
        {
            if (slotViews[i]?.root != null)
                continue;

            _missingSlotWarned = true;
            Debug.LogError(
                $"[PlayerItemHotbarHud] HotbarSlot{i} が未配置です。Main Canvas 配下に HotbarSlot0〜9 を手置きしてください。",
                this);
            return;
        }
    }
}
