using DungeonGen;
using UnityEngine;

/// <summary>
/// 層の目標。層に入るたびに作り直す。
///
///   1. 鍵を手に入れろ … 鍵が要る層だけ。鍵を持った瞬間に終わる
///   2. 次の層へ向かえ … 上りゲートで上がったら終わる
///
/// 鍵の有無は <see cref="FloorKeyState"/> をそのまま見る（数えない）。
/// 鍵持ちを置けなかった層は施錠されないので、1 は飛ばして 2 から出る。
/// </summary>
public static class FloorQuests
{
    public const string IdPrefix = "floor.";

    static bool s_bridged;

    /// <summary>DungeonRunController が層の鍵を置き終えた直後に呼ぶ。</summary>
    public static void BeginForLayer(int depth)
    {
        EnsureBridge();
        QuestLog.AbandonCategory(QuestCategory.Floor);

        // 見出しは付けない（層の番号はミニマップの上に出ている）
        var def = new QuestDefinition(IdPrefix + depth, QuestCategory.Floor, null);

        def.AddStep(new QuestStepDefinition("quest.floor.get_key")
            .Skip(() => !FloorKeyState.IsLayerLocked)
            .With(new ConditionObjective(() => FloorKeyState.HasKey && FloorKeyState.CurrentDepth == depth)));

        def.AddStep(new QuestStepDefinition("quest.floor.ascend")
            .With(new SignalCountObjective(QuestSignalTypes.FloorAscended, depth.ToString())));

        QuestLog.Begin(def);
    }

    /// <summary>ダンジョンを離れるとき（拠点・タイトル・死亡）。</summary>
    public static void EndAll() => QuestLog.AbandonCategory(QuestCategory.Floor);

    /// <summary>今あるゲーム側のイベントを、クエストの出来事へ翻訳する。</summary>
    static void EnsureBridge()
    {
        if (s_bridged)
            return;
        FloorKeyState.Changed += HandleKeyChanged;
        s_bridged = true;
    }

    static void HandleKeyChanged() =>
        QuestSignals.Raise(QuestSignalTypes.FloorKeyChanged, FloorKeyState.CurrentDepth);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        // FloorKeyState.Changed 側も Play 開始時に null にならないので、ここで外しておく
        if (s_bridged)
            FloorKeyState.Changed -= HandleKeyChanged;
        s_bridged = false;
    }
}
