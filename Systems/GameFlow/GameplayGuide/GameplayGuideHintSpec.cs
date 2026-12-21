using UnityEngine;
using UnityEngine.Video;

/// <summary>
/// ガイド 1 枚分の中身。エルデンリングのチュートリアル表示に合わせた構成。
///
///   見出し（上部中央・左右に横罫）
///   本文 2〜3 行（左）          画像（右）
///   キー表記の行（左下）
///   ───────────────
///   閉じ方（下辺中央）
///
/// 画像は未設定でも成立する（枠だけ出す）。スクショを撮ってから差し込めばよい。
/// </summary>
public sealed class GameplayGuideHintSpec
{
    /// <summary>見出し。GameStrings のキー。例: guide.interact.title →「調べる」</summary>
    public string titleKey;

    /// <summary>本文。GameStrings のキー。改行は \n で入れる。2〜3 行を想定。</summary>
    public string bodyKey;

    /// <summary>右に出す説明画像。null なら枠だけ出す。</summary>
    public Sprite image;

    /// <summary>右に出す説明動画。null でなければ image より優先してループ再生する。</summary>
    public VideoClip video;

    /// <summary>「E ：調べる」のような行。上から順に並ぶ。</summary>
    public GameplayGuideKeyPrompt[] prompts;
}

/// <summary>キー表記 1 行分。</summary>
public readonly struct GameplayGuideKeyPrompt
{
    public GameplayGuideKeyPrompt(string glyphKey, string labelKey, bool faceButton = false)
    {
        this.glyphKey = glyphKey;
        this.labelKey = labelKey;
        this.faceButton = faceButton;
    }

    /// <summary>InputGlyphTable のキー。例: "E" / "B"</summary>
    public string glyphKey { get; }

    /// <summary>右に出す文言。GameStrings のキー。</summary>
    public string labelKey { get; }

    /// <summary>true なら丸いパッドボタンとして描く。false ならキーキャップ。</summary>
    public bool faceButton { get; }
}
