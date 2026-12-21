using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 文言テーブル（GameStrings）の整合性チェック（2026-11-18 夜）。
/// 翻訳の抜け・空文字・書式 {0} の食い違いは実機で初めて気づきがちなので、ここで止める。
/// </summary>
[Category("Quick")]
public class GameStringsTests
{
    static readonly Regex PlaceholderRegex = new Regex(@"\{(\d+)[^}]*\}");

    static HashSet<string> Keys(GameLanguage lang) => new HashSet<string>(GameStrings.KeysForTests(lang));

    static string Raw(GameLanguage lang, string key)
    {
        GameStrings.TryGetRawForTests(lang, key, out var v);
        return v;
    }

    static string Placeholders(string text)
    {
        var set = new SortedSet<int>();
        foreach (Match m in PlaceholderRegex.Matches(text ?? string.Empty))
            set.Add(int.Parse(m.Groups[1].Value));
        return string.Join(",", set);
    }

    [Test]
    public void 日本語と英語のキーが完全に一致する()
    {
        var ja = Keys(GameLanguage.Japanese);
        var en = Keys(GameLanguage.English);
        var onlyJa = ja.Where(k => !en.Contains(k)).OrderBy(k => k).ToList();
        var onlyEn = en.Where(k => !ja.Contains(k)).OrderBy(k => k).ToList();
        Assert.IsEmpty(onlyJa, "日本語だけにあるキー: " + string.Join(", ", onlyJa));
        Assert.IsEmpty(onlyEn, "英語だけにあるキー: " + string.Join(", ", onlyEn));
    }

    [Test]
    public void 英語のキーはすべてポルトガル語にもある()
    {
        var en = Keys(GameLanguage.English);
        var pt = Keys(GameLanguage.Portuguese);
        var missing = en.Where(k => !pt.Contains(k)).OrderBy(k => k).ToList();
        Assert.IsEmpty(missing, "ポルトガル語に無いキー: " + string.Join(", ", missing));
    }

    [Test]
    public void どの言語にも空やnullの値がない()
    {
        var bad = new List<string>();
        foreach (var lang in new[] { GameLanguage.Japanese, GameLanguage.English, GameLanguage.Portuguese })
        {
            foreach (var key in GameStrings.KeysForTests(lang))
            {
                // わざと空にしてある物（金額の前に付ける字が無い・英語とポルトガル語では日数に助数詞を付けない）
                if (key == "wallet.prefix" || key == "contract.days_suffix")
                    continue;
                if (string.IsNullOrEmpty(Raw(lang, key)))
                    bad.Add(lang + ":" + key);
            }
        }
        Assert.IsEmpty(bad, "空の値: " + string.Join(", ", bad));
    }

    [Test]
    public void 書式の番号がどの言語でも同じ()
    {
        var bad = new List<string>();
        foreach (var key in Keys(GameLanguage.English).OrderBy(k => k))
        {
            string ja = Raw(GameLanguage.Japanese, key);
            string en = Raw(GameLanguage.English, key);
            string pt = Raw(GameLanguage.Portuguese, key);
            if (ja == null || pt == null)
                continue; // 欠落は別のテストで報告する
            string pj = Placeholders(ja), pe = Placeholders(en), pp = Placeholders(pt);
            if (pj != pe || pe != pp)
                bad.Add(key + " [ja={" + pj + "} en={" + pe + "} pt={" + pp + "}]");
        }
        Assert.IsEmpty(bad, "書式の番号が食い違うキー: " + string.Join("; ", bad));
    }

    [Test]
    public void 拠点の設備7種すべてに名前がある()
    {
        foreach (var id in new[] { "bed", "shop", "forge", "portal", "window", "bookshelf", "storage" })
        {
            string key = "sanctum.station." + id;
            foreach (var lang in new[] { GameLanguage.Japanese, GameLanguage.English, GameLanguage.Portuguese })
                Assert.IsFalse(string.IsNullOrEmpty(Raw(lang, key)), key + " が " + lang + " に無い");
        }
    }

    [Test]
    public void 初回起動の言語はOSの言語に従う()
    {
        Assert.AreEqual(GameLanguage.Japanese, GameSettings.ResolveDefaultLanguage(SystemLanguage.Japanese));
        Assert.AreEqual(GameLanguage.Portuguese, GameSettings.ResolveDefaultLanguage(SystemLanguage.Portuguese));
        Assert.AreEqual(GameLanguage.English, GameSettings.ResolveDefaultLanguage(SystemLanguage.French));
    }
}
