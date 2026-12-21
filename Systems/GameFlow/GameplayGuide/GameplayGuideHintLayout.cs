/// <summary>
/// グリフ 1 個の描き分け。<see cref="InputGlyphVisuals"/> がスプライト解決に使う。
///
/// カード表示（<see cref="GameplayGuideHintSpec"/>）に移行したので、
/// ガイド側で直接使うのは単一キー／パッドボタンだけになった。
/// 残りの値は InputGlyphVisuals と操作ガイドパネルが引き続き参照している。
/// </summary>
public enum GameplayGuideHintLayout
{
    WasdCluster,
    MouseLook,
    /// <summary>キーキャップを1つだけ出す（E など）。</summary>
    SingleKey,
    MouseLeft,
    MouseMiddle,
    LeftStick,
    RightStick,
    StickPress,
    DualKeys,
    DualShoulders,
    FaceButton,
}
