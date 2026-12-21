using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// タイトル画面の右側（2026-10-12）。
///
///   右上   … お知らせ: 見出し＋Next Fest の札／最新のお知らせのバナー（押すと Steam のお知らせ）／NEW・EVENT・INFO の 3 行
///   その下 … 「フィードバックお願いします！」のカード（Steam 掲示板に書く／Discord に参加）
///   右端   … 丸いアイコンの縦列（ウィッシュリスト／Discord／X／YouTube／不具合報告）。選ぶと左に名前が出る
///   右下   … 版数
///
/// 見た目はプレハブ（Scenes/Title/Prefabs/TitleNewsPanel.prefab）として TitleScene に置いてある。
/// 位置や大きさはプレハブを直接いじって調整する。最初の組み立ては TitleNewsPanelPrefabBuilder
/// （RogueAI / Title / Rebuild News Panel Prefab。作り直すと手で直したぶんは消える）。
///
/// ここでやるのは動きだけ:
///   ・ボタンとリンク先のつなぎこみ（<see cref="TitleNewsLink"/>）。URL が無いものは隠す
///   ・アイコン列を、出ているものだけで上から詰め直す
///   ・Next Fest の札の期限、版数の表示
///   ・言語の切り替え（<see cref="TitleNewsText"/> とバナー画像）
///   ・左のメニューとのパッド移動
/// TGS 版では TitleSceneController がこのオブジェクトごと隠す（<see cref="CommunityLinks.IsAvailable"/>）。
/// </summary>
[DisallowMultipleComponent]
public class TitleNewsPanel : MonoBehaviour
{
    /// <summary>「Steam Next Fest 参加中」の札を出す最後の日（この日の 0 時で消える）。</summary>
    static readonly DateTime NextFestBadgeUntil = new DateTime(2026, 10, 28);

    [Header("お知らせ")]
    public Image banner;
    public Sprite bannerJa;
    public Sprite bannerEn;
    public GameObject nextFestBadge;
    [Tooltip("バナー → 3 行の順。パッドの上下はこの順に辿る")]
    public List<Button> content = new List<Button>();

    [Header("フィードバック")]
    public Button feedbackSteam;
    public Button feedbackDiscord;

    [Header("右端のアイコン列（上から）")]
    public List<Button> icons = new List<Button>();
    [Tooltip("一番上のアイコンの上端（画面上端から）")]
    public float iconTop = 150f;
    [Tooltip("アイコンどうしの間隔（中心から中心）")]
    public float iconStep = 76f;

    [Header("その他")]
    public TMP_Text versionLabel;

    readonly List<Selectable> _shownContent = new List<Selectable>();
    readonly List<Selectable> _shownIcons = new List<Selectable>();
    Selectable _fbSteam;
    Selectable _fbDiscord;
    Func<bool> _isBusy;
    Action _onWishlist;
    bool _initialized;

    /// <summary>TitleSceneController から一度だけ呼ぶ。</summary>
    public void Init(Action onWishlist, Func<bool> isBusy)
    {
        if (_initialized)
            return;
        _initialized = true;
        _onWishlist = onWishlist;
        _isBusy = isBusy;

        foreach (TitleNewsLink link in GetComponentsInChildren<TitleNewsLink>(true))
        {
            Button b = link.GetComponent<Button>();
            if (b == null)
                continue;
            TitleNewsLink l = link;
            b.onClick.AddListener(() => OnLinkClicked(l));
            if (!IsLinkAvailable(l))
                l.gameObject.SetActive(false);
        }

        if (nextFestBadge != null)
            nextFestBadge.SetActive(DateTime.Now < NextFestBadgeUntil);
        if (versionLabel != null)
            versionLabel.text = LocalFileSaveBackend.IsDemoBuild
                ? "DEMO  v" + Application.version.Replace("-demo", "")
                : "v" + Application.version;

        _shownContent.Clear();
        foreach (Button b in content)
            if (IsShown(b))
                _shownContent.Add(b);
        _fbSteam = IsShown(feedbackSteam) ? feedbackSteam : null;
        _fbDiscord = IsShown(feedbackDiscord) ? feedbackDiscord : null;
        LayoutIcons();
        Refresh();
    }

    void OnEnable()
    {
        GameSettings.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    void OnDisable()
    {
        GameSettings.LanguageChanged -= OnLanguageChanged;
    }

    void OnLanguageChanged(GameLanguage _) => Refresh();

    /// <summary>塔を昇る演出の頭で、左のメニューと同じくらいの速さで消す。</summary>
    public void FadeOutAndHide(float seconds)
    {
        if (!isActiveAndEnabled)
            return;
        StartCoroutine(CoFadeOut(seconds));
    }

    System.Collections.IEnumerator CoFadeOut(float seconds)
    {
        var group = GetComponent<CanvasGroup>();
        if (group == null)
            group = gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            group.alpha = 1f - Mathf.Clamp01(t / Mathf.Max(0.01f, seconds));
            yield return null;
        }
        gameObject.SetActive(false);
        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;
    }

    void Refresh()
    {
        foreach (TitleNewsText t in GetComponentsInChildren<TitleNewsText>(true))
            t.Apply();
        if (banner != null)
        {
            bool ja = GameSettings.CurrentLanguage == GameLanguage.Japanese;
            Sprite s = ja ? (bannerJa != null ? bannerJa : bannerEn) : (bannerEn != null ? bannerEn : bannerJa);
            if (s != null)
                banner.sprite = s;
        }
    }

    bool IsLinkAvailable(TitleNewsLink link)
    {
        if (link.wishlist)
            return WishlistPrompt.IsAvailable && _onWishlist != null;
        return CommunityLinks.HasUrl(link.kind);
    }

    void OnLinkClicked(TitleNewsLink link)
    {
        if (_isBusy != null && _isBusy())
            return;
        if (link.wishlist)
            _onWishlist?.Invoke();
        else
            CommunityLinks.Open(link.kind);
    }

    static bool IsShown(Selectable s) => s != null && s.gameObject.activeSelf;

    /// <summary>隠したアイコンの穴が空かないよう、出ているものだけ上から並べ直す。</summary>
    void LayoutIcons()
    {
        _shownIcons.Clear();
        foreach (Button icon in icons)
        {
            if (!IsShown(icon))
                continue;
            var r = (RectTransform)icon.transform;
            float top = iconTop + iconStep * _shownIcons.Count;
            // ピボットの位置に関係なく「上端 = top」になるように置く
            float y = -top - r.rect.height * (1f - r.pivot.y);
            r.anchoredPosition = new Vector2(r.anchoredPosition.x, y);
            _shownIcons.Add(icon);
        }
    }

    // ───────────────────────── パッド ─────────────────────────

    /// <summary>
    /// 左のメニュー（上から順）と右側をつなぐ。
    ///   メニュー: 上下で回る。右 → バナー
    ///   右側: バナー → 3 行 → フィードバック（左右に 2 つ）。左 → Play、右 → アイコン列
    ///   アイコン列: 上下。左 → バナー
    /// </summary>
    public void WireNavigation(IList<Selectable> menu)
    {
        Selectable first = _shownContent.Count > 0 ? _shownContent[0] : null;
        Selectable menuTop = menu.Count > 0 ? menu[0] : null;
        Selectable iconTop = _shownIcons.Count > 0 ? _shownIcons[0] : null;
        Selectable iconBottom = _shownIcons.Count > 0 ? _shownIcons[_shownIcons.Count - 1] : null;

        for (int i = 0; i < menu.Count; i++)
        {
            menu[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = menu[(i - 1 + menu.Count) % menu.Count],
                selectOnDown = menu[(i + 1) % menu.Count],
                selectOnRight = first,
            };
        }

        for (int i = 0; i < _shownContent.Count; i++)
        {
            _shownContent[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = i > 0 ? _shownContent[i - 1] : null,
                selectOnDown = i + 1 < _shownContent.Count ? _shownContent[i + 1] : _fbSteam,
                selectOnLeft = menuTop,
                selectOnRight = iconTop,
            };
        }

        Selectable lastRow = _shownContent.Count > 0 ? _shownContent[_shownContent.Count - 1] : null;
        if (_fbSteam != null)
        {
            _fbSteam.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = lastRow,
                selectOnLeft = menuTop,
                selectOnRight = _fbDiscord != null ? _fbDiscord : iconBottom,
            };
        }
        if (_fbDiscord != null)
        {
            _fbDiscord.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = lastRow,
                selectOnLeft = _fbSteam,
                selectOnRight = iconBottom,
            };
        }

        for (int i = 0; i < _shownIcons.Count; i++)
        {
            _shownIcons[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = i > 0 ? _shownIcons[i - 1] : null,
                selectOnDown = i + 1 < _shownIcons.Count ? _shownIcons[i + 1] : null,
                selectOnLeft = first,
            };
        }
    }
}

