using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// クリック移動方式の状態管理（2026-10-08 マイクラ風: 掴んだ物は「手」に持つ。カーソルに付いて見える）。
/// 手に持っている物は、データ上は移動元の枠に入ったまま（パネルを閉じても失くならない）。
/// <see cref="HeldCount"/> が 1 以上なら、移動元の重なりのうちその数だけを持っている（右クリックで半分）。
/// アイテム入りスロット（インベントリ／装備枠）を左クリックで「移動モード」開始（ソースを黄色くハイライト）、
/// 移動先を左クリックで確定。確定処理は InventoryEquipClickRouter に集約する。
/// </summary>
public static class InventoryMoveMode
{
    /// <summary>移動元の種別。</summary>
    public enum SourceKind
    {
        None,
        Inventory,
        Weapon,
        LeftHand,
        Body,
        /// <summary>控え武器枠。</summary>
        ReserveWeapon,
    }

    static bool _active;
    static GameObject _sourceHighlight;

    /// <summary>移動元の UI スロット index（Kind == Inventory のときのみ有効）。</summary>
    public static int SourceSlot { get; private set; } = -1;

    /// <summary>移動元の体装備枠 index（Kind == Body のときのみ有効）。</summary>
    public static int SourceBodySlot { get; private set; } = -1;

    public static SourceKind Kind { get; private set; } = SourceKind.None;

    /// <summary>移動元の枠（手の物を戻す場所・パッドで手を付ける場所の目安）。</summary>
    public static RectTransform SourceRect { get; private set; }

    /// <summary>
    /// -1: 移動元の中身を丸ごと持っている。1 以上: そのうちこの数だけ持っている（重なる品を半分掴んだとき）。
    /// </summary>
    public static int HeldCount { get; private set; } = -1;

    public static bool IsPartialHold => IsActive && Kind == SourceKind.Inventory && HeldCount > 0;

    /// <summary>手に持っている数を変える（1 つずつ置いたとき）。0 以下なら手を空にする。</summary>
    public static void SetHeldCount(int count)
    {
        if (!IsActive)
            return;
        if (count <= 0)
        {
            Cancel();
            return;
        }
        HeldCount = count;
        ApplySourceDim();
    }

    /// <summary>移動元がインベントリ側か。</summary>
    public static bool IsFromInventory => IsActive && Kind == SourceKind.Inventory;

    /// <summary>移動元が装備枠側か。</summary>
    public static bool IsFromEquipment =>
        IsActive && (Kind == SourceKind.Weapon || Kind == SourceKind.LeftHand || Kind == SourceKind.Body
            || Kind == SourceKind.ReserveWeapon);

    /// <summary>
    /// 移動モード中か。
    /// UI が閉じてハイライトが破棄／非表示になったら自動的に false へ戻す
    /// （パネルを閉じた状態で移動モードが残り続けるのを防ぐ）。
    /// </summary>
    public static bool IsActive
    {
        get
        {
            if (!_active)
                return false;

            if (_sourceHighlight == null)
            {
                ClearState();
                return false;
            }

            if (!_sourceHighlight.activeInHierarchy)
            {
                Cancel();
                return false;
            }

            return true;
        }
    }

    // ───────────────────────────────────────────────
    //  開始
    // ───────────────────────────────────────────────

    /// <summary>互換用。インベントリスロットから開始する。</summary>
    public static void Begin(int slotIndex, RectTransform slotRect) =>
        BeginFromInventory(slotIndex, slotRect);

    public static void BeginFromInventory(int slotIndex, RectTransform slotRect) =>
        BeginFromInventory(slotIndex, slotRect, -1);

    /// <summary><paramref name="heldCount"/> が 1 以上なら、重なりのうちその数だけ掴む。</summary>
    public static void BeginFromInventory(int slotIndex, RectTransform slotRect, int heldCount)
    {
        BeginInternal(SourceKind.Inventory, slotIndex, -1, slotRect);
        HeldCount = heldCount > 0 ? heldCount : -1;
        ApplySourceDim();
    }

    public static void BeginFromWeapon(RectTransform slotRect)
    {
        BeginInternal(SourceKind.Weapon, -1, -1, slotRect);
    }

    public static void BeginFromReserveWeapon(RectTransform slotRect)
    {
        BeginInternal(SourceKind.ReserveWeapon, -1, -1, slotRect);
    }

    public static void BeginFromLeftHand(RectTransform slotRect)
    {
        BeginInternal(SourceKind.LeftHand, -1, -1, slotRect);
    }

    public static void BeginFromBody(int bodySlotIndex, RectTransform slotRect)
    {
        BeginInternal(SourceKind.Body, -1, bodySlotIndex, slotRect);
    }

    static void BeginInternal(SourceKind kind, int uiSlot, int bodySlot, RectTransform slotRect)
    {
        Cancel();
        _active = true;
        Kind = kind;
        SourceSlot = uiSlot;
        SourceBodySlot = bodySlot;
        SourceRect = slotRect;
        HeldCount = -1;
        // 掴んだ物は手（カーソル）にあるので、元の枠は暗くして「空いた」ように見せる
        _sourceHighlight = CreateOverlay(slotRect, WholeHoldDim, "MoveSourceHighlight", false);
    }

    static readonly Color WholeHoldDim = new Color(0.05f, 0.04f, 0.03f, 0.72f);
    static readonly Color PartialHoldDim = new Color(1f, 0.85f, 0.25f, 0.18f);

    static void ApplySourceDim()
    {
        if (_sourceHighlight == null)
            return;
        Image img = _sourceHighlight.GetComponent<Image>();
        if (img != null)
            img.color = HeldCount > 0 ? PartialHoldDim : WholeHoldDim;
    }

    public static void Cancel()
    {
        if (_sourceHighlight != null)
        {
            Object.Destroy(_sourceHighlight);
            _sourceHighlight = null;
        }

        ClearState();
    }

    static void ClearState()
    {
        _active = false;
        Kind = SourceKind.None;
        SourceRect = null;
        HeldCount = -1;
        SourceSlot = -1;
        SourceBodySlot = -1;
    }

    /// <summary>移動不可のスロットに赤いフラッシュを出す。</summary>
    public static void FlashInvalid(RectTransform slotRect)
    {
        GameObject go = CreateOverlay(slotRect, new Color(1f, 0.22f, 0.22f, 0.5f), "MoveInvalidFlash", true);
        if (go != null)
            go.AddComponent<InventorySlotFlash>();
    }

    static GameObject CreateOverlay(RectTransform slotRect, Color color, string name, bool autoFade)
    {
        if (slotRect == null)
            return null;

        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(slotRect, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;

        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false; // クリックを塞がない

        // 装備枠は RefreshVisual で Icon が最前面に回されるので、常に最後尾を維持する。
        // 自動フェードするフラッシュには付けない（ハイライトと最後尾を奪い合ってちらつくため）。
        if (!autoFade)
            go.AddComponent<UiKeepAsLastSibling>();

        return go;
    }
}
