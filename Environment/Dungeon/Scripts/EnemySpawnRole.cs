namespace DungeonGen
{
    /// <summary>
    /// 敵のスポーン役割。
    ///
    /// 【重要】現在まともに実装されているのは <see cref="Trash"/> だけ。
    /// 抽選側（DungeonDangerSpawnCatalog.TryRollEntry → RollWeightedEntry）は
    /// Trash 決め打ちで、Wanderer / Gatekeeper は一度も参照されない。
    /// カタログで設定しても**その敵は永久に出現しない**ので注意。
    ///
    /// Boss はこの enum とは別経路（DungeonLayerProfile.bossRoomPrefab /
    /// DungeonBossRoomDirector）で処理されており、ここでは使われていない。
    /// </summary>
    public enum EnemySpawnRole
    {
        /// <summary>部屋のティア別スロットで配置される通常敵。現状これだけが機能する。</summary>
        Trash = 0,

        /// <summary>【未実装】層を徘徊する強敵枠。設定しても抽選されない。</summary>
        Wanderer = 1,

        /// <summary>【未実装】階段前・宝箱前の門番枠。設定しても抽選されない。</summary>
        Gatekeeper = 2,

        /// <summary>【未使用】ボスは別経路で処理される。</summary>
        Boss = 3,
    }
}
