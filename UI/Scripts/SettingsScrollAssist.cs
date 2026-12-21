using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 設定画面のスクロールをマウスで扱いやすくする。
/// <list type="bullet">
/// <item>ホイール 1 目盛りでだいたい 1.5 行進む速さにする（以前は 1 目盛り 6px で、ほぼ動かなかった）</item>
/// <item>右端にスクロールバーを付け、つまみをドラッグ／溝をクリックして動かせるようにする</item>
/// </list>
/// バーはパッドの選択対象にしない（行の上下移動の邪魔になる）。中身が枠に収まるときは隠れる。
/// <see cref="SettingsMenuPanel"/> が Awake で配下の ScrollRect 全部に付ける。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ScrollRect))]
public sealed class SettingsScrollAssist : MonoBehaviour
{
    /// <summary>
    /// InputSystemUIInputModule はホイール 1 目盛りを 6 として渡してくる（scrollDeltaPerTick）。
    /// 20 倍で 1 目盛り 120px ≒ 行 1.5 本分（行 64 + 間隔 16）。
    /// </summary>
    public const float WheelSensitivity = 20f;

    const string BarName = "SettingsScrollbar";
    const float BarWidth = 14f;
    const float BarRightInset = 18f;
    const float BarVerticalInset = 16f;

    // 2026-10-13: UiTheme（真鍮）に合わせた。
    static readonly Color TrackColor = UiTheme.WithAlpha(UiTheme.Ink, 0.6f);
    static readonly Color HandleNormal = UiTheme.WithAlpha(UiTheme.BrassDim, 0.9f);
    static readonly Color HandleHover = UiTheme.BrassLight;
    static readonly Color HandlePressed = UiTheme.Brass;

    /// <summary>配下のスクロール全部に付ける。付いていれば何もしない。</summary>
    public static void EnsureUnder(Transform root)
    {
        if (root == null)
            return;

        foreach (ScrollRect scrollRect in root.GetComponentsInChildren<ScrollRect>(true))
        {
            if (scrollRect.GetComponent<SettingsScrollAssist>() == null)
                scrollRect.gameObject.AddComponent<SettingsScrollAssist>();
        }
    }

    void Awake() => Apply();

    public void Apply()
    {
        ScrollRect scrollRect = GetComponent<ScrollRect>();
        if (scrollRect == null)
            return;

        scrollRect.scrollSensitivity = WheelSensitivity;

        if (!scrollRect.vertical)
            return;

        Scrollbar bar = scrollRect.verticalScrollbar;
        if (bar == null)
        {
            Transform existing = transform.Find(BarName);
            bar = existing != null ? existing.GetComponent<Scrollbar>() : null;
        }

        if (bar == null)
            bar = BuildScrollbar(transform as RectTransform);

        scrollRect.verticalScrollbar = bar;
        // ExpandViewport だとバーの出し入れで Viewport 幅が変わり、行がガタつく。
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
    }

    static Scrollbar BuildScrollbar(RectTransform parent)
    {
        if (parent == null)
            return null;

        GameObject barGo = new GameObject(BarName, typeof(RectTransform), typeof(Image), typeof(Scrollbar));
        barGo.layer = parent.gameObject.layer;
        RectTransform barRt = (RectTransform)barGo.transform;
        barRt.SetParent(parent, false);
        barRt.SetAsLastSibling();
        barRt.anchorMin = new Vector2(1f, 0f);
        barRt.anchorMax = new Vector2(1f, 1f);
        barRt.pivot = new Vector2(1f, 0.5f);
        barRt.sizeDelta = new Vector2(BarWidth, -BarVerticalInset * 2f);
        barRt.anchoredPosition = new Vector2(-BarRightInset, 0f);

        // 溝。ここをクリックするとその方向へ 1 画面ぶん送る（Scrollbar 標準の動き）。
        Image track = barGo.GetComponent<Image>();
        track.color = TrackColor;
        track.raycastTarget = true;

        GameObject areaGo = new GameObject("Sliding Area", typeof(RectTransform));
        areaGo.layer = barGo.layer;
        RectTransform areaRt = (RectTransform)areaGo.transform;
        areaRt.SetParent(barRt, false);
        areaRt.anchorMin = Vector2.zero;
        areaRt.anchorMax = Vector2.one;
        areaRt.offsetMin = Vector2.zero;
        areaRt.offsetMax = Vector2.zero;

        GameObject handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handleGo.layer = barGo.layer;
        RectTransform handleRt = (RectTransform)handleGo.transform;
        handleRt.SetParent(areaRt, false);
        handleRt.anchorMin = Vector2.zero;
        handleRt.anchorMax = Vector2.one;
        handleRt.offsetMin = Vector2.zero;
        handleRt.offsetMax = Vector2.zero;

        Image handle = handleGo.GetComponent<Image>();
        handle.color = Color.white;
        handle.raycastTarget = true;

        Scrollbar bar = barGo.GetComponent<Scrollbar>();
        bar.handleRect = handleRt;
        bar.targetGraphic = handle;
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.transition = Selectable.Transition.ColorTint;

        ColorBlock colors = ColorBlock.defaultColorBlock;
        colors.normalColor = HandleNormal;
        colors.highlightedColor = HandleHover;
        colors.pressedColor = HandlePressed;
        colors.selectedColor = HandleNormal;
        colors.disabledColor = new Color(1f, 1f, 1f, 0.15f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        bar.colors = colors;

        // パッドの上下移動でバーに焦点が飛ばないように。
        bar.navigation = new Navigation { mode = Navigation.Mode.None };

        barGo.AddComponent<SettingsScrollbarDeselect>();
        return bar;
    }
}
