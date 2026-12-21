/// <summary>
/// タイトルシーンから PersistentBootstrap 起動時に「最初に読み込むコンテンツシーン」を伝える。
/// </summary>
public static class TitleSceneIntent
{
    /// <summary>Build Settings のシーン名と一致させる。</summary>
    public const string TitleScene = "TitleScene";

    public static string ContentScene { get; private set; }

    /// <summary>
    /// ContentScene だけを消す。<see cref="PendingAutoNewGameSlot"/> は
    /// タイトル遷移を跨いで生き残る必要があるため、ここでは消さないこと。
    /// </summary>
    public static void Clear()
    {
        ContentScene = null;
    }

    /// <summary>
    /// static 状態はドメインリロードを切ると Play 停止後も残る。
    /// 「起動していきなり New Game」のような事故を防ぐため明示的に初期化する。
    /// </summary>
    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        ContentScene = null;
        PendingAutoNewGameSlot = NoAutoNewGameSlot;
        PendingAutoNewGameDifficulty = RunDifficulty.Hard;
        PendingAutoContinueSlot = NoAutoNewGameSlot;
    }

    public const int NoAutoNewGameSlot = -1;

    /// <summary>
    /// ゲームオーバー画面の「新しく始める」用。タイトル UI を出さずに即 New Game させたいスロット。
    /// 負値なら要求なし。
    /// </summary>
    /// <remarks>
    /// ゲームオーバー画面から直接 StartNewGame + ギルド遷移をすると、死亡ステートの Animator や
    /// 残存する仲間など前ランの状態を引き継いでしまう。既存の New Game 経路（タイトル → ギルド）を
    /// そのまま再利用するために、意図だけをここに残してタイトルシーンを素通りさせる。
    /// </remarks>
    public static int PendingAutoNewGameSlot { get; private set; } = NoAutoNewGameSlot;

    /// <summary>
    /// 直前のランと同じ難易度。ゲームオーバーからの「新しく始める」は
    /// 難易度選択をもう一度出さずに、同じ重さで即やり直させる。
    /// </summary>
    public static RunDifficulty PendingAutoNewGameDifficulty { get; private set; } = RunDifficulty.Hard;

    public static void RequestAutoNewGame(int slotIndex, RunDifficulty difficulty = RunDifficulty.Hard)
    {
        PendingAutoNewGameSlot = slotIndex;
        PendingAutoNewGameDifficulty = difficulty;
    }

    /// <summary>要求を読み取り、同時に消費する。二重発火を防ぐため必ずこちらを使うこと。</summary>
    public static int ConsumeAutoNewGameSlot()
    {
        int slot = PendingAutoNewGameSlot;
        PendingAutoNewGameSlot = NoAutoNewGameSlot;
        return slot;
    }

    /// <summary>
    /// EASY の死亡画面の「やり直す」用。タイトル UI を出さずに、そのスロットを Continue させる。
    /// 負値なら要求なし。
    /// </summary>
    /// <remarks>
    /// Continue はファイル（最後に層・拠点に入ったときの保存）を読み直すので、
    /// 持ち物・スキル・所持金も、やめて再開したときとまったく同じ状態に戻る。
    /// 「新しく始める」と同じ理由で、死亡したシーンから直接遷移せずタイトルを素通りさせる。
    /// </remarks>
    public static int PendingAutoContinueSlot { get; private set; } = NoAutoNewGameSlot;

    public static void RequestAutoContinue(int slotIndex)
    {
        PendingAutoContinueSlot = slotIndex;
    }

    /// <summary>要求を読み取り、同時に消費する。</summary>
    public static int ConsumeAutoContinueSlot()
    {
        int slot = PendingAutoContinueSlot;
        PendingAutoContinueSlot = NoAutoNewGameSlot;
        return slot;
    }
}
