using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スペルイーターの成長の HUD（2026-11-12 設計 §4）。右下のスペルイーターの丸（PlayerDimDecoyCooldownHud）に重ねる。
/// ・丸の上に、つぼみの印を最大 4 つ（持っている数だけ点く・中の魔法の色。空のつぼみは薄い）
/// ・丸の周りの細い輪 = 養分の溜まり具合（緑）。溜まりきるとパッと光る
/// ・上限で止まっている: 輪が灰色・小さく「肥料」
/// ・外した・引きちぎられた: 丸がしおれる（縮んで暗く）→ クールタイムが明けるとパッと戻る／食べた: 丸が一瞬ふくらむ
/// </summary>
public sealed class SpellEaterGrowthHud : MonoBehaviour
{
    static SpellEaterGrowthHud s_instance;
    PlayerDimDecoyCooldownHud _hud;
    RectTransform _root, _icon;
    Image _ring, _ringTrack;
    readonly Image[] _buds = new Image[4];
    float _puffUntil = -1f, _flashUntil = -1f, _wiltStart = -1f;
    Vector3 _iconBaseScale = Vector3.one;
    Color _iconBaseColor = Color.white;
    Image _iconImage;
    PlayerDrainHoleSkill _hole;
    TextMeshProUGUI _gain;
    float _gainBaseY, _gainAt = -1f, _ringShown = -1f;
    int _gainAmount;
    float _nextHoleFind;
    float _nextHudFind;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        var go = new GameObject("__SpellEaterGrowthHud");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SpellEaterGrowthHud>();
        SpellEaterGrowth.BudGrown += () =>
        {
            if (s_instance == null) return;
            s_instance._flashUntil = Time.unscaledTime + 0.5f;            // レベルアップの演出（11-13 夜）: 丸から光の粒がはじけ、白い輪が広がる・チャイム
            SpellEaterLevelUpFx.PlayLevelUp();
            if (s_instance._root != null && s_instance._root.gameObject.activeInHierarchy)
                SpellEaterLevelUpFx.Burst(s_instance._root, new Color(0.55f, 1f, 0.55f, 1f), 20, Mathf.Max(80f, s_instance._root.rect.width * 0.9f), 0.9f);
        };
        PlayerDrainHoleSkill.AteAndReady += () => { if (s_instance != null) { s_instance._puffUntil = Time.unscaledTime + 0.22f; s_instance._wiltStart = -1f; } };
        PlayerDrainHoleSkill.MissedOrTorn += () => { if (s_instance != null) s_instance._wiltStart = Time.unscaledTime; };
        SpellEaterGrowth.NutrientGained += n =>
        {
            if (s_instance == null) return;
            // 0.6 秒以内に続けて入ったら足し合わせる（入れ替え UI の「養分」と、追い出した魔法の +1 が同時に来る）
            bool recent = s_instance._gainAt > 0f && Time.unscaledTime - s_instance._gainAt < 0.6f;
            s_instance._gainAmount = recent ? s_instance._gainAmount + n : n;
            s_instance._gainAt = Time.unscaledTime;
        };
    }

    void Update()
    {
        if (!SpellEaterMinimalRules.Enabled) { if (_root != null) _root.gameObject.SetActive(false); return; }
        if (_hud == null)
        {
            if (Time.unscaledTime < _nextHudFind) return;   // 見つからない間（タイトルなど）毎フレーム全部を探さない
            _nextHudFind = Time.unscaledTime + 0.5f;
            _hud = FindFirstObjectByType<PlayerDimDecoyCooldownHud>();
            if (_hud == null) return;
            Build();
        }
        if (_root == null) return;
        if (_hole == null && Time.unscaledTime >= _nextHoleFind) { _hole = FindFirstObjectByType<PlayerDrainHoleSkill>(); _nextHoleFind = Time.unscaledTime + 0.5f; }   // 毎フレーム探していた
        var hole = _hole;
        bool granted = hole != null && hole.IsGranted;
        _root.gameObject.SetActive(granted);
        if (!granted) return;

        var reg = PlayerSkillRegistry.FindPlayerInstance();
        int buds = SpellEaterGrowth.Buds;
        for (int i = 0; i < 4; i++)
        {
            bool has = i < buds;
            _buds[i].gameObject.SetActive(i < SpellEaterGrowth.BudCap || has);
            PlayerSkillDefinition s = has && reg != null ? reg.GetWheelSkillAt(i) : null;
            Color c = s != null ? SpellEaterUiKit.SpellColor(s) : new Color(0.75f, 0.6f, 0.95f, has ? 0.55f : 0.15f);
            _buds[i].color = c;
            _buds[i].rectTransform.localScale = Vector3.one * (has ? 1f : 0.7f);
        }
        bool cap = SpellEaterGrowth.AtCap;
        // 輪はじわっと満ちる（前は一瞬で変わって、増えたのが見えなかった）。育った瞬間は満タンで光ってから新しい段へ
        float target = SpellEaterGrowth.Maxed ? 1f : SpellEaterGrowth.Progress01;
        float dtu = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (_ringShown < 0f) _ringShown = target;
        if (Time.unscaledTime < _flashUntil) _ringShown = Mathf.MoveTowards(_ringShown, 1f, dtu * 4f);
        else if (target < _ringShown) _ringShown = target;
        else _ringShown = Mathf.MoveTowards(_ringShown, target, dtu * 2.2f);
        _ring.fillAmount = _ringShown;
        TickGain();
        Color green = new Color(0.45f, 0.95f, 0.45f, 0.95f);
        _ring.color = Time.unscaledTime < _flashUntil ? Color.white : cap ? new Color(0.55f, 0.55f, 0.55f, 0.9f) : green;   // 育った瞬間は上限に着いた時でも白く光る（灰色のまま光らなかった）
        // しおれる／ふくらむ（丸の絵）
        if (_icon != null)
        {
            float s = 1f; float dark = 0f;
            if (Time.unscaledTime < _puffUntil) s = 1f + 0.18f * Mathf.Sin((1f - (_puffUntil - Time.unscaledTime) / 0.22f) * Mathf.PI);
            else if (_wiltStart > 0f && hole.CooldownRemainingSeconds > 0.01f)
            {
                float k = 1f - Mathf.Clamp01(hole.CooldownRemainingSeconds / Mathf.Max(0.01f, hole.CooldownTotalSeconds));   // 0 = しおれた直後 → 1 = 生え直した
                s = Mathf.Lerp(0.78f, 1f, k * k);
                dark = Mathf.Lerp(0.55f, 0f, k);
            }
            else if (_wiltStart > 0f) { _wiltStart = -1f; _puffUntil = Time.unscaledTime + 0.22f; }   // 生え直した → パッと
            _icon.localScale = _iconBaseScale * s;
            if (_iconImage != null) _iconImage.color = Color.Lerp(_iconBaseColor, new Color(0.25f, 0.2f, 0.3f, _iconBaseColor.a), dark);
        }
    }

    void TickGain()
    {
        if (_gain == null) return;
        float age = _gainAt > 0f ? Time.unscaledTime - _gainAt : 99f;
        const float life = 1.1f;
        bool on = age < life;
        if (_gain.gameObject.activeSelf != on) _gain.gameObject.SetActive(on);
        if (!on) return;
        // 上限で止まって輪が満タンなら、入った養分は魔力に変わっている
        bool toMana = SpellEaterGrowth.Maxed || (SpellEaterGrowth.AtCap && SpellEaterGrowth.Progress01 >= 0.999f);
        _gain.text = toMana ? "+" + _gainAmount + "<size=70%> " + GameStrings.T("魔力", "mana", "mana") + "</size>" : "+" + _gainAmount;
        var baseCol = toMana ? new Color(0.55f, 0.8f, 1f, 1f) : new Color(0.55f, 1f, 0.55f, 1f);
        _gain.color = new Color(baseCol.r, baseCol.g, baseCol.b, _gain.color.a);
        float k = age / life;
        _gain.rectTransform.anchoredPosition = new Vector2(0f, _gainBaseY + 22f * (1f - (1f - k) * (1f - k)));
        float pop = age < 0.2f ? 1f + 0.35f * Mathf.Sin(age / 0.2f * Mathf.PI) : 1f;
        _gain.rectTransform.localScale = Vector3.one * pop;
        var c = _gain.color; c.a = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f; _gain.color = c;
    }

    void Build()
    {
        var hudRect = _hud.GetComponent<RectTransform>();
        var f = typeof(PlayerDimDecoyCooldownHud).GetField("iconImage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        _iconImage = f != null ? f.GetValue(_hud) as Image : null;
        _icon = _iconImage != null ? _iconImage.rectTransform : null;
        if (_icon != null) { _iconBaseScale = _icon.localScale; _iconBaseColor = _iconImage.color; }
        RectTransform basis = _icon != null ? _icon : hudRect;
        _root = SpellEaterUiKit.Rect("SpellEaterGrowth", basis.parent);
        _root.anchorMin = basis.anchorMin; _root.anchorMax = basis.anchorMax; _root.pivot = basis.pivot;
        _root.anchoredPosition = basis.anchoredPosition; _root.sizeDelta = basis.sizeDelta;
        _root.SetAsLastSibling();
        float size = Mathf.Max(basis.rect.width, basis.rect.height);
        if (size < 10f) size = 120f;
        _ringTrack = SpellEaterUiKit.Img("NutrientTrack", _root, new Color(0f, 0f, 0f, 0.45f), SpellEaterUiKit.Ring);
        _ringTrack.rectTransform.sizeDelta = new Vector2(size * 1.16f, size * 1.16f);
        _ring = SpellEaterUiKit.Img("Nutrient", _root, Color.green, SpellEaterUiKit.Ring);
        _ring.type = Image.Type.Filled; _ring.fillMethod = Image.FillMethod.Radial360; _ring.fillOrigin = (int)Image.Origin360.Top; _ring.fillClockwise = true;
        _ring.rectTransform.sizeDelta = new Vector2(size * 1.16f, size * 1.16f);
        for (int i = 0; i < 4; i++)
        {
            float ang = Mathf.Deg2Rad * (135f - i * 30f);   // 丸の左上から右上へ弧に並べる
            var b = SpellEaterUiKit.Img("Bud" + i, _root, Color.white, SpellEaterUiKit.Circle);
            b.rectTransform.sizeDelta = new Vector2(size * 0.17f, size * 0.17f);
            b.rectTransform.anchoredPosition = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * size * 0.68f;
            _buds[i] = b;
        }
        // 養分が入った瞬間の「+2」（2026-11-12 夜）。輪がじわっと満ちるのと合わせて、何がどれだけ入ったか分かるように
        _gain = SpellEaterUiKit.Text("Gain", _root, "", Mathf.Max(18f, size * 0.24f), new Color(0.55f, 1f, 0.55f, 1f));
        _gain.rectTransform.sizeDelta = new Vector2(size * 1.4f, size * 0.32f);
        _gainBaseY = size * 0.86f;
        _gain.gameObject.SetActive(false);
    }
}
