using System;
using UnityEngine;

/// <summary>
/// スペルイーターの成長（2026-11-12 設計: design/スペルイーターの成長と入れ替えUI_設計_1112.md → 2026-11-13 枝のツリーへ）。
///
/// <para>
/// <b>2026-11-13 から、つぼみの数と輪は <see cref="SpellEaterTree"/> が持つ（ずっと残る）。</b>
/// 魔法陣を食べると「スペルイーター強化」が溜まり、緑の輪が一周するとポイントが 1 入る。ポイントで枝（長さ・吸い込み・つぼみ・口）を伸ばす。
/// 前の一本道（3・5・7 でつぼみが増える・上限と肥料）はやめた。このクラスは今までの呼び口（Buds・Nutrient・AddNutrient…）をそのまま残して、中身をツリーへつなぐ。
/// </para>
/// 魔法陣ボーナス（§6）はランだけのまま: 属性つきの魔法陣でその属性の威力 +10%（最大 +50%）、属性なしで魔力上限 +5（最大 +25）。
/// 数字は全部仮。
/// </summary>
public static class SpellEaterGrowth
{
    // ── 数字（仮）──
    public static int MaxBuds = 4;
    public static int NutrientNew = 1, NutrientSame = 2, NutrientFeed = 2, NutrientEvicted = 1;
    /// <summary>枝が全部伸びきった後の強化 1 = 魔力いくつ。</summary>
    public static float ManaPerOverflowNutrient = 10f;
    public static float ElementBonusPerCircle = 0.10f, ElementBonusMax = 0.50f;
    public static float ManaCapPerNeutralCircle = 5f, ManaCapMax = 25f;

    // ── 状態 ──
    static int s_budFloor;   // セーブの魔法に合わせた最低のつぼみ（ランだけ）
    static readonly int[] s_elementCircles = new int[4];   // 雷・火・毒・氷（ElementMask のビット順）
    static int s_neutralCircles;

    public static event Action Changed;
    /// <summary>輪が一周してポイントが入った（HUD のパッと光る演出用。前はつぼみが増えた時）。</summary>
    public static event Action BudGrown;
    /// <summary>強化が入った（量）。</summary>
    public static event Action<int> NutrientGained;

    /// <summary>つぼみの数（ツリーの「つぼみ」の枝。ずっと残る）。</summary>
    public static int Buds => Mathf.Clamp(Mathf.Max(SpellEaterTree.Buds, s_budFloor), 1, MaxBuds);
    /// <summary>次のポイントまでに溜まった強化（輪の溜まり具合）。</summary>
    public static int Nutrient => SpellEaterTree.Progress;
    public static int NeedForNext => SpellEaterTree.NeedForNext;
    /// <summary>上限は無くなった（ツリーで伸ばす）。HUD・図鑑の互換のため残す。</summary>
    public static int BudCap => Buds;
    public static bool AtCap => false;
    /// <summary>枝が全部伸びきって、輪がもう回らない（強化は魔力に変わる）。</summary>
    public static bool Maxed => SpellEaterTree.RemainingRaises <= 0;
    public static float Progress01 => Maxed ? 1f : NeedForNext <= 0 ? 1f : Mathf.Clamp01(Nutrient / (float)NeedForNext);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Changed = null; BudGrown = null; NutrientGained = null; ResetState(); }

    // 大輪「二輪咲き」（2026-11-13 夜）: 同じ魔法陣を 2 回食べた魔法（そのランの間）。撃つと 2 発同時
    static readonly System.Collections.Generic.HashSet<string> s_twin = new System.Collections.Generic.HashSet<string>();
    public static bool IsTwin(string skillId) => !string.IsNullOrEmpty(skillId) && s_twin.Contains(skillId);
    /// <summary>同じ魔法陣をもう一度食べた（二輪咲きが咲いていれば、その魔法を二輪にする）。</summary>
    public static void OnSameCircleEaten(PlayerSkillDefinition skill)
    {
        if (skill == null || !SpellEaterTree.CapstoneOn(SpellEaterTree.Branch.Buds)) return;
        if (s_twin.Add(skill.skillId)) { Debug.Log($"[SpellEaterTree] 二輪咲き: {skill.ResolveDisplayName()} が 2 発同時になった"); Changed?.Invoke(); }
    }

    static void ResetState()
    {
        s_twin.Clear();
        s_budFloor = 0; s_neutralCircles = 0;
        for (int i = 0; i < s_elementCircles.Length; i++) s_elementCircles[i] = 0;
    }

    /// <summary>ツリーが変わった（枝を伸ばした）。</summary>
    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>死亡・新しいラン。ツリー（つぼみの数・輪）は残る。消えるのは魔法陣ボーナスだけ。</summary>
    public static void ResetForRun()
    {
        ResetState();
        PlayerMana.SetGrowthCapBonus(0f);
        RunBoons.ResetForRun();   // ラン中の恵みもここで消す
        Changed?.Invoke();
    }

    /// <summary>
    /// セーブから魔法を戻したとき、つぼみの数が魔法の数より少なくならないようにする（2026-11-12 夜）。
    /// </summary>
    public static void EnsureBudsAtLeast(int n)
    {
        n = Mathf.Clamp(n, 1, MaxBuds);
        if (Buds >= n) return;
        s_budFloor = n;
        Debug.Log($"[SpellEaterGrowth] セーブの魔法に合わせてつぼみ {Buds}");
        Changed?.Invoke();
    }

    /// <summary>スペルイーター強化が入った。輪が一周したらポイント（<see cref="SpellEaterTree"/>）。枝が全部伸びきっていたら魔力に変える。</summary>
    public static void AddNutrient(int amount, string why = null)
    {
        if (amount <= 0) return;
        NutrientGained?.Invoke(amount);
        int before = SpellEaterTree.EaterLevel;
        int overflow = SpellEaterTree.AddProgress(amount);
        if (overflow > 0)
            PlayerMana.Add(overflow * ManaPerOverflowNutrient, PlayerMana.Reason.AbsorbCircle);
        Debug.Log($"[SpellEaterGrowth] 強化 +{amount}（{why}）→ 輪 {Nutrient}/{NeedForNext}・レベル {SpellEaterTree.EaterLevel}・ポイント {SpellEaterTree.Points}・つぼみ {Buds}");
        if (SpellEaterTree.EaterLevel > before) BudGrown?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>前の「肥料」の受け口。今はポイント +1（中身は後で決める）。</summary>
    public static void ApplyFertilizer()
    {
        SpellEaterTree.DebugGivePoints(1);
        Debug.Log("[SpellEaterGrowth] 肥料 → ポイント +1");
        Changed?.Invoke();
    }

    /// <summary>魔法陣を食べた（魔法陣ボーナス）。</summary>
    public static void OnCircleEaten(PlayerSkillDefinition skill)
    {
        ElementMask e = skill != null ? skill.element : ElementMask.None;
        if (e == ElementMask.None)
        {
            s_neutralCircles++;
            PlayerMana.SetGrowthCapBonus(Mathf.Min(ManaCapMax, s_neutralCircles * ManaCapPerNeutralCircle));
        }
        else
        {
            for (int i = 0; i < 4; i++)
                if (((int)e & (1 << i)) != 0) s_elementCircles[i]++;
        }
        Changed?.Invoke();
    }

    /// <summary>その属性の魔法の威力の倍率（1 = そのまま）。</summary>
    public static float ElementDamageMultiplier(ElementMask e)
    {
        float best = 0f;
        for (int i = 0; i < 4; i++)
            if (((int)e & (1 << i)) != 0)
                best = Mathf.Max(best, Mathf.Min(ElementBonusMax, s_elementCircles[i] * ElementBonusPerCircle));
        return 1f + best;
    }

    public static int ElementCircles(int bit) => bit >= 0 && bit < 4 ? s_elementCircles[bit] : 0;
    public static float ManaCapBonus => Mathf.Min(ManaCapMax, s_neutralCircles * ManaCapPerNeutralCircle);
}
