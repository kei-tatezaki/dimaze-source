using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 段階が「何をしたら終わるか」。
///
/// 新しい条件を足すときは、ここに 1 つ足して <see cref="MainObjectives"/> の
/// BuildObjective に 1 行足し、ゲーム側でその出来事を <see cref="QuestSignals.Raise"/> するだけ。
/// <b>数値はアセットに保存されるので、既存の値は変えないこと。</b>
/// </summary>
public enum ObjectiveTrigger
{
    /// <summary>この層の鍵を持っている（状態を見る）。</summary>
    KeyObtained = 0,

    /// <summary>鍵の扉を越えてゲート部屋に入った。</summary>
    GateRoomEntered = 1,

    /// <summary>上りゲートで層を上がった。</summary>
    FloorAscended = 2,

    /// <summary>ボスとの戦いが始まった。</summary>
    BossEncounterBegan = 3,

    /// <summary>ボスを倒した。</summary>
    BossDefeated = 4,

    /// <summary>拠点から出撃した。</summary>
    DepartedToDungeon = 5,

    /// <summary>ドレインホールを持っている（状態を見る）。</summary>
    DrainHoleObtained = 6,

    /// <summary>妖精を吸った（2026-11-06）。スペルイーターを手に入れた次の目標。</summary>
    FairyAbsorbed = 7,

    /// <summary>終わらない（拠点の常駐表示など）。</summary>
    Never = 99,
}

/// <summary>段階を飛ばす条件。数値はアセットに保存されるので変えないこと。</summary>
public enum ObjectiveSkipRule
{
    Never = 0,

    /// <summary>この層に鍵がかかっていない（鍵持ちを置けなかった層）。</summary>
    FloorNotLocked = 1,
}

[Serializable]
public sealed class ObjectiveStepSpec
{
    [Tooltip("画面に出す文言のキー（GameStrings）。例: quest.main.get_key")]
    public string textKey = "";

    [Tooltip("何をしたらこの段階が終わるか。")]
    public ObjectiveTrigger completeWhen = ObjectiveTrigger.FloorAscended;

    [Tooltip("この段階を飛ばす条件。")]
    public ObjectiveSkipRule skipWhen = ObjectiveSkipRule.Never;

    public ObjectiveStepSpec() { }

    public ObjectiveStepSpec(string textKey, ObjectiveTrigger completeWhen, ObjectiveSkipRule skipWhen = ObjectiveSkipRule.Never)
    {
        this.textKey = textKey;
        this.completeWhen = completeWhen;
        this.skipWhen = skipWhen;
    }
}

/// <summary>
/// 目標の段階の並び 1 本。「普通の層」「ボスの層」「拠点」でそれぞれ 1 つ。
/// 段階を足す・並べ替える・終わる条件を変えるのは、このアセットを触るだけで済む。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/目標/目標の並び", fileName = "ObjectiveProfile")]
public sealed class ObjectiveProfile : ScriptableObject
{
    [Tooltip("見出しの文言キー。空なら見出しなし。")]
    public string titleKey = "";

    public List<ObjectiveStepSpec> steps = new List<ObjectiveStepSpec>();
}
