using UnityEngine;

/// <summary>吸ったものの手応えの段（2026-10-19）。</summary>
public enum AbsorbFeelTier
{
    /// <summary>段分けを切っている（前のまま、全部同じ強さ）。</summary>
    Legacy,
    /// <summary>妖精。いちばん弱い。時間は止めない。</summary>
    Fairy,
    /// <summary>魔法陣・詠唱中の体。吸ったと分かればいい。</summary>
    Circle,
    /// <summary>敵の弾・ビームを普通に吸った。</summary>
    Normal,
    /// <summary>大きい魔法（吸うと魔力が多い弾）を吸った。</summary>
    Big,
    /// <summary>ギリギリ吸い。渦を出した直後（当たる寸前）に飲んだ。いちばん強い。</summary>
    Just,
    /// <summary>早め。口を開けて待っていた所に弾が来た（2026-10-20）。成功だが演出は最小。</summary>
    Early,
}

/// <summary>
/// 吸収の手応えを段に分ける（2026-10-19）。
/// 本人「敵の魔法を吸うのが一番気持ちいい。魔法陣は吸ったのが分かればいい。音は激しくなくていい」。
///
/// 段は <see cref="PlayerAbsorbState.NotifyAbsorbSuccess(Transform,string,Component,AbsorbKind)"/> が決めて
/// <see cref="Last"/> に置く。渦（PlayerDrainHoleSkill）・世界のスロー・周りの暗さ・衝撃波がそれを読む。
///
/// 数値は Player.prefab の <see cref="AbsorbFeelSettings"/>。そのコンポーネントを切ると前のまま（全部同じ強さ）。
/// </summary>
public static class AbsorbFeel
{
    public static AbsorbFeelTier Last { get; private set; } = AbsorbFeelTier.Legacy;

    /// <summary>
    /// 妖精を吸ったときの音の大きさ（2026-11-12 本人「妖精吸っただけで音がうるさいから、妖精とか吸ったときは音を削ってもいいかもね」）。
    /// 吸い込みの音（一撃・吸収音・重低音・飲み込み・手元に収まる音）に掛ける。
    /// </summary>
    public static float FairyAbsorbVolume = 0.25f;
    /// <summary>妖精そのものの音（はじける音・回復の音・引っぱる音）に掛ける。</summary>
    public static float FairyOwnVolume = 0.5f;

    /// <summary>今の吸収の音に掛ける倍率（妖精なら小さく、ほかは 1）。</summary>
    public static float VolumeScale => Last == AbsorbFeelTier.Fairy ? FairyAbsorbVolume : 1f;

    static float s_drainCastStartedUnscaled = -100f;
    static bool s_drainAbsorbedThisCast;

    /// <summary>渦を撃ち出した瞬間（PlayerDrainHoleSkill.FireFromCharge）。ギリギリ吸いの物差しの起点。</summary>
    public static void NoteDrainCastStarted()
    {
        s_drainCastStartedUnscaled = Time.unscaledTime;
        s_drainAbsorbedThisCast = false;
    }

    /// <summary>吸収の入口から 1 回だけ呼ぶ。</summary>
    public static AbsorbFeelTier Classify(AbsorbKind kind, Component threatSource, string stealAttackId, Transform dealer)
    {
        AbsorbFeelSettings s = AbsorbFeelSettings.Active;
        bool firstOfCast = !s_drainAbsorbedThisCast;
        s_drainAbsorbedThisCast = true;

        if (s == null) { Last = AbsorbFeelTier.Legacy; return Last; }

        if (threatSource != null && (threatSource.GetType().Name == "DrainFairy" || threatSource is ElementSoulPickup))   // 属性の魂も妖精と同じ軽い手応え（2026-11-19）
            Last = AbsorbFeelTier.Fairy;
        else if (kind == AbsorbKind.Circle || kind == AbsorbKind.Body)
            Last = AbsorbFeelTier.Circle;
        else
        {
            Last = AbsorbFeelTier.Normal;
            float mana = ResolveMana(stealAttackId, dealer);
            if (mana >= s.bigManaThreshold)
                Last = AbsorbFeelTier.Big;

            // ギリギリ吸い: 弾だけ（ビームは吸い続けるので外す）。渦を出してから最初に飲んだ 1 発で、
            // 出してから飲むまでが短い ＝ 当たる寸前に口を開けた。
            if (kind == AbsorbKind.Projectile || kind == AbsorbKind.Melee || kind == AbsorbKind.Unknown)
            {
                float age = float.MaxValue;
                if (PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole)
                    age = firstOfCast ? Time.unscaledTime - s_drainCastStartedUnscaled : float.MaxValue;
                else
                    age = Time.unscaledTime - PlayerAbsorbState.WindowOpenedAtUnscaled;
                if (age <= s.justWindowSeconds)
                    Last = AbsorbFeelTier.Just;
                // 早め: 口を開けてから長く待っていた（2026-10-20）。最初の 1 発だけ。成功で罰はないが、演出は最小にして
                // 「ギリギリまで引きつけた方が気持ちいい」を差で見せる。
                else if (s.earlyEnabled && firstOfCast && age < float.MaxValue && age >= s.earlyAfterSeconds)
                    Last = AbsorbFeelTier.Early;
            }
        }
        if (s.logTier)
            Debug.Log($"[AbsorbFeel] {Last}（kind={kind} attack={stealAttackId}）");
        return Last;
    }

    static float ResolveMana(string attackId, Transform dealer)
    {
        if (dealer == null) return 0f;
        EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(dealer);
        if (reward == null) return 0f;
        if (!reward.TryResolveStolenSkill(attackId, out PlayerSkillDefinition skill) || skill == null) return 0f;
        return skill.manaOnAbsorb;
    }

    /// <summary>手応えの強さ（渦の揺れ・衝撃波・暗さ・振動に掛ける）。Legacy は 1。</summary>
    public static float Weight
    {
        get
        {
            var s = AbsorbFeelSettings.Active;
            if (s == null) return 1f;
            switch (Last)
            {
                case AbsorbFeelTier.Fairy: return s.fairy.weight;
                case AbsorbFeelTier.Circle: return s.circle.weight;
                case AbsorbFeelTier.Normal: return s.normal.weight;
                case AbsorbFeelTier.Big: return s.big.weight;
                case AbsorbFeelTier.Just: return s.just.weight;
                case AbsorbFeelTier.Early: return s.early.weight;
            }
            return 1f;
        }
    }

    public static AbsorbFeelSettings.Tier Current
    {
        get
        {
            var s = AbsorbFeelSettings.Active;
            if (s == null) return null;
            switch (Last)
            {
                case AbsorbFeelTier.Fairy: return s.fairy;
                case AbsorbFeelTier.Circle: return s.circle;
                case AbsorbFeelTier.Normal: return s.normal;
                case AbsorbFeelTier.Big: return s.big;
                case AbsorbFeelTier.Just: return s.just;
                case AbsorbFeelTier.Early: return s.early;
            }
            return null;
        }
    }
}
