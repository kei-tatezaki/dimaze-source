using UnityEngine;

/// <summary>
/// 魔力の杭の数値と音（2026-11-09）。Resources/MagicStake/MagicStakeSettings に 1 つ置く。
/// 設計: claude.ai の Project の design/移動の作り直し_ジャンプ・杭・回避廃止_設計.md
/// </summary>
[CreateAssetMenu(fileName = "MagicStakeSettings", menuName = "DIMAZE/Magic Stake Settings")]
public sealed class MagicStakeSettings : ScriptableObject
{
    [Header("投げる")]
    [Tooltip("投げる速さ（m/秒）")]
    public float throwSpeed = 42f;
    [Tooltip("飛んでいる間の重力（m/秒²）。小さいほどまっすぐ飛ぶ")]
    public float throwGravity = 5f;
    [Tooltip("狙いの最大距離（m）。照準の先がこれより遠いと、この距離の点へ投げる")]
    public float aimMaxDistance = 60f;
    [Tooltip("狙った点にまっすぐ届く距離（m・2026-11-10）。これより遠いと、重力のぶんを足しきれずに手前へ落ちる")]
    public float throwAccurateDistance = 18f;
    [Tooltip("飛んでいられる最大時間（秒）。何にも当たらなければ消える")]
    public float maxFlightSeconds = 2.5f;
    [Tooltip("敵に当たったときのダメージ（豆鉄砲）")]
    public float enemyDamage = 8f;

    [Header("食いつく（R）")]
    [Tooltip("スペルイーターが杭に食いつける最大距離（m）")]
    public float biteRange = 12f;
    [Tooltip("照準の中心から何度以内の杭に食いつくか")]
    public float biteAimDegrees = 9f;

    [Header("引っ張る")]
    [Tooltip("引っ張られる最高速（m/秒）")]
    public float pullMaxSpeed = 30f;
    [Tooltip("最高速に乗るまでの時間（秒）")]
    public float pullRampSeconds = 0.14f;
    [Tooltip("食いついてから動き出すまでの間（秒）。口が閉じる一瞬")]
    public float pullWindupSeconds = 0.08f;
    [Tooltip("引っ張りの最大時間（秒）")]
    public float pullMaxSeconds = 1.4f;
    [Tooltip("着いたときの跳ね上がり（m/秒）")]
    public float arriveUpVelocity = 6.5f;
    [Tooltip("着いたあとに残す水平の勢い（m/秒）")]
    public float arriveCarrySpeed = 6f;
    [Tooltip("着いたとき、引かれていた勢いのうち「刺さった面に沿う向き」をどれだけ残すか（2026-11-09 本人「横から吸ったらその方向のまま飛ぶ」）。面に向かう成分は消える＝正面から食いつけば止まり、横から食いつけば沿って飛び続ける")]
    [Range(0f, 1.2f)] public float arriveCarryKeep = 0.85f;
    [Tooltip("残す勢いの上限（m/秒）")]
    public float arriveCarryMax = 28f;
    [Header("魔法の杭（2026-11-10 本人「杭を打つ魔法にしよう」）")]
    [Tooltip("ON なら杭を投げても減らない（魔法）。アイテムの杭もそのまま使える")]
    public bool infiniteStakes = true;
    [Tooltip("飛んでいる杭にも食いつける（投げてすぐ R で、杭を追いかけて飛ぶ）")]
    public bool biteFlyingStake = true;
    [Tooltip("空中で杭を構えている間の時間の速さ（狙いやすくするスロー。1 で無し）")]
    [Range(0.1f, 1f)] public float airAimTimeScale = 0.45f;
    [Tooltip("1 回の空中で使えるスローの長さ（実時間の秒）")]
    public float airAimSlowMaxSeconds = 1.5f;

    [Header("回復の結晶（2026-11-10）")]
    [Tooltip("結晶に着いたとき残す勢いの割合（杭より小さく。結晶ごとに狙い直させる）")]
    [Range(0f, 1.2f)] public float anchorCarryKeep = 0.35f;
    [Tooltip("結晶に着いたときの跳ね上がり（m/秒）")]
    public float anchorArriveUpVelocity = 8f;
    [Tooltip("杭のどこへ向かうか: 杭から壁の外へ（m）")]
    public float arriveOutFromWall = 0.6f;
    [Tooltip("杭のどこへ向かうか: 杭より下に足が来る高さ（m）。手が杭に届く高さ")]
    public float arriveFeetBelow = 1.35f;

    [Header("音")]
    public AudioClip throwClip;
    public AudioClip stickClip;
    public AudioClip enemyHitClip;
    public AudioClip biteClip;
    public AudioClip pullClip;
    public AudioClip arriveClip;

    static MagicStakeSettings s_cached;
    public static MagicStakeSettings Get()
    {
        if (s_cached == null)
            s_cached = Resources.Load<MagicStakeSettings>("MagicStake/MagicStakeSettings");
        if (s_cached == null)
            s_cached = CreateInstance<MagicStakeSettings>();
        return s_cached;
    }
}
