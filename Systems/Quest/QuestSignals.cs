using System;
using UnityEngine;

/// <summary>
/// クエストへ届く「出来事」1 件。
///
/// クエストはゲームの他の部分を直接見ない。敵・アイテム・層などの側が
/// <see cref="QuestSignals.Raise"/> で出来事を流し、クエストはそれを数えたり、
/// それをきっかけに条件を見直したりするだけ。こうしておくと、敵や仕掛けを
/// 増やしてもクエスト側を直さずに済む。
/// </summary>
public readonly struct QuestSignal
{
    /// <summary>出来事の種類。<see cref="QuestSignalTypes"/> の定数を使う。</summary>
    public readonly string Type;

    /// <summary>対象の ID（敵の種類、アイテム ID、層の番号など）。無ければ空。</summary>
    public readonly string Subject;

    /// <summary>数（倒した数・拾った数など）。</summary>
    public readonly int Amount;

    public QuestSignal(string type, string subject, int amount)
    {
        Type = type ?? "";
        Subject = subject ?? "";
        Amount = amount;
    }

    public override string ToString() => $"{Type}:{Subject}x{Amount}";
}

/// <summary>出来事の種類の一覧。増やすときはここに足す。</summary>
public static class QuestSignalTypes
{
    /// <summary>層の鍵の状態が変わった（subject = 層の depth）。</summary>
    public const string FloorKeyChanged = "floor.key_changed";

    /// <summary>上りゲートで層を上がった（subject = 上がる前の層の depth）。</summary>
    public const string FloorAscended = "floor.ascended";

    /// <summary>鍵の扉を越えてゲート部屋に入った（subject = 層の depth）。</summary>
    public const string GateRoomEntered = "floor.gate_room_entered";

    /// <summary>ボスとの遭遇演出が始まった。</summary>
    public const string BossEncounterBegan = "boss.encounter_began";

    /// <summary>ボスを倒した。</summary>
    public const string BossDefeated = "boss.defeated";

    /// <summary>ドレインホールの所持が変わった。</summary>
    public const string DrainHoleChanged = "drainhole.changed";

    /// <summary>拠点から出撃した。</summary>
    public const string DepartedToDungeon = "hub.departed";

    /// <summary>プレイヤーが妖精を吸った（2026-11-06）。</summary>
    public const string FairyAbsorbed = "fairy.absorbed";
}

/// <summary>出来事のハブ。どこからでも Raise してよい。</summary>
public static class QuestSignals
{
    public static event Action<QuestSignal> Raised;

    public static void Raise(string type, string subject = "", int amount = 1)
    {
        var signal = new QuestSignal(type, subject, amount);
        Raised?.Invoke(signal);
    }

    public static void Raise(string type, int subject, int amount = 1) =>
        Raise(type, subject.ToString(), amount);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Raised = null;
}
