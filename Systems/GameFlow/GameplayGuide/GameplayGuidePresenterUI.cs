using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
/// <summary>
/// ゲーム内ガイド用 UI。キー／ボタン glyph と矢印で操作を示す。
///
/// 枠（パネル・見出し・本文・画像枠・閉じ方の帯）はプレハブ UI/Resources/RuntimeUi/GameplayGuidePresenterUI.prefab
/// （位置や色はこれを直接直す。2026-10-13）。キーの絵は内容と入力機器で毎回変わるので実行時に作る。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayGuidePresenterUI : MonoBehaviour, IBakedUi
{
    const int SortOrder = 60020;

    /// <summary>
    /// グリフ全体の拡大率。個々のキーキャップの座標は 64px 前提で手計算されているので、
    /// サイズ定数はいじらず、行ごと localScale で拡大する。内部の配置計算を壊さないため。
    /// </summary>
    const float GlyphScale = 1.6f;

    // エルデンリング風の配色。ほぼ黒の箱に、細い金の枠。
    static readonly Color PanelColor = new(0.02f, 0.02f, 0.025f, 0.93f);
    static readonly Color BorderColor = new(0.78f, 0.67f, 0.44f, 0.55f);
    static readonly Color CaptionColor = new(0.95f, 0.92f, 0.84f, 1f);
    static readonly Color BodyColor = new(0.84f, 0.81f, 0.74f, 1f);
    static readonly Color SkipColor = new(0.66f, 0.61f, 0.50f, 0.9f);
    static readonly Color RuleColor = new(0.62f, 0.55f, 0.38f, 0.42f);
    static readonly Color ImageFrameColor = new(0.10f, 0.10f, 0.11f, 1f);

    /// <summary>押すボタンに敷く色。金の枠と喧嘩しないよう、彩度は上げすぎない。</summary>
    static readonly Color ButtonHighlightColor = new(0.34f, 0.72f, 0.95f, 1f);

    const float KeyCapSize = 64f;
    const float KeyCapWideWidth = 140f;
    const float DeviceIconWidth = 104f;
    const float DeviceIconHeight = 136f;
    const float MouseMotionAreaWidth = 280f;
    const float MouseMotionAreaHeight = 140f;
    const float MouseMotionIconWidth = 64f;
    const float MouseMotionIconHeight = 84f;

    static readonly Vector2 MouseArcP0 = new(28f, 31f);
    static readonly Vector2 MouseArcP1 = new(140f, 129f);
    static readonly Vector2 MouseArcP2 = new(252f, 31f);

    [SerializeField] InputGlyphTable glyphTable;

    [SerializeField] CanvasGroup canvasGroup;
    [SerializeField] TMP_Text speakerText;
    [SerializeField] TMP_Text bodyText;
    [SerializeField] TMP_Text skipHintText;
    [SerializeField] Image portraitImage;

    [SerializeField] RectTransform visualHintRoot;
    [SerializeField] RectTransform glyphRowRoot;
    [SerializeField] RectTransform promptRoot;
    [SerializeField] Image motionArrowImage;
    [SerializeField] Image rotateArrowImage;
    [SerializeField] Image imageFrame;
    [SerializeField] Image cardImage;
    [SerializeField] RawImage cardVideoImage;
    [SerializeField] AspectRatioFitter cardVideoFitter;
    [SerializeField] VideoPlayer cardVideoPlayer;
    RenderTexture cardVideoTexture;
    [SerializeField] TMP_Text titleText;
    [SerializeField] TMP_Text bodyCardText;
    [SerializeField] TMP_Text captionText;
    [SerializeField] RectTransform skipGlyphRoot;
    [SerializeField] TMP_Text skipPrefixText;
    [SerializeField] Button skipButton;
    bool _runtimeReady;
    RectTransform mouseMotionIconRt;
    Coroutine hintMotionRoutine;
    Coroutine glyphPulseRoutine;
    GameplayGuideHintSpec lastSpec;
    readonly List<GameObject> spawnedGlyphObjects = new();

    /// <summary>押下ハイライトの Image。明滅コルーチンが毎フレーム alpha を書き換える。</summary>
    readonly List<Image> pulsingHighlights = new();

    GameSettings.InteractionInputDevice cachedSkipDevice =
        GameSettings.InteractionInputDevice.Keyboard;

    public static GameplayGuidePresenterUI EnsureOn(Transform parent)
    {
        GameplayGuidePresenterUI existing = parent.GetComponentInChildren<GameplayGuidePresenterUI>(true);
        if (existing != null)
            return existing;

        GameplayGuidePresenterUI ui = BakedUiPrefab.Spawn<GameplayGuidePresenterUI>(parent);
        if (ui == null)
        {
            var root = new GameObject("GameplayGuidePresenter", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            ui = root.AddComponent<GameplayGuidePresenterUI>();
            ui.BakeLayout();
        }

        ui.gameObject.name = "GameplayGuidePresenter";
        ui.PrepareRuntime();
        ui.Hide();
        return ui;
    }

    /// <summary>実行時だけの準備（キー絵の表・操作一覧の用意、閉じるクリックのつなぎこみ）。</summary>
    void PrepareRuntime()
    {
        if (_runtimeReady)
            return;
        _runtimeReady = true;

        if (glyphTable != null)
            InputGlyphVisuals.SetTable(glyphTable);
        else
            InputGlyphVisuals.EnsureDefaultTable();

        GameplayOperations.EnsureDefaultCatalog();

        if (skipButton != null)
            skipButton.onClick.AddListener(GameplayGuideDirector.RequestSkip);
    }

    /// <summary>枠を組み立てる。エディタでプレハブを焼くときと、プレハブが無いときの予備から呼ぶ。</summary>
    public void BakeLayout()
    {
        if (!(transform is RectTransform))
            gameObject.AddComponent<RectTransform>();
        Transform root = transform;

        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(root, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortOrder;
        UiCanvasScalerUtility.Apply(canvasGo.GetComponent<CanvasScaler>());

        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        panelGo.transform.SetParent(canvasGo.transform, false);
        var panelRt = panelGo.GetComponent<RectTransform>();
        panelRt.anchorMin = new Vector2(0.20f, 0.26f);
        panelRt.anchorMax = new Vector2(0.80f, 0.74f);
        panelRt.offsetMin = Vector2.zero;
        panelRt.offsetMax = Vector2.zero;
        panelGo.GetComponent<Image>().color = PanelColor;
        canvasGroup = panelGo.GetComponent<CanvasGroup>();

        var borderGo = new GameObject("Border", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        borderGo.transform.SetParent(panelGo.transform, false);
        borderGo.transform.SetAsFirstSibling();
        var borderRt = borderGo.GetComponent<RectTransform>();
        borderRt.anchorMin = Vector2.zero;
        borderRt.anchorMax = Vector2.one;
        borderRt.offsetMin = new Vector2(-1f, -1f);
        borderRt.offsetMax = new Vector2(1f, 1f);
        borderGo.GetComponent<Image>().color = BorderColor;
        borderGo.GetComponent<Image>().raycastTarget = false;

        // 枠はパネルの子で全面に敷かれるので、そのままだとパネルが金色に塗りつぶされて文字が読めない（2026-10-26）。
        // 枠の上にパネルと同じ色の地を 1px 内側に重ね、枠は外周だけ見えるようにする。
        var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        fillGo.transform.SetParent(panelGo.transform, false);
        fillGo.transform.SetSiblingIndex(borderGo.transform.GetSiblingIndex() + 1);
        var fillRt = fillGo.GetComponent<RectTransform>();
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;
        fillGo.GetComponent<Image>().color = PanelColor;
        fillGo.GetComponent<Image>().raycastTarget = false;

        BuildLegacyTextBlock(panelGo.transform);
        BuildVisualHintBlock(panelGo.transform);
        BuildSkipBar(panelGo.transform);

        var skipButtonGo = new GameObject("SkipButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        skipButtonGo.transform.SetParent(panelGo.transform, false);
        var skipRt = skipButtonGo.GetComponent<RectTransform>();
        skipRt.anchorMin = Vector2.zero;
        skipRt.anchorMax = Vector2.one;
        skipRt.offsetMin = Vector2.zero;
        skipRt.offsetMax = Vector2.zero;
        skipButtonGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);
        skipButton = skipButtonGo.GetComponent<Button>();

        canvasGroup.alpha = 0f;
        canvasGroup.blocksRaycasts = false;
        canvasGroup.interactable = false;
    }

    void BuildLegacyTextBlock(Transform panel)
    {
        var legacyRoot = new GameObject("LegacyTextRoot", typeof(RectTransform));
        legacyRoot.transform.SetParent(panel, false);
        var legacyRt = legacyRoot.GetComponent<RectTransform>();
        legacyRt.anchorMin = Vector2.zero;
        legacyRt.anchorMax = Vector2.one;
        legacyRt.offsetMin = Vector2.zero;
        legacyRt.offsetMax = Vector2.zero;

        var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        portraitGo.transform.SetParent(legacyRoot.transform, false);
        var portraitRt = portraitGo.GetComponent<RectTransform>();
        portraitRt.anchorMin = new Vector2(0f, 0f);
        portraitRt.anchorMax = new Vector2(0f, 1f);
        portraitRt.pivot = new Vector2(0f, 0.5f);
        portraitRt.sizeDelta = new Vector2(120f, -24f);
        portraitRt.anchoredPosition = new Vector2(16f, 0f);
        portraitImage = portraitGo.GetComponent<Image>();
        portraitImage.color = new Color(0.25f, 0.32f, 0.42f, 1f);

        speakerText = CreateText(legacyRoot.transform, "Speaker", 24, FontStyles.Bold, new Vector2(0.16f, 0.62f), new Vector2(0.96f, 0.96f));
        speakerText.color = new Color(1f, 0.88f, 0.45f, 1f);
        bodyText = CreateText(legacyRoot.transform, "Body", 22, FontStyles.Normal, new Vector2(0.16f, 0.08f), new Vector2(0.96f, 0.6f));
        bodyText.alignment = TextAlignmentOptions.TopLeft;
    }

    /// <summary>
    /// カード本体。エルデンリングのチュートリアル表示に寄せた構成。
    ///   見出し（上部中央・左右に横罫） / 本文とキー表記（左） / 画像（右） / 閉じ方（下辺中央）
    /// </summary>
    void BuildVisualHintBlock(Transform panel)
    {
        var rootGo = new GameObject("VisualHintRoot", typeof(RectTransform));
        rootGo.transform.SetParent(panel, false);
        visualHintRoot = rootGo.GetComponent<RectTransform>();
        visualHintRoot.anchorMin = Vector2.zero;
        visualHintRoot.anchorMax = Vector2.one;
        visualHintRoot.offsetMin = Vector2.zero;
        visualHintRoot.offsetMax = Vector2.zero;

        // 縦の割り当て（パネル基準の正規化座標）。帯が重ならないよう、ここで一度に決めている。
        //   0.84–0.97  見出し（左右の罫は 0.90 の高さ）
        //   0.24–0.80  本文・キー表記（左） / 画像（右）
        //   0.18       下辺の横罫
        //   0.03–0.14  閉じ方（SkipBar 側で指定）
        titleText = CreateText(visualHintRoot, "Title", 34, FontStyles.Normal,
            new Vector2(0.30f, 0.84f), new Vector2(0.70f, 0.97f));
        titleText.alignment = TextAlignmentOptions.Center;
        titleText.color = CaptionColor;
        titleText.characterSpacing = 8f;

        // 見出しの左右に伸びる横罫。枠線を使わず、この罫だけで区切るのが元ネタの作り。
        CreateRule(visualHintRoot, "TitleRuleLeft", new Vector2(0.04f, 0.898f), new Vector2(0.27f, 0.904f));
        CreateRule(visualHintRoot, "TitleRuleRight", new Vector2(0.73f, 0.898f), new Vector2(0.96f, 0.904f));

        bodyCardText = CreateText(visualHintRoot, "BodyCard", 23, FontStyles.Normal,
            new Vector2(0.05f, 0.52f), new Vector2(0.49f, 0.80f));
        bodyCardText.alignment = TextAlignmentOptions.TopLeft;
        bodyCardText.color = BodyColor;
        bodyCardText.lineSpacing = 8f;

        var promptsGo = new GameObject("Prompts", typeof(RectTransform));
        promptsGo.transform.SetParent(visualHintRoot, false);
        promptRoot = promptsGo.GetComponent<RectTransform>();
        promptRoot.anchorMin = new Vector2(0.05f, 0.24f);
        promptRoot.anchorMax = new Vector2(0.49f, 0.50f);
        promptRoot.offsetMin = Vector2.zero;
        promptRoot.offsetMax = Vector2.zero;

        // 右の画像。未設定でもレイアウトが動かないよう、枠は常に同じ場所に確保する。
        var frameGo = CreateImage(visualHintRoot, "ImageFrame");
        imageFrame = frameGo.GetComponent<Image>();
        var frameRt = frameGo.GetComponent<RectTransform>();
        frameRt.anchorMin = new Vector2(0.53f, 0.26f);
        frameRt.anchorMax = new Vector2(0.96f, 0.78f);
        frameRt.offsetMin = Vector2.zero;
        frameRt.offsetMax = Vector2.zero;
        imageFrame.color = ImageFrameColor;

        var shotGo = CreateImage(frameGo.transform, "Image");
        cardImage = shotGo.GetComponent<Image>();
        Stretch(shotGo.GetComponent<RectTransform>());
        cardImage.preserveAspect = true;
        cardImage.enabled = false;

        // 動画版。Image は Sprite しか受け取れないので、RawImage + RenderTexture を別に用意し、
        // VideoClip があるときだけこちらを出す。枠と位置は静止画とまったく同じ。
        var videoGo = new GameObject("Video", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage), typeof(AspectRatioFitter));
        videoGo.transform.SetParent(frameGo.transform, false);
        Stretch(videoGo.GetComponent<RectTransform>());
        cardVideoImage = videoGo.GetComponent<RawImage>();
        cardVideoImage.raycastTarget = false;
        cardVideoImage.color = Color.white;
        cardVideoFitter = videoGo.GetComponent<AspectRatioFitter>();
        cardVideoFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        cardVideoFitter.aspectRatio = 16f / 9f;
        videoGo.SetActive(false);

        cardVideoPlayer = videoGo.AddComponent<VideoPlayer>();
        cardVideoPlayer.playOnAwake = false;
        cardVideoPlayer.isLooping = true;
        cardVideoPlayer.waitForFirstFrame = true;
        cardVideoPlayer.skipOnDrop = true;
        cardVideoPlayer.source = VideoSource.VideoClip;
        cardVideoPlayer.renderMode = VideoRenderMode.RenderTexture;
        // ガイドはナレーションではないので音は出さない。BGM と喧嘩させないため。
        cardVideoPlayer.audioOutputMode = VideoAudioOutputMode.None;

        // 下辺の横罫。この下に閉じ方が入る。SkipBar の上端（0.14）より上に置くこと。
        CreateRule(visualHintRoot, "BottomRule", new Vector2(0.04f, 0.178f), new Vector2(0.96f, 0.184f));
    }

    void CreateRule(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax)
    {
        var go = CreateImage(parent, name);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        go.GetComponent<Image>().color = RuleColor;
    }

    /// <summary>
    /// 「（マウスの絵）：攻撃」の行を上から順に積む。
    ///
    /// マウス・スティックはキーキャップに略号を書かず、デバイスの絵を出して
    /// 押すボタンだけを光らせる。「LMB」は通じない。
    /// 文字で足りるキー（E / Shift / パッドの A など）は従来どおりキーキャップ。
    /// </summary>
    void BuildPromptRows(GameplayGuideKeyPrompt[] prompts)
    {
        if (promptRoot == null || prompts == null)
            return;

        const float keyRowHeight = 46f;
        const float keyGlyphSize = 38f;
        const float labelGap = 16f;

        // Prompts 枠（パネルの 0.24〜0.50）に収まる高さは 1080p 換算で約 135px。
        // ここを超えると下の横罫（0.178）と閉じ方の帯（0.03〜0.14）を突き破る。
        const float availableHeight = 134f;

        // 1 行だけなら目一杯使う。増えたら縮める。
        bool tall = prompts.Length <= 1;
        float deviceRowHeight = tall ? 112f : 62f;
        float deviceGlyphHeight = tall ? 98f : 52f;

        // 行の内訳（デバイス絵かキーキャップか）で高さが変わるので、実際に積む合計を先に出す。
        // 3 行以上や混在で溢れるケースを、個別の分岐ではなく一律の縮小率で潰す。
        float totalHeight = 0f;
        for (int i = 0; i < prompts.Length; i++)
        {
            totalHeight += InputGlyphVisuals.TryResolveDeviceIcon(prompts[i].glyphKey, out _, out _, out _)
                ? deviceRowHeight
                : keyRowHeight;
        }

        float shrink = totalHeight > availableHeight ? availableHeight / totalHeight : 1f;
        deviceRowHeight *= shrink;
        deviceGlyphHeight *= shrink;
        float scaledKeyRowHeight = keyRowHeight * shrink;
        float scaledKeyGlyphSize = keyGlyphSize * shrink;

        float y = 0f;

        for (int i = 0; i < prompts.Length; i++)
        {
            GameplayGuideKeyPrompt prompt = prompts[i];

            // マウスはオプションの操作一覧（InputGlyphChip）と同じ位置図（InputGlyphMap）で出す。
            // 旧来の MouseNeutral.png + 白い当て板だと、一覧側と絵が食い違う。
            bool isMouseMap = TryResolveMouseMap(prompt.glyphKey, out Sprite mouseMap);

            Sprite deviceBody = null;
            Rect deviceHighlight = Rect.zero;
            float deviceAspect = 1f;
            bool isDevice = !isMouseMap && InputGlyphVisuals.TryResolveDeviceIcon(
                prompt.glyphKey,
                out deviceBody,
                out deviceHighlight,
                out deviceAspect);

            float rowHeight = isMouseMap || isDevice ? deviceRowHeight : scaledKeyRowHeight;

            var rowGo = new GameObject("Prompt_" + i, typeof(RectTransform));
            rowGo.transform.SetParent(promptRoot, false);
            spawnedGlyphObjects.Add(rowGo);

            var rowRt = rowGo.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0f, 1f);
            rowRt.anchorMax = new Vector2(1f, 1f);
            // x を左右ストレッチしているので pivot.x は 0.5。
            // 0 にすると anchoredPosition.x=0 が「親の中央に行の左端」を意味してしまい、
            // 行がまるごと右へずれて画像に食い込む。
            rowRt.pivot = new Vector2(0.5f, 1f);
            rowRt.sizeDelta = new Vector2(0f, rowHeight);
            rowRt.anchoredPosition = new Vector2(0f, y);

            // 行ごとに高さが違うので、固定ピッチではなく積み上げで次の y を出す。
            y -= rowHeight;

            float glyphWidth = isMouseMap
                ? BuildMapGlyph(rowGo.transform, mouseMap, deviceGlyphHeight)
                : isDevice
                    ? BuildDeviceGlyph(rowGo.transform, deviceBody, deviceHighlight, deviceAspect, deviceGlyphHeight)
                    : BuildKeyCapPromptGlyph(rowGo.transform, prompt, scaledKeyGlyphSize);

            var label = CreateText(rowGo.transform, "Label", 22f, FontStyles.Normal,
                Vector2.zero, Vector2.one);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.color = BodyColor;
            label.margin = new Vector4(glyphWidth + labelGap, 0f, 0f, 0f);
            label.text = GameStrings.T("：", ": ", ": ") + GameStrings.Get(prompt.labelKey);
        }
    }

    /// <summary>キーキャップ／パッドボタンに文字を重ねる従来の描き方。戻り値は占有幅。</summary>
    float BuildKeyCapPromptGlyph(Transform row, GameplayGuideKeyPrompt prompt, float size)
    {
        // パッド表記かどうかは prompt に無いので、表示の瞬間のデバイスで判断する。
        // Director も同じ基準で glyphKey を選んでいるので食い違わない。
        bool pad = GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad;

        // パッドは刻印の文字ではなく、本体のどこを押すかの図で出す（一覧側と同じ絵）。
        if (InputGlyphMap.TryResolve(prompt.glyphKey, pad || prompt.faceButton, out InputGlyphMap.Part part))
        {
            Sprite map = InputGlyphMap.Get(part);
            if (map != null)
                return BuildPadMapGlyph(row, map, size);
        }

        string text = InputGlyphVisuals.ResolveDisplayText(prompt.glyphKey, pad || prompt.faceButton);

        // Shift / Select / Enter のような複数文字は正方形のキーに入らない。
        // パッドのフェイスボタンは丸なので、文字数に関わらず正方形のまま。
        bool wide = !prompt.faceButton && text != null && text.Length > 2;
        float width = wide ? size * 2.2f : size;

        var glyphGo = CreateImage(row, "Glyph");
        var glyphRt = glyphGo.GetComponent<RectTransform>();
        glyphRt.anchorMin = new Vector2(0f, 0.5f);
        glyphRt.anchorMax = new Vector2(0f, 0.5f);
        glyphRt.pivot = new Vector2(0f, 0.5f);
        glyphRt.sizeDelta = new Vector2(width, size);
        glyphRt.anchoredPosition = Vector2.zero;

        var glyphImage = glyphGo.GetComponent<Image>();
        glyphImage.sprite = prompt.faceButton
            ? InputGlyphVisuals.ResolveFaceButtonBackground()
            : InputGlyphVisuals.ResolveKeyCapBackground(wide);
        // 横長キーは preserveAspect を切らないと、元絵の比率に縮んで文字がはみ出す。
        glyphImage.preserveAspect = !wide;

        var glyphLabel = CreateText(glyphGo.transform, "GlyphLabel", wide ? 16f : 19f, FontStyles.Bold,
            Vector2.zero, Vector2.one);
        glyphLabel.alignment = TextAlignmentOptions.Center;
        // パッドのフェイスボタンは濃い青なので、キーキャップ用の黒文字だと沈む。
        glyphLabel.color = prompt.faceButton
            ? Color.white
            : new Color(0.12f, 0.13f, 0.15f, 1f);
        glyphLabel.text = text;

        return width;
    }

    /// <summary>
    /// パッドの位置図（<see cref="InputGlyphMap"/>）を 1 枚置く。戻り値は占有幅。
    /// 図そのものに光る場所が焼き込んであるので、ここでは重ねも明滅もしない。
    /// </summary>
    float BuildPadMapGlyph(Transform row, Sprite map, float size)
    {
        // 位置図は輪郭の細い線で読ませるので、キーキャップと同じ高さだと潰れる。
        return BuildMapGlyph(row, map, size * 1.35f);
    }

    /// <summary>
    /// マウスの位置図を引く。pad=false で <see cref="InputGlyphMap.TryResolve"/> が返すのはマウスだけなので、
    /// キーボードの A キーなどを取り違えることはない。
    /// </summary>
    static bool TryResolveMouseMap(string glyphKey, out Sprite map)
    {
        map = null;
        if (!InputGlyphMap.TryResolve(glyphKey, false, out InputGlyphMap.Part part))
            return false;

        map = InputGlyphMap.Get(part);
        return map != null;
    }

    /// <summary>
    /// 位置図（<see cref="InputGlyphMap"/>）を指定の高さで 1 枚置く。戻り値は占有幅。
    /// 図そのものに光る場所が焼き込んであるので、ここでは重ねも明滅もしない（オプション一覧と同じ見え方）。
    /// </summary>
    float BuildMapGlyph(Transform row, Sprite map, float height)
    {
        float aspect = map.rect.height > 0f ? map.rect.width / map.rect.height : 1f;
        float width = height * Mathf.Max(0.1f, aspect);

        var go = CreateImage(row, "PadMapGlyph");
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(width, height);
        rt.anchoredPosition = Vector2.zero;

        var image = go.GetComponent<Image>();
        image.sprite = map;
        image.preserveAspect = true;
        return width;
    }

    /// <summary>
    /// デバイスの絵の上に、押すボタンの位置だけ色を乗せる。色は明滅させる。
    /// 静止画だとどのボタンの話か一拍考えるが、動いていれば目が勝手に行く。
    ///
    /// 塗りを絵の「手前」に置いているのは、線画の内側が透明でも白塗りでも同じ結果に
    /// なるから。後ろに置くと、絵の実装しだいで塗りが完全に隠れる。
    /// 領域は輪郭より内側に取ってあるので、線を踏み消すことはない。
    /// 戻り値は占有幅。
    /// </summary>
    float BuildDeviceGlyph(Transform row, Sprite body, Rect highlightRegion, float aspect, float height)
    {
        float width = height * Mathf.Max(0.1f, aspect);

        var rootGo = new GameObject("DeviceGlyph", typeof(RectTransform));
        rootGo.transform.SetParent(row, false);
        spawnedGlyphObjects.Add(rootGo);

        var rootRt = rootGo.GetComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(0f, 0.5f);
        rootRt.anchorMax = new Vector2(0f, 0.5f);
        rootRt.pivot = new Vector2(0f, 0.5f);
        rootRt.sizeDelta = new Vector2(width, height);
        rootRt.anchoredPosition = Vector2.zero;

        // 明るい下地。MouseNeutral.png は黒の線画なので、ほぼ黒のパネルに直接置くと消える。
        // UI/Default は tex * color の乗算なので、Image.color を明るくしても黒は黒のまま。
        // 白い板を敷いてその上に黒で描く（キーキャップと同じ見せ方）のが唯一まともに効く。
        var backdropGo = CreateImage(rootGo.transform, "Backdrop");
        Stretch(backdropGo.GetComponent<RectTransform>());
        var backdrop = backdropGo.GetComponent<Image>();
        backdrop.sprite = InputGlyphVisuals.ResolveKeyCapBackground();
        backdrop.type = Image.Type.Simple;
        backdrop.preserveAspect = false;

        // 下地と線画のあいだに塗る。線画が上に来るので、ボタンの輪郭は塗りに埋もれない。
        if (highlightRegion.width > 0f && highlightRegion.height > 0f)
        {
            var fillGo = CreateImage(rootGo.transform, "ButtonHighlight");
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = highlightRegion.min;
            fillRt.anchorMax = highlightRegion.max;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;

            var fillImage = fillGo.GetComponent<Image>();
            // 角丸のキーキャップ絵を色で染めて流用する。ベタ矩形だと
            // ボタンの丸みに対して四角い当て板に見える。
            // Sliced にはしない。この角丸スプライトは border を持っていないので指定が効かず、
            // 引き伸ばして角丸が潰れた形のほうがボタンの丸みに素直に沿う。
            fillImage.sprite = InputGlyphVisuals.ResolveKeyCapBackground();
            fillImage.type = Image.Type.Simple;
            fillImage.preserveAspect = false;
            fillImage.color = ButtonHighlightColor;
            pulsingHighlights.Add(fillImage);
        }

        var bodyGo = CreateImage(rootGo.transform, "Body");
        Stretch(bodyGo.GetComponent<RectTransform>());
        var bodyImage = bodyGo.GetComponent<Image>();
        bodyImage.sprite = body;
        bodyImage.preserveAspect = true;

        EnsureGlyphPulseRunning();
        return width;
    }

    void EnsureGlyphPulseRunning()
    {
        if (glyphPulseRoutine != null || pulsingHighlights.Count == 0)
            return;

        glyphPulseRoutine = StartCoroutine(CoPulseGlyphHighlights());
    }

    /// <summary>
    /// 押すボタンの明滅。画面は止まっている（timeScale = 0）ので unscaled で回す。
    /// 下限は 0.55。ここを下げすぎると暗いパネルに沈んで、点滅ではなく消灯に見える。
    /// </summary>
    IEnumerator CoPulseGlyphHighlights()
    {
        while (pulsingHighlights.Count > 0)
        {
            float wave = (Mathf.Sin(Time.unscaledTime * 4.2f) + 1f) * 0.5f;
            float alpha = Mathf.Lerp(0.55f, 1f, wave);

            for (int i = pulsingHighlights.Count - 1; i >= 0; i--)
            {
                Image image = pulsingHighlights[i];
                if (image == null)
                {
                    pulsingHighlights.RemoveAt(i);
                    continue;
                }

                Color color = image.color;
                color.a = alpha;
                image.color = color;
            }

            yield return null;
        }

        glyphPulseRoutine = null;
    }

    void BuildSkipBar(Transform panel)
    {
        var skipBar = new GameObject("SkipBar", typeof(RectTransform));
        skipBar.transform.SetParent(panel, false);
        var skipBarRt = skipBar.GetComponent<RectTransform>();
        // 下辺の横罫（0.178）より下。重なると罫がテキストを横切る。
        skipBarRt.anchorMin = new Vector2(0.05f, 0.03f);
        skipBarRt.anchorMax = new Vector2(0.95f, 0.14f);
        skipBarRt.offsetMin = Vector2.zero;
        skipBarRt.offsetMax = Vector2.zero;

        // 閉じ方の案内。主役ではないので小さく暗く、パネル下辺の中央に置く。
        skipPrefixText = CreateText(skipBar.transform, "SkipPrefix", 22, FontStyles.Normal, Vector2.zero, Vector2.one);
        skipPrefixText.alignment = TextAlignmentOptions.Center;
        skipPrefixText.color = SkipColor;
        skipPrefixText.text = GameStrings.Get("guide.skip_hint");

        var skipGlyphGo = new GameObject("SkipGlyphs", typeof(RectTransform));
        skipGlyphGo.transform.SetParent(skipBar.transform, false);
        skipGlyphRoot = skipGlyphGo.GetComponent<RectTransform>();
        skipGlyphRoot.anchorMin = new Vector2(0.34f, 0f);
        skipGlyphRoot.anchorMax = new Vector2(1f, 1f);
        skipGlyphRoot.offsetMin = Vector2.zero;
        skipGlyphRoot.offsetMax = Vector2.zero;

        skipHintText = CreateText(skipBar.transform, "SkipHintLegacy", 18, FontStyles.Italic, new Vector2(0.62f, 0f), new Vector2(1f, 1f));
        skipHintText.gameObject.SetActive(false);
    }

    static TMP_Text CreateText(Transform parent, string name, float fontSize, FontStyles style, Vector2 anchorMin, Vector2 anchorMax)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var tmp = go.GetComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
            tmp.font = TMP_Settings.defaultFontAsset;
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.raycastTarget = false;
        return tmp;
    }

    static GameObject CreateImage(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().raycastTarget = false;
        return go;
    }

    public void Show()
    {
        gameObject.SetActive(true);
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 1f;
            canvasGroup.blocksRaycasts = true;
            canvasGroup.interactable = true;
        }
    }

    public void Hide()
    {
        StopHintMotion();
        StopCardVideo();
        mouseMotionIconRt = null;
        ClearSpawnedGlyphs();
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 0f;
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;
        }
    }

    public void SetLine(string speaker, string body)
    {
        SetLegacyModeVisible(true);
        // カード表示から一時メッセージへ切り替わる経路がある（Director の CoShowTransientMessage）。
        // visualHintRoot を消すだけだと、見えないグリフを明滅コルーチンが回し続ける。
        StopHintMotion();
        ClearSpawnedGlyphs();
        if (speakerText != null)
            speakerText.text = speaker ?? string.Empty;
        if (bodyText != null)
            bodyText.text = body ?? string.Empty;
    }

    public void SetPortrait(Sprite sprite)
    {
        if (portraitImage == null)
            return;

        portraitImage.sprite = sprite;
        portraitImage.enabled = sprite != null;
    }

    /// <summary>
    /// 表示中に言語が変わったら組み直す。ガイド表示中でも ESC のシステムメニューは開けるので
    /// （UiPanelStack が SystemMenu だけは通す）、そこから言語を変えられる経路が実在する。
    /// </summary>
    void OnEnable() => GameSettings.LanguageChanged += HandleLanguageChanged;

    void OnDisable()
    {
        GameSettings.LanguageChanged -= HandleLanguageChanged;

        // 非アクティブ化で Unity がコルーチンを黙って殺す。while の後始末は走らないので、
        // ハンドルが古いまま残らないようここで畳む。
        glyphPulseRoutine = null;
        hintMotionRoutine = null;
        pulsingHighlights.Clear();
    }

    void HandleLanguageChanged(GameLanguage _)
    {
        bool visible = canvasGroup != null && canvasGroup.alpha > 0f;
        if (visible && lastSpec != null)
            ShowVisualHint(lastSpec);
    }

    public void ShowVisualHint(GameplayGuideHintSpec spec)
    {
        if (spec == null)
            return;

        lastSpec = spec;
        SetLegacyModeVisible(false);
        // 先に止めてから壊す。逆にすると、明滅コルーチンが破棄済みの Image を
        // 1フレームだけ触りにいく。
        StopHintMotion();
        ClearSpawnedGlyphs();
        mouseMotionIconRt = null;

        // グリフを組む前に有効化しておく。非アクティブな GameObject では
        // StartCoroutine が例外を投げ、明滅が始まらない。
        Show();

        if (titleText != null)
            titleText.text = GameStrings.Get(spec.titleKey);

        if (bodyCardText != null)
            bodyCardText.text = GameStrings.Get(spec.bodyKey);

        // 画像も動画も未設定でよい。そのときは枠だけ残る（レイアウトは動かない）。
        ApplyCardVisual(spec);

        BuildPromptRows(spec.prompts);

        RefreshSkipGlyphs();
    }

    /// <summary>
    /// 枠の中身を決める。動画があれば動画をループ再生し、無ければ従来どおり静止画。
    /// どちらも無ければ枠だけ残す。
    /// </summary>
    void ApplyCardVisual(GameplayGuideHintSpec spec)
    {
        VideoClip clip = spec != null ? spec.video : null;

        if (clip != null && cardVideoPlayer != null && cardVideoImage != null)
        {
            if (cardImage != null)
            {
                cardImage.sprite = null;
                cardImage.enabled = false;
            }

            PlayCardVideo(clip);
            return;
        }

        StopCardVideo();

        if (cardImage != null)
        {
            cardImage.sprite = spec != null ? spec.image : null;
            cardImage.enabled = cardImage.sprite != null;
        }
    }

    void PlayCardVideo(VideoClip clip)
    {
        int width = Mathf.Max(1, (int)clip.width);
        int height = Mathf.Max(1, (int)clip.height);

        // 同じクリップを出し直すだけ（言語切り替えの組み直しなど）なら頭出しし直さない。
        bool sameClip = cardVideoPlayer.clip == clip
            && cardVideoTexture != null
            && cardVideoTexture.width == width
            && cardVideoTexture.height == height;

        if (!sameClip)
        {
            ReleaseCardVideoTexture();

            cardVideoTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            cardVideoTexture.name = "GameplayGuideCardVideo";
            cardVideoTexture.wrapMode = TextureWrapMode.Clamp;
            cardVideoTexture.Create();

            cardVideoPlayer.clip = clip;
            cardVideoPlayer.targetTexture = cardVideoTexture;
            cardVideoImage.texture = cardVideoTexture;
        }

        if (cardVideoFitter != null)
            cardVideoFitter.aspectRatio = (float)width / height;

        // Play する前に有効化する。非アクティブな GameObject の VideoPlayer は再生を始めない。
        cardVideoImage.gameObject.SetActive(true);

        if (!cardVideoPlayer.isPlaying)
        {
            cardVideoPlayer.time = 0d;
            cardVideoPlayer.Play();
        }
    }

    void StopCardVideo()
    {
        if (cardVideoPlayer != null && cardVideoPlayer.isPlaying)
            cardVideoPlayer.Stop();

        if (cardVideoImage != null && cardVideoImage.gameObject.activeSelf)
            cardVideoImage.gameObject.SetActive(false);
    }

    /// <summary>RenderTexture は GC 任せにできない。差し替え時と破棄時に必ず解放する。</summary>
    void ReleaseCardVideoTexture()
    {
        if (cardVideoTexture == null)
            return;

        if (cardVideoPlayer != null)
            cardVideoPlayer.targetTexture = null;
        if (cardVideoImage != null)
            cardVideoImage.texture = null;

        cardVideoTexture.Release();
        Destroy(cardVideoTexture);
        cardVideoTexture = null;
    }

    void OnDestroy() => ReleaseCardVideoTexture();

    void SetLegacyModeVisible(bool visible)
    {
        // 一時メッセージ表示へ切り替わる経路がある。見えない動画を回し続けないよう先に止める。
        if (visible)
            StopCardVideo();

        if (speakerText != null)
            speakerText.transform.parent.gameObject.SetActive(visible);
        if (visualHintRoot != null)
            visualHintRoot.gameObject.SetActive(!visible);
    }

    /// <summary>
    /// 閉じ方の案内。任意キーで閉じる仕様なので、特定のキーキャップは出さない。
    /// Space だけを描くと「そのキーでないと閉じられない」と読まれ、
    /// スタッフ不在のブースでは気づかない人がそのまま固まる。文言だけにしている。
    /// </summary>
    void RefreshSkipGlyphs()
    {
        cachedSkipDevice = GameSettings.CurrentInteractionInputDevice;

        if (skipPrefixText != null)
            skipPrefixText.text = GameStrings.Get("guide.skip_hint");
    }

    float AppendSkipKeyCap(string label, float x, bool wide = false)
    {
        if (skipGlyphRoot == null)
            return x;

        float width = wide ? KeyCapWideWidth : KeyCapSize;
        var go = new GameObject("Skip_" + label, typeof(RectTransform));
        go.transform.SetParent(skipGlyphRoot, false);
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(width, KeyCapSize);
        rt.anchoredPosition = new Vector2(x, 0f);

        var bgGo = CreateImage(go.transform, "Bg");
        var bg = bgGo.GetComponent<Image>();
        bg.sprite = InputGlyphVisuals.ResolveKeyCapBackground(wide);
        bg.type = Image.Type.Sliced;
        bg.preserveAspect = false;
        Stretch(bgGo.GetComponent<RectTransform>());

        var text = CreateText(go.transform, "Label", wide ? 20f : 24f, FontStyles.Bold, Vector2.zero, Vector2.one);
        text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(0.12f, 0.16f, 0.22f, 1f);
        text.text = InputGlyphVisuals.ResolveDisplayText(label);
        return x + width;
    }

    void AppendSkipFaceButton(float x)
    {
        if (skipGlyphRoot == null)
            return;

        var go = new GameObject("Skip_B", typeof(RectTransform));
        go.transform.SetParent(skipGlyphRoot, false);
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(KeyCapSize, KeyCapSize);
        rt.anchoredPosition = new Vector2(x, 0f);

        var bgGo = CreateImage(go.transform, "Bg");
        var bg = bgGo.GetComponent<Image>();
        bg.sprite = InputGlyphVisuals.ResolveFaceButtonBackground();
        bg.preserveAspect = true;
        Stretch(bgGo.GetComponent<RectTransform>());

        var text = CreateText(go.transform, "Label", 24f, FontStyles.Bold, Vector2.zero, Vector2.one);
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.text = "B";
    }

    void AppendSlash(float x)
    {
        if (skipGlyphRoot == null)
            return;

        var go = CreateImage(skipGlyphRoot, "Slash");
        spawnedGlyphObjects.Add(go);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(24f, KeyCapSize);
        rt.anchoredPosition = new Vector2(x, 0f);
        var image = go.GetComponent<Image>();
        image.sprite = InputGlyphVisuals.ResolveSeparatorSlash();
        image.preserveAspect = true;
    }

    void BuildWasdCluster()
    {
        if (glyphRowRoot == null)
            return;

        CreateKeyCap(glyphRowRoot, "W", new Vector2(72f, 28f));
        CreateKeyCap(glyphRowRoot, "A", new Vector2(8f, -44f));
        CreateKeyCap(glyphRowRoot, "S", new Vector2(72f, -44f));
        CreateKeyCap(glyphRowRoot, "D", new Vector2(136f, -44f));
    }

    /// <summary>キーキャップを1つだけ置く。E で調べる、のような単一キー用。</summary>
    void BuildSingleKeyGlyph(string primary)
    {
        if (glyphRowRoot == null || string.IsNullOrEmpty(primary))
            return;

        CreateKeyCap(glyphRowRoot, primary, new Vector2(8f, 0f));
    }

    void BuildDualKeyGlyphs(string primary, string secondary, bool useShoulderStyle)
    {
        if (glyphRowRoot == null)
            return;

        if (useShoulderStyle)
        {
            CreateShoulderButton(glyphRowRoot, primary, new Vector2(8f, 0f));
            CreateSlashGlyph(new Vector2(116f, 0f));
            CreateShoulderButton(glyphRowRoot, secondary, new Vector2(156f, 0f));
            return;
        }

        CreateKeyCap(glyphRowRoot, primary, new Vector2(8f, 0f));
        CreateSlashGlyph(new Vector2(84f, 0f));
        CreateKeyCap(glyphRowRoot, secondary, new Vector2(124f, 0f));
    }

    void BuildFaceButtonGlyph(string label)
    {
        if (glyphRowRoot == null)
            return;

        var go = new GameObject("Face_" + label, typeof(RectTransform));
        go.transform.SetParent(glyphRowRoot, false);
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(KeyCapSize, KeyCapSize);
        rt.anchoredPosition = new Vector2(8f, 0f);

        var bgGo = CreateImage(go.transform, "Bg");
        var bg = bgGo.GetComponent<Image>();
        bg.sprite = InputGlyphVisuals.ResolveFaceButtonBackground();
        Stretch(bgGo.GetComponent<RectTransform>());

        var text = CreateText(go.transform, "Label", 26f, FontStyles.Bold, Vector2.zero, Vector2.one);
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.text = InputGlyphVisuals.ResolveDisplayText(label, true);
    }

    void BuildLayoutIconGlyph(GameplayGuideHintLayout layout)
    {
        Sprite sprite = InputGlyphVisuals.ResolveLayoutSprite(layout);
        if (sprite == null)
            return;

        bool isMouse = layout is GameplayGuideHintLayout.MouseLeft
            or GameplayGuideHintLayout.MouseMiddle;
        float width = isMouse ? DeviceIconWidth : 104f;
        float height = isMouse ? DeviceIconHeight : 104f;
        BuildStaticIconGlyph(sprite, width, height);
    }

    void BuildMouseMotionHint()
    {
        if (glyphRowRoot == null)
            return;

        Sprite mouseSprite = InputGlyphVisuals.ResolveNeutralMouseSprite();
        if (mouseSprite == null)
            return;

        var rootGo = new GameObject("MouseMotionRoot", typeof(RectTransform));
        rootGo.transform.SetParent(glyphRowRoot, false);
        spawnedGlyphObjects.Add(rootGo);

        var rootRt = rootGo.GetComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(0f, 0.5f);
        rootRt.anchorMax = new Vector2(0f, 0.5f);
        rootRt.pivot = new Vector2(0f, 0.5f);
        rootRt.sizeDelta = new Vector2(MouseMotionAreaWidth, MouseMotionAreaHeight);
        rootRt.anchoredPosition = new Vector2(8f, 0f);

        var arcGo = CreateImage(rootGo.transform, "ArcPath");
        var arcRt = arcGo.GetComponent<RectTransform>();
        Stretch(arcRt);
        var arcImage = arcGo.GetComponent<Image>();
        arcImage.sprite = InputGlyphVisuals.ResolveMotionArcSprite();
        arcImage.preserveAspect = false;
        arcImage.color = Color.white;

        var mouseGo = CreateImage(rootGo.transform, "MouseIcon");
        mouseMotionIconRt = mouseGo.GetComponent<RectTransform>();
        mouseMotionIconRt.anchorMin = new Vector2(0f, 0f);
        mouseMotionIconRt.anchorMax = new Vector2(0f, 0f);
        mouseMotionIconRt.pivot = new Vector2(0.5f, 0.5f);
        mouseMotionIconRt.sizeDelta = new Vector2(MouseMotionIconWidth, MouseMotionIconHeight);
        var mouseImage = mouseGo.GetComponent<Image>();
        mouseImage.sprite = mouseSprite;
        mouseImage.preserveAspect = true;

        hintMotionRoutine = StartCoroutine(CoAnimateMouseAlongArc());
    }

    void BuildStaticIconGlyph(Sprite sprite, float width, float height)
    {
        if (glyphRowRoot == null || sprite == null)
            return;

        var backdropGo = CreateImage(glyphRowRoot, "DeviceIconBackdrop");
        spawnedGlyphObjects.Add(backdropGo);
        var backdropRt = backdropGo.GetComponent<RectTransform>();
        backdropRt.anchorMin = new Vector2(0f, 0.5f);
        backdropRt.anchorMax = new Vector2(0f, 0.5f);
        backdropRt.pivot = new Vector2(0f, 0.5f);
        backdropRt.sizeDelta = new Vector2(width + 24f, height + 24f);
        backdropRt.anchoredPosition = new Vector2(0f, 0f);
        var backdrop = backdropGo.GetComponent<Image>();
        backdrop.sprite = InputGlyphVisuals.ResolveKeyCapBackground();
        backdrop.color = new Color(0.08f, 0.12f, 0.18f, 0.88f);
        backdrop.preserveAspect = false;

        var go = CreateImage(glyphRowRoot, "DeviceIcon");
        spawnedGlyphObjects.Add(go);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(width, height);
        rt.anchoredPosition = new Vector2(12f, 0f);
        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
    }

    IEnumerator CoAnimateMouseAlongArc()
    {
        if (mouseMotionIconRt == null)
            yield break;

        while (mouseMotionIconRt != null)
        {
            float wave = (Mathf.Sin(Time.unscaledTime * 2.8f) + 1f) * 0.5f;
            Vector2 position = EvaluateQuadraticBezier(MouseArcP0, MouseArcP1, MouseArcP2, wave);
            mouseMotionIconRt.anchoredPosition = position;
            mouseMotionIconRt.localRotation = Quaternion.identity;
            yield return null;
        }
    }

    static Vector2 EvaluateQuadraticBezier(Vector2 a, Vector2 b, Vector2 c, float t)
    {
        float u = 1f - t;
        return u * u * a + 2f * u * t * b + t * t * c;
    }

    static Vector2 EvaluateQuadraticBezierTangent(Vector2 a, Vector2 b, Vector2 c, float t)
    {
        return 2f * (1f - t) * (b - a) + 2f * t * (c - b);
    }

    void StopHintMotion()
    {
        if (hintMotionRoutine != null)
        {
            StopCoroutine(hintMotionRoutine);
            hintMotionRoutine = null;
        }

        if (glyphPulseRoutine != null)
        {
            StopCoroutine(glyphPulseRoutine);
            glyphPulseRoutine = null;
        }

        // Image はこのあと ClearSpawnedGlyphs が壊すので、参照だけ先に手放す。
        pulsingHighlights.Clear();

        if (mouseMotionIconRt != null)
        {
            mouseMotionIconRt.localRotation = Quaternion.identity;
        }
    }
    void CreateKeyCap(Transform parent, string label, Vector2 anchoredPosition)
    {
        if (InputGlyphVisuals.TryResolveSprite(label, out Sprite sprite) && sprite != null)
        {
            CreateKeyImage(parent, label, anchoredPosition, sprite);
            return;
        }

        var go = new GameObject("Key_" + label, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(KeyCapSize, KeyCapSize);
        rt.anchoredPosition = anchoredPosition;

        var bgGo = CreateImage(go.transform, "Bg");
        var bg = bgGo.GetComponent<Image>();
        bg.sprite = InputGlyphVisuals.ResolveKeyCapBackground();
        Stretch(bgGo.GetComponent<RectTransform>());

        var text = CreateText(go.transform, "Label", 26f, FontStyles.Bold, Vector2.zero, Vector2.one);
        text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(0.12f, 0.16f, 0.22f, 1f);
        text.text = InputGlyphVisuals.ResolveDisplayText(label);
    }

    void CreateKeyImage(Transform parent, string label, Vector2 anchoredPosition, Sprite sprite)
    {
        var go = CreateImage(parent, "KeyImg_" + label);
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(KeyCapSize, KeyCapSize);
        rt.anchoredPosition = anchoredPosition;

        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.color = Color.white;
    }

    void CreateShoulderButton(Transform parent, string label, Vector2 anchoredPosition)
    {
        var go = new GameObject("Shoulder_" + label, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(96f, 56f);
        rt.anchoredPosition = anchoredPosition;

        var bgGo = CreateImage(go.transform, "Bg");
        var bg = bgGo.GetComponent<Image>();
        bg.sprite = InputGlyphVisuals.ResolveShoulderButtonBackground();
        Stretch(bgGo.GetComponent<RectTransform>());

        var text = CreateText(go.transform, "Label", 22f, FontStyles.Bold, Vector2.zero, Vector2.one);
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.text = InputGlyphVisuals.ResolveDisplayText(label, true);
    }

    void CreateSlashGlyph(Vector2 anchoredPosition)
    {
        if (glyphRowRoot == null)
            return;

        var go = CreateImage(glyphRowRoot, "Slash");
        spawnedGlyphObjects.Add(go);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(28f, KeyCapSize);
        rt.anchoredPosition = anchoredPosition;
        var image = go.GetComponent<Image>();
        image.sprite = InputGlyphVisuals.ResolveSeparatorSlash();
        image.preserveAspect = true;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    void BuildStickPressGlyph(string label)
    {
        if (glyphRowRoot == null)
            return;

        var go = new GameObject("StickPress", typeof(RectTransform));
        go.transform.SetParent(glyphRowRoot, false);
        spawnedGlyphObjects.Add(go);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(96f, 96f);
        rt.anchoredPosition = new Vector2(8f, 0f);

        var bgGo = CreateImage(go.transform, "Bg");
        var bg = bgGo.GetComponent<Image>();
        bg.sprite = InputGlyphVisuals.ResolveLayoutSprite(
            string.Equals(label, "R3", System.StringComparison.OrdinalIgnoreCase)
                ? GameplayGuideHintLayout.RightStick
                : GameplayGuideHintLayout.LeftStick);
        Stretch(bgGo.GetComponent<RectTransform>());

        var text = CreateText(go.transform, "Label", 22f, FontStyles.Bold, new Vector2(0f, 0f), new Vector2(1f, 0.42f));
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.text = InputGlyphVisuals.ResolveDisplayText(label, true);
    }

    /// <summary>
    /// 生成済みグリフを消す。
    /// Destroy はフレーム末まで遅延するので、同フレーム内で組み直すと行が二重に出る
    /// （言語切替の再構築がまさにそれ）。即時破棄にして取りこぼさないようにする。
    /// </summary>
    void ClearSpawnedGlyphs()
    {
        for (int i = spawnedGlyphObjects.Count - 1; i >= 0; i--)
        {
            GameObject go = spawnedGlyphObjects[i];
            if (go == null)
                continue;

            if (Application.isPlaying)
            {
                // Destroy はフレーム末まで残るので、先に消して同フレームの二重描画を防ぐ。
                go.SetActive(false);
                Destroy(go);
            }
            else
            {
                DestroyImmediate(go);
            }
        }

        spawnedGlyphObjects.Clear();
    }
}
