using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 「新しく手に入れた」の通知（2026-10-16）。
///
/// ・新しい魔法を覚えた／武器・アイテムを拾ったら、バックパックの HUD（左下）の右上に赤い丸と数字を出す。数はたまる
/// ・バックパックを開いて、そのタブ（持ち物／スキル）を見たら、そのぶんが消える
/// ・バックパックの中では、まだ見ていない方のタブの名前の横にも小さく数を出す
/// </summary>
public class BackpackNewBadge : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_newSkills = 0;
        s_newItems = 0;
        s_subscribed = false;
        s_seen = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (!s_subscribed)
        {
            WorldDroppedItem.ItemPickedUpWithRoll += (id, count, rarity, roll) => AddItemIfNew(id);
            SpellEaterTree.PointGained += () => s_bump = true;   // 枝のポイントが増えた瞬間も丸を弾ませる（数は UnusedPoints で足す）
            s_subscribed = true;
        }
        var go = new GameObject("[BackpackNewBadge]");
        DontDestroyOnLoad(go);
        // DontSave を付けると、エディタで再生を止めても消えずに残り続ける。付けない。
        go.AddComponent<BackpackNewBadge>();
    }

    static int s_newSkills;
    static int s_newItems;
    static bool s_subscribed;

    public static int NewSkills => s_newSkills;
    public static int NewItems => s_newItems;
    public static int Total => s_newSkills + s_newItems;

    /// <summary>使っていない枝のポイント（2026-11-18）。使い切るまでずっと赤い数字に足して出す（見て消える物ではない）。</summary>
    public static int UnusedPoints => SpellEaterTree.Points;

    /// <summary>新しい魔法を覚えた（ホイールに入った・控えに入った）。</summary>
    public static void AddSkill(int n = 1) { s_newSkills += n; s_bump = true; }

    /// <summary>武器・アイテムを手に入れた。</summary>
    public static void AddItem(int n = 1) { s_newItems += n; s_bump = true; }

    // ---- 初めて手に入れた種類だけ数える（14:53）。一度手に入れた種類は PlayerPrefs に覚えておく ----
    const string SeenPrefsKey = "DIMAZE.BackpackNewBadge.SeenItems";
    static System.Collections.Generic.HashSet<string> s_seen;

    static System.Collections.Generic.HashSet<string> Seen
    {
        get
        {
            if (s_seen != null)
                return s_seen;
            s_seen = new System.Collections.Generic.HashSet<string>();
            string raw = PlayerPrefs.GetString(SeenPrefsKey, "");
            if (!string.IsNullOrEmpty(raw))
                foreach (string id in raw.Split('|'))
                    if (!string.IsNullOrEmpty(id))
                        s_seen.Add(id);
            return s_seen;
        }
    }

    /// <summary>武器・アイテムを手に入れた（拾った・店で買った）。初めての種類のときだけ +1。</summary>
    public static void AddItemIfNew(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !Seen.Add(itemId))
            return;
        PlayerPrefs.SetString(SeenPrefsKey, string.Join("|", Seen));
        PlayerPrefs.Save();
        AddItem(1);
    }

    static bool s_bump;

    /// <summary>
    /// 「はじめから」「スロット削除」用。初めて手に入れた種類の記録（PlayerPrefs）と赤い丸の数を空に戻す。
    /// 丸の表示は毎フレーム数から作り直されるので、数を 0 にすれば消える。
    /// </summary>
    public static void ResetAllForNewGame()
    {
        s_newSkills = 0;
        s_newItems = 0;
        s_bump = false;
        s_seen = null;   // 次に触るとき PlayerPrefs（消した後）から空で読み直す
        try
        {
            PlayerPrefs.DeleteKey(SeenPrefsKey);
            PlayerPrefs.Save();
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[BackpackNewBadge] 初回取得の記録を消せなかった: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- 表示
    RectTransform _hudBadge;
    TMP_Text _hudLabel;
    RectTransform _itemsTabBadge, _skillsTabBadge, _eaterTabBadge;
    TMP_Text _itemsTabLabel, _skillsTabLabel, _eaterTabLabel;
    GameObject _backpackPanel, _itemsPanel, _skillsPanel;
    float _nextFind;
    float _punch;
    float _itemsSeenFor, _skillsSeenFor;
    int _shownTotal = -1;

    static Sprite s_circle;

    void Awake()
    {
        SceneManager.sceneLoaded += (s, m) => _nextFind = 0f;
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        EnsureBuilt();

        // ---- 開いて見たら消す（0.3 秒見たら） ----
        bool open = _backpackPanel != null && _backpackPanel.activeInHierarchy;
        bool itemsShown = open && _itemsPanel != null && _itemsPanel.activeInHierarchy;
        // スペルイーターのタブも skillPanel を使うので、スキル（図鑑）を本当に見ている時だけ「見た」にする
        bool skillsShown = open && _skillsPanel != null && _skillsPanel.activeInHierarchy && ItemBoxUI.IsSkillTabShowing;
        _itemsSeenFor = itemsShown ? _itemsSeenFor + dt : 0f;
        _skillsSeenFor = skillsShown ? _skillsSeenFor + dt : 0f;
        if (_itemsSeenFor > 0.3f) s_newItems = 0;
        if (_skillsSeenFor > 0.3f) s_newSkills = 0;

        // ---- HUD の丸 ----
        if (s_bump)
        {
            s_bump = false;
            _punch = 1f;
        }
        _punch = Mathf.MoveTowards(_punch, 0f, dt * 2.6f);
        int total = Total + UnusedPoints;
        if (_hudBadge != null)
        {
            bool show = total > 0;
            if (_hudBadge.gameObject.activeSelf != show)
                _hudBadge.gameObject.SetActive(show);
            if (show)
            {
                if (total != _shownTotal)
                    _hudLabel.text = total > 99 ? "99+" : total.ToString();
                float e = _punch * _punch * (3f - 2f * _punch);
                float idle = 1f + 0.05f * Mathf.Sin(Time.unscaledTime * 4f);
                _hudBadge.localScale = Vector3.one * (idle + 0.45f * e);
            }
        }
        _shownTotal = total;

        // ---- タブの横の小さな丸（開いている間・まだ見ていない方だけ） ----
        UpdateTab(_itemsTabBadge, _itemsTabLabel, open && !itemsShown ? s_newItems : 0);
        UpdateTab(_skillsTabBadge, _skillsTabLabel, open && !skillsShown ? s_newSkills : 0);
        // スペルイーターのタブ: 使っていないポイント。使うまで消えない（そのタブを見ている間だけ、中にポイントの表示があるので消す）
        EnsureEaterTabBadge();
        UpdateTab(_eaterTabBadge, _eaterTabLabel, open && !ItemBoxUI.IsEaterTabShowing ? UnusedPoints : 0);
    }

    /// <summary>スペルイーターのタブのボタンは実行時に作られるので、出来てから丸を付ける（壊れて作り直されたら付け直す）。</summary>
    void EnsureEaterTabBadge()
    {
        RectTransform btn = ItemBoxUI.EaterTabButtonRectForTutorial;   // 出ていない間は null
        if (btn == null)
            return;
        if (_eaterTabBadge != null && _eaterTabBadge.transform.IsChildOf(btn))
            return;
        TMP_Text anchor = null;
        foreach (TMP_Text t in btn.GetComponentsInChildren<TMP_Text>(true))
            if (t.name != "Count" && t.transform.parent == btn) { anchor = t; break; }
        if (anchor == null)
            return;
        _eaterTabBadge = MakeTabBadge(anchor, out _eaterTabLabel);
    }

    static void UpdateTab(RectTransform badge, TMP_Text label, int n)
    {
        if (badge == null)
            return;
        bool show = n > 0;
        if (badge.gameObject.activeSelf != show)
            badge.gameObject.SetActive(show);
        if (show)
            label.text = n > 99 ? "99+" : n.ToString();
    }

    void EnsureBuilt()
    {
        if (_hudBadge != null && _backpackPanel != null)
            return;
        if (Time.unscaledTime < _nextFind)
            return;
        _nextFind = Time.unscaledTime + 0.5f;

        if (_hudBadge == null)
        {
            BackpackCapacityRingUI ring = BackpackCapacityRingUI.Instance != null
                ? BackpackCapacityRingUI.Instance
                : FindFirstObjectByType<BackpackCapacityRingUI>();
            if (ring != null)
            {
                _hudBadge = MakeBadge(ring.transform, 52f, 32f, out _hudLabel);
                _hudBadge.anchorMin = _hudBadge.anchorMax = new Vector2(1f, 1f);
                _hudBadge.anchoredPosition = new Vector2(-14f, -14f);
                _hudBadge.gameObject.SetActive(false);
            }
        }

        if (_backpackPanel == null)
        {
            BackpackTabHeaderUI header = FindFirstObjectByType<BackpackTabHeaderUI>(FindObjectsInactive.Include);
            if (header != null)
            {
                Transform panel = header.transform.parent;
                _backpackPanel = panel != null ? panel.gameObject : null;
                Transform items = panel != null ? panel.Find("ItemBoxPanel") : null;
                Transform skills = panel != null ? panel.Find("SkillPanel") : null;
                _itemsPanel = items != null ? items.gameObject : null;
                _skillsPanel = skills != null ? skills.gameObject : null;
                if (header.itemsLabel != null)
                    _itemsTabBadge = MakeTabBadge(header.itemsLabel, out _itemsTabLabel);
                if (header.skillsLabel != null)
                    _skillsTabBadge = MakeTabBadge(header.skillsLabel, out _skillsTabLabel);
            }
        }
    }

    static RectTransform MakeTabBadge(TMP_Text tabLabel, out TMP_Text label)
    {
        // タブの枠の右上の角に置く（イメージ画像どおり・14:47）。
        // 枠 = ラベルの親で Image を持つもの。見つからなければラベルの枠の右上。
        RectTransform frame = null;
        for (Transform p = tabLabel.transform.parent; p != null && frame == null; p = p.parent)
        {
            if (p.GetComponent<Image>() != null && p.GetComponent<BackpackTabHeaderUI>() == null)
                frame = p as RectTransform;
            if (p.GetComponent<BackpackTabHeaderUI>() != null)
                break;
        }
        RectTransform host = frame != null ? frame : tabLabel.rectTransform;
        RectTransform b = MakeBadge(host, 40f, 26f, out label);
        b.anchorMin = b.anchorMax = new Vector2(1f, 1f);
        b.pivot = new Vector2(0.5f, 0.5f);
        b.anchoredPosition = frame != null ? new Vector2(-2f, -2f) : new Vector2(18f, 4f);
        b.SetAsLastSibling();
        b.gameObject.SetActive(false);
        return b;
    }

    internal static RectTransform MakeBadge(Transform parent, float size, float fontSize, out TMP_Text label)
    {
        var go = new GameObject("NewBadge", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = new Vector2(size, size);

        // 外の真鍮の縁 → 赤い丸 → 数字
        Image rim = NewImage("Rim", rt, Circle(), size + 6f);
        rim.color = UiTheme.BrassLight;
        Image body = NewImage("Body", rt, Circle(), size);
        body.color = new Color(0.86f, 0.16f, 0.16f, 1f);
        // 丸の中は赤一色（明るい部分を重ねると、そこが削れて見えた・14:47）

        var lgo = new GameObject("Count", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        lgo.transform.SetParent(rt, false);
        var t = lgo.GetComponent<TextMeshProUGUI>();
        if (UiTheme.FontNumeric != null) t.font = UiTheme.FontNumeric;
        t.fontSize = fontSize;
        t.fontStyle = FontStyles.Bold;
        t.alignment = TextAlignmentOptions.Center;
        t.color = Color.white;
        t.raycastTarget = false;
        t.enableWordWrapping = false;
        t.outlineWidth = 0.12f;
        t.outlineColor = new Color32(110, 0, 0, 255);
        var trt = t.rectTransform;
        trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0.5f);
        trt.sizeDelta = new Vector2(size * 1.6f, size);
        trt.anchoredPosition = new Vector2(0f, size * 0.03f);
        label = t;
        return rt;
    }

    static Image NewImage(string name, Transform parent, Sprite sprite, float size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(size, size);
        return img;
    }

    static Sprite Circle()
    {
        if (s_circle != null)
            return s_circle;
        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[n * n];
        float h = n * 0.5f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt((x + 0.5f - h) * (x + 0.5f - h) + (y + 0.5f - h) * (y + 0.5f - h));
                float a = Mathf.Clamp01(h - 1f - d);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s_circle = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        return s_circle;
    }
}
