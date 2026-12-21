/// <summary>
/// 敵の移動を一時的に握るコンポーネント。
/// <see cref="EnemyNavMeshSimpleTwinDriver"/> は、同じ敵にこれを実装した部品があり
/// <see cref="OwnsLocomotion"/> が true のあいだ、エージェントに触らず攻撃命令も出さない。
/// </summary>
public interface IEnemyLocomotionOwner
{
    bool OwnsLocomotion { get; }
}
