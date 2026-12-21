using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 進行中のクエストの一覧と、進め方の中心。
///
/// ■ 進み方
/// 出来事（<see cref="QuestSignals"/>）が届くたびに、今の段階の目標へ渡してから見直す。
/// 今の段階の目標が全部終わっていれば次の段階へ。<see cref="QuestStepDefinition.SkipIf"/> が
/// 立っている段階は黙って飛ばす。最後の段階を抜けたら完了。
///
/// ■ 「今やること」
/// <see cref="GetCurrent"/> が Floor → Main → Sub の順で 1 本だけ返す。HUD はこれだけを見る。
///
/// ■ セーブ
/// まだしない（今あるのは層の目標だけで、層に入るたびに作り直すため）。
/// メイン／サブを足すときに、id・段階・数だけを RunSaveData に書く。
/// </summary>
public static class QuestLog
{
    static readonly List<QuestInstance> s_active = new List<QuestInstance>();
    static bool s_subscribed;

    /// <summary>一覧か進み具合が変わった。</summary>
    public static event Action Changed;

    /// <summary>段階を 1 つ終えた（飛ばした段階では呼ばない）。引数は終えた段階の番号。</summary>
    public static event Action<QuestInstance, int> StepCompleted;

    /// <summary>クエストを終えた。この時点で一覧からは外れている。</summary>
    public static event Action<QuestInstance> QuestCompleted;

    public static IReadOnlyList<QuestInstance> Active => s_active;

    /// <summary>クエストを始める。同じ id が進行中なら作り直す。</summary>
    public static QuestInstance Begin(QuestDefinition definition)
    {
        if (definition == null || string.IsNullOrEmpty(definition.Id))
            return null;

        EnsureSubscribed();
        RemoveInternal(definition.Id);

        var quest = new QuestInstance(definition);
        s_active.Add(quest);
        Debug.Log($"[Quest] 開始 {definition.Id}（{definition.Category}）");

        // 始めた時点で終わっている段階（飛ばす段階・既に満たしている状態）を先に進める
        Advance(quest);
        Changed?.Invoke();
        return quest;
    }

    /// <summary>完了させずに外す。</summary>
    public static void Abandon(string id)
    {
        if (RemoveInternal(id))
            Changed?.Invoke();
    }

    /// <summary>その種類のクエストを全部外す（層を出たとき・タイトルへ戻ったときなど）。</summary>
    public static void AbandonCategory(QuestCategory category)
    {
        int removed = s_active.RemoveAll(q => q.Category == category);
        if (removed > 0)
            Changed?.Invoke();
    }

    public static QuestInstance Find(string id)
    {
        for (int i = 0; i < s_active.Count; i++)
            if (s_active[i].Id == id)
                return s_active[i];
        return null;
    }

    /// <summary>「今やること」。Floor → Main → Sub の順で最初に見つかった 1 本。</summary>
    public static QuestInstance GetCurrent()
    {
        QuestInstance best = null;
        for (int i = 0; i < s_active.Count; i++)
        {
            QuestInstance q = s_active[i];
            if (q.IsCompleted)
                continue;
            if (best == null || Compare(q, best) < 0)
                best = q;
        }

        return best;
    }

    /// <summary>種類 → 定義の優先度 → 始めた順。</summary>
    static int Compare(QuestInstance a, QuestInstance b)
    {
        int c = Priority(a.Category).CompareTo(Priority(b.Category));
        if (c != 0)
            return c;
        c = a.Definition.Priority.CompareTo(b.Definition.Priority);
        if (c != 0)
            return c;
        return s_active.IndexOf(a).CompareTo(s_active.IndexOf(b));
    }

    static int Priority(QuestCategory category) => category switch
    {
        QuestCategory.Floor => 0,
        QuestCategory.Main => 1,
        _ => 2,
    };

    /// <summary>出来事を待たずに条件を見直す。状態だけを見る目標が変わったかもしれないとき。</summary>
    public static void Reevaluate()
    {
        bool any = false;
        for (int i = s_active.Count - 1; i >= 0; i--)
        {
            if (i >= s_active.Count)
                continue;
            any |= Advance(s_active[i]);
        }

        if (any)
            Changed?.Invoke();
    }

    static void HandleSignal(QuestSignal signal)
    {
        for (int i = 0; i < s_active.Count; i++)
        {
            QuestInstance q = s_active[i];
            QuestStepDefinition step = q.CurrentStep;
            if (step == null)
                continue;

            QuestObjectiveState[] states = q.States[q.StepIndex];
            for (int o = 0; o < step.Objectives.Count; o++)
                step.Objectives[o].OnSignal(in signal, states[o]);
        }

        Reevaluate();
    }

    /// <summary>進められるだけ進める。何か変わったら true。</summary>
    static bool Advance(QuestInstance quest)
    {
        if (quest == null || quest.IsCompleted)
            return false;

        bool changed = false;
        List<QuestStepDefinition> steps = quest.Definition.Steps;
        while (quest.StepIndex < steps.Count)
        {
            QuestStepDefinition step = steps[quest.StepIndex];
            if (step.SkipIf != null && step.SkipIf())
            {
                quest.StepIndex++;
                changed = true;
                continue;
            }

            if (!IsStepComplete(quest, quest.StepIndex))
                break;

            int done = quest.StepIndex;
            quest.StepIndex++;
            changed = true;
            Debug.Log($"[Quest] {quest.Id} 段階 {done}「{step.TextKey}」達成");
            StepCompleted?.Invoke(quest, done);
        }

        if (quest.StepIndex >= steps.Count)
        {
            quest.Status = QuestStatus.Completed;
            s_active.Remove(quest);
            Debug.Log($"[Quest] 完了 {quest.Id}");
            QuestCompleted?.Invoke(quest);
            changed = true;
        }

        return changed;
    }

    static bool IsStepComplete(QuestInstance quest, int stepIndex)
    {
        QuestStepDefinition step = quest.Definition.Steps[stepIndex];
        QuestObjectiveState[] states = quest.States[stepIndex];
        for (int o = 0; o < step.Objectives.Count; o++)
        {
            if (!step.Objectives[o].IsComplete(states[o]))
                return false;
        }

        return true;
    }

    static bool RemoveInternal(string id) => s_active.RemoveAll(q => q.Id == id) > 0;

    static void EnsureSubscribed()
    {
        if (s_subscribed)
            return;
        QuestSignals.Raised += HandleSignal;
        s_subscribed = true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_active.Clear();
        s_subscribed = false;
        Changed = null;
        StepCompleted = null;
        QuestCompleted = null;
    }
}
