using NUnit.Framework;
using UnityEngine;

/// <summary>物理の刻みがプロジェクト設定で壊れていないか（2026-10-16 に 1/64 で保存されていた）。</summary>
public class TimeSettingsTests
{
    [Test, Category("Quick")]
    public void FixedTimestepIsDefault()
    {
        Assert.That(Time.fixedDeltaTime, Is.EqualTo(TimeScaleGuard.BaseFixedDelta).Within(0.00001f),
            "Project Settings > Time の Fixed Timestep が既定（0.02）ではない。再生中のスロー処理が書き込んだ値が残っている可能性。DIMAZE/時間/物理の刻みを既定に戻す");
    }

    [Test, Category("Quick")]
    public void TimeScaleIsOneInEditMode()
    {
        Assert.That(Time.timeScale, Is.EqualTo(1f).Within(0.0001f));
    }
}
