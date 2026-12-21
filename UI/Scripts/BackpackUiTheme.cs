using UnityEngine;

/// <summary>
/// 持ち物まわりの配色・寸法。
///
/// <para>
/// <b>なぜ要るか。</b> 持ち物パネルは真鍮（#D4A85C）と焦げ茶で組んであるのに、
/// スロット枠の色分けとタブだけが青系のまま残っていた。さらに右クリックの小窓は
/// Unity 既定の <c>UISprite</c> ―― 灰色の丸ボタン ―― で、同じ画面の中で三つの
/// 出自が混ざって見えていた。色を各所に直値で書いている限り、片方を直しても
/// もう片方は取り残される。ここを唯一の出どころにする。
/// </para>
///
/// <para>
/// 値は拠点パレット（<see cref="GuildShopSellQuantityPopup"/>）とシーンの
/// Title / ItemBoxBrassRule / ListText から採ってあるので、既にある見た目を
/// 変えるのではなく、そこから外れている物を引き戻すための表である。
/// </para>
/// </summary>
public static class BackpackUiTheme
{
    // ── 文字色（rich text 用の16進も併記）────────────────

    /// <summary>触れる物・見出し。シーンの Title と同じ。</summary>
    public static readonly Color Brass = Hex(0xD4A85C);
    public const string BrassHex = "#D4A85C";

    /// <summary>罫線・枠。Title より一段沈める。</summary>
    public static readonly Color BrassDim = Hex(0x8A6B36);

    /// <summary>説明・補助。シーンの ListText と同じ。</summary>
    public static readonly Color SubText = Hex(0xBAAD9C);
    public const string SubTextHex = "#BAAD9C";

    /// <summary>本文。白ではなく生成り。</summary>
    public static readonly Color BodyText = Hex(0xEBE3D6);

    /// <summary>「捨てる」など戻せない操作。赤だが彩度は落とす（拠点の茶と喧嘩させない）。</summary>
    public static readonly Color DangerText = Hex(0xD87A5C);

    // ── 面 ──────────────────────────────────────────

    /// <summary>小窓の地。後ろのスロットを透かさない ―― 透かすと文字が読めない。</summary>
    public static readonly Color PopupBackground = new(0.086f, 0.075f, 0.063f, 0.98f);

    /// <summary>小窓の縁。</summary>
    public static readonly Color PopupBorder = new(0.83f, 0.66f, 0.36f, 0.80f);

    /// <summary>行の地（通常）。</summary>
    public static readonly Color RowIdle = new(0.227f, 0.200f, 0.169f, 0f);

    /// <summary>行の地（ホバー／パッド選択中）。</summary>
    public static readonly Color RowHighlight = new(0.36f, 0.29f, 0.17f, 1f);

    /// <summary>行の地（押下）。</summary>
    public static readonly Color RowPressed = new(0.47f, 0.37f, 0.20f, 1f);

    /// <summary>ボタンの地。シーンの CloseButton と同じ。</summary>
    public static readonly Color ButtonBackground = Hex(0x3A332B, 0.95f);

    // ── スロット枠の色分け ──────────────────────────
    //
    // かつては青系（#B8D6FF 等）だった。持ち物の枠絵は茶なので、青を掛けると
    // くすんだ灰色になり、「拡張済み」と「素」の区別が付かないまま色だけ濁っていた。

    /// <summary>素のスロット。枠絵の色をそのまま出す。</summary>
    public static readonly Color SlotFrameBase = Color.white;

    /// <summary>拡張で解放したスロット。真鍮寄りに明るく。</summary>
    public static readonly Color SlotFrameExpanded = Hex(0xE8C489);

    /// <summary>未解放。触れないことが分かる程度まで沈める。</summary>
    public static readonly Color SlotFrameLocked = new(0.34f, 0.31f, 0.27f, 0.75f);

    /// <summary>ホットバー段。素より一段明るい真鍮。</summary>
    public static readonly Color SlotFrameHotbar = Hex(0xD4A85C);

    /// <summary>ホットバー段かつ拡張済み。</summary>
    public static readonly Color SlotFrameHotbarExpanded = Hex(0xF0D6A4);

    /// <summary>ホットバー段の未解放。</summary>
    public static readonly Color SlotFrameHotbarLocked = new(0.40f, 0.34f, 0.25f, 0.75f);

    // ── タブ ────────────────────────────────────────

    /// <summary>選択中のタブ。</summary>
    public static readonly Color TabActive = Hex(0xD4A85C, 0.95f);

    /// <summary>非選択のタブ。</summary>
    public static readonly Color TabInactive = Hex(0x453B2E, 0.95f);

    // ── 寸法 ────────────────────────────────────────

    public const float PopupWidth = 236f;
    public const float PopupBorderThickness = 2f;
    public const float PopupPaddingH = 10f;

    /// <summary>見出し（アイコン＋アイテム名）の高さ。</summary>
    public const float HeaderHeight = 52f;
    public const float HeaderIconSize = 36f;
    public const float HeaderNameFontSize = 17f;
    public const float HeaderSubFontSize = 12f;

    /// <summary>見出しと操作行を分ける罫線。</summary>
    public const float RuleHeight = 1f;

    public const float RowHeight = 38f;
    public const float RowSpacing = 2f;
    public const float RowFontSize = 17f;

    /// <summary>パッド接続時だけ出すボタンヒント段。</summary>
    public const float FooterHeight = 24f;
    public const float FooterFontSize = 12f;

    public const float VerticalPadding = 8f;

    static Color Hex(uint rgb, float alpha = 1f) => new(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        alpha);
}
