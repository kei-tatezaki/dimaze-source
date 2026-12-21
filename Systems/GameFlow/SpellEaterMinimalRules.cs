using UnityEngine;

/// <summary>
/// スペルイーター中心の最小版（2026-11-12）の決まりをまとめたスイッチ。
/// 設計: design/戦闘の価値観_奪う者が勝つ_剣なし試作_1112.md・design/スペルイーター中心_つぼみの成長と魔法図鑑_1112.md
/// 計画: design/最小版_スペルイーター中心_テスター配布_実装計画_1112.md
///
/// <see cref="Enabled"/> を false にすると、全部今までの遊び方に戻る。
/// </summary>
public static class SpellEaterMinimalRules
{
    /// <summary>最小版の決まりを使うか（全体のスイッチ）。</summary>
    public static bool Enabled = true;

    // ── 剣なし ──
    /// <summary>最初の剣（背中の控えに配る鉄の剣）を配らない。</summary>
    public static bool NoStartingWeapon => Enabled;

    // ── 素手＝攻撃力 0 ──
    /// <summary>武器を持っていないときの攻撃は攻撃力 0。当たりの処理（手応え・のけぞり・押し戻し）は普段どおり（2026-11-12 08:38）。</summary>
    // 2026-11-14 本人「素手で普通に殴るときもダメージ計算はしてほしい」「殻が割れた場合は拳でもダメージが入るように」
    // → 素手もふつうにダメージを計算する（攻撃力 0 はやめた）。殻が割れていないゴロツキには拳は 0（<see cref="ShellBlocksBareHands"/>）
    public static bool BareHandZeroPower => false;
    /// <summary>割れていない殻は拳を通さない（0 ダメージ・「0」と出る）。割れたら拳もふつうに入る（2026-11-14）。</summary>
    public static bool ShellBlocksBareHands => Enabled;
    /// <summary>魔法壁を出さない（2026-11-14 本人「魔法壁を消す」）。通路・強制戦闘の封印（→ 石の封印）・祭壇の閉じ込め・見張りの檻。</summary>
    public static bool NoMagicWalls => Enabled;

    // ── ゴロツキの殻 ──
    /// <summary>殻は弱点の属性の技でしか割れない（剣・拳・弱点でない技では削れない）（2026-11-12 08:38）。</summary>
    public static bool ShellOnlyBreaksByWeakness => Enabled;
    /// <summary>
    /// 殻も属性の鎧も、いったん割れないことにする（2026-11-13 01:47 本人「そもそも割れることを一回なくそう。考えなくていいよ。バーも消そう」）。
    /// 当たった手応え（ひびの音・弾かれ）は残す。殻の上からのダメージは減るだけで通る。
    /// 2026-11-14 本人「最初の戦闘を気持ちよくしたいからやっぱ殻が割れるのを追加して」→ <see cref="ShellCanBreak"/> で割れるのを戻した
    /// （前の決まり＝弱点の属性の技で割れる。最初の檻の間のゴロツキだけ「割れる寸前の殻」で、どの技でも 1 回で割れる）。
    /// </summary>
    public static bool ShellNeverBreaks => Enabled && !ShellCanBreak;
    /// <summary>殻が割れる（2026-11-14）。false で 11-13 の「割れない」に戻る。</summary>
    public static bool ShellCanBreak = true;

    // ── スペルイーターのクールタイム ──
    /// <summary>食べたら <see cref="AteCooldownSeconds"/>、外したら <see cref="MissCooldownSeconds"/>。</summary>
    public static bool HitMissCooldown => Enabled;
    /// <summary>外した後の待ち。枝の「口」で短くなる（<see cref="SpellEaterTree"/>・最初 5 秒）。</summary>
    public static float MissCooldownSeconds => SpellEaterTree.MissCooldownSeconds;
    public static float AteCooldownSeconds = 0f;

    // ── 持てる魔法 ──
    /// <summary>持てる魔法の数（つぼみの数）。最小版は 1。控えは無し（満杯なら入れ替え画面）。</summary>
    public static int SkillCapacity => Enabled ? Mathf.Clamp(SpellEaterGrowth.Buds, 1, 4) : 4;   // つぼみの数（成長で増える）
    public static bool NoSkillReserve => Enabled;

    // ── 杭とアスレ ──
    /// <summary>杭（部屋の杭・杭のアイテム・杭への食いつき）とアスレの部屋を出さない。</summary>
    public static bool NoStakes => Enabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        // 吸い取りの途中で引きちぎられたら外し（クールタイム 5 秒）
        SpellEaterTug.TornOff -= OnTornOff;
        SpellEaterTug.TornOff += OnTornOff;
    }

    static void OnTornOff(string reason)
    {
        if (!Enabled) return;
        var hole = Object.FindFirstObjectByType<PlayerDrainHoleSkill>();
        if (hole != null) hole.ApplyMissCooldownNow();
    }
}
