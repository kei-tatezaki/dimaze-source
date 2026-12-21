#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// ビルド直前の安全装置（2026-11-18 夜）。
/// 製品版のつもりが DIMAZE_DEMO 付きのまま出ると、3 階ごとにボスで終わる版を配ってしまう。
/// メニューで最後に選んだ構成（EditorPrefs）と、今のシンボルが食い違ったらビルドを止める。
/// 一度もメニューを使っていなければ止めず、警告にシンボルだけ出す。
/// </summary>
public sealed class BuildVariantGuard : IPreprocessBuildWithReport
{
    public const string PrefsKey = "DIMAZE.BuildVariant";
    public const string VariantRelease = "release";
    public const string VariantDemo = "demo";
    public const string VariantTgs = "tgs";

    const string DemoSymbol = "DIMAZE_DEMO";
    const string TgsSymbol = "DIMAZE_TGS";

    public int callbackOrder => 0;

    /// <summary>OK なら null、食い違いなら日本語のエラー文。未指定・不明な構成は止めない。</summary>
    public static string CheckSymbols(string variantName, string defineSymbols)
    {
        if (string.IsNullOrEmpty(variantName))
            return null;

        // 部分一致で DIMAZE_DEMO_X を誤認しないよう、; 区切りの完全一致で見る。
        bool demo = Has(defineSymbols, DemoSymbol);
        bool tgs = Has(defineSymbols, TgsSymbol);

        switch (variantName.Trim().ToLowerInvariant())
        {
            case VariantRelease:
                if (demo || tgs)
                    return "製品版のビルドなのに体験版のシンボルが残っています（"
                        + (demo ? DemoSymbol : "") + (demo && tgs ? " / " : "") + (tgs ? TgsSymbol : "")
                        + "）。メニュー DIMAZE/ビルド構成/製品版 を選び直してください。";
                return null;
            case VariantDemo:
                if (!demo)
                    return "体験版のビルドなのに " + DemoSymbol + " がありません。メニュー DIMAZE/ビルド構成/体験版 を選び直してください。";
                if (tgs)
                    return "体験版のビルドなのに TGS 版のシンボル（" + TgsSymbol + "）が残っています。メニュー DIMAZE/ビルド構成/体験版 を選び直してください。";
                return null;
            case VariantTgs:
                if (!tgs || !demo)
                    return "TGS 版のビルドなのに " + (!tgs ? TgsSymbol : DemoSymbol) + " がありません（TGS 版は "
                        + DemoSymbol + " と " + TgsSymbol + " の両方）。メニュー DIMAZE/ビルド構成/TGS 版 を選び直してください。";
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// 製品版（release）なのに Development Build が立っていたら日本語のエラー文、問題なければ null。
    /// 体験版・TGS 版・未指定は止めない（テスター配布で使うため）。
    /// </summary>
    public static string CheckDevelopment(string variantName, bool developmentBuild)
    {
        if (!developmentBuild || string.IsNullOrEmpty(variantName))
            return null;
        if (variantName.Trim().ToLowerInvariant() != VariantRelease)
            return null;
        return "製品版のビルドなのに Development Build が有効です。開発用の機能が製品版に残ります。"
            + "Build Settings の Development Build を外してください。";
    }

    static bool Has(string defineSymbols, string symbol)
    {
        if (string.IsNullOrEmpty(defineSymbols))
            return false;
        foreach (string s in defineSymbols.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (s.Trim() == symbol)
                return true;
        }
        return false;
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        string symbols = PlayerSettings.GetScriptingDefineSymbols(
            NamedBuildTarget.FromBuildTargetGroup(report.summary.platformGroup));
        string variant = EditorPrefs.GetString(PrefsKey, "");

        if (string.IsNullOrEmpty(variant))
        {
            Debug.LogWarning("[BuildVariantGuard] ビルド構成がメニューで選ばれていないため検査しません。今のシンボル: " + symbols);
            return;
        }

        bool development = (report.summary.options & BuildOptions.Development) != 0;
        string devError = CheckDevelopment(variant, development);
        if (devError != null)
            throw new BuildFailedException("[BuildVariantGuard] " + devError + "（選択: " + variant + "）");
        if (development)
            Debug.LogWarning("[BuildVariantGuard] Development Build です（選択: " + variant + "）。配布前に外すこと。");

        string error = CheckSymbols(variant, symbols);
        if (error != null)
            throw new BuildFailedException("[BuildVariantGuard] " + error + "（選択: " + variant + " / シンボル: " + symbols + "）");
    }
}
#endif
