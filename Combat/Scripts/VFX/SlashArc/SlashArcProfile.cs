using System.Collections.Generic;
using UnityEngine;

/// <summary>武器が剣筋の色を決めたいとき実装する（刀: レア度の刃文の色）。</summary>
public interface ISlashArcTint
{
    bool TryGetSlashArcTint(out Color tint);
}

/// <summary>
/// 武器ごとの剣筋の設定（2026-10-11）。<see cref="ItemData.slashArcProfile"/> に入れると、その武器の 1〜3 段目に剣筋が出る。
/// <para>
/// 段ごとの「剣筋の面・中心・半径・角度・出す時間」は、<see cref="WeaponSlashArcDriver"/> の記録モードで
/// 実際の振り（刀身の切っ先の軌道）から自動で求めて書き込む。キャラの向きを基準に置くので、どの角度から見ても同じ剣筋になる。
/// 形はきれいな円弧に整える（軌道そのものはなぞらない）。見た目の値は武器全体で共通。
/// </para>
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/VFX/Slash Arc Profile", fileName = "SlashArc_")]
public sealed class SlashArcProfile : ScriptableObject
{
    [System.Serializable]
    public class Stroke
    {
        [Tooltip("どの振りから求めたか（記録モードが書く）")]
        public string label;
        [Tooltip("コンボの段（0 = 1 段目）")]
        public int comboStage;
        [Tooltip("出し始める時間（段の正規化時間）。刀身が走り出す所")]
        public float startN = 0.1f;
        [Tooltip("振り終わる時間（段の正規化時間）")]
        public float endN = 0.2f;
        [Tooltip("円弧の中心（キャラ基準 m。x 右・y 上・z 前。キャラの左右の向きだけ使う）")]
        public Vector3 center;
        [Tooltip("円弧の面の向き（キャラ基準）。ローカル X = 振り始めの方向、Y = 面の法線、角度は振る向きに増える")]
        public Vector3 euler;
        [Tooltip("切っ先の半径（m）")]
        public float radius = 1.2f;
        [Tooltip("刀身の根元の半径（m）。帯の太さ = radius − innerRadius")]
        public float innerRadius = 0.5f;
        [Tooltip("振った角度（度）")]
        public float spanDeg = 150f;
        [Tooltip("振りの長さ（秒）。先頭が走りきる時間")]
        public float drawSeconds = 0.08f;
        [Tooltip("面からの高さ（m）を弧の進み s（0〜1）の 3 次式で: h = x·s³ + y·s² + z·s + w。上がったり下がったりする振り（2 段目など）に合わせる")]
        public Vector4 heightCoeffs;
        [Tooltip("刀身が弧のどこにいるか: 横 = 段の正規化時間、縦 = 弧の進み（0〜1）。剣筋の先頭をこれで刀身に合わせる")]
        public AnimationCurve progress = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        [Tooltip("あてはめのずれ（cm、最大 / 平均）")]
        public Vector2 fitErrorCm;
        [Tooltip("記録モードで求めた値か")]
        public bool baked;
    }

    [Header("剣筋（段ごと。記録モードで書き込む）")]
    public List<Stroke> strokes = new List<Stroke>();

    [Header("形（武器全体）")]
    [Tooltip("振った角度を前後にこの割合だけ伸ばす（勢いを大きく見せる）")]
    [Range(0f, 0.5f)] public float spanOvershoot = 0.12f;
    [Tooltip("半径の倍率")]
    [Range(0.5f, 2f)] public float radiusScale = 1.06f;
    [Tooltip("帯の太さの倍率と、最小・最大（m）")]
    [Range(0.2f, 2f)] public float widthScale = 0.9f;
    public float minWidth = 0.22f, maxWidth = 0.75f;
    [Tooltip("帯を円すい状に傾ける量（太さの割合）。平らな帯は面を真横から見ると線になるので、厚みを持たせる。向きはキャラの後ろ上（カメラが居やすい側）")]
    [Range(0f, 1.2f)] public float coneTilt = 0.55f;

    [Header("時間")]
    [Tooltip("振りの長さの下限・上限（秒）")]
    public float minDrawSeconds = 0.05f, maxDrawSeconds = 0.12f;
    [Tooltip("振り終わってから消えきるまで（秒）")]
    [Range(0.05f, 0.6f)] public float fadeSeconds = 0.22f;
    [Tooltip("消えるときに外へ広がる量（半径の割合）")]
    [Range(0f, 0.5f)] public float expand = 0.1f;

    [Header("色（武器が ISlashArcTint を持てばその色）")]
    public Color tint = new Color(0.8f, 0.88f, 1f, 1f);
    [Tooltip("芯（先端・外側の縁）の明るさ")]
    [Range(0f, 16f)] public float coreIntensity = 7f;
    [Tooltip("縁の明るさ")]
    [Range(0f, 8f)] public float edgeIntensity = 2.2f;
    [Tooltip("内側の明るさ")]
    [Range(0f, 4f)] public float bodyIntensity = 0.7f;
    [Tooltip("内側を寄せる色と割合（白い刃でも奥行きが出るように）")]
    public Color bodyShift = new Color(0.32f, 0.5f, 1f, 1f);
    [Range(0f, 1f)] public float bodyShiftMix = 0.45f;
    [Tooltip("下地（暗い層）の色と濃さ。明るい床でも形が読めるように")]
    public Color underlayColor = new Color(0.02f, 0.03f, 0.08f, 0.5f);

    [Header("火花")]
    [Range(0, 80)] public int sparkCount = 28;
    public float sparkSpeed = 3.2f;
    public float sparkLifetime = 0.22f;
    public float sparkSize = 0.03f;
    [Range(0f, 16f)] public float sparkIntensity = 5f;

    [Header("材質")]
    [Tooltip("本体（DIMAZE/SlashArc、_Layer = 1、足し算）")]
    public Material arcMaterial;
    [Tooltip("下地（DIMAZE/SlashArc、_Layer = 0、半透明）")]
    public Material underlayMaterial;
    [Tooltip("火花（DIMAZE/SlashSpark）")]
    public Material sparkMaterial;

    public Stroke FindStroke(int comboStage)
    {
        for (int i = 0; i < strokes.Count; i++)
            if (strokes[i] != null && strokes[i].comboStage == comboStage)
                return strokes[i];
        return null;
    }

    public Stroke GetOrAddStroke(int comboStage)
    {
        Stroke s = FindStroke(comboStage);
        if (s != null)
            return s;
        s = new Stroke { comboStage = comboStage };
        strokes.Add(s);
        strokes.Sort((a, b) => a.comboStage.CompareTo(b.comboStage));
        return s;
    }
}
