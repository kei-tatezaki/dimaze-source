/// <summary>
/// ドレインホール取得演出 v3 の時間割（秒）。主人公のクリップ（Editor の DrainRitualClipBuilder）と
/// 演出（DrainOrbRitualDirector.V3）が同じ値を使う。変えたらクリップを作り直すこと（DIMAZE > Animation > Build Drain Ritual Clip）。
/// </summary>
public static class DrainRitualTimes
{
    // 2026-10-18 08:30 v9: Blender で作った 1 本のアニメ（hero@DrainRitual.fbx / _blender/Hero_DrainRitual.blend）に合わせた。
    // 流れ: F で渦の見た目が変わる → ビクッ（0.12〜0.55）→ 様子を見て近づく → ためらいながら手を伸ばし触れる（3.55）
    // → ドクン → 飛びつかれて呑まれる → 腕に集まる → 1 匹ずつ吸う（6.8 / 7.55 / 8.3）→ 渦が閉じ、膝に手 → 腕を確かめて握る
    public const float Length = 13.7f;
    public const float TStartle = 0.12f, TTouch = 3.55f, TBeat1 = 4.0f, TBeat2 = 4.3f, TLunge = 4.5f, TLungeEnd = 4.66f,
        TEngulfEnd = 5.25f, TConverge = 5.65f, TConvergeEnd = 6.1f,
        TWrapEnd = 6.1f, TArmUp = 6.1f, TArmUpEnd = 6.6f, TGrow = 6.6f, TGrowEnd = 7.0f, TEat = 6.8f, TEatEvery = 0.75f,
        TShrink = 8.95f, TShrinkEnd = 9.45f, TGrant = 11.15f, TFist = 12.55f, TEnd = 13.3f;
}
