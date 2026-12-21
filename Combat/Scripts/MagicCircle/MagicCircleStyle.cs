using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>魔法陣をどの向きに置くか。魔法ごとに選べる。</summary>
public enum MagicCircleOrientation
{
    [Tooltip("撃つ方向に正対する立ち円。銃口の少し前に置く。弾が円を貫いて出る。")]
    FaceAimDirection = 0,

    [Tooltip("地面と平行に寝かせる。足元から立ち上がる技向け。")]
    Horizontal = 1,

    [Tooltip("カメラに正対する。撃つ向きに左右されず、いつも同じ見え方になる。")]
    FaceCamera = 2,
}

/// <summary>魔法陣の 1 枚ぶん。層を重ねて、それぞれ別の速さ・向きで回す。</summary>
[Serializable]
public class MagicCircleLayer
{
    [Tooltip("この層の絵（アルファ付き）。")]
    public Texture2D texture;

    [Tooltip("半径に対する大きさの割合。外輪が 1、内側ほど小さく。")]
    [Range(0.2f, 1.6f)] public float scale = 1f;

    [Tooltip("回る速さ（度/秒）。負で逆回転。層ごとに向きと速さを変えると奥行きが出る。")]
    public float spinDegreesPerSecond = 30f;

    [Tooltip("この層の色味（基本色に掛ける）。")]
    public Color tint = Color.white;

    [Range(0f, 1f)] public float alpha = 1f;
}

/// <summary>
/// 魔法陣の見た目と動きの設定。<b>魔法ごとに 1 つ持つ</b>（色・向き・層・閃光の強さ）。
///
/// 設定を撃ち手のコードに埋めない理由: 氷は青白く立ち円、別の魔法は赤く寝かせる、のように
/// 魔法ごとに変えたいので、コードを触らずにアセットだけで差し替えられるようにしておく。
/// 使う側（杖の呪文・スキル定義）は、このアセットを 1 つ指すだけ。空なら魔法陣は出ない。
/// </summary>
[CreateAssetMenu(fileName = "MagicCircleStyle", menuName = "Combat/Magic Circle Style")]
public sealed class MagicCircleStyle : ScriptableObject
{
    [Header("見た目")]
    [Tooltip("加算の材質（URP Particles/Unlit・加算）。テクスチャと色は層ごとに実行時に差し替えるので、材質は共有でよい。")]
    public Material material;

    [Tooltip("基本の色（HDR）。魔法ごとの色はここで決める。")]
    [ColorUsage(false, true)] public Color baseColor = new Color(0.35f, 0.85f, 1.5f, 1f);

    [Tooltip("閃光の瞬間に寄せる色（HDR）。基本色より白く明るくすると『光った』が読める。")]
    [ColorUsage(false, true)] public Color flashColor = new Color(1f, 1.7f, 2.4f, 1f);

    [Tooltip("重ねる層（外側から）。")]
    public List<MagicCircleLayer> layers = new List<MagicCircleLayer>();

    [Header("モデル（演出プレハブ）")]
    [Tooltip("魔法陣のモデル（パーティクルで組んだ演出プレハブ）。<b>設定すると、上の層（layers）の代わりにこちらを使う。</b>\n\n"
        + "地面に寝かせて作られた円を前提に、実行時に撃つ向きへ立てる（地面と平行に固定される描き方は板に置き換える）。"
        + "大きさは radius に合わせ、色は prefabTint に塗り替える。元のプレハブは変更しない。")]
    public GameObject circlePrefab;

    [Tooltip("モデルの色。各パーティクルの色をこの色に塗り替える（元の明るさの差と透け方は保つ）。魔法ごとに変える。")]
    public Color prefabTint = new Color(0.45f, 0.8f, 1f, 1f);

    [Tooltip("モデル全体を回す速さ（度/秒）。モデルの中の輪は自分でも回っているので、既定は 0。溜め・連射の回転はこれに足される。")]
    public float prefabSpinDegreesPerSecond;

    [Tooltip("モデルの明るさの倍率。元のプレハブの明るさ（_Brightness）に掛ける。薄いと感じたら上げる。")]
    [Min(0f)] public float prefabBrightness = 1f;

    [Tooltip("モデルの濃さ（粒の不透明度）の倍率。元のプレハブは寝かせて遠目で見る前提で薄めに作られているので、手元で立てると薄く見える。")]
    [Min(0f)] public float prefabAlphaBoost = 1f;

    [Header("置き方")]
    public MagicCircleOrientation orientation = MagicCircleOrientation.FaceAimDirection;

    [Tooltip("半径（m）。")]
    [Min(0.1f)] public float radius = 0.85f;

    [Tooltip("銃口から撃つ方向へ出す距離（m）。弾はこの手前で生まれ、円を貫いて飛ぶ。")]
    public float forwardOffset = 0.3f;

    [Tooltip("銃口からの高さのずれ（m）。寝かせる円は足元へ下げるのに使う。")]
    public float heightOffset;

    [Tooltip("立ち円の上下の傾きの微調整（度）。正で上向き。")]
    [Range(-90f, 90f)] public float pitchOffsetDegrees;

    [Header("出入り")]
    [Min(0.01f)] public float appearSeconds = 0.16f;
    [Min(0.01f)] public float fadeSeconds = 0.22f;

    [Tooltip("最後の 1 発のあと、この秒数だけ残してから消す。連射の発と発のあいだで消えて点滅するのを防ぐ。")]
    [Min(0f)] public float lingerAfterPulseSeconds = 0.35f;

    [Header("真ん中から満ちる（2026-10-18）")]
    [Tooltip("溜めに合わせて、魔法陣が真ん中から光っていき、外輪まで満ちたら発動。切ると全体が一度に明るくなる（前の見た目）。")]
    public bool radialFill = true;
    [Tooltip("まだ魔力が届いていない所の明るさ（0 で見えない）。")]
    [Range(0f, 1f)] public float unfilledBrightness = 0.05f;
    [Tooltip("満ちていく先頭の光の強さ。")]
    [Min(0f)] public float fillEdgeBoost = 2.4f;
    [Tooltip("溜めの量を知らせない魔法（出したらすぐ使う）で、満ちきるまでの秒数。")]
    [Min(0.01f)] public float autoFillSeconds = 0.15f;

    [Header("層の厚み（2026-10-19）")]
    [Tooltip("溜めに合わせて層が開く（発動前はぺちゃんこ、満ちきるころに開ききる）。中心が見る人の側、外枠が奥。切ると平らのまま。")]
    public bool layerDepthOpen = true;
    [Tooltip("開ききったときの、外枠から中心までの距離（魔法陣の半径に対する割合）。")]
    [Min(0f)] public float layerDepth = 0.6f;
    [Tooltip("開ききったとき、中心の層をどれだけ大きくするか（0.25 で 1.25 倍）。正面から見ても「開いた・近づいた」と分かるように。外枠は大きくしない。")]
    [Min(0f)] public float layerScaleBoost = 0.25f;

    [Header("溜め")]
    [Tooltip("溜めていないときの明るさ。")]
    [Range(0f, 1f)] public float idleBrightness = 0.55f;

    [Tooltip("溜めきったときの回転の倍率。")]
    [Min(1f)] public float chargeSpinMultiplier = 3f;

    [Header("発動の閃光")]
    [Tooltip("撃った瞬間に、明るさへ足す量のピーク（ピーク = 平時 + (この値 − 1)）。\n\n"
        + "平時の明るさ（idleBrightness）を暗めに置いてあるので、見た目は数字よりずっと強く光る。"
        + "眩しすぎるときは、この値か flashColor を下げる。")]
    [Min(1f)] public float flashPeakMultiplier = 3.2f;

    [Min(0.02f)] public float flashDecaySeconds = 0.25f;

    [Tooltip("撃った瞬間に円がぽこっと膨らむ割合。")]
    [Range(0f, 0.6f)] public float scalePunch = 0.22f;

    [Min(0.02f)] public float scalePunchSeconds = 0.09f;

    [Tooltip("撃った瞬間に回転が一瞬だけ速くなる量（度/秒）。")]
    [Min(0f)] public float pulseSpinKickDegrees = 70f;

    [Tooltip("全力の閃光を、この間隔より近づけない。近すぎると弱める（点滅しすぎない）。")]
    [Min(0f)] public float minFlashIntervalSeconds = 0.06f;

    [Tooltip("連射中の 1 発ごとの閃光の強さ（0〜1）。速いほどこの値へ寄る。連射中も 1 発ごとに点滅させる。\n\n毎発全力で光らせると、ガトリングは目に刺さる点滅になる。")]
    [Range(0f, 1f)] public float rapidFlashAmplitude = 0.85f;

    [Tooltip("連射中の閃光の残り方。撃つ間隔に対する割合で、小さいほど 1 発ごとにくっきり点滅する。\n\n"
        + "0.4 なら、0.07 秒おき（毎秒 14 発）の連射で閃光は約 0.03 秒で消え、次の 1 発までに暗くなる。")]
    [Range(0.1f, 1f)] public float rapidBlinkDecayFraction = 0.4f;

    [Tooltip("連射中、発と発のあいだの明るさ。低いほど点滅がはっきりする（平時の明るさは idleBrightness）。")]
    [Range(0f, 1f)] public float rapidBaseBrightness = 0.35f;

    [Tooltip("撃った瞬間に広がる衝撃の輪（細い輪の絵）。空なら出さない。")]
    public Texture2D shockwaveTexture;

    [Header("連射中の回転")]
    [Tooltip("連射が 1 発/秒 速くなるごとに足す回転（度/秒）。撃つ速さは魔法陣が合図の間隔から測るので、加速するガトリングなら自然に速く回る。")]
    [Min(0f)] public float sustainSpinPerShotRate = 55f;

    [Min(0f)] public float maxSustainSpinDegrees = 900f;

    [Header("光")]
    public Color lightColor = new Color(0.55f, 0.85f, 1f, 1f);
    [Min(0f)] public float lightPeakIntensity = 3.5f;
    [Min(0.5f)] public float lightRange = 4f;

    [Header("照準を隠さない")]
    [Tooltip("円の中心が画面の照準の近くにあるときの、濃さの下限（0〜1）。\n\n"
        + "銃口は画面中央の十字の手前にあるので、濃いまま重なると狙う先が見えなくなる。"
        + "1 にすると薄めない。")]
    [Range(0f, 1f)] public float alphaNearCrosshair = 0.45f;
}
