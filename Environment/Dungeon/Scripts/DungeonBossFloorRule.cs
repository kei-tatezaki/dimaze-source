namespace DungeonGen
{
    /// <summary>
    /// 「何階がボス層か」の判定をシーンに依存せず参照できるようにする共有ルール。
    ///
    /// <see cref="DungeonRunController"/> は Inspector の bossFloorInterval を
    /// <see cref="Interval"/> へ公開する。ダンジョンがまだロードされていない場面
    /// （拠点からの出撃演出など）では <see cref="DefaultInterval"/> が使われる。
    /// </summary>
    public static class DungeonBossFloorRule
    {
        /// <summary>DungeonRunController が未初期化のときに使う既定値。</summary>
        public const int DefaultInterval = 5;

        /// <summary>
        /// 体験版だけのボス層の間隔（2026-10-20 本人「1層と2層だけにして…3層目で5層になるように」）。
        /// 1 層 → 2 層 → 3 層目がボス層（マジャクの登場で体験版が終わる）。
        /// 0 にすると Inspector の bossFloorInterval（製品版と同じ 5 層ごと）に戻る。
        /// </summary>
#if DIMAZE_DEMO
        public static int DemoInterval = 3;
#else
        public static int DemoInterval = 0;
#endif

        static int interval = DemoInterval > 0 ? DemoInterval : DefaultInterval;

        /// <summary>ボス層の間隔。0 以下でボス層なし。</summary>
        public static int Interval
        {
            get => DemoInterval > 0 ? DemoInterval : interval;
            set => interval = value;
        }

        /// <summary>
        /// 深度（0 始まり）がボス層か。<c>(depth + 1) % Interval == 0</c>。
        /// </summary>
        public static bool IsBossDepth(int depth) =>
            Interval > 0 && ((depth + 1) % Interval) == 0;

        /// <summary>
        /// 階層番号（1 始まり。UI 表示と同じ数え方）がボス層か。
        /// 間隔 5 なら 5F / 10F / 15F… が該当する。
        /// </summary>
        public static bool IsBossFloorNumber(int floorNumber) =>
            Interval > 0 && floorNumber > 0 && (floorNumber % Interval) == 0;
    }
}
