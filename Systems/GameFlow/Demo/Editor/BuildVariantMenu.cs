using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

/// <summary>
/// 製品版 / 体験版 / TGS 版の切り替え。
///
/// なぜメニューにするか:
/// この 3 つの違いは Scripting Define Symbols という<b>見えない一行</b>でしかない。
/// Player Settings の入力欄を手で書き換える運用だと、
/// 「TGS ビルドのつもりが体験版のシンボルのまま」「製品版に DIMAZE_DEMO が残ったまま」
/// という事故が必ず起きる。しかも起きたことに気づけるのは配布した後になる。
/// 排他であることをコードに書いて、選ぶだけにする。
///
/// 構成:
///   製品版  : (なし)
///   体験版  : DIMAZE_DEMO
///   TGS 版  : DIMAZE_DEMO + DIMAZE_TGS
///
/// TGS 版が DIMAZE_DEMO も持つのは意図的。TGS 版は体験版の派生であり、
/// 「ボスを渡さない」等の体験版の制限をすべて引き継いだ上で、
/// 終わり方だけを展示向けに差し替えたものだから。
/// 体験版の制限を TGS 用に書き直す必要が無くなる。
/// </summary>
static class BuildVariantMenu
{
    const string DemoSymbol = "DIMAZE_DEMO";
    const string TgsSymbol = "DIMAZE_TGS";

    const string MenuRoot = "DIMAZE/ビルド構成/";
    const string MenuRelease = MenuRoot + "製品版";
    const string MenuDemo = MenuRoot + "体験版 (Steam)";
    const string MenuTgs = MenuRoot + "TGS 版 (展示)";

    // 切り替えの対象は Windows スタンドアロンのみ。他プラットフォームは触らない。
    static readonly NamedBuildTarget Target = NamedBuildTarget.Standalone;

    [MenuItem(MenuRelease, priority = 0)]
    static void SetRelease() => Apply(demo: false, tgs: false, label: "製品版");

    [MenuItem(MenuDemo, priority = 1)]
    static void SetDemo() => Apply(demo: true, tgs: false, label: "体験版 (Steam)");

    [MenuItem(MenuTgs, priority = 2)]
    static void SetTgs() => Apply(demo: true, tgs: true, label: "TGS 版 (展示)");

    // 今どの構成かをメニューのチェックで見せる。
    // 「確認するために Player Settings を開く」を無くすのがここの目的。
    [MenuItem(MenuRelease, validate = true)]
    static bool ValidateRelease() => Check(MenuRelease, !Has(DemoSymbol) && !Has(TgsSymbol));

    [MenuItem(MenuDemo, validate = true)]
    static bool ValidateDemo() => Check(MenuDemo, Has(DemoSymbol) && !Has(TgsSymbol));

    [MenuItem(MenuTgs, validate = true)]
    static bool ValidateTgs() => Check(MenuTgs, Has(DemoSymbol) && Has(TgsSymbol));

    static bool Check(string menuPath, bool on)
    {
        Menu.SetChecked(menuPath, on);
        return true;
    }

    static void Apply(bool demo, bool tgs, string label)
    {
        List<string> symbols = CurrentSymbols();

        // 他のシンボル（SENTIS_ANALYTICS_ENABLED 等）は絶対に消さない。
        // ここが管理しているのはこの 2 つだけ。
        symbols.Remove(DemoSymbol);
        symbols.Remove(TgsSymbol);

        if (demo)
            symbols.Add(DemoSymbol);
        if (tgs)
            symbols.Add(TgsSymbol);

        PlayerSettings.SetScriptingDefineSymbols(Target, string.Join(";", symbols));
        AssetDatabase.SaveAssets();

        // 2026-11-18 夜: 選んだ構成を覚える。ビルド前の BuildVariantGuard が「意図」と突き合わせる。
        EditorPrefs.SetString(BuildVariantGuard.PrefsKey, tgs ? BuildVariantGuard.VariantTgs : demo ? BuildVariantGuard.VariantDemo : BuildVariantGuard.VariantRelease);

        Debug.Log(
            $"[BuildVariant] {label} に切り替えました。\n"
            + $"  Standalone のシンボル: {string.Join(";", symbols)}\n"
            + "  再コンパイルが終わるまで待ってからビルドしてください。");
    }

    static List<string> CurrentSymbols()
    {
        string raw = PlayerSettings.GetScriptingDefineSymbols(Target);
        return raw
            .Split(new[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct()
            .ToList();
    }

    static bool Has(string symbol) => CurrentSymbols().Contains(symbol);
}
