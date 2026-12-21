using DungeonGen;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// メイン目標。場面ごとに <see cref="ObjectiveProfile"/>（段階の並び）から作り直す。
///
///   普通の層: 鍵を手に入れろ → ゲートへ進め
///   ボスの層: 先へ進め
///   野外の層: 集落の主を倒せ → ゲートへ進め（2026-10-26）
///   拠点    : 次の層へ向かえ
///
/// 並びと「何をしたら終わるか」は <c>Resources/MainObjectiveCatalog</c> のアセットで変えられる。
/// （例: ボスの層を「先へ進め（ボス戦開始で終了）→ ボスを倒せ → ゲートへ進め」にする）
///
/// ■ セーブしない理由
/// 層の途中で中断すると、再開は必ず層の入口から（鍵も持ち越さない）。拠点は入るたびに同じ。
/// どちらも場面に入ったときに作り直せば正しい状態になるので、保存する中身が無い。
/// </summary>
public static class MainObjectives
{
    public const string FloorIdPrefix = "main.floor.";
    public const string HubId = "main.hub";
    public const string DrainHoleId = "main.drainhole";

    static MainObjectiveCatalog s_catalog;
    static bool s_catalogLoaded;
    static bool s_bridged;

    /// <summary>DungeonRunController が層の鍵を置き終えた直後に呼ぶ。</summary>
    public static void BeginForFloor(int depth)
    {
        EnsureBridge();
        RunGoal.SetDepth(depth);
        // 前の層の目標だけ外す。「渦に触れろ」は球の置き場所が決める（層の生成と前後するので、ここでは触らない）
        EndFloorSteps();
        QuestLog.Abandon(HubId);

        bool boss = DungeonBossFloorRule.IsBossDepth(depth);
        // 野外の層（2026-10-26）: 集落の主を倒せ → ゲートへ進め
        bool field = !boss && FieldLayerRule.IsFieldDepth(depth);
        ObjectiveProfile profile = boss ? Catalog?.bossFloor : field ? Catalog?.fieldFloor : Catalog?.normalFloor;
        var def = profile != null
            ? Build(FloorIdPrefix + depth, profile.titleKey, profile.steps, depth)
            : (boss ? DefaultBossFloor(depth) : field ? DefaultFieldFloor(depth) : DefaultNormalFloor(depth));
        QuestLog.Begin(def);
    }

    /// <summary>
    /// ドレインホールの球がこの層に置かれた（まだ持っていない）。層の目標より先に出す。
    /// 球が無い層では出さない ―― 拾えない目標は出さない（詰み防止。レバーの要求と同じ考え方）。
    /// </summary>
    public static void BeginDrainHole()
    {
        EnsureBridge();
        if (DrainHoleGrantState.IsGranted || QuestLog.Find(DrainHoleId) != null)
            return;

        ObjectiveProfile profile = Catalog?.drainHole;
        var def = profile != null
            ? Build(DrainHoleId, profile.titleKey, profile.steps, -1)
            : DefaultDrainHole();
        def.Priority = -10;
        QuestLog.Begin(def);
    }

    /// <summary>球が片付けられた（置けなかった・層を離れた）。拾っていないなら目標も外す。</summary>
    public static void EndDrainHole() => QuestLog.Abandon(DrainHoleId);

    /// <summary>ダンジョンを離れるとき（拠点・タイトル・死亡）。</summary>
    public static void EndFloor()
    {
        RunGoal.Clear();
        EndDrainHole();
        EndFloorSteps();
        QuestLog.Abandon(DungeonGen.FirstRoomLockdown.QuestId);   // 檻の間の目標も層を出たら外す（2026-11-13 見回り）
    }

    static void EndFloorSteps()
    {
        var active = QuestLog.Active;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            if (i < active.Count && active[i].Id.StartsWith(FloorIdPrefix, System.StringComparison.Ordinal))
                QuestLog.Abandon(active[i].Id);
        }
    }

    public static void BeginForHub()
    {
        EnsureBridge();
        EndFloor();
        ObjectiveProfile profile = Catalog?.hub;
        var def = profile != null ? Build(HubId, profile.titleKey, profile.steps, -1) : DefaultHub();
        QuestLog.Begin(def);
    }

    public static void EndHub() => QuestLog.Abandon(HubId);

    /// <summary>今いるのが拠点か（HUD の「拠点ではずっと出す」に使う）。</summary>
    public static bool IsInHub => GameSessionState.IsActiveHubScene();

    // ---------------------------------------------------------------- 組み立て

    static QuestDefinition Build(string id, string titleKey, System.Collections.Generic.List<ObjectiveStepSpec> steps, int depth)
    {
        var def = new QuestDefinition(id, QuestCategory.Main, string.IsNullOrEmpty(titleKey) ? null : titleKey);
        if (steps == null)
            return def;

        for (int i = 0; i < steps.Count; i++)
        {
            ObjectiveStepSpec spec = steps[i];
            if (spec == null)
                continue;
            def.AddStep(new QuestStepDefinition(spec.textKey)
                .Skip(BuildSkip(spec.skipWhen))
                .With(BuildObjective(spec.completeWhen, depth)));
        }

        return def;
    }

    /// <summary>「何をしたら終わるか」→ 目標。条件を足すときはここに 1 行。</summary>
    static QuestObjective BuildObjective(ObjectiveTrigger trigger, int depth)
    {
        string d = depth.ToString();
        switch (trigger)
        {
            case ObjectiveTrigger.KeyObtained:
                return new ConditionObjective(() => FloorKeyState.HasKey && FloorKeyState.CurrentDepth == depth);
            case ObjectiveTrigger.GateRoomEntered:
                return new SignalCountObjective(QuestSignalTypes.GateRoomEntered, d);
            case ObjectiveTrigger.FloorAscended:
                return new SignalCountObjective(QuestSignalTypes.FloorAscended, d);
            case ObjectiveTrigger.BossEncounterBegan:
                return new SignalCountObjective(QuestSignalTypes.BossEncounterBegan);
            case ObjectiveTrigger.BossDefeated:
                return new SignalCountObjective(QuestSignalTypes.BossDefeated);
            case ObjectiveTrigger.DepartedToDungeon:
                return new SignalCountObjective(QuestSignalTypes.DepartedToDungeon);
            case ObjectiveTrigger.DrainHoleObtained:
                return new ConditionObjective(() => DrainHoleGrantState.IsGranted);
            case ObjectiveTrigger.FairyAbsorbed:
                return new SignalCountObjective(QuestSignalTypes.FairyAbsorbed);
            default:
                return new ConditionObjective(() => false);
        }
    }

    static System.Func<bool> BuildSkip(ObjectiveSkipRule rule)
    {
        switch (rule)
        {
            case ObjectiveSkipRule.FloorNotLocked:
                return () => !FloorKeyState.IsLayerLocked;
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------- 既定値（アセットが無いとき）

    static QuestDefinition DefaultNormalFloor(int depth) => Build(FloorIdPrefix + depth, null, new System.Collections.Generic.List<ObjectiveStepSpec>
    {
        new ObjectiveStepSpec("quest.main.get_key", ObjectiveTrigger.KeyObtained, ObjectiveSkipRule.FloorNotLocked),
        new ObjectiveStepSpec("quest.main.go_gate", ObjectiveTrigger.FloorAscended),
    }, depth);

    static QuestDefinition DefaultFieldFloor(int depth) => Build(FloorIdPrefix + depth, null, new System.Collections.Generic.List<ObjectiveStepSpec>
    {
        new ObjectiveStepSpec("quest.floor.defeat_chief", ObjectiveTrigger.KeyObtained, ObjectiveSkipRule.FloorNotLocked),
        new ObjectiveStepSpec("quest.main.go_gate", ObjectiveTrigger.FloorAscended),
    }, depth);

    static QuestDefinition DefaultBossFloor(int depth) => Build(FloorIdPrefix + depth, null, new System.Collections.Generic.List<ObjectiveStepSpec>
    {
        new ObjectiveStepSpec("quest.main.press_on", ObjectiveTrigger.FloorAscended),
    }, depth);

    static QuestDefinition DefaultDrainHole() => Build(DrainHoleId, null, new System.Collections.Generic.List<ObjectiveStepSpec>
    {
        new ObjectiveStepSpec("quest.main.touch_spell_eater", ObjectiveTrigger.DrainHoleObtained),
        new ObjectiveStepSpec("quest.main.drain_fairy", ObjectiveTrigger.FairyAbsorbed),
    }, -1);

    static QuestDefinition DefaultHub() => Build(HubId, null, new System.Collections.Generic.List<ObjectiveStepSpec>
    {
        new ObjectiveStepSpec("quest.main.next_floor", ObjectiveTrigger.DepartedToDungeon),
    }, -1);

    static MainObjectiveCatalog Catalog
    {
        get
        {
            if (!s_catalogLoaded)
            {
                s_catalog = Resources.Load<MainObjectiveCatalog>(MainObjectiveCatalog.ResourcePath);
                s_catalogLoaded = true;
            }

            return s_catalog;
        }
    }

    // ---------------------------------------------------------------- ゲーム側のつなぎ

    static void EnsureBridge()
    {
        if (s_bridged)
            return;
        FloorKeyState.Changed += HandleKeyChanged;
        DrainHoleGrantState.Changed += HandleDrainHoleChanged;
        s_bridged = true;
    }

    static void HandleDrainHoleChanged() => QuestSignals.Raise(QuestSignalTypes.DrainHoleChanged);

    static void HandleKeyChanged() =>
        QuestSignals.Raise(QuestSignalTypes.FloorKeyChanged, FloorKeyState.CurrentDepth);

    /// <summary>拠点に入ったら拠点の目標、出たら外す。</summary>
    static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (GameSessionState.IsContinueHubScene(scene.name))
            BeginForHub();
    }

    static void HandleSceneUnloaded(Scene scene)
    {
        if (GameSessionState.IsContinueHubScene(scene.name))
            EndHub();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        if (s_bridged)
        {
            FloorKeyState.Changed -= HandleKeyChanged;
            DrainHoleGrantState.Changed -= HandleDrainHoleChanged;
        }
        s_bridged = false;
        s_catalog = null;
        s_catalogLoaded = false;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneUnloaded -= HandleSceneUnloaded;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookScenes()
    {
        SceneManager.sceneLoaded += HandleSceneLoaded;
        SceneManager.sceneUnloaded += HandleSceneUnloaded;
    }
}
