using System;
using UnityEngine;

/// <summary>
/// スロットの「通算の記録」（2026-10-14）。死んで装備だけ持って 1 層から起き上がっても引き継ぐ。
/// セーブ選択画面（<see cref="TitleSaveSlotRowUI"/>）で見せる。
///
/// <para>
/// 数えるのはメモリ上。ファイルへ書くのは他の進行と同じく、層・拠点に入ったとき（SaveCheckpoint）と、
/// 死んだときの作り直し（<see cref="GameSessionState.RespawnAfterDeathKeepingEquipment"/>）。
/// 途中でやめると、最後に保存した所からの分は数えない（持ち物と同じ扱い）。
/// </para>
///
/// <para>
/// 死亡数は <see cref="GameSlotSaveData.totalGameOvers"/>、プレイ時間は <see cref="GameSlotSaveData.totalPlayTimeSeconds"/> をそのまま使う。
/// 旧セーブにはこの欄が無く、全部 0 から数え始める（JsonUtility は欠けた欄を初期値のまま残す）。
/// </para>
/// </summary>
[Serializable]
public class SlotLifetimeStatsSave
{
    /// <summary>このスロットを始めた日時（UTC 秒）。0 は不明（旧セーブ）。</summary>
    public long firstPlayedUtc;

    /// <summary>到達した一番深い層（0 始まり）。</summary>
    public int deepestDepth;

    /// <summary>倒れた敵の数（練習用の人形は数えない）。</summary>
    public int enemiesDefeated;

    /// <summary>そのうちボス（画面上部に体力バーが出る敵）。</summary>
    public int bossesDefeated;

    /// <summary>塔の頂（10 層）のボスを倒した回数。</summary>
    public int towerClears;

    /// <summary>ドレインホールで飲み込んだ攻撃の数。</summary>
    public int drainAbsorbs;

    /// <summary>手に入れた金の合計（使った分は引かない）。</summary>
    public float goldEarned;

    /// <summary>今の命で生きている時間（秒）。死ぬと 0 に戻る。</summary>
    public float currentLifeSeconds;

    /// <summary>一番長く生きた時間（秒）。</summary>
    public float longestLifeSeconds;

    /// <summary>最後に死んだときの死因の一行（表示用。言語はその時点のもの）。</summary>
    public string lastDeathCause = "";

    /// <summary>最後に死んだ層（0 始まり）。-1 はまだ死んでいない。</summary>
    public int lastDeathDepth = -1;

    public SlotLifetimeStatsSave Clone() => (SlotLifetimeStatsSave)MemberwiseClone();
}

/// <summary>
/// ゲーム中の出来事を通算の記録へ足す係。シーンへの配置は要らない。
/// 時間・最深層・手に入れた金は <see cref="GameSessionState"/> 側で直接数える。
/// </summary>
public static class SlotLifetimeStatsRecorder
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        // ドメインリロードを切った Play でも二重に数えないよう、外してから付ける。
        EnemyCombatVitality.AnyEnemyDied -= HandleEnemyDied;
        EnemyCombatVitality.AnyEnemyDied += HandleEnemyDied;
        PlayerDrainHoleSkill.AnyAbsorbed -= HandleDrainAbsorbed;
        PlayerDrainHoleSkill.AnyAbsorbed += HandleDrainAbsorbed;
    }

    /// <summary>今遊んでいるスロットの記録。タイトル等でスロットが無ければ null。</summary>
    public static SlotLifetimeStatsSave Current
    {
        get
        {
            GameSessionState session = GameSessionState.Instance;
            GameSlotSaveData save = session != null && session.HasActiveSlot ? session.ActiveSave : null;
            if (save == null)
                return null;

            if (save.stats == null)
                save.stats = new SlotLifetimeStatsSave();
            return save.stats;
        }
    }

    static void HandleEnemyDied(EnemyCombatVitality enemy)
    {
        if (enemy == null || enemy.GetComponentInParent<TrainingDummy>() != null)
            return;

        SlotLifetimeStatsSave stats = Current;
        if (stats == null)
            return;

        stats.enemiesDefeated++;
        if (enemy.GetComponentInParent<BossScreenHealthBar>() != null
            || enemy.GetComponentInChildren<BossScreenHealthBar>(true) != null)
            stats.bossesDefeated++;
    }

    /// <summary>EnemyCombatVitality を持たないボスを倒した時に、通算の撃破数・ボス数へ足す。</summary>
    public static void AddBossDefeated()
    {
        SlotLifetimeStatsSave stats = Current;
        if (stats == null)
            return;

        stats.enemiesDefeated++;
        stats.bossesDefeated++;
    }

    /// <summary>塔の頂を登りきった回数を 1 足す。</summary>
    public static void AddTowerClear()
    {
        SlotLifetimeStatsSave stats = Current;
        if (stats != null)
            stats.towerClears++;
    }

    static void HandleDrainAbsorbed()
    {
        SlotLifetimeStatsSave stats = Current;
        if (stats != null)
            stats.drainAbsorbs++;
    }
}
