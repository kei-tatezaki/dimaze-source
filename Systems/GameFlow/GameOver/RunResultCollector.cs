using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 死亡時点のラン情報を集めて <see cref="RunResultSnapshot"/> を作る。
///
/// <para>
/// <b>呼び出し順の制約</b>: <c>GameSessionState.WipeActiveSlot()</c> より前に <see cref="Capture"/> すること。
/// Wipe 後は階層もスロット番号も失われる。
/// </para>
/// </summary>
/// <summary>
/// この命（死ぬまで）の記録: 倒した敵・食べた魔法（2026-11-16）。死亡画面に出して、出したら 0 に戻す。
/// 通算の記録（SlotLifetimeStats）とは別。練習用の人形は数えない。
/// </summary>
public static class LifeRunCounters
{
    public static bool Enabled = true;
    public static int EnemiesDefeated { get; private set; }
    public static int SpellsEaten { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        ResetForNewLife();
        EnemyCombatVitality.AnyEnemyDied -= OnEnemyDied;
        EnemyCombatVitality.AnyEnemyDied += OnEnemyDied;
        SpellCodex.Eaten -= OnEaten;
        SpellCodex.Eaten += OnEaten;
    }

    static void OnEnemyDied(EnemyCombatVitality enemy)
    {
        if (enemy == null || enemy.GetComponentInParent<TrainingDummy>() != null) return;
        EnemiesDefeated++;
    }

    static void OnEaten(string id) => SpellsEaten++;

    /// <summary>EnemyCombatVitality を持たないボスを倒した時に 1 足す（ボス撃破側から呼ぶ）。</summary>
    public static void AddBossDefeated() => EnemiesDefeated++;

    public static void ResetForNewLife()
    {
        EnemiesDefeated = 0;
        SpellsEaten = 0;
        PlayerStatusAilmentController.ClearLethalRecord();   // 毒・火傷の死因も次の命へ持ち越さない
    }
}

public static class RunResultCollector
{
    public static RunResultSnapshot Capture(Health playerHealth)
    {
        GameSessionState session = GameSessionState.Instance;
        GameSlotSaveData save = session != null ? session.ActiveSave : null;
        RunSaveData run = save != null ? save.run : null;

        Scene activeScene = SceneManager.GetActiveScene();

        int reachedFloor = ResolveReachedFloor(activeScene, run);
        int deepestFloor = reachedFloor > 0 && run != null
            ? Mathf.Max(run.dungeonHighestGeneratedDepth + 1, reachedFloor)
            : reachedFloor;

        ResolveCause(playerHealth, out DeathCause cause, out string killerName);
        string environmentKey = ResolveEnvironmentKey(ref cause);

        // スロット通算の最深層（0 始まり → 1 始まり）。Wipe より前に控える。
        SlotLifetimeStatsSave lifetime = SlotLifetimeStatsRecorder.Current;
        int lifetimeDeepest = lifetime != null ? Mathf.Max(lifetime.deepestDepth + 1, reachedFloor) : 0;

        return new RunResultSnapshot(
            cause,
            killerName,
            reachedFloor,
            deepestFloor,
            save != null ? save.totalPlayTimeSeconds : 0f,
            activeScene.IsValid() ? activeScene.name : string.Empty,
            session != null ? session.ActiveSlotIndex : -1,
            lifetimeDeepest,
            environmentKey);
    }

    /// <summary>死因の解決後に、直近の DoT で倒れていれば Environment に上書きして "poison"/"burn" を返す。</summary>
    static string ResolveEnvironmentKey(ref DeathCause cause)
    {
        string key = ResolveDotKey(
            PlayerStatusAilmentController.IsApplyingDot,
            PlayerStatusAilmentController.ApplyingKind);
        if (key != null)
            cause = DeathCause.Environment;
        return key;
    }

    /// <summary>DoT 死の判定（純粋関数）。DoT を当てている最中なら "poison"/"burn"、それ以外は null。</summary>
    public static string ResolveDotKey(bool applyingDot, PlayerStatusAilmentKind kind)
    {
        if (!applyingDot)
            return null;
        return kind == PlayerStatusAilmentKind.Poison ? "poison" : "burn";
    }

    /// <summary>
    /// 現在階層を表示用の 1 始まりで返す。ダンジョン外（ギルド・ショップ等）なら 0。
    ///
    /// <para>
    /// <c>DungeonRunController.CurrentDepth</c> も <c>RunSaveData.dungeonDepth</c> も 0 始まりで、
    /// 1 階が 0 になる。そのため「0 かどうか」ではダンジョン内外を判定できない。
    /// HUD（<c>DungeonRunHud.RefreshDepthLabel</c>）と同じく +1 して表示値へ揃える。
    /// </para>
    /// </summary>
    static int ResolveReachedFloor(Scene activeScene, RunSaveData run)
    {
        DungeonRunController controller = FindDungeonControllerInScene(activeScene);
        if (controller != null && controller.IsDungeonReady)
            return Mathf.Max(0, controller.CurrentDepth) + 1;

        if (run != null && run.phase == RunPhase.InDungeon)
            return Mathf.Max(0, run.dungeonDepth) + 1;

        return 0;
    }

    static DungeonRunController FindDungeonControllerInScene(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            return null;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root == null)
                continue;

            DungeonRunController found = root.GetComponentInChildren<DungeonRunController>(true);
            if (found != null)
                return found;
        }

        return null;
    }

    /// <summary>
    /// 死因の解決。ダメージ元が解決できて、親に敵の名前か敵の体力があれば <see cref="DeathCause.Enemy"/>、
    /// ダメージ元はあるが敵ではない（罠など）なら <see cref="DeathCause.Trap"/>、元が無ければ <see cref="DeathCause.Unknown"/>。
    /// </summary>
    static void ResolveCause(Health playerHealth, out DeathCause cause, out string killerName)
    {
        cause = DeathCause.Unknown;
        killerName = null;

        if (playerHealth == null)
            return;

        Transform source = playerHealth.LastDamageSource;
        if (source == null)
            return;

        // ResolveFrom は名前の部品が無いと物の名前で代用するので、敵かどうかは部品の有無で見る
        bool hasEnemy = source.GetComponentInParent<CombatDisplayName>() != null
            || source.GetComponentInParent<EnemyCombatVitality>() != null;
        string resolved = hasEnemy ? CombatDisplayName.ResolveFrom(source) : null;
        bool hasName = !string.IsNullOrWhiteSpace(resolved);

        // 罠ではないものは Unknown のまま返す: プレイヤー自身が元の時と、弾そのものが元の時（撃った敵が辿れない）
        if (!hasEnemy && (IsPlayerSelf(source, playerHealth)
            || source.GetComponentInParent<EnemyRangedProjectile>() != null))
            return;

        cause = ClassifyCause(true, hasEnemy);
        if (cause == DeathCause.Enemy && hasName)
            killerName = resolved;
        else if (cause == DeathCause.Enemy)
            cause = DeathCause.Unknown;   // 敵だが名前が取れない
    }

    /// <summary>ダメージ元がプレイヤー自身か（親に Player タグ、または同じ Health のルート）。</summary>
    static bool IsPlayerSelf(Transform source, Health playerHealth)
    {
        if (source == null)
            return false;
        if (playerHealth != null && source.GetComponentInParent<Health>() == playerHealth)
            return true;
        for (Transform t = source; t != null; t = t.parent)
        {
            if (t.CompareTag("Player"))
                return true;
        }
        return false;
    }

    /// <summary>死因の分類（純粋関数）。元が無ければ Unknown、敵の素性があれば Enemy、無ければ Trap。</summary>
    public static DeathCause ClassifyCause(bool hasSource, bool hasEnemyIdentity)
    {
        if (!hasSource)
            return DeathCause.Unknown;
        return hasEnemyIdentity ? DeathCause.Enemy : DeathCause.Trap;
    }

    /// <summary>死因の 1 行文。</summary>
    public static string FormatCauseLine(RunResultSnapshot snapshot)
    {
        if (snapshot == null)
            return GameStrings.Get("gameover.cause.unknown");

        switch (snapshot.Cause)
        {
            case DeathCause.Enemy when !string.IsNullOrWhiteSpace(snapshot.KillerDisplayName):
                return GameStrings.Format("gameover.cause.enemy", snapshot.KillerDisplayName);
            case DeathCause.Trap:
                return GameStrings.Get("gameover.cause.trap");
            case DeathCause.Fall:
                return GameStrings.Get("gameover.cause.fall");
            case DeathCause.Environment when snapshot.EnvironmentKey == "poison":
                return GameStrings.Get("gameover.cause.poison");
            case DeathCause.Environment when snapshot.EnvironmentKey == "burn":
                return GameStrings.Get("gameover.cause.burn");
            default:
                return GameStrings.Get("gameover.cause.unknown");
        }
    }

    /// <summary>
    /// 到達階層の表示。HUD と同じ「第 N 層」表記に揃える（ダンジョンは上へ登るので地下表記はしない）。
    /// </summary>
    public static string FormatDepth(RunResultSnapshot snapshot)
    {
        if (snapshot == null || !snapshot.HasDepthInfo)
            return string.Empty;

        string reached = GameStrings.Format("dungeon.depth_label", snapshot.ReachedFloor);
        if (snapshot.DeepestFloor <= snapshot.ReachedFloor)
            return reached;

        return GameStrings.Format(
            "gameover.depth_with_deepest",
            reached,
            GameStrings.Format("dungeon.depth_label", snapshot.DeepestFloor));
    }

    /// <summary>経過時間の表示。ロード画面と同じ書式を使う。</summary>
    public static string FormatElapsed(RunResultSnapshot snapshot) =>
        SceneLoadStatsFormatter.FormatPlayTime(snapshot != null ? snapshot.ElapsedSeconds : 0f);
}
