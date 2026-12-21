using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>ディムグリフの種類。色＝種類（赤=危険 / 金=報酬 / 紫=縛り）。</summary>
public enum DimglyphType
{
    Danger = 0,
    Reward = 1,
    Bind = 2,
}

/// <summary>
/// 今の周回で持っているディムグリフ。層をまたいで持ち歩き、拠点で開封する。
/// まだセーブには繋いでいない（Play を抜けると消える）。
/// </summary>
public static class DimglyphRun
{
    public const int MaxHeld = 3;

    static readonly List<DimglyphType> held = new List<DimglyphType>();

    /// <summary>枚数か中身が変わったとき。背中の表示などが購読する。</summary>
    public static event Action Changed;

    public static IReadOnlyList<DimglyphType> Held { get { return held; } }
    public static int Count { get { return held.Count; } }
    public static bool IsFull { get { return held.Count >= MaxHeld; } }

    /// <summary>1 枚足す。上限に達していたら false。</summary>
    public static bool TryAdd(DimglyphType type)
    {
        if (held.Count >= MaxHeld)
        {
            Debug.Log("[Dimglyph] 上限（" + MaxHeld + "枚）なので受け取れません");
            return false;
        }

        held.Add(type);
        Debug.Log("[Dimglyph] 入手: " + type + "（所持 " + held.Count + "枚）");
        RaiseChanged();
        return true;
    }

    /// <summary>拠点で開封したぶんを 1 枚外す。</summary>
    public static bool TryRemoveAt(int index)
    {
        if (index < 0 || index >= held.Count)
            return false;

        held.RemoveAt(index);
        RaiseChanged();
        return true;
    }

    public static void Clear()
    {
        if (held.Count == 0)
            return;

        held.Clear();
        RaiseChanged();
    }

    /// <summary>壺から出る種類の抽選。重みは呼び出し側から渡す。</summary>
    public static DimglyphType Roll(float dangerWeight, float rewardWeight, float bindWeight)
    {
        float d = Mathf.Max(0f, dangerWeight);
        float r = Mathf.Max(0f, rewardWeight);
        float b = Mathf.Max(0f, bindWeight);
        float total = d + r + b;
        if (total <= 0.0001f)
            return (DimglyphType)UnityEngine.Random.Range(0, 3);

        float roll = UnityEngine.Random.value * total;
        if (roll < d) return DimglyphType.Danger;
        if (roll < d + r) return DimglyphType.Reward;
        return DimglyphType.Bind;
    }

    static void RaiseChanged()
    {
        Action handler = Changed;
        if (handler != null)
            handler();
    }

    // Play に入り直したときに前回の所持が残らないようにする。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        held.Clear();
        Changed = null;
    }
}
