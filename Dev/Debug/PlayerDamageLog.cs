using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 自分が受けたダメージを「どこから来たか」と一緒に残す（2026-11-14 本人「いつの間にかHP減ってたり」）。
///
/// <list type="bullet">
/// <item>ファイル: persistentDataPath/claude_damage_log.txt（ビルドでも残る。1 回の起動ごとに区切り線。古い行は 3000 行で切る）</item>
/// <item>画面: F12 で左下に最近 8 回の被ダメを出す／消す（ふだんは出さない）</item>
/// <item>1 行: 時刻・量・残り HP・出どころ（当てた物の名前）・技か・継続ダメージ（火傷など）か・属性・呼んだ場所（関数名 3 つ）</item>
/// </list>
/// 継続ダメージ（炎の床など）は出どころが空なので、呼んだ場所の関数名で見分ける。
/// </summary>
public static class PlayerDamageLog
{
    public static bool Enabled = true;
    public static bool WriteFile = true;
    const int MaxFileLines = 3000;
    const int OverlayLines = 8;

    /// <summary>ファイルへ書いてよいか。製品ビルド（エディタでも開発ビルドでもない）では書かない。</summary>
    static bool CanWriteFile => WriteFile && (Application.isEditor || Debug.isDebugBuild);

    static readonly List<string> _recent = new List<string>();
    static readonly List<string> _pending = new List<string>();
    static string _path;
    static float _lastFlush;
    static int _hitCount;
    static float _total;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Health.AnyDamageApplied -= OnDamage;
        Health.AnyDamageApplied += OnDamage;
        _path = System.IO.Path.Combine(Application.persistentDataPath, "claude_damage_log.txt");
        _recent.Clear(); _pending.Clear(); _hitCount = 0; _total = 0f;
        if (CanWriteFile) _pending.Add("==== " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " 起動 " + (Application.isEditor ? "(エディタ)" : "(ビルド)") + " ====");
        if (Object.FindAnyObjectByType<PlayerDamageLogView>() == null)
        {
            var go = new GameObject("PlayerDamageLogView");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<PlayerDamageLogView>();
        }
#endif
    }

    /// <summary>今の起動での被ダメの回数と合計（ボットの記録用）。</summary>
    public static int HitCount => _hitCount;
    public static float Total => _total;
    public static IReadOnlyList<string> Recent => _recent;

    static void OnDamage(Health victim, float amount, DamageHitContext ctx)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!Enabled || victim == null || !victim.CompareTag("Player")) return;
        _hitCount++; _total += amount;
        string src = SourceName(ctx.DamageSource);
        var sb = new StringBuilder(160);
        sb.Append(Time.time.ToString("0.0")).Append("s  -").Append(amount.ToString("0.#"))
          .Append("  HP ").Append(victim.CurrentHealth.ToString("0")).Append('/').Append(victim.maxHealth.ToString("0"))
          .Append("  出どころ: ").Append(src);
        if (ctx.IsDamageOverTime) sb.Append("  [継続]");
        if (ctx.IsSkillDamage) sb.Append("  [技]");
        if (ctx.Elements != ElementMask.None) sb.Append("  [").Append(ctx.Elements).Append(']');
        string where = Caller();
        if (where.Length > 0) sb.Append("  ← ").Append(where);
        string line = sb.ToString();
        _recent.Add(line);
        while (_recent.Count > OverlayLines) _recent.RemoveAt(0);
        if (CanWriteFile) _pending.Add(line);
        if (Application.isEditor) Debug.Log("[被ダメ] " + line);
#endif
    }

    static string SourceName(Transform t)
    {
        if (t == null) return "（なし）";
        var root = t.root;
        return root == t ? t.name : root.name + "/" + t.name;
    }

    /// <summary>Health と自分以外で、ダメージを入れた関数の名前を 3 つ（深い方から）。</summary>
    static string Caller()
    {
        var st = new System.Diagnostics.StackTrace(2, false);
        var sb = new StringBuilder(80);
        int n = 0;
        for (int i = 0; i < st.FrameCount && n < 3; i++)
        {
            var m = st.GetFrame(i).GetMethod();
            if (m == null || m.DeclaringType == null) continue;
            var ty = m.DeclaringType;
            if (ty == typeof(Health) || ty == typeof(PlayerDamageLog)) continue;
            string tn = ty.Name;
            int lt = tn.IndexOf('<');
            if (lt > 0) tn = tn.Substring(0, lt);   // コルーチン・ラムダの名前を短く
            if (tn.StartsWith("<")) { var dt = ty.DeclaringType; tn = dt != null ? dt.Name : tn; }
            if (n > 0) sb.Append(" < ");
            sb.Append(tn).Append('.').Append(m.Name.Length > 0 && m.Name[0] == '<' ? "lambda" : m.Name);
            n++;
        }
        return sb.ToString();
    }

    /// <summary>たまったログをファイルへ（毎フレームは書かない）。</summary>
    internal static void Flush(bool force)
    {
        if (!CanWriteFile || _pending.Count == 0 || string.IsNullOrEmpty(_path)) return;
        if (!force && Time.unscaledTime - _lastFlush < 2f) return;
        _lastFlush = Time.unscaledTime;
        try
        {
            System.IO.File.AppendAllLines(_path, _pending, Encoding.UTF8);
            _pending.Clear();
            var fi = new System.IO.FileInfo(_path);
            if (fi.Length > 400_000)
            {
                var all = System.IO.File.ReadAllLines(_path, Encoding.UTF8);
                if (all.Length > MaxFileLines)
                {
                    var keep = new string[MaxFileLines];
                    System.Array.Copy(all, all.Length - MaxFileLines, keep, 0, MaxFileLines);
                    System.IO.File.WriteAllLines(_path, keep, Encoding.UTF8);
                }
            }
        }
        catch (System.Exception e) { Debug.LogWarning("[被ダメ] 書けなかった: " + e.Message); _pending.Clear(); }
    }
}

/// <summary>F12 で左下に最近の被ダメを出す。ファイルへの書き出しもここから。</summary>
[DisallowMultipleComponent]
public sealed class PlayerDamageLogView : MonoBehaviour
{
    public static bool Visible;
    GUIStyle _style;

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.f12Key.wasPressedThisFrame) Visible = !Visible;
        PlayerDamageLog.Flush(false);
    }

    void OnApplicationQuit() => PlayerDamageLog.Flush(true);
    void OnDisable() => PlayerDamageLog.Flush(true);

    void OnGUI()
    {
        if (!Visible) return;
        if (_style == null) { _style = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = false }; _style.normal.textColor = new Color(1f, 0.85f, 0.75f); }
        var r = PlayerDamageLog.Recent;
        float h = 22f * (r.Count + 1) + 10f;
        var box = new Rect(12f, Screen.height - h - 140f, Mathf.Min(Screen.width - 24f, 1100f), h);
        GUI.color = new Color(0f, 0f, 0f, 0.7f); GUI.DrawTexture(box, Texture2D.whiteTexture); GUI.color = Color.white;
        GUI.Label(new Rect(box.x + 8f, box.y + 4f, box.width, 22f), "被ダメの記録（F12 で消す） 合計 " + PlayerDamageLog.HitCount + " 回 / " + PlayerDamageLog.Total.ToString("0"), _style);
        for (int i = 0; i < r.Count; i++)
            GUI.Label(new Rect(box.x + 8f, box.y + 4f + 22f * (i + 1), box.width - 16f, 22f), r[i], _style);
    }
}
