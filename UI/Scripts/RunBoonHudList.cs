using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ラン中の恵みを画面右（ミニマップの下）に小さく並べる HUD（2026-11-18）。プレハブ不要で実行時に Canvas を作る。
/// 持っている恵みが 1 つ以上・ダンジョン内・RunBoons.Enabled のときだけ出す。メニュー／演出中は隠す。
/// </summary>
public sealed class RunBoonHudList : MonoBehaviour
{
    const int SortOrder = 40;            // 通常 HUD 並み（選ぶ画面 960 より下）
    const float FontSize = 19f;
    const float LineHeight = 28f;
    const float PadX = 14f, PadY = 8f;
    const float PanelWidth = 300f;
    const float MarginRight = 24f, MarginTop = 340f;   // ミニマップ（右上 300x300）の下
    const float RefreshSeconds = 1f;     // 言語変更通知が無い場合の保険

    static RunBoonHudList s_instance;

    Canvas _canvas;
    RectTransform _panel;
    TextMeshProUGUI _text;
    int _count;
    float _refreshTimer;
    bool _dirty = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        var go = new GameObject("__RunBoonHudList");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<RunBoonHudList>();
    }

    void OnEnable()
    {
        // static イベントは -= してから += で二重登録を避ける
        RunBoons.Changed -= MarkDirty;
        RunBoons.Changed += MarkDirty;
        RunGoal.Changed -= MarkDirty;
        RunGoal.Changed += MarkDirty;
        GameSettings.LanguageChanged -= OnLanguageChanged;
        GameSettings.LanguageChanged += OnLanguageChanged;
        _dirty = true;
    }

    void OnDisable()
    {
        RunBoons.Changed -= MarkDirty;
        RunGoal.Changed -= MarkDirty;
        GameSettings.LanguageChanged -= OnLanguageChanged;
    }

    void OnDestroy()
    {
        if (s_instance == this) s_instance = null;
    }

    void MarkDirty() { _dirty = true; }
    void OnLanguageChanged(GameLanguage _) { _dirty = true; }

    void Update()
    {
        if (_dirty)
        {
            _dirty = false;
            Rebuild();
        }

        bool show = _count > 0
                    && RunBoons.Enabled
                    && RunGoal.Depth >= 0
                    && UiPanelStack.IsEmpty
                    && !PlayerInputModeState.IsCinematicBlockActive;
        if (_canvas != null && _canvas.enabled != show) _canvas.enabled = show;
    }

    void Rebuild()
    {
        var sb = new StringBuilder();
        int n = 0;
        for (int i = 0; i < RunBoons.Count; i++)
        {
            var id = (RunBoonId)i;
            int st = RunBoons.Stacks(id);
            if (st <= 0) continue;
            if (n > 0) sb.Append('\n');
            sb.Append(RunBoons.NameOf(id));
            if (st > 1) sb.Append(" ×").Append(st);
            n++;
        }
        _count = n;

        if (n == 0)
        {
            if (_canvas != null) _canvas.enabled = false;
            return;
        }

        if (_canvas == null) Build();
        _text.text = sb.ToString();
        _panel.sizeDelta = new Vector2(PanelWidth, n * LineHeight + PadY * 2f);
    }

    void Build()
    {
        _canvas = SpellEaterUiKit.OverlayCanvas("RunBoonHudCanvas", SortOrder);
        _canvas.transform.SetParent(transform, false);

        Image bg = SpellEaterUiKit.Img("Panel", _canvas.transform, new Color(0.05f, 0.04f, 0.03f, 0.35f));
        _panel = bg.rectTransform;
        _panel.anchorMin = _panel.anchorMax = new Vector2(1f, 1f);
        _panel.pivot = new Vector2(1f, 1f);
        _panel.anchoredPosition = new Vector2(-MarginRight, -MarginTop);

        _text = SpellEaterUiKit.Text("List", _panel, "", FontSize, UiTheme.TextStrong, TextAlignmentOptions.TopRight);
        _text.lineSpacing = 0f;
        _text.overflowMode = TextOverflowModes.Overflow;
        RectTransform rt = _text.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(PadX, PadY); rt.offsetMax = new Vector2(-PadX, -PadY);
    }
}
