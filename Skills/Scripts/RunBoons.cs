using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>ラン中だけの恵みの種類。</summary>
public enum RunBoonId
{
    LongNeck,        // 長い首: 口が届く距離 ×1.25
    BigMouth,        // 大口: 口の大きさ ×1.25
    StrongSuction,   // 強い吸い込み: 吸い込む範囲 +1.5m
    QuickRegrow,     // 早い生え直し: 外した後の待ち -1 秒（下限 1）
    FireTongue,      // 炎の舌: 火属性の与ダメ +20%（足し算）
    IceTongue,       // 氷の舌: 氷属性の与ダメ +20%（足し算）
    GrassTongue,     // 草の舌: 草属性の与ダメ +20%（足し算）
    FullStomach,     // 満ちる胃: 魔力の上限 +20
    EatToHeal,       // 食べて癒える: 魔法陣を食べるたび最大 HP の 3% 回復
    SharpEye,        // 鋭い目: 会心率 +0.10
    // ↓ 2026-11-18 追加。セーブは番号順なので、必ず末尾に足す（既存の番号は変えない）
    ThickHide,       // 厚い皮: 受けるダメージ -8%（足し算。0.92 / 0.84 / 0.76 倍）
    GoldNose,        // 金の匂い: 拾うゴールド +20%（足し算。端数は持ち越す）
    SwiftFeet,       // 速い足: 移動速度 +6%（足し算。1.06 / 1.12 / 1.18 倍）
    ManaSpring,      // 魔力の泉: 層に入った時、魔力を上限の 20% / 40% / 60% まで補充
}

/// <summary>
/// ラン中だけの恵み（2026-11-18）。1 回の挑戦の間だけ効き、死亡・ラン終了・新規開始で消える。ランのセーブ（RunSkillStateSave）には入る。
/// 同じ恵みは <see cref="MaxStacks"/> 回まで重なる。各効果の読み口は「スタック数 → 値」の純粋な計算（テストしやすいよう引数版も用意）。
/// 炎・氷・草の舌は 1 重ねにつき +20% の足し算（1.2 / 1.4 / 1.6）。食べて癒えるは 1 秒に 1 回まで（<see cref="CanHealNow"/>）。
/// ボスの前の層の 3 択には氷の舌を 1 枚固定で入れる（<c>RollChoices</c> の forced 引数）。
/// 全 14 種（既存 10 ＋ 厚い皮・金の匂い・速い足・魔力の泉）。厚い皮は Health、金の匂いは CoinMagnet、速い足は FrostStatus.PlayerMoveSpeedMultiplier、
/// 魔力の泉はこのファイル内の RunGoal.Changed 購読（OnDepthForSpring）につながる。
/// 切る: <c>RunBoons.Enabled = false</c>（選ぶ画面が出なくなる。すでに持っている分の効果は残る）
/// </summary>
public static class RunBoons
{
    /// <summary>false なら選ぶ画面を出さない（安全弁）。</summary>
    public static bool Enabled = true;

    public const int MaxStacks = 3;
    public const int Count = 14;

    public const float ReachPerStack = 1.25f;
    public const float SizePerStack = 1.25f;
    public const float SuctionPerStack = 1.5f;
    public const float CooldownCutPerStack = 1f;
    public const float MinMissCooldown = 1f;
    public const float ElementPerStack = 0.20f;   // 1 重ねにつき +20%（足し算）
    public const float HealIntervalSeconds = 1f;  // 食べて癒えるは 1 秒に 1 回まで
    public const float ManaCapPerStack = 20f;
    public const float HealFractionPerStack = 0.03f;
    public const float CritPerStack = 0.10f;
    public const float DamageTakenCutPerStack = 0.08f;   // 厚い皮
    public const float GoldPerStack = 0.20f;             // 金の匂い
    public const float MoveSpeedPerStack = 0.06f;        // 速い足
    public const float ManaSpringPerStack = 0.20f;       // 魔力の泉（上限の割合）

    static readonly int[] s_stacks = new int[Count];

    // ドメインリロード無効でも前回の static が残らないようにする
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Array.Clear(s_stacks, 0, s_stacks.Length);
        LastOfferedDepth = 0;
        LastHealAt = float.NegativeInfinity;
        s_springDepth = -1;
        s_goldCarry = 0.0001f;
        Changed = null;
    }

    // ── 魔力の泉: 層に入った時に補充する ──
    static int s_springDepth = -1;   // 補充した一番新しい層（同じ層で二度補充しない）

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void BootSpring()
    {
        RunGoal.Changed -= OnDepthForSpring;
        RunGoal.Changed += OnDepthForSpring;
    }

    static void OnDepthForSpring()
    {
        int depth = RunGoal.Depth;
        if (depth < 0) { s_springDepth = -1; return; }   // ダンジョンを出た。次の入場でまた効かせる
        if (depth == s_springDepth) return;
        s_springDepth = depth;
        int st = Stacks(RunBoonId.ManaSpring);
        if (st <= 0) return;
        float target = ManaSpringTarget(PlayerMana.Cap, st);
        if (PlayerMana.Current < target)
            PlayerMana.Add(target - PlayerMana.Current, PlayerMana.Reason.Restore);
    }

    /// <summary>恵みが増えた・消えた。</summary>
    public static event Action Changed;

    public static int Stacks(RunBoonId id)
    {
        int i = (int)id;
        return i >= 0 && i < Count ? s_stacks[i] : 0;
    }

    public static void Grant(RunBoonId id)
    {
        int i = (int)id;
        if (i < 0 || i >= Count || s_stacks[i] >= MaxStacks) return;
        s_stacks[i]++;
        Changed?.Invoke();
    }

    /// <summary>死亡・ラン終了・新規開始・スロット読み込み（SpellEaterGrowth.ResetForRun と GameSessionState から呼ばれる）。</summary>
    /// <summary>恵みを出し終えた一番深い層（0 始まり）。同じ層で二度出さないため。</summary>
    public static int LastOfferedDepth;

    public static void ResetForRun()
    {
        LastOfferedDepth = 0;
        LastHealAt = float.NegativeInfinity;
        s_springDepth = -1;
        s_goldCarry = 0.0001f;
        bool any = false;
        for (int i = 0; i < Count; i++)
        {
            if (s_stacks[i] != 0) any = true;
            s_stacks[i] = 0;
        }
        if (any) Changed?.Invoke();
    }

    /// <summary>セーブ用: RunBoonId の番号順にスタック数を書き出す（stacks は一度空にする）。</summary>
    public static void CaptureTo(List<int> stacks)
    {
        if (stacks == null) return;
        stacks.Clear();
        for (int i = 0; i < Count; i++) stacks.Add(s_stacks[i]);
    }

    /// <summary>セーブから戻す。null・長さ不足/超過に耐え、0〜MaxStacks に切る。Changed は 1 回だけ。</summary>
    public static void RestoreFrom(IList<int> stacks, int lastOfferedDepth)
    {
        for (int i = 0; i < Count; i++)
        {
            int v = (stacks != null && i < stacks.Count) ? stacks[i] : 0;
            s_stacks[i] = Mathf.Clamp(v, 0, MaxStacks);
        }
        // 層に着いた後に戻しが走っても、もう出した層を巻き戻さない
        LastOfferedDepth = Mathf.Max(LastOfferedDepth, Mathf.Max(0, lastOfferedDepth));
        Changed?.Invoke();
    }

    // ── 効果（スタック数 → 値。純粋な計算）──
    public static float ReachMul(int stacks) => Mathf.Pow(ReachPerStack, Mathf.Clamp(stacks, 0, MaxStacks));
    public static float SizeMul(int stacks) => Mathf.Pow(SizePerStack, Mathf.Clamp(stacks, 0, MaxStacks));
    public static float SuctionBonus(int stacks) => SuctionPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    public static float MissCooldownCut(int stacks) => CooldownCutPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    public static float ManaCapBonus(int stacks) => ManaCapPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    public static float CritBonus(int stacks) => CritPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    public static float HealFraction(int stacks) => HealFractionPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    /// <summary>受けるダメージの倍率（足し算で 1 - 0.08 × 重ね）。</summary>
    public static float DamageTakenMul(int stacks) => 1f - DamageTakenCutPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    /// <summary>移動速度の倍率（足し算で 1 + 0.06 × 重ね）。</summary>
    public static float MoveSpeedMul(int stacks) => 1f + MoveSpeedPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    /// <summary>拾ったゴールドの増えた後の値（+20% × 重ね、四捨五入、重ねがあれば最低 +1）。</summary>
    public static int ApplyGold(int baseGold, int stacks)
    {
        int s = Mathf.Clamp(stacks, 0, MaxStacks);
        if (s <= 0 || baseGold <= 0) return baseGold;
        float carry = 0.0001f;
        return ApplyGold(baseGold, stacks, ref carry);
    }
    /// <summary>
    /// 端数を持ち越す版。コインは 1 枚 1G で 1 枚ずつ入るので、四捨五入だと 1 重ねで倍・2〜3 重ねで増えない、になる。
    /// 増える分を carry に貯め、1 以上たまった分だけ足す（5 枚拾うと +1、が 1 重ね）。
    /// </summary>
    public static int ApplyGold(int baseGold, int stacks, ref float carry)
    {
        int s = Mathf.Clamp(stacks, 0, MaxStacks);
        if (s <= 0 || baseGold <= 0) return baseGold;
        carry += baseGold * GoldPerStack * s;
        int extra = (int)carry;
        carry -= extra;
        return baseGold + extra;
    }
    /// <summary>魔力の泉で補充する先の値（上限 × 20% × 重ね）。</summary>
    public static float ManaSpringTarget(float cap, int stacks) => Mathf.Max(0f, cap) * ManaSpringPerStack * Mathf.Clamp(stacks, 0, MaxStacks);
    /// <summary>外した後の待ち（秒）から切った後の値。下限 1 秒（元がそれより短ければ元のまま）。</summary>
    public static float ApplyMissCooldown(float baseSeconds, int stacks)
        => Mathf.Min(baseSeconds, Mathf.Max(MinMissCooldown, baseSeconds - MissCooldownCut(stacks)));
    /// <summary>その属性の与ダメ倍率（火・氷・草。複数属性なら効いているものの最大）。</summary>
    public static float ElementMul(ElementMask e, int fire, int ice, int grass)
    {
        float best = 1f;
        if ((e & ElementMask.Fire) != 0) best = Mathf.Max(best, 1f + ElementPerStack * Mathf.Clamp(fire, 0, MaxStacks));
        if ((e & ElementMask.Ice) != 0) best = Mathf.Max(best, 1f + ElementPerStack * Mathf.Clamp(ice, 0, MaxStacks));
        if ((e & ElementMask.Grass) != 0) best = Mathf.Max(best, 1f + ElementPerStack * Mathf.Clamp(grass, 0, MaxStacks));
        return best;
    }

    /// <summary>「食べて癒える」の回復は 1 秒に 1 回まで。now と前回の時刻から、今回復してよいか。</summary>
    public static bool CanHealNow(float now, float lastHealAt) => now - lastHealAt >= HealIntervalSeconds;

    /// <summary>前回回復した時刻（Time.time）。ラン開始・リセットで負の大きな値に戻す。</summary>
    public static float LastHealAt = float.NegativeInfinity;

    // ── 今の持ち物での読み口（既存の計算が呼ぶ）──
    public static float ReachMul() => ReachMul(Stacks(RunBoonId.LongNeck));
    public static float SizeMul() => SizeMul(Stacks(RunBoonId.BigMouth));
    public static float SuctionBonus() => SuctionBonus(Stacks(RunBoonId.StrongSuction));
    public static float ApplyMissCooldown(float baseSeconds) => ApplyMissCooldown(baseSeconds, Stacks(RunBoonId.QuickRegrow));
    public static float ElementMul(ElementMask e)
        => ElementMul(e, Stacks(RunBoonId.FireTongue), Stacks(RunBoonId.IceTongue), Stacks(RunBoonId.GrassTongue));
    public static float ManaCapBonus() => ManaCapBonus(Stacks(RunBoonId.FullStomach));
    public static float CritBonus() => CritBonus(Stacks(RunBoonId.SharpEye));
    public static float HealFraction() => HealFraction(Stacks(RunBoonId.EatToHeal));
    public static float DamageTakenMul() => DamageTakenMul(Stacks(RunBoonId.ThickHide));
    public static float MoveSpeedMul() => MoveSpeedMul(Stacks(RunBoonId.SwiftFeet));
    static float s_goldCarry = 0.0001f;   // 金の匂いの端数（ラン中だけ持ち越す）
    public static int ApplyGold(int baseGold) => ApplyGold(baseGold, Stacks(RunBoonId.GoldNose), ref s_goldCarry);

    /// <summary>上限に達していない恵みから、重複なしで count 個選ぶ（残りが少なければ少なく返す）。</summary>
    public static RunBoonId[] RollChoices(System.Random rng, int count = 3)
        => RollChoices(rng, count, null);

    /// <summary>除外する恵みを渡せる版（効かない恵みを出さないため。null なら除外なし）。</summary>
    public static RunBoonId[] RollChoices(System.Random rng, int count, ICollection<RunBoonId> exclude)
        => RollChoices(rng, count, exclude, null);

    /// <summary>
    /// 必ず入れる恵み（forced）を渡せる版。forced は 1 枚目に固定する。
    /// 上限に達している・除外リストにある・範囲外のときは固定せず、ふつうの抽選になる。
    /// </summary>
    public static RunBoonId[] RollChoices(System.Random rng, int count, ICollection<RunBoonId> exclude, RunBoonId? forced)
    {
        var pool = new List<RunBoonId>();
        for (int i = 0; i < Count; i++)
        {
            var id = (RunBoonId)i;
            if (s_stacks[i] < MaxStacks && (exclude == null || !exclude.Contains(id))) pool.Add(id);
        }
        if (rng == null) rng = new System.Random();
        int n = Mathf.Min(Mathf.Max(0, count), pool.Count);
        var result = new RunBoonId[n];
        int start = 0;
        if (forced.HasValue && n > 0 && pool.Contains(forced.Value))
        {
            result[0] = forced.Value;
            pool.Remove(forced.Value);
            start = 1;
        }
        for (int k = start; k < n; k++)
        {
            int j = rng.Next(pool.Count);
            result[k] = pool[j];
            pool.RemoveAt(j);
        }
        return result;
    }

    public static string NameOf(RunBoonId id)
    {
        switch (id)
        {
            case RunBoonId.LongNeck: return GameStrings.T("長い首", "Long Neck", "Pescoço Longo");
            case RunBoonId.BigMouth: return GameStrings.T("大口", "Big Mouth", "Boca Grande");
            case RunBoonId.StrongSuction: return GameStrings.T("強い吸い込み", "Strong Suction", "Sucção Forte");
            case RunBoonId.QuickRegrow: return GameStrings.T("早い生え直し", "Quick Regrow", "Rebrota Rápida");
            case RunBoonId.FireTongue: return GameStrings.T("炎の舌", "Fire Tongue", "Língua de Fogo");
            case RunBoonId.IceTongue: return GameStrings.T("氷の舌", "Ice Tongue", "Língua de Gelo");
            case RunBoonId.GrassTongue: return GameStrings.T("草の舌", "Grass Tongue", "Língua de Grama");
            case RunBoonId.FullStomach: return GameStrings.T("満ちる胃", "Full Stomach", "Estômago Cheio");
            case RunBoonId.EatToHeal: return GameStrings.T("食べて癒える", "Eat to Heal", "Comer para Curar");
            case RunBoonId.SharpEye: return GameStrings.T("鋭い目", "Sharp Eye", "Olhar Afiado");
            case RunBoonId.ThickHide: return GameStrings.T("厚い皮", "Thick Hide", "Pele Grossa");
            case RunBoonId.GoldNose: return GameStrings.T("金の匂い", "Nose for Gold", "Faro para Ouro");
            case RunBoonId.SwiftFeet: return GameStrings.T("速い足", "Swift Feet", "Pés Ligeiros");
            case RunBoonId.ManaSpring: return GameStrings.T("魔力の泉", "Mana Spring", "Fonte de Mana");
        }
        return id.ToString();
    }

    public static string DescOf(RunBoonId id)
    {
        switch (id)
        {
            case RunBoonId.LongNeck: return GameStrings.T("口が届く距離 ×1.25", "Mouth reach ×1.25", "Alcance da boca ×1,25");
            case RunBoonId.BigMouth: return GameStrings.T("口の大きさ ×1.25", "Mouth size ×1.25", "Tamanho da boca ×1,25");
            case RunBoonId.StrongSuction: return GameStrings.T("吸い込む範囲 +1.5m", "Suction range +1.5 m", "Alcance de sucção +1,5 m");
            case RunBoonId.QuickRegrow: return GameStrings.T("外した後の待ち -1 秒（最短 1 秒）", "Wait after a miss -1 s (min 1 s)", "Espera após errar -1 s (mín. 1 s)");
            case RunBoonId.FireTongue: return GameStrings.T("炎の魔法のダメージ +20%", "Fire spell damage +20%", "Dano de feitiços de fogo +20%");
            case RunBoonId.IceTongue: return GameStrings.T("氷の魔法のダメージ +20%", "Ice spell damage +20%", "Dano de feitiços de gelo +20%");
            case RunBoonId.GrassTongue: return GameStrings.T("草の魔法のダメージ +20%", "Grass spell damage +20%", "Dano de feitiços de grama +20%");
            case RunBoonId.FullStomach: return GameStrings.T("魔力の上限 +20", "Max mana +20", "Mana máxima +20");
            case RunBoonId.EatToHeal: return GameStrings.T("魔法陣を食べるたび最大 HP の 3% 回復（1 秒に 1 回まで）", "Eating a casting circle heals 3% of max HP (once per second)", "Devorar um círculo de conjuração cura 3% do HP máximo (1 vez por segundo)");
            case RunBoonId.SharpEye: return GameStrings.T("会心率 +10%", "Crit chance +10%", "Chance de crítico +10%");
            case RunBoonId.ThickHide: return GameStrings.T("受けるダメージ -8%", "Damage taken -8%", "Dano recebido -8%");
            case RunBoonId.GoldNose: return GameStrings.T("拾うお金 +20%", "Gold picked up +20%", "Ouro coletado +20%");
            case RunBoonId.SwiftFeet: return GameStrings.T("移動速度 +6%", "Move speed +6%", "Velocidade de movimento +6%");
            case RunBoonId.ManaSpring: return GameStrings.T("層に入ると魔力が上限の 20% まで満ちる（重ねるごとに +20%）", "On entering a floor, mana refills to 20% of max (+20% per stack)", "Ao entrar num andar, a mana enche até 20% do máximo (+20% por nível)");
        }
        return "";
    }
}
