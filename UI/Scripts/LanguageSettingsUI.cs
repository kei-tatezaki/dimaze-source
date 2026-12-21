using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>設定パネルで日本語 / English / Português を切り替える（ポルトガル語のボタンは英語のボタンを写して足す。2026-11-14）。</summary>
[DisallowMultipleComponent]
public sealed class LanguageSettingsUI : MonoBehaviour, ISettingsOptionRow
{
    [SerializeField] Button japaneseButton;
    [SerializeField] Button englishButton;
    Button portugueseButton;

    // 設定画面の色はタブ（金）に合わせる。ここだけ青だと、選ばれている物が別の系統に見える。
    [SerializeField] Color selectedModeColor = new Color(0.96f, 0.78f, 0.28f, 1f);
    [SerializeField] Color unselectedModeColor = new Color(0.21f, 0.27f, 0.34f, 1f);
    [SerializeField] Color unselectedHoverColor = new Color(0.28f, 0.35f, 0.43f, 1f);
    [SerializeField] Color selectedLabelColor = new Color(0.07f, 0.09f, 0.12f, 1f);
    [SerializeField] Color unselectedLabelColor = new Color(0.78f, 0.80f, 0.84f, 1f);

    void Awake()
    {
        ResolveReferencesIfNeeded();
        WireClickListeners();
        ApplyButtonLabels();
    }

    void OnEnable()
    {
        ResolveReferencesIfNeeded();
        GameSettings.LanguageChanged += OnLanguageChanged;
        RefreshButtonVisuals();
        ApplyButtonLabels();
    }

    void OnDisable()
    {
        GameSettings.LanguageChanged -= OnLanguageChanged;
    }

    /// <summary>
    /// 言語が変わったら、ラベルの文字だけでなく選択色も塗り直す。
    /// ここで RefreshButtonVisuals を呼んでいなかったため、
    /// 切り替えても日本語ボタンが選択色のまま残っていた。
    /// </summary>
    void OnLanguageChanged(GameLanguage _)
    {
        ApplyButtonLabels();
        RefreshButtonVisuals();
    }

    public void Configure(Button japanese, Button english)
    {
        japaneseButton = japanese;
        englishButton = english;
        EnsureWired();
    }

    /// <summary>設定パネル表示時に Prefab の OnClick 未設定対策。</summary>
    public void EnsureWired()
    {
        ResolveReferencesIfNeeded();
        WireClickListeners();
        ApplyButtonLabels();
        RefreshButtonVisuals();
    }

    public void OnClickJapanese() => GameSettings.SetLanguage(GameLanguage.Japanese);

    public void OnClickEnglish() => GameSettings.SetLanguage(GameLanguage.English);

    public void OnClickPortuguese() => GameSettings.SetLanguage(GameLanguage.Portuguese);

    // ── パッドの左右（SettingsRowNav から） ────────────────
    public int OptionCount => portugueseButton != null ? 3 : 2;

    public int ActiveOptionIndex => GameSettings.CurrentLanguage == GameLanguage.Portuguese ? 2 : GameSettings.CurrentLanguage == GameLanguage.English ? 1 : 0;

    public void SelectOption(int index)
    {
        if (index == 2 && portugueseButton != null)
            OnClickPortuguese();
        else if (index == 1)
            OnClickEnglish();
        else
            OnClickJapanese();
    }

    void ApplyButtonLabels()
    {
        SetButtonLabel(japaneseButton, GameStrings.Get("settings.language.ja"));
        SetButtonLabel(englishButton, GameStrings.Get("settings.language.en"));
        SetButtonLabel(portugueseButton, GameStrings.Get("settings.language.pt"));
    }

    static void SetButtonLabel(Button button, string text)
    {
        if (button == null)
            return;

        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            label.text = text;
    }

    void ResolveReferencesIfNeeded()
    {
        if (japaneseButton != null && englishButton != null)
        {
            EnsurePortugueseButton();
            return;
        }

        Transform row = transform;
        if (row.name != "SettingRow_Language")
        {
            Transform found = FindDeepChild(transform, "SettingRow_Language");
            if (found != null)
                row = found;
        }

        if (japaneseButton == null)
            japaneseButton = FindButton(row, "JapaneseButton") ?? FindButton(row, "Button");
        if (englishButton == null)
            englishButton = FindButton(row, "EnglishButton") ?? FindButton(row, "Button (1)");
        EnsurePortugueseButton();
    }

    /// <summary>
    /// 英語のボタンを写してポルトガル語のボタンを作る（プレハブは触らない）。
    /// 並べ方は日本語→英語の間隔をそのまま右へもう 1 つ。レイアウトグループがあればそれに任せる。
    /// </summary>
    void EnsurePortugueseButton()
    {
        if (portugueseButton != null || englishButton == null)
            return;
        Transform parent = englishButton.transform.parent;
        Transform existing = parent != null ? parent.Find("PortugueseButton") : null;
        if (existing != null)
        {
            portugueseButton = existing.GetComponent<Button>();
            if (portugueseButton != null)
                return;
        }
        Button clone = Instantiate(englishButton, parent);
        clone.name = "PortugueseButton";
        // 写した字に「English」の鍵（LocalizedText）が付いたままで、ポルトガル語のボタンに English と出ていた（11-14 写真）
        foreach (var loc in clone.GetComponentsInChildren<LocalizedText>(true))
            Destroy(loc);
        clone.onClick = new Button.ButtonClickedEvent();
        clone.transform.SetSiblingIndex(englishButton.transform.GetSiblingIndex() + 1);
        var en = englishButton.transform as RectTransform;
        var ja = japaneseButton != null ? japaneseButton.transform as RectTransform : null;
        var pt = clone.transform as RectTransform;
        bool laidOut = parent != null && parent.GetComponent<LayoutGroup>() != null;
        if (!laidOut && en != null && pt != null)
        {
            Vector2 step = ja != null ? en.anchoredPosition - ja.anchoredPosition : new Vector2(en.rect.width + 12f, 0f);
            if (step.sqrMagnitude < 1f)
                step = new Vector2(en.rect.width + 12f, 0f);
            pt.anchoredPosition = en.anchoredPosition + step;
        }
        portugueseButton = clone;
    }

    static Button FindButton(Transform parent, string objectName)
    {
        Transform t = FindDeepChild(parent, objectName);
        return t != null ? t.GetComponent<Button>() : null;
    }

    static Transform FindDeepChild(Transform parent, string objectName)
    {
        if (parent == null || string.IsNullOrEmpty(objectName))
            return null;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == objectName)
                return child;

            Transform nested = FindDeepChild(child, objectName);
            if (nested != null)
                return nested;
        }

        return null;
    }

    void WireClickListeners()
    {
        if (japaneseButton != null)
        {
            japaneseButton.onClick.RemoveListener(OnClickJapanese);
            japaneseButton.onClick.AddListener(OnClickJapanese);
        }

        if (englishButton != null)
        {
            englishButton.onClick.RemoveListener(OnClickEnglish);
            englishButton.onClick.AddListener(OnClickEnglish);
        }

        if (portugueseButton != null)
        {
            portugueseButton.onClick.RemoveListener(OnClickPortuguese);
            portugueseButton.onClick.AddListener(OnClickPortuguese);
        }
    }

    void RefreshButtonVisuals()
    {
        ClearSelectionOnOurButtons();

        GameLanguage language = GameSettings.CurrentLanguage;
        ApplySelectableVisual(japaneseButton, language == GameLanguage.Japanese);
        ApplySelectableVisual(englishButton, language == GameLanguage.English);
        ApplySelectableVisual(portugueseButton, language == GameLanguage.Portuguese);
    }

    void ClearSelectionOnOurButtons()
    {
        // パッドの選択式ではここで選択を落とすと、**行の焦点ごと消えて入力が死ぬ。**
        // 選択を消したいのはキーマウで押した直後の押しっぱなし見た目だけ。
        if (UiInputMode.IsSelectionMode)
            return;

        EventSystem es = EventSystem.current;
        if (es == null)
            return;

        GameObject sel = es.currentSelectedGameObject;
        if (sel == null)
            return;

        if (japaneseButton != null && sel == japaneseButton.gameObject)
            es.SetSelectedGameObject(null);
        else if (englishButton != null && sel == englishButton.gameObject)
            es.SetSelectedGameObject(null);
        else if (portugueseButton != null && sel == portugueseButton.gameObject)
            es.SetSelectedGameObject(null);
    }

    void ApplySelectableVisual(Button button, bool isSelectedMode)
    {
        if (button == null)
            return;

        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        Color bg = isSelectedMode ? selectedModeColor : unselectedModeColor;
        if (button.targetGraphic is Image image)
            image.color = bg;

        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            label.color = isSelectedMode ? selectedLabelColor : unselectedLabelColor;
    }
}
