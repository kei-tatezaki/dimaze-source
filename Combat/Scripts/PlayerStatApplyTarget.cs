/// <summary>
/// 割り振りポイントが <see cref="UnitStats"/> のどのボーナスへ入るか。
///
/// 数値は .asset に int でシリアライズされているため、明示的に固定すること。
/// 2 は廃止した Magic の欠番。詰めると Defense/MaxHp/Stamina が繰り上がって
/// PlayerStatCatalog_Default.asset の既存データが壊れるので、埋めも詰めもしない。
/// </summary>
public enum PlayerStatApplyTarget
{
    Attack = 0,
    MoveSpeed = 1,
    // 2 = 欠番（旧 Magic）
    Defense = 3,
    MaxHp = 4,
    Stamina = 5,
}
