using System;
using System.Collections.Generic;

/// <summary>
/// クエストの種類。「今やること」はこの順（Floor → Main → Sub）で選ぶ。
/// 数値はまだセーブに書いていないが、書くときに備えて固定しておく。
/// </summary>
public enum QuestCategory
{
    Main = 0,
    Sub = 1,

    /// <summary>層の中だけの目標。層に入るたびに作り直し、セーブしない。</summary>
    Floor = 2,
}

/// <summary>
/// クエスト 1 本の定義。段階（Step）を順に進める。
///
/// 今はコードで組み立てている（層の目標は層の番号で中身が変わるため）。
/// メイン／サブを足すときは、同じ形の ScriptableObject から作れば済む。
/// </summary>
public sealed class QuestDefinition
{
    public string Id;
    public QuestCategory Category;

    /// <summary>同じ種類の中での優先度。小さいほど先に「今やること」になる。</summary>
    public int Priority;

    /// <summary>見出しの文言キー（GameStrings）。</summary>
    public string TitleKey;
    public object[] TitleArgs;

    public readonly List<QuestStepDefinition> Steps = new List<QuestStepDefinition>();

    public QuestDefinition(string id, QuestCategory category, string titleKey, params object[] titleArgs)
    {
        Id = id;
        Category = category;
        TitleKey = titleKey;
        TitleArgs = titleArgs;
    }

    public QuestDefinition AddStep(QuestStepDefinition step)
    {
        Steps.Add(step);
        return this;
    }

    public string ResolveTitle() => QuestText.Resolve(TitleKey, TitleArgs);
}

/// <summary>
/// 段階 1 つ。中の目標が<b>全部</b>終わったら次の段階へ進む。
/// </summary>
public sealed class QuestStepDefinition
{
    /// <summary>「今やること」として出す文言キー。</summary>
    public string TextKey;
    public object[] TextArgs;

    public readonly List<QuestObjective> Objectives = new List<QuestObjective>();

    /// <summary>true を返す間はこの段階を飛ばす（例: 鍵の無い層では「鍵を手に入れろ」を出さない）。</summary>
    public Func<bool> SkipIf;

    public QuestStepDefinition(string textKey, params object[] textArgs)
    {
        TextKey = textKey;
        TextArgs = textArgs;
    }

    public QuestStepDefinition With(QuestObjective objective)
    {
        Objectives.Add(objective);
        return this;
    }

    public QuestStepDefinition Skip(Func<bool> skipIf)
    {
        SkipIf = skipIf;
        return this;
    }

    public string ResolveText() => QuestText.Resolve(TextKey, TextArgs);
}

/// <summary>目標 1 つの進み具合。定義とは分けて持つ（同じ定義を何度でも使えるように）。</summary>
public sealed class QuestObjectiveState
{
    public int Count;
}

/// <summary>目標の土台。種類を増やすときはこれを継承する。</summary>
public abstract class QuestObjective
{
    /// <summary>達成に要る数（表示用）。</summary>
    public virtual int Required => 1;

    /// <summary>出来事を受け取ったとき。数える目標はここで数を足す。</summary>
    public virtual void OnSignal(in QuestSignal signal, QuestObjectiveState state) { }

    public abstract bool IsComplete(QuestObjectiveState state);
}

/// <summary>
/// 状態を見る目標（「鍵を持っている」「第 3 層にいる」など）。
/// 数えないので、ロード直後や途中から始めても正しく判定できる。
/// </summary>
public sealed class ConditionObjective : QuestObjective
{
    readonly Func<bool> condition;

    public ConditionObjective(Func<bool> condition) => this.condition = condition;

    public override bool IsComplete(QuestObjectiveState state) => condition != null && condition();
}

/// <summary>
/// 出来事を数える目標（「〇〇を 5 体倒す」など）。
/// subject が空なら種類だけ見る。
/// </summary>
public sealed class SignalCountObjective : QuestObjective
{
    readonly string type;
    readonly string subject;
    readonly int required;

    public SignalCountObjective(string type, string subject = "", int required = 1)
    {
        this.type = type;
        this.subject = subject ?? "";
        this.required = Math.Max(1, required);
    }

    public override int Required => required;

    public override void OnSignal(in QuestSignal signal, QuestObjectiveState state)
    {
        if (!string.Equals(signal.Type, type, StringComparison.Ordinal))
            return;
        if (subject.Length > 0 && !string.Equals(signal.Subject, subject, StringComparison.Ordinal))
            return;
        state.Count = Math.Min(required, state.Count + Math.Max(1, signal.Amount));
    }

    public override bool IsComplete(QuestObjectiveState state) => state.Count >= required;
}

public enum QuestStatus
{
    Active = 0,
    Completed = 1,
}

/// <summary>進行中のクエスト 1 本（定義＋今どこまで進んだか）。</summary>
public sealed class QuestInstance
{
    public readonly QuestDefinition Definition;
    public int StepIndex { get; internal set; }
    public QuestStatus Status { get; internal set; }

    /// <summary>[段階][目標] ごとの進み具合。</summary>
    internal readonly List<QuestObjectiveState[]> States = new List<QuestObjectiveState[]>();

    public QuestInstance(QuestDefinition definition)
    {
        Definition = definition;
        for (int s = 0; s < definition.Steps.Count; s++)
        {
            var objs = new QuestObjectiveState[definition.Steps[s].Objectives.Count];
            for (int o = 0; o < objs.Length; o++)
                objs[o] = new QuestObjectiveState();
            States.Add(objs);
        }
    }

    public string Id => Definition.Id;
    public QuestCategory Category => Definition.Category;
    public bool IsCompleted => Status == QuestStatus.Completed;

    public QuestStepDefinition CurrentStep =>
        StepIndex >= 0 && StepIndex < Definition.Steps.Count ? Definition.Steps[StepIndex] : null;
}

/// <summary>文言キー＋引数 → 表示文字列。</summary>
public static class QuestText
{
    public static string Resolve(string key, object[] args)
    {
        if (string.IsNullOrEmpty(key))
            return "";
        string text = GameStrings.Get(key);
        if (args == null || args.Length == 0)
            return text;
        try { return string.Format(text, args); }
        catch (FormatException) { return text; }
    }
}
