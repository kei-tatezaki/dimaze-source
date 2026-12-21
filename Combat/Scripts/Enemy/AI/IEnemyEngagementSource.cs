/// <summary>
/// 「今プレイヤーと交戦しているか」を教える AI（GorotsukiCombatAI 型の 1 本の AI）。
/// 狂化・ステップ回避・構えなどの付け足し部品は、<see cref="EnemyEngagementBrain"/> が無い敵ではこれを見る。
/// </summary>
public interface IEnemyEngagementSource
{
    bool IsEngagedWithPlayer { get; }
}

/// <summary>
/// 「今、自分の攻撃（溜め〜振り終わり）の最中か」を教える AI。
/// ステップ回避などの付け足し部品は、これが true の間は体を動かさない ――
/// 振りの途中で横へ飛ぶと、モーションが消えたまま当たり判定だけ出る（何に斬られたか分からない）。
/// </summary>
public interface IEnemyAttackBusySource
{
    bool IsAttackBusy { get; }
}
