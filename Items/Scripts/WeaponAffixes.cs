using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// 武器のオプション（2026-10-12）。拾ったとき／買ったときに自動で抽選され、武器 1 本ごとに付く。
///
/// <para>
/// <b>レア度は攻撃力を上げない。</b>強さの差はここ（付くオプションの数と中身）で出す。
/// 付く数はレア度で決まる（<see cref="WeaponAffixSettings"/>）。
/// </para>
/// <para>
/// 効くのは<b>武器の通常攻撃だけ</b>（属性の纏いと同じ扱い）。スキル・魔法には乗らない。
/// ただし「攻撃力 +%」は武器の攻撃力そのものを上げるので、杖の呪文（攻撃力 × ％）には乗る。
/// </para>
/// <para>
/// 保存はスロットの raw 文字列（<see cref="WeaponRaritySlotCodec"/>）の後ろに
/// <c>|atk.6,crt.4</c> の形で付ける。値は整数（％）。
/// </para>
/// </summary>
public enum WeaponAffixKind
{
    None = 0,
    /// <summary>攻撃力 +N%。</summary>
    AttackPercent = 1,
    /// <summary>会心率 +N%（コンボの流れの会心率に足す）。</summary>
    CritChance = 2,
    /// <summary>鉱石を一撃で壊す（値は 1）。</summary>
    OreBreaker = 3,
    /// <summary>与えたダメージの N% を吸収して回復。</summary>
    LifeSteal = 4,
    /// <summary>当てると N% の確率で毒。</summary>
    Poison = 5,
}

[Serializable]
public struct WeaponAffix
{
    public WeaponAffixKind kind;
    public int value;

    public WeaponAffix(WeaponAffixKind kind, int value)
    {
        this.kind = kind;
        this.value = value;
    }
}

/// <summary>1 本の武器に付いているオプションの組。読み取り専用。</summary>
public sealed class WeaponAffixSet
{
    public static readonly WeaponAffixSet Empty = new WeaponAffixSet(Array.Empty<WeaponAffix>());

    readonly WeaponAffix[] _items;

    public WeaponAffixSet(IList<WeaponAffix> items)
    {
        if (items == null || items.Count == 0)
        {
            _items = Array.Empty<WeaponAffix>();
            return;
        }

        var list = new List<WeaponAffix>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].kind != WeaponAffixKind.None)
                list.Add(items[i]);
        }
        _items = list.ToArray();
    }

    public int Count => _items.Length;
    public bool IsEmpty => _items.Length == 0;
    public WeaponAffix this[int index] => _items[index];

    public int Get(WeaponAffixKind kind)
    {
        int sum = 0;
        for (int i = 0; i < _items.Length; i++)
        {
            if (_items[i].kind == kind)
                sum += _items[i].value;
        }
        return sum;
    }

    public bool Has(WeaponAffixKind kind)
    {
        for (int i = 0; i < _items.Length; i++)
        {
            if (_items[i].kind == kind)
                return true;
        }
        return false;
    }

    /// <summary>攻撃力に掛ける倍率（1 + N/100）。</summary>
    public float AttackMultiplier => 1f + Get(WeaponAffixKind.AttackPercent) / 100f;

    /// <summary>足す会心率（0〜1）。</summary>
    public float CritChance => Get(WeaponAffixKind.CritChance) / 100f;

    /// <summary>与えたダメージのうち回復に回す割合（0〜1）。</summary>
    public float LifeStealRatio => Get(WeaponAffixKind.LifeSteal) / 100f;

    /// <summary>当てたときに毒にする確率（0〜1）。</summary>
    public float PoisonChance => Get(WeaponAffixKind.Poison) / 100f;

    public bool BreaksOreInOneHit => Has(WeaponAffixKind.OreBreaker);

    // ─────────────────────────────────────────────
    //  文字列化（セーブ・スロット raw）
    // ─────────────────────────────────────────────

    static string CodeOf(WeaponAffixKind kind) => kind switch
    {
        WeaponAffixKind.AttackPercent => "atk",
        WeaponAffixKind.CritChance => "crt",
        WeaponAffixKind.OreBreaker => "ore",
        WeaponAffixKind.LifeSteal => "lif",
        WeaponAffixKind.Poison => "psn",
        _ => string.Empty,
    };

    static WeaponAffixKind KindOf(string code) => code switch
    {
        "atk" => WeaponAffixKind.AttackPercent,
        "crt" => WeaponAffixKind.CritChance,
        "ore" => WeaponAffixKind.OreBreaker,
        "lif" => WeaponAffixKind.LifeSteal,
        "psn" => WeaponAffixKind.Poison,
        _ => WeaponAffixKind.None,
    };

    /// <summary>「atk.6,crt.4」の形。空なら空文字。</summary>
    public string Encode()
    {
        if (_items.Length == 0)
            return string.Empty;

        var sb = new StringBuilder();
        for (int i = 0; i < _items.Length; i++)
        {
            string code = CodeOf(_items[i].kind);
            if (string.IsNullOrEmpty(code))
                continue;
            if (sb.Length > 0)
                sb.Append(',');
            sb.Append(code).Append('.').Append(_items[i].value);
        }
        return sb.ToString();
    }

    /// <summary>読めないものは飛ばす（後から種類を消しても壊れない）。</summary>
    public static WeaponAffixSet Parse(string code)
    {
        if (string.IsNullOrEmpty(code))
            return Empty;

        var list = new List<WeaponAffix>();
        string[] parts = code.Split(',');
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i].Trim();
            int dot = p.IndexOf('.');
            if (dot <= 0)
                continue;

            WeaponAffixKind kind = KindOf(p.Substring(0, dot));
            if (kind == WeaponAffixKind.None)
                continue;
            if (!int.TryParse(p.Substring(dot + 1), out int value))
                continue;

            list.Add(new WeaponAffix(kind, value));
        }

        return list.Count == 0 ? Empty : new WeaponAffixSet(list);
    }

    // ─────────────────────────────────────────────
    //  表示
    // ─────────────────────────────────────────────

    public static string Describe(WeaponAffix affix) => affix.kind switch
    {
        WeaponAffixKind.AttackPercent => GameStrings.Format("item.affix.attack", affix.value),
        WeaponAffixKind.CritChance => GameStrings.Format("item.affix.crit", affix.value),
        WeaponAffixKind.OreBreaker => GameStrings.Get("item.affix.ore"),
        WeaponAffixKind.LifeSteal => GameStrings.Format("item.affix.lifesteal", affix.value),
        WeaponAffixKind.Poison => GameStrings.Format("item.affix.poison", affix.value),
        _ => string.Empty,
    };

    /// <summary>説明欄に出す行（「◆ 攻撃力 +6%」…）。</summary>
    public string DescribeLines()
    {
        if (_items.Length == 0)
            return string.Empty;

        var sb = new StringBuilder();
        for (int i = 0; i < _items.Length; i++)
        {
            string line = Describe(_items[i]);
            if (string.IsNullOrEmpty(line))
                continue;
            if (sb.Length > 0)
                sb.Append('\n');
            sb.Append("◆ ").Append(line);
        }
        return sb.ToString();
    }
}

/// <summary>オプションの抽選。数値は <see cref="WeaponAffixSettings"/>（Resources）。</summary>
public static class WeaponAffixRules
{
    static WeaponAffixSettings s_settings;

    public static WeaponAffixSettings Settings
    {
        get
        {
            if (s_settings == null)
            {
                s_settings = Resources.Load<WeaponAffixSettings>("WeaponAffixSettings");
                if (s_settings == null)
                    s_settings = ScriptableObject.CreateInstance<WeaponAffixSettings>();
            }
            return s_settings;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_settings = null;

    /// <summary>このレア度の武器に付く数。</summary>
    public static int CountFor(ItemRarity rarity) => Settings.CountFor(rarity);

    /// <summary>
    /// このアイテムに付けられる種類。<b>近接武器だけ</b>が全部を持てる。
    /// 杖・弓は通常攻撃で殴らないので「攻撃力 +%」だけ（会心・吸収・毒・鉱石は効く場所が無い）。
    /// </summary>
    public static void CollectPool(ItemData data, List<WeaponAffixKind> dst)
    {
        dst.Clear();
        if (data == null || !data.IsWeapon)
            return;

        WeaponAffixSettings s = Settings;
        bool melee = data.weaponKind != WeaponKind.Staff && data.weaponKind != WeaponKind.Bow;

        if (s.attack.enabled)
            dst.Add(WeaponAffixKind.AttackPercent);
        if (!melee)
            return;

        if (s.crit.enabled)
            dst.Add(WeaponAffixKind.CritChance);
        if (s.oreBreakerEnabled)
            dst.Add(WeaponAffixKind.OreBreaker);
        if (s.lifeSteal.enabled)
            dst.Add(WeaponAffixKind.LifeSteal);
        if (s.poison.enabled)
            dst.Add(WeaponAffixKind.Poison);
    }

    /// <summary>抽選する。同じ種類は重ねない。</summary>
    public static WeaponAffixSet Roll(ItemData data, ItemRarity rarity)
    {
        int count = CountFor(rarity);
        if (count <= 0 || data == null)
            return WeaponAffixSet.Empty;

        var pool = new List<WeaponAffixKind>();
        CollectPool(data, pool);

        var picked = new List<WeaponAffix>(count);
        WeaponAffixSettings s = Settings;
        while (picked.Count < count && pool.Count > 0)
        {
            int index = UnityEngine.Random.Range(0, pool.Count);
            WeaponAffixKind kind = pool[index];
            pool.RemoveAt(index);
            picked.Add(new WeaponAffix(kind, s.RollValue(kind)));
        }

        return new WeaponAffixSet(picked);
    }
}

/// <summary>
/// いまプレイヤーが握っている武器のオプション。<see cref="PlayerEquipmentSync"/> が装備のたびに入れ替える。
/// 剣のヒット・鉱石・会心の抽選はここだけを見る。
/// </summary>
public static class PlayerWeaponAffixState
{
    public static WeaponAffixSet Current { get; private set; } = WeaponAffixSet.Empty;

    public static event Action Changed;

    public static void Set(WeaponAffixSet affixes)
    {
        Current = affixes ?? WeaponAffixSet.Empty;
        Changed?.Invoke();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Current = WeaponAffixSet.Empty;
        Changed = null;
    }
}
