using System;
using UnityEngine;

/// <summary>
/// ロード画面1枚分のデータ。画像1枚＋日英のテキスト。
/// 文字は画像に焼かず TMP で出すので、あとから文言を直せる。
/// </summary>
[CreateAssetMenu(fileName = "LoadingTip_", menuName = "UI/Loading Tip")]
public sealed class LoadingTipDefinition : ScriptableObject
{
    /// <summary>画像に添える見出し。位置は画像の横幅に対する割合で指定する。</summary>
    [Serializable]
    public struct Caption
    {
        [Tooltip("画像の左端 0 〜 右端 1 のどこに置くか")]
        [Range(0f, 1f)] public float normalizedX;
        public string japanese;
        public string english;
        [Tooltip("文字色。黒（アルファ0）なら白で表示する")]
        public Color color;
    }

    [Header("図版")]
    public Sprite image;
    [Tooltip("画像の表示サイズ（px）。0 なら Sprite の原寸を使う")]
    public Vector2 imageSize = new Vector2(1500f, 300f);
    [Tooltip("画面中央からの縦オフセット")]
    public float imageOffsetY = 120f;

    [Header("見出し（画像の下に並ぶ小さい文字）")]
    public Caption[] captions = Array.Empty<Caption>();

    [Header("本文")]
    public string titleJapanese = "";
    public string titleEnglish = "";
    [TextArea(2, 6)] public string bodyJapanese = "";
    [TextArea(2, 6)] public string bodyEnglish = "";

    [Header("出す条件")]
    [Tooltip("次に入る層がこれ以上なら候補に入る（まだ会っていない敵は出さない）")]
    public int minNextDepth = 0;
    [Tooltip("初めてこの層へ行く前は必ずこの1枚を出す。-1 なら使わない")]
    public int forceBeforeDepth = -1;

    public bool IsEligible(int nextDepth) => nextDepth >= minNextDepth;

    public string ResolveTitle(bool english) =>
        english ? (string.IsNullOrEmpty(titleEnglish) ? titleJapanese : titleEnglish) : titleJapanese;

    public string ResolveBody(bool english) =>
        english ? (string.IsNullOrEmpty(bodyEnglish) ? bodyJapanese : bodyEnglish) : bodyJapanese;
}
