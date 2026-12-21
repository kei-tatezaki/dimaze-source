using UnityEngine;

/// <summary>
/// 吸収成功時に敵からスキルを奪う。
/// 攻撃開始時に指定された attackId に対応するスキルのみ（未登録は奪取なし）。
///
/// <b>奪えるのは魔力を帯びた技だけ</b>（<see cref="PlayerSkillDefinition.carriesMagic"/>）。
/// 突進のような物理技は、渦が飲めないのと同じ理由で奪えない ――
/// 吸収と奪取は同じ瞬間に起きる1つの出来事なので、条件がずれると
/// 「飲めないのに奪える」という説明のつかない状態ができる。
/// </summary>
public static class PlayerSkillAbsorbSteal
{
    static bool _stolenThisAbsorb;


    /// <summary>吸ったときに起きること（覚えるか・魔力がいくつ入るか）。</summary>
    public struct AbsorbGain
    {
        public bool Learn;
        public float Mana;
    }

    /// <summary>
    /// 吸ったときの決まり（2026-10-16）。テストから直接呼べるよう、状態に触らない関数にしてある。
    ///   魔法陣を吸う → 覚えていなければ覚える。魔力は弾と同じ（11/18 に 2 倍をやめた）。
    ///   弾を吸う     → 魔力だけ。ただし魔法陣を出さない技（learnFromCircleOnly が OFF）は弾でも覚える。
    /// </summary>
    /// <summary>入れ替え待ち（養分にするか選ぶ）の時も魔力を入れる。false で前の動き（入れない）。</summary>
    public static bool ManaEvenWhenFed = true;

    /// <summary>魔法陣を食べたときの魔力の倍率（弾を 1 として）。</summary>
    public const float CircleManaMultiplier = 1f;

    public static AbsorbGain ResolveGain(PlayerSkillDefinition skill, bool fromCircle, bool known)
    {
        if (skill == null)
            return default;
        bool mayLearn = fromCircle || !skill.learnFromCircleOnly;
        bool learn = !known && mayLearn;
        // 魔法陣でも魔力は弾と同じ（2026-11-18 本人「魔法陣なら 2 倍をやめよう」。前は 2 倍で、最初の 1 個を食べただけであふれていた）。
        // 魔法陣のうまみは「覚える」と「スペルイーターが育つ」（SpellEaterGrowth.AddNutrient は魔法陣だけ）。
        float mana = Mathf.Max(0f, skill.manaOnAbsorb) * (fromCircle ? CircleManaMultiplier : 1f);
        // 溜め込ませない決まり: 上限を小さくした代わりに、食べた時にたくさん入る（2026-11-16）
        if (PlayerMana.NoHoardRules)
            mana *= PlayerMana.AbsorbGainMultiplier;
        // 初めて覚えたときは、少なくとも 1 発ぶん入れる（覚えたのに暗いまま、を作らない）。
        // 見張りのレーザー（魔法陣で 24／1 回 30）、バンジャの狂化、ゴロツキの突進を体で吸ったとき（+10／1 回 20）が該当していた。
        if (learn)
            mana = Mathf.Max(mana, skill.ManaUnit);
        return new AbsorbGain { Learn = learn, Mana = mana };
    }
    static bool _bound;

    public static void Bind()
    {
        if (_bound)
            return;

        PlayerAbsorbState.OnAbsorbWindowOpened -= OnAbsorbWindowOpened;
        PlayerAbsorbState.OnAbsorbWindowOpened += OnAbsorbWindowOpened;
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= OnSuccess;
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += OnSuccess;

        // 攻撃中断は必ず奪取のあと。先に中断すると EnemySkillRewardOnDeath.ActiveAttackId が
        // 消えて、近接攻撃（attackId を弾から受け取れない側）の奪取が落ちる。
        EnemyAbsorbCancelDispatcher.Bind();
        _bound = true;
    }

    public static void Unbind()
    {
        PlayerAbsorbState.OnAbsorbWindowOpened -= OnAbsorbWindowOpened;
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= OnSuccess;
        EnemyAbsorbCancelDispatcher.Unbind();
        _bound = false;
    }

    /// <summary>
    /// 直近の吸収で実際にスキルを奪えたか（Placed / Stacked）。
    /// 攻撃を畳む側が「奪った」と「打ち消しただけ」で演出を分けるために読む。
    /// 中断処理は奪取処理の後に走るので、その時点でこの値は確定している。
    /// </summary>
    public static bool LastDodgeStoleSkill { get; private set; }

    static void OnAbsorbWindowOpened()
    {
        _stolenThisAbsorb = false;
        LastDodgeStoleSkill = false;
    }

    /// <summary>
    /// ON にすると、奪えなかったときも理由を出す。
    ///
    /// 既定で ON。判定が通っているのに何も起きないとき、
    /// 「判定が通っていない」のか「奪う物が登録されていない」のかが
    /// 区別できないと、当たり判定側を延々と疑うことになる。
    /// 失敗の理由はここでしか分からない。
    /// </summary>
    public static bool LogStealFailures { get; set; } = true;

    static void LogFail(string reason, Transform dealer)
    {
        if (!LogStealFailures)
            return;

        Debug.Log($"[StolenSkill] 奪取できず: {reason}（相手={dealer?.name ?? "不明"}）");
    }

    static void OnSuccess(Transform dealer)
    {
        if (_stolenThisAbsorb)
            return;
        _stolenThisAbsorb = true;

        if (dealer == null)
        {
            LogFail("攻撃してきた相手が特定できない（dealer が null）", null);
            return;
        }

        EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(dealer);
        if (reward == null)
        {
            LogFail("相手に EnemySkillRewardOnDeath が付いていない", dealer);
            return;
        }

        if (!reward.TryResolveStolenSkill(
                PlayerAbsorbState.LastAbsorbStealAttackId,
                out PlayerSkillDefinition skill)
            || skill == null
            || !skill.HasValidId)
        {
            string attackId = PlayerAbsorbState.LastAbsorbStealAttackId
                ?? reward.ActiveAttackId ?? "(不明)";
            LogFail($"この攻撃に対応する奪取スキルが登録されていない attackId={attackId}"
                + "（敵プレハブの Steal Skills か Skill Reward を確認）", dealer);
            return;
        }

        // 魔力を帯びていない技は奪えない。
        //
        // ドレインホール側（PlayerAbsorbResolver.requireMagicForDrainHole）は
        // 既に同じ条件で飲むのを断っているので、渦から来た成功はここを必ず通る。
        // ここで再び見るのは<b>ドレインホール以外の吸収経路の抜け道</b>を塞ぐため ――
        // 奪取は渦だけでなくディムデコイ由来の吸収成功でも走るので、この一行が無いと
        // 「渦では飲めない突進が、デコイで吸ったら奪えた」になる。
        //
        // 吸収と奪取は同じ瞬間の1つの出来事、という前提を壊さないための同期。
        // 物理技を別経路（ドロップ・撃破報酬）で配るなら、それはここではなく
        // その経路の側に足すこと。
        if (!skill.carriesMagic)
        {
            LogFail($"『{skill.displayName}』は魔力を帯びていないので奪えない"
                + $"（{skill.name} の Carries Magic が OFF）", dealer);
            return;
        }

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null || !registry.isActiveAndEnabled)
        {
            LogFail("PlayerSkillRegistry が見つからない", dealer);
            return;
        }

        // 吸った魔法を手元に含む。もう一度ドレインホールのボタンで、そのまま撃ち返せる（2026-10-21）
        PlayerHeldSpell.Hold(registry.transform, skill);

        // ---- 魔力制（2026-10-16）----
        // 詠唱中の魔法陣（攻撃 ID の末尾が _Cast）を吸う → 覚えていなければ覚える＋魔力（弾と同じ）
        // 撃った後の弾・ビームを吸う → 魔力だけ。
        //   ただし魔法陣を出さない技（learnFromCircleOnly が OFF: ヘドロ・突風突進・魔法壁など）は、
        //   弾を吸っても覚えられるようにする。覚える道が無くなるため。
        string stealAttackId = PlayerAbsorbState.LastAbsorbStealAttackId ?? reward.ActiveAttackId ?? "";
        // 何を吸ったかは吸収の入口（PlayerAbsorbState）が決めて渡してくる。
        // 魔法陣と「詠唱中の体」は同じ扱い（覚える＋魔力）。
        AbsorbKind kind = PlayerAbsorbState.LastAbsorbKind;
        bool fromCircle = kind == AbsorbKind.Circle || kind == AbsorbKind.Body;
        Vector3 gainAt = dealer.position + Vector3.up * 1.2f;
        bool known = registry.FindSlotIndexBySkillId(skill.skillId) >= 0
            || registry.FindReserveIndexBySkillId(skill.skillId) >= 0;
        AbsorbGain gain = ResolveGain(skill, fromCircle, known);
        float manaGain = gain.Mana;
        // 胃袋 段 1（2026-11-14）: 弾の魔力 ×1.25
        if (!fromCircle && SpellEaterMinimalRules.Enabled && SpellEaterTree.StomachLevel >= 1) manaGain *= SpellEaterTree.StomachBulletManaMul;
        manaGain *= DungeonGen.FloorTraits.AbsorbGainMul;   // 飢えの層: 食べた魔力 ×1.5

        if (!gain.Learn)
        {
            LastDodgeStoleSkill = true;
            PlayerMana.Add(manaGain, fromCircle ? PlayerMana.Reason.AbsorbCircle : PlayerMana.Reason.Absorb, gainAt);
            // もう覚えている魔法の陣を吸った: 止めて、アイコンを枠へ飛ばす（2026-11-05 本人「取れたかわからない」）。
            // 弾を吸っただけのときは出さない（数が多く、毎回止めると戦闘が途切れる）。
            if (fromCircle && known)
                PlayerStolenSkillAcquireFx.PlayKnownCircleAbsorb(skill, dealer, registry.FindSlotIndexBySkillId(skill.skillId));
            Debug.Log($"[Mana] 吸収 +{manaGain:0}（{skill.displayName}・{(fromCircle ? "魔法陣" : "弾")}"
                + $"{(known ? "" : "・まだ覚えていない")}） → {PlayerMana.Current:0}/{PlayerMana.Cap:0}");
            return;
        }

        StolenSkillOfferResult result = registry.TryOfferStolenSkill(skill);
        int slotIndex = registry.FindSlotIndexBySkillId(skill.skillId);
        // 2026-11-16 本人「養分にしたら魔力が回復しないのやめよう」: つぼみが満杯で入れ替え待ち（→ 養分にする）でも魔力は入れる
        if (result != StolenSkillOfferResult.Rejected && (result != StolenSkillOfferResult.NeedsSwap || ManaEvenWhenFed))
        {
            PlayerMana.Add(manaGain, fromCircle ? PlayerMana.Reason.AbsorbCircle : PlayerMana.Reason.Absorb, gainAt);
            Debug.Log($"[Mana] 技を覚えた: {skill.displayName}  魔力 +{manaGain:0} → {PlayerMana.Current:0}/{PlayerMana.Cap:0}");
        }
        switch (result)
        {
            case StolenSkillOfferResult.Stacked:
            case StolenSkillOfferResult.Placed:
                LastDodgeStoleSkill = true;
                // 魔法陣を吸って初めて覚えた: 世界を止めて手元→枠まで見せる（2026-10-20）
                bool firstLearnCine = fromCircle && result == StolenSkillOfferResult.Placed
                    && FirstSpellLearnCinematic.TryPlay(skill, slotIndex);
                PlayerStolenSkillAcquireFx.Play(result, skill, dealer, slotIndex, firstLearnCine);
                // 初めて覚える演出のときは文字の通知を出さない（本人 10/20「名前は出さない、アイコンだけ」）
                if (!firstLearnCine)
                    ItemPickupFeedUI.NotifySkillLearned(skill);

                // 選んでいる枠にまだ魔法が残っていれば、勝手に切り替えない（2026-10-14 自分「まだスロットに魔法が残ってたのに
                // 自動で次の魔法に切り替わる仕様は消す」）。選んでいる枠が空のときだけ、奪った技へ寄せる。
                PlayerSkillDefinition selectedNow = registry.GetSelectedWheelSkill();
                if (selectedNow == null || selectedNow == skill)
                    registry.SelectWheelSkill(skill);

                // スロー中、その枠を光らせる（選択が動いた後に呼ぶ）。
                PlayerSkillHotbarHud.BeginStolenSkillGlow(
                    registry.FindSlotIndexBySkillId(skill.skillId));

                Debug.Log(
                    $"[StolenSkill] 吸収奪取 ({result}): {skill.displayName} ({skill.skillId}) " +
                    $"attackId={PlayerAbsorbState.LastAbsorbStealAttackId ?? reward.ActiveAttackId ?? "(legacy)"}");
                break;

            case StolenSkillOfferResult.Reserved:
                // ホイールが埋まっていたので控えへ。撃つにはスキルパネルでホイールへ移す。
                // 演出は Placed と同じ（停止・灰化・スロー・粒・目の衝撃・アイコン飛行）。
                // アイコンの行き先だけホイールの枠ではなくバックパックにする（2026-10-25）。
                LastDodgeStoleSkill = true;
                bool flewToBackpack = PlayerStolenSkillAcquireFx.Play(result, skill, dealer, -1);
                // 飛ぶなら未読バッジは着弾で増やす。飛べない（アイコン無し等）ならここで増やす。
                ItemPickupFeedUI.NotifySkillReserved(skill, addBadgeNow: !flewToBackpack);
                Debug.Log($"[StolenSkill] 吸収奪取 → 控え: {skill.displayName} ({skill.skillId})");
                break;

            case StolenSkillOfferResult.NeedsSwap:
                Debug.Log($"[StolenSkill] 満杯 → 入れ替え待ち: {skill.displayName} ({skill.skillId})");
                break;

            case StolenSkillOfferResult.Rejected:
            default:
                LogFail($"レジストリが受け取らなかった: {skill.displayName}"
                    + "（既に持っている／枠の条件を満たさない）", dealer);
                break;
        }
    }
}
