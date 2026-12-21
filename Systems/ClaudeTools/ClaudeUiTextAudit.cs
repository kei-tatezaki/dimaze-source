#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

/// <summary>
/// 確かめ用（エディタだけ・2026-11-15 夜）: 画面の文字を言語ごとに見回る。
///   ・日本語のまま残っている文字（英語・ポルトガル語の時）
///   ・枠からはみ出している文字（横・縦）／自動縮小が一番小さい大きさまで縮んだ文字
/// HUD・バッグ（魔法図鑑・スペルイーターの枝）・設定の全部のタブ・メニュー・ローディングのヒント全部を順に開いて調べる。
/// 使い方: Play 中に ClaudeUiTextAudit.Begin(1) → Busy が false になったら Result（Library/ClaudeUiTextAudit.txt にも書く）。
/// 言語: 0 日本語・1 英語・2 ポルトガル語。終わったら元の言語に戻す。
/// </summary>
public static class ClaudeUiTextAudit
{
    public static bool Busy;
    public static string Result = "";
    static Runner s_runner;
    sealed class Runner : MonoBehaviour { }

    static readonly Regex Cjk = new Regex("[぀-ヿ㐀-鿿！-｠]");
    static readonly HashSet<string> s_seen = new HashSet<string>();
    static StringBuilder s_sb;
    static int s_issues;

    public static string Begin(int lang)
    {
        if (Busy) return "busy";
        if (s_runner == null) { var go = new GameObject("[ClaudeUiTextAudit]"); Object.DontDestroyOnLoad(go); s_runner = go.AddComponent<Runner>(); }
        Busy = true;
        s_runner.StartCoroutine(Co((GameLanguage)lang));
        return "started";
    }

    static IEnumerator Co(GameLanguage lang)
    {
        GameLanguage before = GameSettings.CurrentLanguage;
        s_sb = new StringBuilder(); s_seen.Clear(); s_issues = 0;
        s_sb.AppendLine("[画面の文字の見回り] 言語 " + lang + "  画面 " + Screen.width + "x" + Screen.height);
        GameSettings.SetLanguage(lang);
        yield return Wait(0.6f);
        Scan("HUD");

        // バッグ → 魔法図鑑 → スペルイーターの枝
        var box = Object.FindFirstObjectByType<ItemBoxUI>(FindObjectsInactive.Include);
        if (box != null)
        {
            box.OpenInventory(); yield return Wait(0.5f); Scan("バッグ");
            box.ShowSkillTab(); yield return Wait(0.6f); Scan("魔法図鑑");
            box.ShowEaterTab(); yield return Wait(0.8f); Scan("スペルイーターの枝");   // 枝はタブで開く（コーデックスが IsEaterTabShowing を見て切り替える）
            box.ShowSkillTab(); yield return Wait(0.3f);
            box.CloseInventory(); yield return Wait(0.4f);
        }
        else s_sb.AppendLine("  （バッグが見つからない）");

        // メニュー → 設定の全部のタブ
        var menu = Object.FindFirstObjectByType<SystemMenuOverlay>(FindObjectsInactive.Include);
        if (menu != null)
        {
            typeof(SystemMenuOverlay).GetMethod("Open", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(menu, null);
            yield return Wait(0.5f); Scan("メニュー");
            menu.OnClickOpenSettings(); yield return Wait(0.6f);
            var sp = Object.FindFirstObjectByType<SettingsMenuPanel>();
            if (sp != null)
            {
                string[] names = { "一般", "キーとマウス", "コントローラー", "画面", "音" };
                System.Action[] tabs = { sp.ShowGeneralPanel, sp.ShowKeyMousePanel, sp.ShowControllerPanel, sp.ShowVideoPanel, sp.ShowAudioPanel };
                for (int i = 0; i < tabs.Length; i++)
                {
                    try { tabs[i](); } catch (System.Exception e) { s_sb.AppendLine("  タブ " + names[i] + " を開けない: " + e.Message); continue; }
                    yield return Wait(0.45f); Scan("設定・" + names[i]);
                }
                sp.gameObject.SetActive(false);
            }
            SystemMenuOverlay.CloseIfOpen();
            yield return Wait(0.4f);
        }

        // ローディングのヒント全部
        yield return ScanTips();

        GameSettings.SetLanguage(before);
        s_sb.Insert(0, "問題 " + s_issues + " 件\n");
        Result = s_sb.ToString();
        try { System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../Library/ClaudeUiTextAudit_" + lang + ".txt"), Result); } catch { }
        Busy = false;
    }

    static IEnumerator Wait(float s)
    {
        float t = Time.unscaledTime + s;
        while (Time.unscaledTime < t) yield return null;
    }

    static IEnumerator ScanTips()
    {
        var pres = Object.FindFirstObjectByType<LoadingTipPresenter>(FindObjectsInactive.Include);
        if (pres == null) { s_sb.AppendLine("== ローディングのヒント: 見つからない"); yield break; }
        var lib = typeof(LoadingTipPresenter).GetField("library", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(pres) as LoadingTipLibrary;
        var tipsF = typeof(LoadingTipLibrary).GetField("tips", BindingFlags.NonPublic | BindingFlags.Instance);
        var tips = lib != null && tipsF != null ? tipsF.GetValue(lib) as List<LoadingTipDefinition> : null;
        if (tips == null) { s_sb.AppendLine("== ローディングのヒント: 一覧が読めない"); yield break; }
        // 表示の入れ物を一時的に出す（画面の外で文字の大きさだけ測る）
        var chain = new List<GameObject>();
        for (Transform t = pres.transform; t != null; t = t.parent) if (!t.gameObject.activeSelf) { chain.Add(t.gameObject); t.gameObject.SetActive(true); }
        var current = typeof(LoadingTipPresenter).GetField("_current", BindingFlags.NonPublic | BindingFlags.Instance);
        object prev = current?.GetValue(pres);
        s_sb.AppendLine("== ローディングのヒント（" + tips.Count + " 枚）");
        int before = s_issues;
        foreach (var tip in tips)
        {
            if (tip == null) continue;
            pres.Apply(tip);
            yield return null;
            foreach (var tmp in pres.GetComponentsInChildren<TMP_Text>(true))
                Check(tmp, "ヒント「" + tip.name + "」");
        }
        if (s_issues == before) s_sb.AppendLine("  問題なし");
        if (prev is LoadingTipDefinition p) pres.Apply(p);
        foreach (var g in chain) g.SetActive(false);
    }

    static void Scan(string label)
    {
        s_sb.AppendLine("== " + label);
        int before = s_issues;
        foreach (var tmp in Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
        {
            if (tmp == null || !tmp.isActiveAndEnabled || string.IsNullOrEmpty(tmp.text)) continue;
            if (!(tmp is TextMeshProUGUI)) continue;   // 3D の文字（敵の上の印など）は見ない
            if (IsHidden(tmp)) continue;
            Check(tmp, label);
        }
        if (s_issues == before) s_sb.AppendLine("  問題なし");
    }

    static bool IsHidden(TMP_Text tmp)
    {
        if (tmp.color.a < 0.05f) return true;
        for (Transform t = tmp.transform; t != null; t = t.parent)
        {
            var cg = t.GetComponent<CanvasGroup>();
            if (cg != null && cg.alpha < 0.05f) return true;
        }
        var cv = tmp.canvas;
        return cv == null || !cv.isActiveAndEnabled;
    }

    static void Check(TMP_Text tmp, string label)
    {
        string text = tmp.text;
        string path = Path(tmp.transform);
        bool latin = GameSettings.CurrentLanguage != GameLanguage.Japanese;
        if (latin && Cjk.IsMatch(Strip(text)))
            Report(label, path, "日本語のまま", text);

        tmp.ForceMeshUpdate();
        Rect r = tmp.rectTransform.rect;
        if (r.width < 1f || r.height < 1f) return;
        Vector2 size = tmp.GetRenderedValues(true);
        if (tmp.isTextOverflowing)
            Report(label, path, "枠に入りきらない（切れている）", text);
        else if (size.x > r.width + 6f && !tmp.enableWordWrapping)
            Report(label, path, "横にはみ出し " + size.x.ToString("F0") + " > 枠 " + r.width.ToString("F0"), text);
        else if (size.y > r.height + 8f && tmp.overflowMode == TextOverflowModes.Overflow && tmp.enableWordWrapping)
            Report(label, path, "縦にはみ出し " + size.y.ToString("F0") + " > 枠 " + r.height.ToString("F0"), text);
        if (tmp.enableAutoSizing && tmp.fontSize <= tmp.fontSizeMin + 0.01f && size.x > r.width * 0.97f)
            Report(label, path, "自動縮小が一番小さい大きさ（" + tmp.fontSizeMin + "）", text);
    }

    static string Strip(string s) => Regex.Replace(s ?? "", "<[^>]+>", "");

    static void Report(string label, string path, string what, string text)
    {
        string key = path + "|" + what + "|" + text;
        if (!s_seen.Add(key)) return;
        s_issues++;
        string t = Strip(text).Replace("\n", " / ");
        if (t.Length > 70) t = t.Substring(0, 70) + "…";
        s_sb.AppendLine("  " + what + " | " + path + " | 「" + t + "」");
    }

    static string Path(Transform t)
    {
        var parts = new List<string>();
        for (int i = 0; t != null && i < 4; i++, t = t.parent) parts.Insert(0, t.name);
        return string.Join("/", parts);
    }
}
#endif
