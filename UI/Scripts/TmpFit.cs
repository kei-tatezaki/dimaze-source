using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// 文字が枠に入りきらない時だけ、文字を少し小さくして収める（2026-11-15 夜・英語とポルトガル語の画面の見回り）。
///
/// 日本語に合わせて作った枠に、英語・ポルトガル語の長い言葉が入ると、はみ出したり切れたりしていた
/// （例: 左下の操作一覧の「Swap Weapon」「Camera View」、バッグの札「Habilidades」、ローディングのヒントの本文）。
/// 元の大きさを覚えておき、言語を戻すと元の大きさに戻る。縮めるのは最小で元の 70%。
/// </summary>
public static class TmpFit
{
    static readonly Dictionary<int, float> s_base = new Dictionary<int, float>();

    /// <summary>1 行の文字（折り返さない）: 横幅に収まるまで縮める。</summary>
    public static void Width(TMP_Text t, float minRatio = 0.7f)
    {
        if (t == null || t.enableAutoSizing) return;
        float baseSize = Base(t);
        t.fontSize = baseSize;
        if (t.enableWordWrapping) return;
        float w = t.rectTransform.rect.width;
        if (w < 20f || string.IsNullOrEmpty(t.text)) return;
        float pw = t.GetPreferredValues(t.text).x;
        if (pw > w + 1f) t.fontSize = Mathf.Max(baseSize * minRatio, baseSize * w / pw);
    }

    /// <summary>折り返す文字（本文）: 枠の高さに収まるまで少しずつ縮める。</summary>
    public static void Box(TMP_Text t, float minRatio = 0.72f)
    {
        if (t == null || t.enableAutoSizing) return;
        float baseSize = Base(t);
        t.fontSize = baseSize;
        Rect r = t.rectTransform.rect;
        if (r.width < 20f || r.height < 10f || string.IsNullOrEmpty(t.text)) return;
        for (int i = 0; i < 12; i++)
        {
            Vector2 pv = t.GetPreferredValues(t.text, r.width, 0f);
            if (pv.y <= r.height + 1f) return;
            float next = t.fontSize * 0.95f;
            if (next < baseSize * minRatio) { t.fontSize = baseSize * minRatio; return; }
            t.fontSize = next;
        }
    }

    static float Base(TMP_Text t)
    {
        int id = t.GetInstanceID();
        if (!s_base.TryGetValue(id, out float b)) { b = t.fontSize; s_base[id] = b; }
        return b;
    }
}
