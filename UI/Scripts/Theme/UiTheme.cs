using TMPro;
using UnityEngine;

/// <summary>
/// DIMAZE の UI 見た目「真鍮と墨」の唯一の出どころ。
///
/// <para>
/// <b>なぜ要るか。</b> HUD は緑×水色、案内は緑帯、持ち物は真鍮、設定は紺×黄と、
/// 画面ごとに出自の違う色が直書きされていて、一画面の中で混ざって見えていた。
/// 色・書体・部品スプライトはここから取る。個別スクリプトに色を書き足さないこと。
/// </para>
///
/// <para>
/// 三層だけで組む：<b>真鍮</b>＝触れる物・枠、<b>墨</b>＝面、<b>意味色</b>＝ゲージと状態。
/// 部品スプライトと書体は <c>UI/Resources/UiTheme/</c> にあり、Resources から読む。
/// </para>
/// </summary>
public static class UiTheme
{
    // ── 真鍮 ──────────────────────────────────────────

    /// <summary>選択中・強調の縁、明るいハイライト。</summary>
    public static readonly Color BrassLight = Hex(0xF0D6A4);
    /// <summary>見出し・触れる物。持ち物パネルの Title と同じ。</summary>
    public static readonly Color Brass = Hex(0xD4A85C);
    /// <summary>通常の枠・罫線。</summary>
    public static readonly Color BrassDim = Hex(0x8A6B36);
    /// <summary>二重枠の内側線など、さらに沈めた真鍮。</summary>
    public static readonly Color BrassDeep = Hex(0x6E5530);

    // ── 面（墨） ──────────────────────────────────────

    public static readonly Color SurfaceLight = Hex(0x3A332B);
    public static readonly Color Surface = Hex(0x15110E);
    public static readonly Color Ink = Hex(0x0E0B09);

    /// <summary>HUD の半透明パネル地。背景の 3D を少し透かす。</summary>
    /// <remarks>プロジェクトは Linear 色空間。半透明の暗色は sRGB の感覚より明るく抜けるので高めに取る。</remarks>
    public static readonly Color HudPanel = Hex(0x0E0B09, 0.9f);
    /// <summary>ゲージの溝（空の部分）。</summary>
    public static readonly Color GaugeTrack = Hex(0x0E0B09, 0.95f);

    // ── 文字 ──────────────────────────────────────────

    public static readonly Color TextStrong = Hex(0xF3ECE0);
    public static readonly Color TextBody = Hex(0xEBE3D6);
    public static readonly Color TextSub = Hex(0xBAAD9C);
    public static readonly Color TextMuted = Hex(0x7D7264);
    /// <summary>真鍮地（キー表記など）の上に載せる墨文字。</summary>
    public static readonly Color TextOnBrass = Hex(0x1A1511);

    // ── 意味色 ────────────────────────────────────────

    public static readonly Color Hp = Hex(0xC83E30);
    public static readonly Color HpLight = Hex(0xEC7058);
    public static readonly Color HpDark = Hex(0x8C261E);
    /// <summary>瀕死（25% 以下）。赤を一段明るくして目に入れる。</summary>
    public static readonly Color HpCritical = Hex(0xF0503A);
    /// <summary>被弾直後に遅れて縮む残像。赤と混ざらない生成り。</summary>
    public static readonly Color HpResidue = Hex(0xF0D6A4);
    public static readonly Color DamageFlash = Hex(0xFF6A4E);

    /// <summary>スタミナ＝緑青（古い真鍮に出る青緑）。</summary>
    // 2026-10-18: 青緑は魔力（青）と紛れるので黄色へ。スピードポーション（琥珀）と揃える（元: 62A98E / A6DCC2 / 3E7A64）
    public static readonly Color Stamina = Hex(0xF0C020);
    public static readonly Color StaminaLight = Hex(0xF8E07A);
    public static readonly Color StaminaDark = Hex(0xA07C10);
    /// <summary>枯渇・体幹（琥珀）。</summary>
    public static readonly Color Amber = Hex(0xD9913F);
    public static readonly Color Overcharge = Hex(0xF0D6A4);

    /// <summary>回復の数字・発光。</summary>
    public static readonly Color Heal = Hex(0xF2A6A0); // 2026-10-17 回復は赤（HP ゲージの回復の光）

    /// <summary>次元（R スキル・ドレイン穴）の紫。</summary>
    public static readonly Color Void = Hex(0x9A7BE0);
    public static readonly Color VoidLight = Hex(0xC3A8FF);
    public static readonly Color VoidDark = Hex(0x5A4390);

    /// <summary>戻せない操作・敵。彩度を落とした朱。</summary>
    public static readonly Color Danger = Hex(0xD87A5C);
    public static readonly Color Enemy = Hex(0xE4604A);

    /// <summary>鍵・宝物の金。真鍮より黄に寄せて「拾う物」だと分かるように。</summary>
    public static readonly Color KeyGold = Hex(0xF0C850);

    // ── レアリティ（真鍮に馴染む彩度に揃える） ─────────

    public static readonly Color RarityCommon = Hex(0xBAAD9C);
    public static readonly Color RarityUncommon = Hex(0x6FB38A);
    public static readonly Color RarityRare = Hex(0x6F9FD8);
    public static readonly Color RarityEpic = Hex(0xA884E0);
    public static readonly Color RarityLegendary = Hex(0xE0A84A);

    // ── 書体 ──────────────────────────────────────────

    const string FontDir = "UiTheme/Fonts/";
    static TMP_FontAsset s_body, s_bodyBold, s_heading, s_numeric;

    /// <summary>本文・操作ラベル。Zen Kaku Gothic New Medium。</summary>
    public static TMP_FontAsset FontBody => LoadFont(ref s_body, "ZenKakuGothicNew-Medium SDF");
    /// <summary>強調ラベル。Zen Kaku Gothic New Bold。</summary>
    public static TMP_FontAsset FontBodyBold => LoadFont(ref s_bodyBold, "ZenKakuGothicNew-Bold SDF");
    /// <summary>見出し・階層名・パネル名。Shippori Mincho B1 Bold。</summary>
    public static TMP_FontAsset FontHeading => LoadFont(ref s_heading, "ShipporiMinchoB1-Bold SDF");
    /// <summary>数字・欧文・キー表記。Cinzel Bold（日本語はゴシックへフォールバック）。</summary>
    public static TMP_FontAsset FontNumeric => LoadFont(ref s_numeric, "Cinzel-Bold SDF");

    static TMP_FontAsset LoadFont(ref TMP_FontAsset cache, string name)
    {
        if (cache == null)
            cache = Resources.Load<TMP_FontAsset>(FontDir + name);
        return cache != null ? cache : TMP_Settings.defaultFontAsset;
    }

    // ── 部品スプライト（9 スライス済み） ─────────────

    const string SpriteDir = "UiTheme/Sprites/";
    static Sprite s_plate, s_frame, s_slot, s_slotSel, s_slotEmpty, s_panel, s_panelFrame, s_panelSimple,
        s_keyCap, s_keyCapWide, s_diamond, s_diamondFrame, s_row, s_rowSel;

    /// <summary>面取りの白い板（色は Image.color で付ける）。</summary>
    public static Sprite PlateCham => LoadSprite(ref s_plate, "UiPlateCham");
    /// <summary>面取りの白い縁だけ（2px）。</summary>
    public static Sprite FrameCham => LoadSprite(ref s_frame, "UiFrameCham");
    /// <summary>スロット：真鍮・暗の縁＋墨の地（色は焼き込み済み、Image.color は白で使う）。</summary>
    public static Sprite Slot => LoadSprite(ref s_slot, "UiSlot");
    public static Sprite SlotSelected => LoadSprite(ref s_slotSel, "UiSlotSelected");
    public static Sprite SlotEmpty => LoadSprite(ref s_slotEmpty, "UiSlotEmpty");
    /// <summary>地図・大パネル用の二重枠。</summary>
    public static Sprite PanelBrass => LoadSprite(ref s_panel, "UiPanelBrass");
    /// <summary><see cref="PanelBrass"/> の縁だけ（内側は抜き）。地図など中身が枠へはみ出す物の上に重ねる。</summary>
    public static Sprite PanelBrassFrame => LoadSprite(ref s_panelFrame, "UiPanelBrassFrame");
    public static Sprite PanelSimple => LoadSprite(ref s_panelSimple, "UiPanelSimple");
    /// <summary>キー表記の真鍮キャップ。</summary>
    public static Sprite KeyCap => LoadSprite(ref s_keyCap, "UiKeyCap");
    public static Sprite KeyCapWide => LoadSprite(ref s_keyCapWide, "UiKeyCapWide");
    public static Sprite Diamond => LoadSprite(ref s_diamond, "UiDiamond");
    public static Sprite DiamondFrame => LoadSprite(ref s_diamondFrame, "UiDiamondFrame");
    /// <summary>一覧の行（通常／選択中）。</summary>
    public static Sprite Row => LoadSprite(ref s_row, "UiRow");
    public static Sprite RowSelected => LoadSprite(ref s_rowSel, "UiRowSelected");

    static Sprite s_fadeRight;

    /// <summary>
    /// 左が濃く右へ抜ける帯（通知・取得フィードの地）。絵を置くほどでもないので実行時に作る。
    /// </summary>
    public static Sprite FadeRight
    {
        get
        {
            if (s_fadeRight != null)
                return s_fadeRight;

            const int w = 64;
            var tex = new Texture2D(w, 1, TextureFormat.RGBA32, false)
            {
                name = "UiTheme_FadeRight",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color32[w];
            for (int x = 0; x < w; x++)
            {
                float t = x / (float)(w - 1);
                // 左 6 割はほぼ一定、残りで抜く。文字の下は暗く、端は景色に溶かす。
                float a = t < 0.55f ? 1f - t * 0.35f : Mathf.Lerp(0.81f, 0f, (t - 0.55f) / 0.45f);
                px[x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            s_fadeRight = Sprite.Create(tex, new Rect(0, 0, w, 1), new Vector2(0.5f, 0.5f), 100f);
            s_fadeRight.name = "UiTheme_FadeRight";
            s_fadeRight.hideFlags = HideFlags.HideAndDontSave;
            return s_fadeRight;
        }
    }

    static Sprite LoadSprite(ref Sprite cache, string name)
    {
        if (cache == null)
            cache = Resources.Load<Sprite>(SpriteDir + name);
        return cache;
    }

    // ── 補助 ──────────────────────────────────────────

    /// <summary>
    /// ゲージの左右グラデーション端点。根元（左）は沈め、満タン側（右）は明るく。
    /// <see cref="HpBarGradientFill.ResolveGradientEndpoints"/> は色相を黄へ寄せるので、
    /// 赤が橙に転ぶ。真鍮の画面では色相を動かさずに明度だけで差をつける。
    /// </summary>
    public static void GaugeEndpoints(Color tone, out Color left, out Color right)
    {
        tone.a = 1f;
        // Linear 色空間では明るい側がすぐ白っぽく転ぶので、白は少しだけ混ぜる。
        left = Color.Lerp(tone, Color.black, 0.38f);
        right = Color.Lerp(tone, Color.white, 0.07f);
        left.a = 1f;
        right.a = 1f;
    }

    /// <summary>数字ラベル（個数・秒数・所持金）を Cinzel で統一する。</summary>
    public static void StyleNumeric(TMP_Text label, Color color)
    {
        if (label == null)
            return;
        label.font = FontNumeric;
        label.color = color;
        label.fontStyle &= ~FontStyles.Bold; // Bold 書体そのものを使うので疑似太字は外す
    }

    /// <summary>本文ラベルを Zen Kaku Gothic New で統一する。</summary>
    public static void StyleBody(TMP_Text label, Color color, bool bold = false)
    {
        if (label == null)
            return;
        label.font = bold ? FontBodyBold : FontBody;
        label.color = color;
        label.fontStyle &= ~FontStyles.Bold;
    }

    public static Color WithAlpha(Color c, float a)
    {
        c.a = a;
        return c;
    }

    static Color Hex(uint rgb, float alpha = 1f) => new(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        alpha);
}
