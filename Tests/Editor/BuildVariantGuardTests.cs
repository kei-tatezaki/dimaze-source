using NUnit.Framework;

/// <summary>
/// ビルド前の構成チェック（BuildVariantGuard.CheckSymbols）の決まり（2026-11-18 夜）。
/// 製品版に DIMAZE_DEMO が残る事故を止める。
/// </summary>
[Category("Quick")]
public class BuildVariantGuardTests
{
    [Test]
    public void 製品版に体験版のシンボルがあればエラー()
    {
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("release", "DIMAZE_DEMO"));
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("release", "A;DIMAZE_DEMO;DIMAZE_TGS"));
    }

    [Test]
    public void 製品版でシンボルが無ければOK()
    {
        Assert.IsNull(BuildVariantGuard.CheckSymbols("release", ""));
        Assert.IsNull(BuildVariantGuard.CheckSymbols("release", "SENTIS_ANALYTICS_ENABLED"));
    }

    [Test]
    public void 体験版でDIMAZE_DEMOがあればOK()
    {
        Assert.IsNull(BuildVariantGuard.CheckSymbols("demo", "DIMAZE_DEMO"));
    }

    [Test]
    public void 体験版でDIMAZE_DEMOが無ければエラー()
    {
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("demo", ""));
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("demo", "A;B"));
    }

    [Test]
    public void TGS版でDIMAZE_TGSが無ければエラー_あればOK()
    {
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("tgs", "DIMAZE_DEMO"));
        Assert.IsNull(BuildVariantGuard.CheckSymbols("tgs", "DIMAZE_DEMO;DIMAZE_TGS"));
    }

    [Test]
    public void 体験版にTGSが残っていればエラー()
    {
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("demo", "DIMAZE_DEMO;DIMAZE_TGS"));
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("demo", "DIMAZE_TGS"));
    }

    [Test]
    public void TGS版にDEMOが無ければエラー()
    {
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("tgs", "DIMAZE_TGS"));
    }

    [Test]
    public void 構成が不明なら止めない()
    {
        Assert.IsNull(BuildVariantGuard.CheckSymbols("", "DIMAZE_DEMO"));
        Assert.IsNull(BuildVariantGuard.CheckSymbols(null, "DIMAZE_DEMO"));
        Assert.IsNull(BuildVariantGuard.CheckSymbols("unknown", "DIMAZE_DEMO"));
    }

    [Test]
    public void 製品版でDevelopmentBuildならエラー()
    {
        Assert.IsNotNull(BuildVariantGuard.CheckDevelopment("release", true));
        Assert.IsNotNull(BuildVariantGuard.CheckDevelopment(" Release ", true));
    }

    [Test]
    public void 製品版でもDevelopmentBuildでなければOK()
    {
        Assert.IsNull(BuildVariantGuard.CheckDevelopment("release", false));
    }

    [Test]
    public void 体験版_TGS版_未指定はDevelopmentBuildでも止めない()
    {
        Assert.IsNull(BuildVariantGuard.CheckDevelopment("demo", true));
        Assert.IsNull(BuildVariantGuard.CheckDevelopment("tgs", true));
        Assert.IsNull(BuildVariantGuard.CheckDevelopment("", true));
        Assert.IsNull(BuildVariantGuard.CheckDevelopment(null, true));
        Assert.IsNull(BuildVariantGuard.CheckDevelopment("unknown", true));
    }

    [Test]
    public void シンボルは完全一致で読む()
    {
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("release", "A;DIMAZE_DEMO;B"));
        // DIMAZE_DEMO_X は別物。製品版では OK、体験版では DIMAZE_DEMO が無いのでエラー。
        Assert.IsNull(BuildVariantGuard.CheckSymbols("release", "A;DIMAZE_DEMO_X;B"));
        Assert.IsNotNull(BuildVariantGuard.CheckSymbols("demo", "A;DIMAZE_DEMO_X;B"));
    }
}
