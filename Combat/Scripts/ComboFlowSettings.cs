using UnityEngine;

/// <summary>
/// 流れ（コンボ）の数値。遊びながら直せるように全部ここへ出す。
/// 置き場所は Resources/ComboFlowSettings.asset。無ければ既定値で動く。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Combo Flow Settings", fileName = "ComboFlowSettings")]
public class ComboFlowSettings : ScriptableObject
{
    [Header("段が上がる点数")]
    [SerializeField, Min(1)] int stage1Points = 2;
    [SerializeField, Min(1)] int stage2Points = 5;
    [SerializeField, Min(1)] int stage3Points = 9;

    [Tooltip("段4以降の点数。菱形は3つのままで、ここから先は色で伝える。増やせばいくらでも段を足せる。")]
    [SerializeField] int[] higherStagePoints = { 14, 20, 27, 35, 44, 54, 65 };

    [Header("猶予（秒）")]
    [Tooltip("最後に振った・当てた・吸収してからこの秒数で流れが終わる。ポーズ中は進まない。")]
    [SerializeField, Min(0.1f)] float graceSeconds = 3f;

    [Header("点の入り方")]
    [SerializeField, Min(0)] int pointsPerHit = 1;
    [SerializeField, Min(0)] int pointsPerAbsorb = 2;

    [Header("会心率（続くほど会心が出やすくなる）")]
    [Tooltip("2026-10-12: 流れでは火力は増えない。増えるのは会心率だけ。1点ごとに上がる会心率。0.02 なら 1 点で +2%。\n会心の倍率はダウン中の一撃と同じ（DamageHitContext.CriticalMultiplier）。")]
    [SerializeField, Range(0f, 1f)] float critChancePerPoint = 0.02f;
    [Tooltip("会心率の上限。")]
    [SerializeField, Range(0f, 1f)] float maxCritChance = 0.3f;

    [Header("音")]
    [Tooltip("段が上がる音・途切れる音を鳴らす。波形はコードで作るので素材は要らない。")]
    [SerializeField] bool enableSounds = true;

    [Tooltip("段が上がる音の大きさ。")]
    [SerializeField, Range(0f, 1f)] float stageUpVolume = 0.5f;

    [Tooltip("被弾で途切れた音の大きさ。")]
    [SerializeField, Range(0f, 1f)] float breakVolume = 0.4f;

    [Tooltip("時間切れで締まった音の大きさ。0 で鳴らさない。")]
    [SerializeField, Range(0f, 1f)] float confirmVolume = 0.22f;

    public float GraceSeconds => graceSeconds;
    public bool EnableSounds => enableSounds;
    public float StageUpVolume => stageUpVolume;
    public float BreakVolume => breakVolume;
    public float ConfirmVolume => confirmVolume;
    public int PointsPerHit => pointsPerHit;
    public int PointsPerAbsorb => pointsPerAbsorb;

    /// <summary>段の最大値。色の段数はこれに合わせる。</summary>
    public int MaxStage => 3 + (higherStagePoints != null ? higherStagePoints.Length : 0);

    /// <summary>点数から段を出す。0 から <see cref="MaxStage"/> まで。</summary>
    public int ResolveStage(int points)
    {
        if (higherStagePoints != null)
        {
            for (int i = higherStagePoints.Length - 1; i >= 0; i--)
            {
                if (points >= higherStagePoints[i])
                    return 4 + i;
            }
        }

        if (points >= stage3Points)
            return 3;
        if (points >= stage2Points)
            return 2;
        if (points >= stage1Points)
            return 1;
        return 0;
    }

    /// <summary>点数から会心率（0〜1）を出す。</summary>
    public float ResolveCritChance(int points)
    {
        if (points <= 0)
            return 0f;
        return Mathf.Min(maxCritChance, critChancePerPoint * points);
    }
}
