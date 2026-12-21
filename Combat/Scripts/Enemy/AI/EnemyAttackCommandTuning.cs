using UnityEngine;

/// <summary>
/// 敵の「攻撃命令」抽選パラメータを1か所で調整する。
/// <see cref="EnemyNavMeshSimpleTwinDriver"/> の Attack Command Tuning に割り当てる。
/// </summary>
[CreateAssetMenu(fileName = "EnemyAttackCommandTuning", menuName = "Combat/Enemy Attack Command Tuning")]
public class EnemyAttackCommandTuning : ScriptableObject
{
    [Header("攻撃命令の抽選")]
    [Tooltip("待ち時間到来時に攻撃命令を出す確率（0〜1）。")]
    [SerializeField, Range(0f, 1f)] float issueProbability = 0.62f;
    [Tooltip("抽選までの最短〜最長秒（毎回ランダム）。")]
    [SerializeField, Min(0.05f)] float randomIssueMinDelay = 0.22f;
    [SerializeField, Min(0.05f)] float randomIssueMaxDelay = 0.85f;
    [Tooltip("攻撃成功後、次の抽選までの最短〜最長秒。")]
    [SerializeField, Min(0.2f)] float reRollAfterStrikeMinSeconds = 1.3f;
    [SerializeField, Min(0.2f)] float reRollAfterStrikeMaxSeconds = 2.6f;

    public float IssueProbability => issueProbability;
    public float RandomIssueMinDelay => randomIssueMinDelay;
    public float RandomIssueMaxDelay => randomIssueMaxDelay;
    public float ReRollAfterStrikeMinSeconds => reRollAfterStrikeMinSeconds;
    public float ReRollAfterStrikeMaxSeconds => reRollAfterStrikeMaxSeconds;

    public void ApplyTo(EnemyNavMeshSimpleTwinDriver driver)
    {
        if (driver == null)
            return;

        driver.ConfigureAttackCommandTuning(
            issueProbability,
            randomIssueMinDelay,
            randomIssueMaxDelay,
            reRollAfterStrikeMinSeconds,
            reRollAfterStrikeMaxSeconds);
    }
}
