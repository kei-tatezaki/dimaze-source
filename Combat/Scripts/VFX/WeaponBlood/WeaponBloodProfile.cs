using System;
using UnityEngine;

/// <summary>
/// 武器に付く血の設定（2026-10-11）。<see cref="ItemData.bloodProfile"/> に入れた武器だけ血が付く。
/// <para>
/// 斬った敵の血（<see cref="EnemyBloodProfile"/> の色。「血を出す」がオフの敵では付かない）が刃に溜まる。
/// 当てるほど増え（最大 1）、<see cref="flings"/> の区間（血振り）で切っ先の速さに合わせて刃から飛ぶ。
/// 区間が無い武器は <see cref="decayPerSecond"/> で薄れ、<see cref="dripsPerSecondAtFull"/> で滴が落ちる。
/// </para>
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/VFX/武器に付く血 (WeaponBloodProfile)", fileName = "WeaponBlood_")]
public sealed class WeaponBloodProfile : ScriptableObject
{
    [Serializable]
    public sealed class FlingWindow
    {
        public string label;
        [Tooltip("段（0 = 1 撃目）")]
        public int comboStage;
        [Tooltip("区間の始まり（段の再生位置 0〜1）")]
        [Range(0f, 1f)] public float startN;
        [Tooltip("区間の終わり（段の再生位置 0〜1）")]
        [Range(0f, 1f)] public float endN;
        [Tooltip("切っ先がこの速さ（m/s、キャラから見て）を超えている間だけ飛ばす")]
        public float minTipSpeed = 8f;
        [Tooltip("この区間で落とす血の割合（1 = 全部）")]
        [Range(0f, 1f)] public float clearAmount = 1f;
    }

    [Header("付き方")]
    [Tooltip("1 回当てたときに増える量（最大 1）")]
    [Range(0f, 1f)] public float coatPerHit = 0.34f;
    [Tooltip("3 撃目など強い攻撃で増える量")]
    [Range(0f, 1f)] public float coatPerHeavyHit = 0.5f;
    [Tooltip("1 秒に薄れる量。0 なら血振りまで残る")]
    [Min(0f)] public float decayPerSecond = 0f;
    [Tooltip("刃の根元（0）〜切っ先（1）のどこに付くか")]
    public Vector2 bladeRange = new Vector2(0.04f, 1.02f);
    [Tooltip("0 = 刃全体にむら、1 = 切っ先側から付く")]
    [Range(0f, 1f)] public float tipBias = 0.55f;
    [Tooltip("違う色の血が付いたとき、新しい色へ寄せる割合")]
    [Range(0f, 1f)] public float colorMix = 0.6f;

    [Header("血振り（区間で刃から飛ぶ）")]
    public FlingWindow[] flings = new FlingWindow[0];
    [Tooltip("全部付いた刃から、区間 1 回で飛ぶ粒の数")]
    [Min(0)] public int dropletsAtFullCoat = 70;
    [Tooltip("区間の血を、切っ先がこの距離（m）動くあいだに配って飛ばす")]
    [Min(0.05f)] public float flingPathMeters = 1.1f;
    [Tooltip("粒の速さ = 刃のその点の速さ × これ")]
    public float dropletSpeedScale = 0.8f;
    [Tooltip("粒の速さのばらつき（m/s）")]
    public float dropletSpread = 1.4f;
    public Vector2 dropletSize = new Vector2(0.02f, 0.055f);
    public Vector2 dropletLifetime = new Vector2(0.45f, 0.85f);

    [Header("滴（血振りの無い武器）")]
    [Tooltip("全部付いているとき、1 秒に切っ先から落ちる滴の数")]
    [Min(0f)] public float dripsPerSecondAtFull = 0f;

    [Header("床の血")]
    [Tooltip("飛んだ粒が床や壁に当たったら小さな血の跡を残す")]
    public bool dropletsLeaveDecals = true;
    [Min(0.05f)] public float decalScale = 0.3f;

    [Header("見た目")]
    [Tooltip("刃に重ねる素材（DIMAZE/WeaponBlood）")]
    public Material coatMaterial;
    [Tooltip("飛ぶ粒の素材（パーティクル・頂点色を使うもの）")]
    public Material dropletMaterial;
    [Tooltip("刃に付いた血の暗さ（乾いて黒ずむ感じ）")]
    [Range(0f, 1f)] public float coatDarken = 0.45f;

    public FlingWindow FindFling(int stage, float n)
    {
        if (flings == null)
            return null;
        for (int i = 0; i < flings.Length; i++)
        {
            FlingWindow w = flings[i];
            if (w != null && w.comboStage == stage && n >= w.startN && n <= w.endN)
                return w;
        }
        return null;
    }
}
