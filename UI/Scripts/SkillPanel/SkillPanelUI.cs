using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 持ち物の「スキル」タブ（2026-10-05 復活 → 2026-10-08 ホイール 4 枠＋控え）。
///
/// <para>
/// 上: ホイールの 4 枠（戦闘で撃てるのはここだけ）。下: 控え（吸ったスキルがためておける。撃てない）。右: 説明。
/// </para>
/// <para>
/// 入れ替え: ドラッグ＆ドロップ（控え→枠、枠→枠、枠→控え、控えの中）。
/// ドラッグできないとき（パッド）は、控えのスキルを選ぶと右に「ホイールのどこに入れる？ I〜IV」が出る。
/// 枠のスキルは「控えに戻す」。枠を 2 回押す（パッドは A）と、その技を「使う」に切り替える。
/// </para>
/// <para>
/// 部品は <c>RogueAI/UI/Build Skill Panel</c>（Editor/UI/SkillPanelLayoutSetup.cs）で Main Canvas.prefab に焼いてある。
/// ここは中身を流し込むだけで、位置・大きさは書き換えない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class SkillPanelUI : MonoBehaviour, IUiPadFocusProvider
{
    const int WheelCount = 4;
    static readonly string[] SlotNumerals = { "I", "II", "III", "IV" };

    [Header("ホイール（上）")]
    public SkillPanelCellUI[] wheelCells = new SkillPanelCellUI[WheelCount];
    public TMP_Text wheelHeading;
    public TMP_Text wheelHint;

    [Header("控え（下）")]
    public SkillPanelCellUI[] reserveCells = new SkillPanelCellUI[PlayerSkillRegistry.DefaultReserveCapacity];
    [Tooltip("控えの一覧の地。空いた所に落としたら控えの末尾へ。")]
    public SkillPanelCellUI reserveArea;
    public TMP_Text reserveHeading;
    public TMP_Text reserveHint;

    [Tooltip("一覧の上の 1 行（ストック合計・使用中）。")]
    public TMP_Text summaryLabel;

    [Header("詳細の札")]
    public GameObject detailContent;
    [Tooltip("空き枠・スキルなしのときに出す。")]
    public GameObject detailEmpty;
    public TMP_Text detailEmptyTitle;
    public TMP_Text detailEmptyBody;
    public Image detailIconFrame;
    public Image detailIcon;
    public TMP_Text detailName;
    public TMP_Text detailTag;
    public TMP_Text detailDescription;
    public TMP_Text stockCaption;
    public TMP_Text stockValue;

    [Header("詳細のボタン（ホイールの枠を見ているとき）")]
    public Button useButton;
    public Image useButtonPlate;
    public TMP_Text useButtonLabel;
    public Button reserveButton;
    public Image reserveButtonPlate;
    public TMP_Text reserveButtonLabel;

    [Header("控えを見ているときの案内")]
    public GameObject pickerRoot;
    public TMP_Text pickerCaption;

    [Header("ドラッグ")]
    [Tooltip("ドラッグ中にカーソルに付いてくるアイコン。")]
    public Image dragGhost;

    [Header("入力")]
    [Tooltip("使用中の札に出す発動ボタン。キー設定を変えたら表示も付いてくる。")]
    [SerializeField] string castActionPath = "Player/Skill1";

    [Header("切り替えた瞬間の手応え")]
    [SerializeField, Min(1f)] float equipPunchScale = 1.06f;
    [SerializeField, Min(0.01f)] float equipPunchSeconds = 0.2f;

    SkillPanelCellUI.CellKind _viewKind = SkillPanelCellUI.CellKind.Wheel;
    int _viewIndex = -1;
    bool _wired;
    string _glyphCacheKey;
    Coroutine _punch;
    Transform _punchTarget;

    SkillPanelCellUI _held;
    float _pickTime = -10f;
    bool _dragging;
    SkillPanelCellUI _dragHover;
    bool _dropHandled;
    readonly List<RaycastResult> _raycastBuffer = new List<RaycastResult>();

    // ── 色（UiTheme から） ─────────────────────
    static Color NameColor => UiTheme.TextStrong;
    static Color EmptyColor => UiTheme.TextMuted;
    static Color MagicTagColor => UiTheme.VoidLight;
    static Color PhysicalTagColor => UiTheme.TextSub;

    bool ViewingWheel => _viewKind == SkillPanelCellUI.CellKind.Wheel;

    void OnEnable()
    {
        WireOnce();
        PlayerSkillRegistry.SkillsChanged += Refresh;
        GameSettings.LanguageChanged += HandleLanguageChanged;
        GameSettings.InteractionInputDeviceChanged += HandleDeviceChanged;
        InputRebindRow.BindingsChanged += HandleBindingsChanged;

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        _viewKind = SkillPanelCellUI.CellKind.Wheel;
        _viewIndex = ResolveInitialViewedSlot(registry);
        _glyphCacheKey = null;
        Refresh();
    }

    void OnDisable()
    {
        PlayerSkillRegistry.SkillsChanged -= Refresh;
        GameSettings.LanguageChanged -= HandleLanguageChanged;
        GameSettings.InteractionInputDeviceChanged -= HandleDeviceChanged;
        InputRebindRow.BindingsChanged -= HandleBindingsChanged;

        if (_punch != null)
        {
            StopCoroutine(_punch);
            _punch = null;
        }

        if (_punchTarget != null)
            _punchTarget.localScale = Vector3.one;

        CancelDrag();
    }

    void HandleLanguageChanged(GameLanguage _) => Refresh();

    void HandleDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        _glyphCacheKey = null;
        CancelDrag();
        Refresh();
    }

    void HandleBindingsChanged()
    {
        _glyphCacheKey = null;
        Refresh();
    }

    void WireOnce()
    {
        if (_wired)
            return;

        _wired = true;
        foreach (SkillPanelCellUI cell in AllCells())
        {
            cell.owner = this;
            cell.Selected += HandleCellSelected;
            if (cell.button != null)
            {
                SkillPanelCellUI captured = cell;
                cell.button.onClick.AddListener(() => HandleCellClicked(captured));
            }
        }

        if (reserveArea != null)
            reserveArea.owner = this;

        if (useButton != null)
            useButton.onClick.AddListener(() => TryUse(_viewIndex));
        if (reserveButton != null)
            reserveButton.onClick.AddListener(MoveViewedToReserve);


        if (dragGhost != null)
        {
            dragGhost.raycastTarget = false;
            dragGhost.gameObject.SetActive(false);
        }
    }

    IEnumerable<SkillPanelCellUI> AllCells()
    {
        for (int i = 0; i < wheelCells.Length; i++)
            if (wheelCells[i] != null)
                yield return wheelCells[i];
        for (int i = 0; i < reserveCells.Length; i++)
            if (reserveCells[i] != null)
                yield return reserveCells[i];
    }

    // ── 操作（2026-10-08 マイクラ風: クリックで掴む → 置きたいマスでクリック） ─────────

    const float QuickReclickSeconds = 0.35f;

    static bool IsPad =>
        GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;

    /// <summary>
    /// 押した（クリック／パッドの A）。
    /// 何も持っていない: スキルのあるマスなら掴む（空きマスなら見るだけ）。
    /// 持っている: 掴んだマスなら戻す（すぐ押し直したらホイールのスキルは「使う」に切り替え）。
    /// 別のマスなら置く。そこにスキルがあれば入れ替えて、今度はそれを持つ。
    /// </summary>
    /// <summary>控えの一覧の隙間を押した（持っていればそこへ置く＝控えの末尾へ）。</summary>
    public void HandleAreaClicked()
    {
        if (_held != null && reserveArea != null)
            PlaceOn(reserveArea);
    }

    void HandleCellClicked(SkillPanelCellUI cell)
    {
        if (cell == null)
            return;

        if (_held == null)
        {
            if (SkillAt(cell) != null)
                Pick(cell);
            else
                View(cell.kind, cell.index);
            return;
        }

        if (cell == _held)
        {
            bool quick = Time.unscaledTime - _pickTime <= QuickReclickSeconds;
            PutDown();
            if (quick && cell.kind == SkillPanelCellUI.CellKind.Wheel)
                TryUse(cell.index);
            return;
        }

        PlaceOn(cell);
    }

    /// <summary>パッドの十字で選んだマスは説明を出す（持っている間は見るだけ変えない）。</summary>
    void HandleCellSelected(SkillPanelCellUI cell)
    {
        if (cell == null || !IsPad || _held != null)
            return;

        View(cell.kind, cell.index);
    }

    void View(SkillPanelCellUI.CellKind kind, int index)
    {
        if (kind == _viewKind && index == _viewIndex)
            return;

        _viewKind = kind;
        _viewIndex = index;
        Refresh();
    }

    void Pick(SkillPanelCellUI cell)
    {
        _held = cell;
        _pickTime = Time.unscaledTime;
        _dropHandled = false;
        _viewKind = cell.kind;
        _viewIndex = cell.index;
        Refresh();
    }

    /// <summary>手の物を元に戻す（データ上は元のマスに入ったままなので、表示を戻すだけ）。</summary>
    void PutDown()
    {
        _held = null;
        SetHover(null);
        if (dragGhost != null)
            dragGhost.gameObject.SetActive(false);
        Refresh();
    }

    void PlaceOn(SkillPanelCellUI target)
    {
        SkillPanelCellUI source = _held;
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (source == null || target == null || registry == null)
            return;

        if (!CanDropOn(target))
        {
            Punch(target);
            return;
        }

        bool swapped = SkillAt(target) != null;
        if (!ApplyDrop(registry, source, target, out SkillPanelCellUI.CellKind viewKind, out int viewIndex))
        {
            Punch(target);
            return;
        }

        // 入れ替えたら、元のマスに来たスキルを今度は手に持つ（マイクラと同じ）
        bool keep = swapped && SkillAt(source) != null;
        _held = keep ? source : null;
        _pickTime = -10f;
        if (!keep)
        {
            SetHover(null);
            if (dragGhost != null)
                dragGhost.gameObject.SetActive(false);
        }

        _viewKind = viewKind;
        _viewIndex = viewIndex;
        Refresh();
        Punch(Cell(viewKind, viewIndex));
    }

    void TryUse(int slotIndex)
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null || slotIndex < 0 || slotIndex >= WheelCount)
            return;

        if (registry.GetWheelSkillAt(slotIndex) == null)
            return;

        _viewKind = SkillPanelCellUI.CellKind.Wheel;
        _viewIndex = slotIndex;
        bool changed = registry.SelectedWheelIndex != slotIndex;
        if (!registry.SelectWheelSlot(slotIndex))
            return;

        if (!changed)
            Refresh();

        Punch(Cell(SkillPanelCellUI.CellKind.Wheel, slotIndex));
    }

    void MoveViewedToReserve()
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null || !ViewingWheel)
            return;

        _held = null;
        int before = registry.ReserveCount;
        if (!registry.UnequipToReserve(_viewIndex))
            return;

        View(SkillPanelCellUI.CellKind.Reserve, before);
        Punch(Cell(SkillPanelCellUI.CellKind.Reserve, before));
        FocusIfPad(Cell(SkillPanelCellUI.CellKind.Reserve, before));
    }

    // ── ドラッグ＆ドロップ（押した瞬間のクリックで掴んでいるので、離した所に置くだけ） ─────

    public void BeginCellDrag(SkillPanelCellUI cell, PointerEventData eventData)
    {
        if (_held == null && SkillAt(cell) != null)
            Pick(cell);
        if (_held == null)
            return;

        _dragging = true;
        _dropHandled = false;
    }

    public void UpdateCellDrag(PointerEventData eventData)
    {
        if (_held == null)
            return;

        SetHover(FindCellUnder(eventData));
    }

    public void EndCellDrag(PointerEventData eventData)
    {
        bool wasDragging = _dragging;
        _dragging = false;
        if (!wasDragging || _held == null || _dropHandled)
            return;

        // 何も無い所で離した → 手の物を戻す（掴んだマスの上で離したならそのまま持つ）
        if (FindCellUnder(eventData) == null)
            PutDown();
    }

    public void DropOnCell(SkillPanelCellUI target)
    {
        if (!_dragging || _held == null || target == null || target == _held)
            return;

        _dropHandled = true;
        PlaceOn(target);
    }

    static bool ApplyDrop(PlayerSkillRegistry registry, SkillPanelCellUI source, SkillPanelCellUI target,
        out SkillPanelCellUI.CellKind viewKind, out int viewIndex)
    {
        viewKind = source.kind;
        viewIndex = source.index;

        bool fromWheel = source.kind == SkillPanelCellUI.CellKind.Wheel;
        switch (target.kind)
        {
            case SkillPanelCellUI.CellKind.Wheel:
                viewKind = SkillPanelCellUI.CellKind.Wheel;
                viewIndex = target.index;
                return fromWheel
                    ? registry.SwapWheelSlots(source.index, target.index)
                    : registry.EquipFromReserve(source.index, target.index);

            case SkillPanelCellUI.CellKind.Reserve:
                if (fromWheel)
                {
                    // 控えのスキルの上 → 入れ替え。空いた所 → 控えへ戻す
                    if (registry.GetReserveSkillAt(target.index) != null)
                    {
                        viewKind = SkillPanelCellUI.CellKind.Reserve;
                        viewIndex = target.index;
                        return registry.EquipFromReserve(target.index, source.index);
                    }

                    viewKind = SkillPanelCellUI.CellKind.Reserve;
                    viewIndex = registry.ReserveCount;
                    return registry.UnequipToReserve(source.index);
                }

                viewKind = SkillPanelCellUI.CellKind.Reserve;
                if (registry.GetReserveSkillAt(target.index) != null)
                {
                    viewIndex = target.index;
                    return registry.SwapReserve(source.index, target.index);
                }
                viewIndex = registry.ReserveCount - 1;
                return registry.MoveReserve(source.index, registry.ReserveCount - 1);

            case SkillPanelCellUI.CellKind.ReserveArea:
                if (!fromWheel)
                    return false;
                viewKind = SkillPanelCellUI.CellKind.Reserve;
                viewIndex = registry.ReserveCount;
                return registry.UnequipToReserve(source.index);
        }

        return false;
    }

    void CancelDrag()
    {
        _dragging = false;
        if (_held != null)
            PutDown();
    }

    void SetHover(SkillPanelCellUI cell)
    {
        if (cell != null && !CanDropOn(cell))
            cell = null;

        if (_dragHover == cell)
            return;

        if (_dragHover != null)
            _dragHover.SetDropHighlight(false);
        _dragHover = cell;
        if (_dragHover != null)
            _dragHover.SetDropHighlight(true);
    }

    bool CanDropOn(SkillPanelCellUI cell)
    {
        if (_held == null || cell == null || cell == _held)
            return false;

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
            return false;

        bool fromWheel = _held.kind == SkillPanelCellUI.CellKind.Wheel;
        switch (cell.kind)
        {
            case SkillPanelCellUI.CellKind.Wheel:
                return true;
            case SkillPanelCellUI.CellKind.Reserve:
                if (fromWheel)
                    return registry.GetReserveSkillAt(cell.index) != null || !registry.IsReserveFull;
                return true;
            case SkillPanelCellUI.CellKind.ReserveArea:
                return fromWheel && !registry.IsReserveFull;
        }

        return false;
    }

    SkillPanelCellUI FindCellUnder(PointerEventData eventData)
    {
        EventSystem es = EventSystem.current;
        if (es == null)
            return null;

        _raycastBuffer.Clear();
        es.RaycastAll(eventData, _raycastBuffer);
        for (int i = 0; i < _raycastBuffer.Count; i++)
        {
            GameObject go = _raycastBuffer[i].gameObject;
            if (go == null)
                continue;
            SkillPanelCellUI cell = go.GetComponentInParent<SkillPanelCellUI>();
            if (cell != null && (cell.owner == this || cell == reserveArea))
                return cell;
        }

        return null;
    }

    /// <summary>手に持っているスキルをカーソル（パッドは選んでいるマス）に付ける。</summary>
    void LateUpdate()
    {
        if (_held == null || dragGhost == null)
            return;

        PlayerSkillDefinition skill = SkillAt(_held);
        if (skill == null)
        {
            PutDown();
            return;
        }

        if (!dragGhost.gameObject.activeSelf)
            dragGhost.gameObject.SetActive(true);
        dragGhost.sprite = skill.icon;
        dragGhost.enabled = skill.icon != null;
        dragGhost.transform.SetAsLastSibling();

        Vector2 screen;
        EventSystem es = EventSystem.current;
        if (IsPad && UiInputMode.IsSelectionMode && es != null && es.currentSelectedGameObject != null
            && es.currentSelectedGameObject.transform is RectTransform sel)
        {
            screen = RectTransformUtility.WorldToScreenPoint(null, sel.TransformPoint(new Vector3(sel.rect.xMax, sel.rect.yMax, 0f)));
            screen += new Vector2(-30f, -30f);
        }
        else
        {
            CustomUiCursor cursor = CustomUiCursor.Instance;
            screen = cursor != null ? cursor.ScreenPosition
                : UnityEngine.InputSystem.Mouse.current != null ? UnityEngine.InputSystem.Mouse.current.position.ReadValue() : Vector2.zero;
            screen += new Vector2(24f, -24f);
        }

        var parent = dragGhost.rectTransform.parent as RectTransform;
        Canvas canvas = dragGhost.canvas;
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        if (parent != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, cam, out Vector2 local))
            dragGhost.rectTransform.localPosition = local;

        // パッド・クリックで持っているときも、置ける先を光らせる
        if (!_dragging && es != null)
        {
            SkillPanelCellUI under = null;
            if (IsPad && es.currentSelectedGameObject != null)
                under = es.currentSelectedGameObject.GetComponentInParent<SkillPanelCellUI>();
            else
            {
                var ped = new PointerEventData(es) { position = screen - new Vector2(24f, -24f) };
                under = FindCellUnder(ped);
            }
            SetHover(under);
        }
    }

    static void SetAlpha(Graphic g, float a)
    {
        Color c = g.color;
        c.a = a;
        g.color = c;
    }

    // ── 手応え・フォーカス ───────────────────────

    void Punch(SkillPanelCellUI cell)
    {
        if (!isActiveAndEnabled || cell == null)
            return;

        if (_punch != null)
        {
            StopCoroutine(_punch);
            if (_punchTarget != null)
                _punchTarget.localScale = Vector3.one;
        }

        _punchTarget = cell.transform;
        _punch = StartCoroutine(PunchRoutine(cell.transform));
    }

    IEnumerator PunchRoutine(Transform target)
    {
        float t = 0f;
        while (t < equipPunchSeconds)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / equipPunchSeconds);
            // 0 → 1 → 0 の山（すぐ膨らんで、ゆっくり戻る）
            float bump = k < 0.3f ? k / 0.3f : 1f - (k - 0.3f) / 0.7f;
            target.localScale = Vector3.one * Mathf.Lerp(1f, equipPunchScale, bump * bump * (3f - 2f * bump));
            yield return null;
        }

        target.localScale = Vector3.one;
        _punch = null;
    }

    static void FocusIfPad(SkillPanelCellUI cell)
    {
        if (!IsPad || cell == null || cell.button == null)
            return;
        UiEventSystemUtility.FocusSelectable(cell.button);
    }

    public Selectable GetDefaultFocusSelectable()
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        int slot = registry != null ? Mathf.Clamp(registry.SelectedWheelIndex, 0, WheelCount - 1) : 0;
        SkillPanelCellUI cell = Cell(SkillPanelCellUI.CellKind.Wheel, slot);
        return cell != null ? cell.button : null;
    }

    SkillPanelCellUI Cell(SkillPanelCellUI.CellKind kind, int index)
    {
        SkillPanelCellUI[] list = kind == SkillPanelCellUI.CellKind.Wheel ? wheelCells : reserveCells;
        return index >= 0 && index < list.Length ? list[index] : null;
    }

    static PlayerSkillDefinition SkillAt(SkillPanelCellUI cell)
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null || cell == null)
            return null;

        return cell.kind == SkillPanelCellUI.CellKind.Wheel ? registry.GetWheelSkillAt(cell.index)
            : cell.kind == SkillPanelCellUI.CellKind.Reserve ? registry.GetReserveSkillAt(cell.index)
            : null;
    }

    // ── 表示 ─────────────────────────────

    static int ResolveInitialViewedSlot(PlayerSkillRegistry registry)
    {
        if (registry == null)
            return 0;

        int selected = Mathf.Clamp(registry.SelectedWheelIndex, 0, WheelCount - 1);
        if (registry.GetWheelSkillAt(selected) != null)
            return selected;

        for (int i = 0; i < WheelCount; i++)
        {
            if (registry.GetWheelSkillAt(i) != null)
                return i;
        }

        return 0;
    }

    public void Refresh()
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();

        if (ViewingWheel)
        {
            if (_viewIndex < 0 || _viewIndex >= WheelCount)
                _viewIndex = ResolveInitialViewedSlot(registry);
        }
        else
        {
            int count = registry != null ? registry.ReserveCount : 0;
            if (_viewIndex >= count)
                _viewIndex = count - 1;
            if (_viewIndex < 0)
            {
                _viewKind = SkillPanelCellUI.CellKind.Wheel;
                _viewIndex = ResolveInitialViewedSlot(registry);
            }
        }

        int activeSlot = -1;
        if (registry != null && registry.GetWheelSkillAt(registry.SelectedWheelIndex) != null)
            activeSlot = registry.SelectedWheelIndex;

        RebuildGlyphsIfNeeded();

        for (int i = 0; i < wheelCells.Length && i < WheelCount; i++)
            ApplyWheelCell(wheelCells[i], i, registry, activeSlot);

        int capacity = registry != null ? registry.ReserveCapacity : reserveCells.Length;
        for (int i = 0; i < reserveCells.Length; i++)
            ApplyReserveCell(reserveCells[i], i, registry, capacity);

        ApplyHeadings(registry);
        ApplySummary(registry, activeSlot);
        ApplyDetail(registry, activeSlot);
        WireNavigation(registry);
    }

    void ApplyWheelCell(SkillPanelCellUI cell, int slot, PlayerSkillRegistry registry, int activeSlot)
    {
        if (cell == null)
            return;

        cell.kind = SkillPanelCellUI.CellKind.Wheel;
        cell.index = slot;

        PlayerSkillDefinition skill = registry != null ? registry.GetWheelSkillAt(slot) : null;
        bool has = skill != null;
        bool active = has && slot == activeSlot;
        bool viewed = ViewingWheel && slot == _viewIndex;

        if (cell.background != null)
            cell.background.sprite = viewed ? UiTheme.RowSelected : UiTheme.Row;
        if (cell.activeAccent != null)
            cell.activeAccent.enabled = active;
        if (cell.iconFrame != null)
            cell.iconFrame.sprite = active ? UiTheme.SlotSelected : has ? UiTheme.Slot : UiTheme.SlotEmpty;

        ApplyIcon(cell, skill);
        SetText(cell.indexLabel, SlotNumerals[slot], active ? UiTheme.Brass : UiTheme.TextMuted);

        if (has)
        {
            SetText(cell.nameLabel, skill.ResolveDisplayName(), NameColor);
            SetText(cell.stockValue, FormatCost(skill), ManaTextColor);
        }
        else
        {
            SetText(cell.nameLabel, GameStrings.Get("skills.slot.empty"), EmptyColor);
            SetText(cell.stockValue, string.Empty, UiTheme.Brass);
        }

        if (cell.activeBadge != null)
            cell.activeBadge.SetActive(active);
        if (cell.activeBadgeLabel != null)
            cell.activeBadgeLabel.text = GameStrings.Get("skills.active");
        cell.SetDropHighlight(cell == _dragHover);
    }

    void ApplyReserveCell(SkillPanelCellUI cell, int index, PlayerSkillRegistry registry, int capacity)
    {
        if (cell == null)
            return;

        cell.kind = SkillPanelCellUI.CellKind.Reserve;
        cell.index = index;

        bool usable = index < capacity;
        if (cell.gameObject.activeSelf != usable)
            cell.gameObject.SetActive(usable);
        if (!usable)
            return;

        PlayerSkillDefinition skill = registry != null ? registry.GetReserveSkillAt(index) : null;
        bool has = skill != null;
        bool viewed = !ViewingWheel && index == _viewIndex;

        if (cell.background != null)
        {
            cell.background.sprite = viewed ? UiTheme.RowSelected : UiTheme.Row;
            cell.background.color = has ? Color.white : new Color(1f, 1f, 1f, 0.4f);
        }
        if (cell.iconFrame != null)
            cell.iconFrame.sprite = has ? UiTheme.Slot : UiTheme.SlotEmpty;
        // 空いた控えのマスも押せる（手に持っているスキルをここへ置くため）
        if (cell.button != null)
            cell.button.interactable = true;

        ApplyIcon(cell, skill);

        if (has)
        {
            SetText(cell.nameLabel, skill.ResolveDisplayName(), NameColor);
            SetText(cell.tagLabel,
                GameStrings.Get(skill.carriesMagic ? "skills.tag.magic" : "skills.tag.physical"),
                skill.carriesMagic ? MagicTagColor : PhysicalTagColor);
            SetText(cell.stockValue, FormatCost(skill), ManaTextColor);
        }
        else
        {
            SetText(cell.nameLabel, GameStrings.Get("skills.reserve.empty"), EmptyColor);
            SetText(cell.tagLabel, string.Empty, EmptyColor);
            SetText(cell.stockValue, string.Empty, UiTheme.Brass);
        }

        cell.SetDropHighlight(cell == _dragHover);
    }

    void ApplyIcon(SkillPanelCellUI cell, PlayerSkillDefinition skill)
    {
        if (cell.icon == null)
            return;

        // 掴んでいるマスは薄くして「今これを持っている」を見せる
        bool dragging = cell == _held;
        if (skill != null && skill.icon != null)
        {
            cell.icon.sprite = skill.icon;
            cell.icon.color = dragging ? new Color(1f, 1f, 1f, 0.35f) : Color.white;
        }
        else
        {
            cell.icon.sprite = UiRingSprite.Vortex();
            cell.icon.color = new Color(EmptyColor.r, EmptyColor.g, EmptyColor.b, 0.4f);
        }
        SkillElementBadge.Apply(cell.icon, skill != null && skill.icon != null ? skill : null, 0.36f);

        if (cell.iconFrame != null)
            SetAlpha(cell.iconFrame, dragging ? 0.35f : 1f);
    }

    void ApplyHeadings(PlayerSkillRegistry registry)
    {
        SetText(wheelHeading, GameStrings.Get("skills.wheel.heading"), UiTheme.BrassLight);
        SetText(wheelHint, GameStrings.Get(IsPad ? "skills.wheel.hint_pad" : "skills.wheel.hint"), UiTheme.TextMuted);

        int count = registry != null ? registry.ReserveCount : 0;
        int cap = registry != null ? registry.ReserveCapacity : PlayerSkillRegistry.DefaultReserveCapacity;
        SetText(reserveHeading, GameStrings.Format("skills.reserve.heading", count, cap), UiTheme.BrassLight);
        SetText(reserveHint, GameStrings.Get(IsPad ? "skills.reserve.hint_pad" : "skills.reserve.hint"), UiTheme.TextMuted);
    }

    void ApplySummary(PlayerSkillRegistry registry, int activeSlot)
    {
        if (summaryLabel == null)
            return;

        int total = 0;
        bool infinite = false;
        bool any = false;
        if (registry != null)
        {
            for (int i = 0; i < WheelCount; i++)
            {
                if (registry.GetWheelSkillAt(i) == null)
                    continue;

                any = true;
                if (registry.IsSlotInfinite(i))
                    infinite = true;
                else
                    total += registry.GetStockAt(i);
            }

            any |= registry.ReserveCount > 0;
        }

        if (!any)
        {
            summaryLabel.text = GameStrings.Get("skills.summary_none");
            return;
        }

        PlayerSkillDefinition active = activeSlot >= 0 ? registry.GetWheelSkillAt(activeSlot) : null;
        string activeName = active != null ? active.ResolveDisplayName() : "-";
        // 魔力制（2026-10-16）: 合計ストックではなく、今の魔力
        summaryLabel.text = string.Format(
            GameStrings.Get("skills.summary"),
            infinite ? "∞" : Mathf.FloorToInt(PlayerMana.Current + 0.001f).ToString(),
            activeName);
    }

    void ApplyDetail(PlayerSkillRegistry registry, int activeSlot)
    {
        PlayerSkillDefinition skill = null;
        if (registry != null)
            skill = ViewingWheel ? registry.GetWheelSkillAt(_viewIndex) : registry.GetReserveSkillAt(_viewIndex);
        bool has = skill != null;

        if (detailContent != null)
            detailContent.SetActive(has);
        if (detailEmpty != null)
            detailEmpty.SetActive(!has);

        if (!has)
        {
            bool anySkill = registry != null && registry.ReserveCount > 0;
            for (int i = 0; registry != null && i < WheelCount; i++)
                anySkill |= registry.GetWheelSkillAt(i) != null;

            SetText(detailEmptyTitle,
                anySkill ? GameStrings.Get("skills.slot.empty") : GameStrings.Get("skills.detail.empty_title"),
                UiTheme.TextSub);
            SetText(detailEmptyBody,
                anySkill && registry.ReserveCount > 0 ? GameStrings.Get(IsPad ? "skills.slot.empty_from_reserve_pad" : "skills.slot.empty_from_reserve")
                : anySkill ? GameStrings.Get("skills.slot.empty_hint")
                : GameStrings.Get("skills.summary_none"),
                UiTheme.TextMuted);
            return;
        }

        bool wheel = ViewingWheel;
        bool active = wheel && _viewIndex == activeSlot;
        bool infinite = wheel ? registry.IsSlotInfinite(_viewIndex) : registry.IsReserveInfinite(_viewIndex);
        int stock = wheel ? registry.GetStockAt(_viewIndex) : registry.GetReserveStockAt(_viewIndex);

        if (detailIcon != null)
        {
            detailIcon.sprite = skill.icon;
            detailIcon.enabled = skill.icon != null;
            SkillElementBadge.Apply(detailIcon, skill, 0.3f);
        }

        if (detailIconFrame != null)
            detailIconFrame.sprite = active ? UiTheme.SlotSelected : UiTheme.Slot;

        SetText(detailName, skill.ResolveDisplayName(), NameColor);
        string kindTag = GameStrings.Get(skill.carriesMagic ? "skills.tag.magic" : "skills.tag.physical");
        string where = wheel
            ? GameStrings.Format("skills.detail.on_wheel", SlotNumerals[_viewIndex])
            : GameStrings.Get("skills.detail.in_reserve");
        SetText(detailTag, kindTag + "   ·   " + where, skill.carriesMagic ? MagicTagColor : PhysicalTagColor);
        SetText(detailDescription, skill.ResolveDescriptionWithMana(), UiTheme.TextBody);
        TmpFit.Box(detailDescription);   // ポルトガル語の説明が枠の下で切れていた（2026-11-15）

        // 魔力制（2026-10-16）: 「ストック ×n」ではなく「1 回の魔力」
        SetText(stockCaption, GameStrings.Get("skills.detail.stock"), UiTheme.TextSub);
        SetText(stockValue, infinite ? "∞" : skill.ManaUnit.ToString(), ManaTextColor);

        // ホイールの枠: 「これを使う」「控えに戻す」
        SetActive(useButton, wheel);
        SetActive(reserveButton, wheel);
        if (wheel)
        {
            if (useButton != null)
                useButton.interactable = !active;
            if (useButtonPlate != null)
                useButtonPlate.color = active ? UiTheme.SurfaceLight : UiTheme.Brass;
            SetText(useButtonLabel,
                GameStrings.Get(active ? "skills.detail.in_use" : "skills.detail.use"),
                active ? UiTheme.Brass : UiTheme.TextOnBrass);

            bool canReserve = !registry.IsReserveFull;
            if (reserveButton != null)
                reserveButton.interactable = canReserve;
            if (reserveButtonPlate != null)
                reserveButtonPlate.color = canReserve ? UiTheme.SurfaceLight : UiTheme.Surface;
            SetText(reserveButtonLabel,
                GameStrings.Get(canReserve ? "skills.detail.to_reserve" : "skills.detail.reserve_full"),
                canReserve ? UiTheme.BrassLight : UiTheme.TextMuted);
        }

        // 控え: 入れ方の案内（掴んで、ホイールの枠に置く）
        if (pickerRoot != null)
            pickerRoot.SetActive(!wheel);
        if (!wheel)
            SetText(pickerCaption, GameStrings.Get(IsPad ? "skills.detail.how_to_equip_pad" : "skills.detail.how_to_equip"), UiTheme.TextSub);
    }

    static void SetActive(Component c, bool on)
    {
        if (c != null && c.gameObject.activeSelf != on)
            c.gameObject.SetActive(on);
    }

    static readonly Color ManaTextColor = new Color(0.55f, 0.85f, 1f, 1f);

    /// <summary>枠に出す「1 回の魔力」。</summary>
    static string FormatCost(PlayerSkillDefinition skill) =>
        skill != null ? GameStrings.Format("skills.cost_short", skill.ManaUnit) : string.Empty;

    static string FormatWheelStock(PlayerSkillRegistry registry, int slot) =>
        registry.IsSlotInfinite(slot) ? "×∞" : "×" + registry.GetStockAt(slot);

    static void SetText(TMP_Text label, string text, Color color)
    {
        if (label == null)
            return;

        label.text = text ?? string.Empty;
        label.color = color;
    }

    // ── パッドの移動 ─────────────────────────

    /// <summary>
    /// ホイール（横 4 つ）・控え（2 列）・右の札のボタンを十字で行き来できるように結ぶ。
    /// </summary>
    void WireNavigation(PlayerSkillRegistry registry)
    {
        Selectable right = ResolveDetailEntry();

        for (int i = 0; i < wheelCells.Length; i++)
        {
            Button b = wheelCells[i] != null ? wheelCells[i].button : null;
            if (b == null)
                continue;

            Navigation nav = new Navigation { mode = Navigation.Mode.Explicit };
            nav.selectOnLeft = WheelButton(i - 1);
            nav.selectOnRight = i == WheelCount - 1 ? right : WheelButton(i + 1);
            nav.selectOnDown = ReserveButton(i < 2 ? 0 : 1) ?? ReserveButton(0);
            b.navigation = nav;
        }

        for (int i = 0; i < reserveCells.Length; i++)
        {
            Button b = reserveCells[i] != null ? reserveCells[i].button : null;
            if (b == null)
                continue;

            int col = i % 2;
            Navigation nav = new Navigation { mode = Navigation.Mode.Explicit };
            nav.selectOnUp = i >= 2 ? ReserveButton(i - 2) : WheelButton(col == 0 ? 0 : 2);
            nav.selectOnDown = ReserveButton(i + 2);
            nav.selectOnLeft = col == 1 ? ReserveButton(i - 1) : null;
            nav.selectOnRight = col == 0 ? (ReserveButton(i + 1) ?? right) : right;
            b.navigation = nav;
        }

        Selectable back = ViewingWheel ? WheelButton(_viewIndex) : ReserveButton(_viewIndex);
        if (useButton != null)
        {
            Navigation nav = new Navigation { mode = Navigation.Mode.Explicit };
            nav.selectOnLeft = back;
            nav.selectOnRight = ActiveInteractable(reserveButton);
            useButton.navigation = nav;
        }
        if (reserveButton != null)
        {
            Navigation nav = new Navigation { mode = Navigation.Mode.Explicit };
            nav.selectOnLeft = ActiveInteractable(useButton) ?? back;
            reserveButton.navigation = nav;
        }

    }

    Selectable ResolveDetailEntry()
    {
        if (!ViewingWheel)
            return null;

        return ActiveInteractable(useButton) ?? ActiveInteractable(reserveButton);
    }

    static Selectable ActiveInteractable(Selectable s) =>
        s != null && s.interactable && s.gameObject.activeInHierarchy ? s : null;

    Button WheelButton(int i) =>
        i >= 0 && i < wheelCells.Length && wheelCells[i] != null ? wheelCells[i].button : null;

    Button ReserveButton(int i) =>
        i >= 0 && i < reserveCells.Length && reserveCells[i] != null && reserveCells[i].gameObject.activeInHierarchy
            && reserveCells[i].button != null
            && (_held != null || SkillAt(reserveCells[i]) != null)
            ? reserveCells[i].button
            : null;

    /// <summary>使用中の札の発動キー。機器・割り当てが変わったときだけ作り直す。</summary>
    void RebuildGlyphsIfNeeded()
    {
        bool pad = IsPad;
        string key = ActionGlyph.ResolveGlyphKey(castActionPath, pad, pad ? "Y" : "V");
        string cacheKey = (pad ? "pad:" : "kb:") + key;
        if (cacheKey == _glyphCacheKey)
            return;

        _glyphCacheKey = cacheKey;
        TMP_FontAsset font = UiTheme.FontNumeric;
        for (int i = 0; i < wheelCells.Length; i++)
        {
            RectTransform host = wheelCells[i] != null ? wheelCells[i].activeBadgeGlyphHost : null;
            if (host == null)
                continue;

            for (int c = host.childCount - 1; c >= 0; c--)
            {
                GameObject child = host.GetChild(c).gameObject;
                if (Application.isPlaying)
                    Destroy(child);
                else
                    DestroyImmediate(child);
            }

            InputGlyphChip.Build(host, key, pad, host.rect.height > 1f ? host.rect.height : 26f, font, out _);
        }
    }
}
