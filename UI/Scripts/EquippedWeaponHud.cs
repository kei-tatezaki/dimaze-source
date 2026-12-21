using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 今の装備が目に入るように（2026-11-14 本人「今使ってる武器とかのアイコンが目に入らなくて今装備してたのかわからなくなる」→ 案 A＋B）。
///
/// <list type="bullet">
/// <item><b>A</b>: 体力バーの右に、今の武器の絵（金の枠）。武器を持っていない時は「素手」</item>
/// <item><b>B</b>: 拾った・持ち替えた・素手になった時だけ、照準の下に絵と名前を 2 秒大きく出して消える</item>
/// </list>
/// 置き場所は Main Canvas の PlayerPanel の体力バー（HpSlider）に付ける。実行時に自分で探して組み立てる（シーンは触らない）。
/// 案の図: Artifact「枝分かれの枝と装備の見せ方」
/// </summary>
[DisallowMultipleComponent]
public sealed class EquippedWeaponHud : MonoBehaviour
{
    public static bool Enabled = true;
    public static float ToastSeconds = 2f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindAnyObjectByType<EquippedWeaponHud>() != null) return;
        var go = new GameObject("EquippedWeaponHud");
        DontDestroyOnLoad(go);
        go.AddComponent<EquippedWeaponHud>();
    }

    RectTransform _hp;           // 体力バー
    RectTransform _badge, _toast;
    Image _badgeIcon, _toastIcon;
    TextMeshProUGUI _badgeText, _toastText;
    CanvasGroup _toastGroup;
    SimpleSwordAttack _atk;
    ItemData _shown;
    bool _hasShown;
    float _toastAt = -99f, _nextFind;
    GameLanguage _shownLang;

    void Update()
    {
        if (!Enabled) { SetVisible(false); return; }
        if ((_hp == null || _atk == null) && Time.unscaledTime >= _nextFind)
        {
            _nextFind = Time.unscaledTime + 1f;
            Find();
        }
        if (_hp == null || _atk == null) { SetVisible(false); return; }
        bool active = _hp.gameObject.activeInHierarchy;
        if (_badge != null) _badge.gameObject.SetActive(active);
        if (!active) { if (_toast != null) _toast.gameObject.SetActive(false); return; }

        ItemData w = _atk.EquippedWeaponData;
        if (!_hasShown || w != _shown)
        {
            bool first = !_hasShown;
            _shown = w; _hasShown = true;
            Apply(w);
            _shownLang = GameSettings.CurrentLanguage;
            if (!first) _toastAt = Time.unscaledTime;   // 最初に見つけた時は出さない（ゲームを始めた瞬間に出ないように）
        }
        else if (_shownLang != GameSettings.CurrentLanguage) { _shownLang = GameSettings.CurrentLanguage; Apply(w); }   // 言語を替えたら「素手」の字だけ直す（トーストは出さない）
        TickToast();
    }

    void Find()
    {
        var player = GameObject.FindWithTag("Player");
        _atk = player != null ? player.GetComponentInChildren<SimpleSwordAttack>() : null;
        if (_hp == null)
        {
            foreach (var s in FindObjectsByType<Slider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (s.name == "HpSlider" && s.transform.parent != null && s.transform.parent.name == "PlayerPanel") { _hp = (RectTransform)s.transform; break; }
            if (_hp != null) Build();
        }
    }

    void Build()
    {
        var canvas = _hp.GetComponentInParent<Canvas>();
        if (canvas == null) return;
        canvas = canvas.rootCanvas;
        TMP_FontAsset font = null;
        var anyText = canvas.GetComponentInChildren<TextMeshProUGUI>(true);
        if (anyText != null) font = anyText.font;

        // A: 体力バーの右
        _badge = NewRect("EquippedWeaponBadge", _hp);
        _badge.anchorMin = _badge.anchorMax = new Vector2(1f, 0.5f); _badge.pivot = new Vector2(0f, 0.5f);
        _badge.anchoredPosition = new Vector2(20f, -14f); _badge.sizeDelta = new Vector2(64f, 64f);
        var bg = _badge.gameObject.AddComponent<Image>(); bg.color = new Color(0.1f, 0.08f, 0.06f, 0.88f); bg.raycastTarget = false;
        var bo = _badge.gameObject.AddComponent<Outline>(); bo.effectColor = new Color(0.95f, 0.76f, 0.3f, 0.95f); bo.effectDistance = new Vector2(2f, 2f);
        _badgeIcon = NewRect("Icon", _badge).gameObject.AddComponent<Image>();
        Stretch(_badgeIcon.rectTransform, 6f); _badgeIcon.preserveAspect = true; _badgeIcon.raycastTarget = false;
        _badgeText = NewRect("Text", _badge).gameObject.AddComponent<TextMeshProUGUI>();
        Stretch(_badgeText.rectTransform, 2f);
        if (font != null) _badgeText.font = font;
        _badgeText.alignment = TextAlignmentOptions.Center; _badgeText.fontSize = 17f; _badgeText.fontStyle = FontStyles.Bold;
        _badgeText.color = new Color(1f, 0.93f, 0.75f, 1f); _badgeText.raycastTarget = false;

        // B: 照準の下（画面の真ん中から少し下）
        _toast = NewRect("EquippedWeaponToast", canvas.transform);
        _toast.anchorMin = _toast.anchorMax = new Vector2(0.5f, 0.5f); _toast.pivot = new Vector2(0.5f, 0.5f);
        _toast.anchoredPosition = new Vector2(0f, -110f); _toast.sizeDelta = new Vector2(360f, 64f);
        var tbg = _toast.gameObject.AddComponent<Image>(); tbg.color = new Color(0.1f, 0.08f, 0.06f, 0.9f); tbg.raycastTarget = false;
        var to = _toast.gameObject.AddComponent<Outline>(); to.effectColor = new Color(0.95f, 0.76f, 0.3f, 1f); to.effectDistance = new Vector2(2f, 2f);
        _toastGroup = _toast.gameObject.AddComponent<CanvasGroup>(); _toastGroup.blocksRaycasts = false; _toastGroup.interactable = false;
        _toastIcon = NewRect("Icon", _toast).gameObject.AddComponent<Image>();
        var ti = _toastIcon.rectTransform; ti.anchorMin = ti.anchorMax = new Vector2(0f, 0.5f); ti.pivot = new Vector2(0f, 0.5f);
        ti.anchoredPosition = new Vector2(10f, 0f); ti.sizeDelta = new Vector2(52f, 52f); _toastIcon.preserveAspect = true; _toastIcon.raycastTarget = false;
        _toastText = NewRect("Text", _toast).gameObject.AddComponent<TextMeshProUGUI>();
        var tt = _toastText.rectTransform; tt.anchorMin = Vector2.zero; tt.anchorMax = Vector2.one; tt.offsetMin = new Vector2(72f, 4f); tt.offsetMax = new Vector2(-12f, -4f);
        if (font != null) _toastText.font = font;
        _toastText.alignment = TextAlignmentOptions.MidlineLeft; _toastText.fontSize = 26f; _toastText.fontStyle = FontStyles.Bold;
        _toastText.enableAutoSizing = true; _toastText.fontSizeMin = 16f; _toastText.fontSizeMax = 26f;
        _toastText.color = new Color(1f, 0.85f, 0.45f, 1f); _toastText.raycastTarget = false;
        _toast.gameObject.SetActive(false);
        _hasShown = false;
    }

    void Apply(ItemData w)
    {
        if (_badge == null) return;
        Sprite icon = w != null ? w.icon : null;
        // 素手は拳の絵（2026-11-16）。前は枠の中に「Fists」の字だけで、作りかけの枠に見えた
        if (w == null)
        {
            if (s_bareHands == null) s_bareHands = Resources.Load<Sprite>("WeaponHud/BareHands_Icon");
            icon = s_bareHands;
        }
        string name = w != null ? w.ResolveDisplayName() : GameStrings.T("素手", "Bare hands", "Mãos nuas");
        _badgeIcon.sprite = icon; _badgeIcon.enabled = icon != null;
        _badgeText.text = icon != null ? "" : (w != null ? Short(name) : GameStrings.T("素手", "Fists", "Punhos"));
        _toastIcon.sprite = icon; _toastIcon.enabled = icon != null;
        _toastText.text = (w != null ? GameStrings.T("装備: ", "Equipped: ", "Equipado: ") : "") + name;
    }

    static Sprite s_bareHands;

    static string Short(string s) { int max = GameStrings.IsLatin ? 6 : 4; return string.IsNullOrEmpty(s) ? "" : (s.Length > max ? s.Substring(0, max) : s); }   // ラテン文字は 4 字だと「Punho(s)」で切れた

    void TickToast()
    {
        if (_toast == null) return;
        float t = Time.unscaledTime - _toastAt;
        bool on = t >= 0f && t < ToastSeconds;
        _toast.gameObject.SetActive(on);
        if (!on) return;
        float a = t < 0.15f ? t / 0.15f : t > ToastSeconds - 0.4f ? (ToastSeconds - t) / 0.4f : 1f;
        _toastGroup.alpha = Mathf.Clamp01(a);
        float pop = t < 0.2f ? 1f + 0.15f * Mathf.Sin(t / 0.2f * Mathf.PI) : 1f;
        _toast.localScale = Vector3.one * pop;
        if (_badge != null) _badge.localScale = Vector3.one * pop;
    }

    void SetVisible(bool v)
    {
        if (_badge != null) _badge.gameObject.SetActive(v);
        if (_toast != null && !v) _toast.gameObject.SetActive(false);
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform rt, float pad)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(pad, pad); rt.offsetMax = new Vector2(-pad, -pad);
    }
}
