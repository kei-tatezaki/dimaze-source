using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// キー／パッドのボタン 1 個を「絵」で描くチップ。
///
/// 文字だけの "LMB" "MMB" "Esc" は、読めても手が動かない。チュートリアルのカード
/// （<see cref="GameplayGuidePresenterUI"/>）は既にキーキャップの絵とマウスの絵で見せているので、
/// 一覧側もそれに揃える。描き分けは 3 通り。
///
///   1. マウス・スティック … デバイスの絵を出し、押す場所だけ塗る（<see cref="InputGlyphVisuals.TryResolveDeviceIcon"/>）
///   2. 専用の絵がある …… InputGlyphTable の Sprite をそのまま出す（W/A/S/D など）
///   3. それ以外 ……… キーキャップ／丸ボタン／肩ボタンの下地に文字を重ねる
///
/// カード側と同じ <see cref="InputGlyphVisuals"/> を通すので、絵を差し替えれば両方に効く。
/// カードと違って明滅はさせない。一覧は読みに来る場所で、目を引く必要がないため。
/// </summary>
public static class InputGlyphChip
{
    /// <summary>キーキャップの上に置く文字色。下地が明るいので黒寄り。</summary>
    static Color CapTextColor => UiTheme.TextOnBrass;

    /// <summary>丸ボタン（×○□△）は下地が濃いので白抜き。</summary>
    static readonly Color DarkCapTextColor = Color.white;

    /// <summary>
    /// 横長キーキャップの幅倍率（高さに対する比）の下限と上限。
    /// 固定倍率にすると OPTION のような長い刻印が枠からはみ出すので、文字数で決めてここへ丸める。
    /// </summary>
    const float MinWideRatio = 1.45f;
    const float MaxWideRatio = 3.2f;

    /// <summary>
    /// デバイスの絵だけキーキャップより大きく描く倍率。
    /// マウスは輪郭とボタンの区切りで意味が決まるので、文字と同じ高さだと形が読めない。
    /// </summary>
    const float DeviceHeightRatio = 1.55f;

    /// <summary>
    /// <paramref name="parent"/> の右端にチップを 1 個作る。作れなければ null を返す
    /// （呼び出し側は従来どおり文字で出せばよい）。
    /// </summary>
    /// <param name="pad">パッド表記か。パッドの A/B/X/Y をキーボードの A キー画像と取り違えないために要る。</param>
    /// <param name="width">占有した幅。行のレイアウト幅を決めるのに使う。</param>
    public static GameObject Build(
        Transform parent,
        string glyphKey,
        bool pad,
        float height,
        TMP_FontAsset font,
        out float width)
    {
        width = 0f;
        if (parent == null || string.IsNullOrWhiteSpace(glyphKey) || height <= 0f)
            return null;

        // 位置図で見せるもの（マウスと、パッドのフェイスボタン／十字キー）。
        // 名前では通じないものだけがここに来る。L2 / R3 / OPTION は下のキーキャップ行きで、
        // そちらは名前がほぼ機種共通なので文字のままで足りる。
        if (InputGlyphMap.TryResolve(glyphKey, pad, out InputGlyphMap.Part part))
        {
            Sprite map = InputGlyphMap.Get(part);
            if (map != null)
                return BuildAuthored(parent, map, height * DeviceHeightRatio, out width);
        }

        bool face = pad && IsFaceButton(glyphKey);
        bool shoulder = pad && IsShoulderButton(glyphKey);

        // パッドの A と、キーボードの A キーの絵は同じ "A" を引いてしまう。
        // パッド表記のときは表の Sprite より先に丸ボタンへ倒す。
        if (!face && !shoulder
            && InputGlyphVisuals.TryResolveSprite(glyphKey, out Sprite authored)
            && authored != null)
        {
            return BuildAuthored(parent, authored, height, out width);
        }

        return BuildCap(parent, glyphKey, pad, face, shoulder, height, font, out width);
    }

    static GameObject BuildAuthored(Transform parent, Sprite sprite, float height, out float width)
    {
        float aspect = sprite.rect.height > 0f ? sprite.rect.width / sprite.rect.height : 1f;
        width = height * Mathf.Max(0.1f, aspect);

        GameObject rootGo = CreateChipRoot(parent, "Glyph", width, height);
        GameObject imageGo = CreateImage(rootGo.transform, "Body");
        Stretch(imageGo.GetComponent<RectTransform>());
        Image image = imageGo.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        return rootGo;
    }

    static GameObject BuildCap(
        Transform parent, string glyphKey, bool pad, bool face, bool shoulder, float height, TMP_FontAsset font, out float width)
    {
        string text = InputGlyphVisuals.ResolveDisplayText(glyphKey, face || shoulder || pad);

        // 2 文字以上は正方形に入れると窮屈（Esc / L2 / OPTION）。丸ボタンは文字数によらず丸のまま。
        // 幅は文字数で決める。固定倍率にすると OPTION のような長い刻印が枠からはみ出す。
        int length = text != null ? text.Length : 0;
        bool wide = !face && length > 1;
        width = wide
            ? height * Mathf.Clamp(0.55f + 0.45f * length, MinWideRatio, MaxWideRatio)
            : height;

        GameObject rootGo = CreateChipRoot(parent, "KeyCap", width, height);
        GameObject capGo = CreateImage(rootGo.transform, "Cap");
        Stretch(capGo.GetComponent<RectTransform>());

        Image cap = capGo.GetComponent<Image>();
        // 肩ボタン（LB / RT）は専用の下地があるが、この大きさだと細く薄くて文字だけが浮く。
        // 横長キーキャップを流用したほうが RS / Start と揃って読みやすい。
        cap.sprite = face
            ? InputGlyphVisuals.ResolveFaceButtonBackground()
            : InputGlyphVisuals.ResolveKeyCapBackground(wide);
        // 横長・肩ボタンは preserveAspect を切る。切らないと元絵の比率まで縮んで、
        // 下地が細い帯になり文字だけが浮く。
        cap.preserveAspect = !wide && !shoulder;
        // 真鍮キャップは縁が 9 スライスで入っている。横に伸ばしても縁の太さを保つ。
        if (!face && cap.sprite != null && cap.sprite.border.sqrMagnitude > 0f)
        {
            cap.type = Image.Type.Sliced;
            cap.pixelsPerUnitMultiplier = Mathf.Max(1f, 72f / Mathf.Max(8f, height));
            cap.preserveAspect = false;
        }

        var labelGo = new GameObject("Label", typeof(RectTransform));
        labelGo.transform.SetParent(rootGo.transform, false);
        Stretch(labelGo.GetComponent<RectTransform>());

        var label = labelGo.AddComponent<TextMeshProUGUI>();
        // キーの刻印は全画面で Cinzel（欧文）。丸ボタン（A/B/X/Y）は呼び出し側の書体のまま。
        TMP_FontAsset capFont = face ? font : UiTheme.FontNumeric;
        if (capFont != null)
            label.font = capFont;
        label.text = text;
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = false;
        // 長い刻印（OPTION）は一段小さくしないと左右の余白が無くなる。
        label.fontSize = !wide ? height * 0.5f : length >= 5 ? height * 0.36f : height * 0.42f;
        label.fontStyle = face ? FontStyles.Bold : FontStyles.Normal;
        // 丸ボタンだけ下地が濃いので白抜き。ほかは明るい下地なので黒寄り。
        label.color = face ? DarkCapTextColor : CapTextColor;
        label.raycastTarget = false;
        return rootGo;
    }

    static bool IsFaceButton(string glyphKey)
    {
        switch (glyphKey.Trim().ToUpperInvariant())
        {
            case "A":
            case "B":
            case "X":
            case "Y":
                return true;
            default:
                return false;
        }
    }

    static bool IsShoulderButton(string glyphKey)
    {
        switch (glyphKey.Trim().ToUpperInvariant())
        {
            case "LB":
            case "RB":
            case "LT":
            case "RT":
            case "L1":
            case "R1":
            case "L2":
            case "R2":
                return true;
            default:
                return false;
        }
    }

    static GameObject CreateChipRoot(Transform parent, string name, float width, float height)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        // 右詰め。文字表示だったときの見え方（右端に揃う）を変えない。
        rt.anchorMin = new Vector2(1f, 0.5f);
        rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.sizeDelta = new Vector2(width, height);
        rt.anchoredPosition = Vector2.zero;
        return go;
    }

    static GameObject CreateImage(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().raycastTarget = false;
        return go;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
