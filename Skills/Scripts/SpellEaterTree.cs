using System;
using UnityEngine;

/// <summary>
/// スペルイーターの枝（2026-11-13 設計: design/スペルイーターの枝分かれツリー_設計_1113.md）。
///
/// <para>
/// 本人 13:22「最初から上げるべきものが分かってた方がやりやすい」→「全部見えて、ポイントで選ぶ」「吸い込みは最初から少しある」。
/// スペルイーター強化が溜まって緑の輪が一周すると、レベルが 1 上がってポイントが 1 もらえる。
/// ポイント 1 で好きな枝を 1 段伸ばす。枝は全部・最大まで最初から見えている。
/// </para>
/// <list type="bullet">
/// <item><b>長さ</b>: 口が届く距離と口の大きさ。最初は手のひらの上につぼみがあるくらい（本人 11-13「最初はスペルイーター短くしよう」「手のひらに蕾があるくらい」）</item>
/// <item><b>吸い込み</b>: 妖精などの軽い物を口へ引き寄せる範囲。最初から少しある</item>
/// <item><b>つぼみ</b>: 持てる魔法の数（1 → 4）</item>
/// <item><b>生え直し</b>: 外した後の待ち時間</item>
/// <item><b>胃袋</b>（2026-11-14）: 図鑑で 5 種類食べると生える。弾の魔力・食べても口が閉じない・魔力回復・大輪「暴食」（5 個食べると巨大化）</item>
/// </list>
/// 大輪の上に<b>共鳴</b>（隣り合う 2 本の大輪を咲かせると開く・ポイント 3）、その上に<b>頂上「満開」</b>（共鳴 3 つで開く・ポイント 5）。
/// 設計: design/スペルイーターの枝_全体図_チート級まで_1113.md
/// <b>ずっと残る</b>（本人 12:25「ずっと残る」）: 枝の段・輪の溜まり具合は死んでも残る。
/// 2026-11-18 から<b>スロットのセーブ</b>（<see cref="GameSlotSaveData.eater"/>）に入る（前は PlayerPrefs）。ここはディスクに書かない。
/// スロットを有効にしたとき <see cref="Import"/> で入り、<see cref="GameSessionState.SaveCheckpoint"/> が <see cref="Export"/> で書き出す。
/// 使っていないポイントは持たない（<see cref="Points"/> = もらった − 使った。使った分は今の表から計算）。
/// 数字は全部仮。
/// </summary>
public static class SpellEaterTree
{
    public enum Branch { Reach = 0, Suction = 1, Buds = 2, Mouth = 3, Stomach = 4 }
    public const int BranchCount = 5;
    /// <summary>旧セーブ（v4 以前）の置き場。読むだけ（移行用）。書かない・消さない。</summary>
    public const string LegacyPrefsKey = "DIMAZE.SpellEaterTree.v1";

    // ── セーブ用の名前（Branch / Resonance の並び順どおり）──
    // これらの文字列は出荷後に変えない（セーブに入る。enum の名前や順番を変えても、ここは動かさない）。
    // 共鳴は「実際に隣り合わせる茎」で名付けた（enum 名の BudsRegrow は、今の並びでは 長さ × 生え直し）。
    public static readonly string[] BranchIds = { "reach", "suction", "buds", "regrow", "stomach" };
    public static readonly string[] ResonanceIds = { "eye_taste", "taste_reach", "reach_suction", "suction_buds", "reach_regrow", "regrow_stomach" };

    // ── 数字（仮）── 段 0 が最初
    // 最初は手のひらの上につぼみがあるくらい（本人 15:59「最初は本当に手のひらに出るくらいにしようぜ」16:00「手のひらに蕾があるくらい」）:
    // 届く距離 0・口の大きさ 1/4。食べるのは手元まで来た物だけ ―― 最初は吸い込み（4m）で引き寄せて食べる
    // 2026-11-19 夜 本人「最初の吸える範囲狭すぎない？最終的な長さをバカ長く」「長くしないとうまくいってるかわからん」→ 最初から口が伸びる（前は 0・0.45・0.8・1.1）
    public static readonly float[] ReachScaleByLevel = { 0.5f, 1.0f, 2.0f, 4.0f };        // 口が届く距離（元の長さに掛ける）
    public static readonly float[] SizeScaleByLevel = { 0.25f, 0.55f, 0.8f, 1.0f };      // 口の大きさ（元の大きさに掛ける）
    public static readonly float[] SuctionRadiusByLevel = { 1f, 1.3f, 1.6f, 2f };   // 11-19 21:45 本人「軽いものが吸える範囲が広すぎる」→ 半分に（直前は 2・2.5・3・4）   // 口が届く先からさらに吸い寄せる距離。本人「点線のほうが長すぎる」→ 口の長さより短く   // 2026-11-19 夜 本人「最初が狭すぎる。最終はバカ長く」（その前は 4・5.5・7・8.5）
    /// <summary>枝の画面の絵で使う輪の大きさ（本当の距離だと絵から大きくはみ出すので、絵の中だけ前の大きさ）。</summary>
    public static readonly float[] SuctionPreviewRadiusByLevel = { 4f, 5.5f, 7f, 8.5f };       // 引き寄せる範囲（m）。2026-11-19 全部の段を +1.5m（前は 2.5・4・5.5・7。吸う向きを前の扇に絞ったので狭く感じた）
    public static readonly float[] SuctionSpeedByLevel = { 6f, 7f, 8f, 9f };            // 引き寄せる速さ（m/秒・近いほど速い）
    public static readonly int[] BudsByLevel = { 1, 2, 3, 4 };                         // つぼみの数
    public static readonly float[] MissCooldownByLevel = { 5f, 4f, 3f, 2f };            // 外した後の待ち（秒）
    // 胃袋（2026-11-14・本人 21:36「魔法を吸うと持続時間が伸びる」「一回の発動で 5 個魔法を吸うとクソデカくなる」）
    public const int StomachUnlockKinds = 5;              // 図鑑で食べた種類がこれだけになると生える
    public static float StomachBulletManaMul = 1.25f;     // 段 1: 弾の魔力
    public static float StomachExtendPerAbsorb = 0.3f;    // 段 2: 食べるたびに口が開いている時間（秒）
    public static float StomachExtendMax = 3f;
    public static float StomachManaOnEatRatio = 0.05f;    // 段 3: 食べるたびに魔力（最大の割合）
    public static int GluttonyNeed = 5;                   // 大輪「暴食」: 1 回で食べる数（弾 1・魔法陣 2）。満開で 3
    public static int GluttonyNeedSummit = 3;
    // 11-14 06:18 本人「もっと壊れてもいいな」→ 口 ×3→×4・届く距離 ×1.5→×2・8→12 秒・最大 15→25 秒
    public static float GiantSeconds = 12f, GiantSizeMul = 4f, GiantReachMul = 2f, GiantExtendPerEat = 1.5f, GiantMaxSeconds = 25f;
    /// <summary>数字が伸びる段の数（1〜3 段目）。</summary>
    public const int MaxLevelPerBranch = 3;
    /// <summary>
    /// 大輪（2026-11-13 夜・本人 20:41「2 はよくわからんからとりあえず実装してくれ」）: 3 段目の先の 4 つ目の節。ポイント 2。
    /// 数字は増えないが、手の動かし方が変わる（長さ＝鞭噛み・吸い込み＝渦・つぼみ＝二輪咲き・生え直し＝噛み直し）。
    /// 設計: design/スペルイーターの枝_中身を増やす_設計_1113.md §1
    /// </summary>
    public const int CapstoneLevel = 4;
    public const int CapstoneCost = 2;
    /// <summary>1 本の枝の節の数（3 段＋大輪）。</summary>
    public const int NodesPerBranch = 4;
    public static int CostOf(int lv) => lv == CapstoneLevel ? CapstoneCost : 1;
    /// <summary>大輪を取っていて、オンになっている。</summary>
    public static bool CapstoneOn(Branch b) => IsOn(b, CapstoneLevel);
    public static string CapstoneName(Branch b)
    {
        switch (b)
        {
            case Branch.Reach: return GameStrings.T("鞭噛み", "Whip Bite", "Mordida Chicote");
            case Branch.Suction: return GameStrings.T("渦", "Vortex", "Vórtice");
            case Branch.Buds: return GameStrings.T("二輪咲き", "Twin Bloom", "Flor Dupla");
            case Branch.Stomach: return GameStrings.T("暴食", "Gluttony", "Gula");
            default: return GameStrings.T("噛み直し", "Second Bite", "Segunda Mordida");
        }
    }
    public static string CapstoneText(Branch b)
    {
        switch (b)
        {
            case Branch.Reach: return GameStrings.T("ボタンを長押しして離すと、首がしなって 2 倍遠くまで噛む（外すと待ちも 2 倍）", "Hold the button and release: the neck lashes out to bite twice as far (a miss doubles the wait too)", "Segure o botão e solte: o pescoço chicoteia e morde duas vezes mais longe (errar também dobra a espera)");
            case Branch.Suction: return GameStrings.T("吸い込みが敵の弾も引き寄せる（引き寄せた弾は魔力になる）", "Suction also pulls in enemy shots (shots pulled in become mana)", "A sucção também puxa os disparos inimigos (os disparos puxados viram mana)");
            case Branch.Buds: return GameStrings.T("同じ魔法陣を 2 回食べた魔法は、撃つと 2 発同時に出る（そのランの間）", "A spell whose circle you've eaten twice fires two at once (for the rest of the run)", "Um feitiço cujo círculo você devorou duas vezes dispara dois de uma vez (pelo resto da expedição)");
            case Branch.Stomach: return GameStrings.T("1 回の噛みで 5 個食べると（弾 1・魔法陣 2）巨大化: 口 ×4・届く距離 ×2・12 秒。巨大化中に食べると延びる", "Eat 5 in one bite (shot = 1, circle = 2) to go giant: mouth ×4, reach ×2 for 12 s. Eating while giant extends it", "Devore 5 numa só mordida (disparo = 1, círculo = 2) para ficar gigante: boca ×4, alcance ×2 por 12 s. Devorar enquanto gigante prolonga o efeito");
            default: return GameStrings.T("外した直後 0.7 秒だけ、もう一度噛める（1 回だけ）", "For 0.7 s right after a miss, you can bite once more (once only)", "Por 0,7 s logo após errar, você pode morder mais uma vez (só uma vez)");
        }
    }
    // ── 胃袋が生える ──
    /// <summary>胃袋の茎が生えている（図鑑で <see cref="StomachUnlockKinds"/> 種類食べた。一度生えたら消えない）。</summary>
    public static bool StomachUnlocked { get { EnsureLoaded(); return s_level[(int)Branch.Stomach] > 0 || SpellCodex.EatenKinds >= StomachUnlockKinds; } }
    public static bool BranchUnlocked(Branch b) => b != Branch.Stomach || StomachUnlocked;

    // ── 枝分かれ（2026-11-14 本人「だんだん枝分かれするスキルツリーにして、これから開放するんだよって道しるべを」）──
    // 根元 → 長さ 1 → { 長さの先 2・3・鞭噛み ／ 吸い込み } 、長さ 2 → 生え直し、吸い込み 1 → つぼみ、生え直し 1 → 胃袋（図鑑 5 種類も要る）
    // 1 段目を開くには、親の茎がその段まで伸びている必要がある。一度開いた茎は親をオフにしても消えない
    static readonly int[] ParentBranchOf = { -1, (int)Branch.Reach, (int)Branch.Suction, (int)Branch.Reach, (int)Branch.Mouth };
    static readonly int[] ParentLevelOf = { 0, 1, 1, 2, 1 };
    /// <summary>通しチェック用: 枝分かれの順番を無視する。</summary>
    public static bool DebugIgnorePrereqs;
    public static bool HasParent(Branch b) => ParentBranchOf[(int)b] >= 0;
    public static Branch ParentBranch(Branch b) => (Branch)Mathf.Max(0, ParentBranchOf[(int)b]);
    public static int ParentLevel(Branch b) => ParentLevelOf[(int)b];
    /// <summary>この茎の 1 段目を開ける順番に来ている（親が伸びている）。</summary>
    public static bool PrereqMet(Branch b) => DebugIgnorePrereqs || !HasParent(b) || Level(ParentBranch(b)) >= ParentLevel(b);
    /// <summary>この茎に手が届く（もう開いている、または親が伸びている）。</summary>
    public static bool BranchReachable(Branch b) => Level(b) > 0 || PrereqMet(b);

    // ── 共鳴（2026-11-14・隣り合う茎の大輪の掛け算）──
    // 茎の並び（設計）: 目・味覚・長さ・吸い込み ｜根元｜ つぼみ・生え直し・胃袋。目と味覚の茎はまだ無いので、その 2 つの共鳴は開けない
    public enum Resonance { EyeTaste = 0, TasteReach = 1, ReachSuction = 2, SuctionBuds = 3, BudsRegrow = 4, RegrowStomach = 5 }
    public const int ResonanceCount = 6;
    public const int ResonanceCost = 3;
    public const int SummitCost = 5;
    public const int SummitNeedResonances = 3;
    // 11-14 枝分かれで並びが 胃袋・生え直し・長さ・吸い込み・つぼみ になったので、連続咀嚼は 生え直し × 長さ（隣どうし）に変えた
    static readonly int[] ResLeft = { -1, -1, (int)Branch.Reach, (int)Branch.Suction, (int)Branch.Reach, (int)Branch.Mouth };
    static readonly int[] ResRight = { -1, (int)Branch.Reach, (int)Branch.Suction, (int)Branch.Buds, (int)Branch.Mouth, (int)Branch.Stomach };
    /// <summary>この共鳴の茎が両方ある（目・味覚の茎はまだ無い）。</summary>
    public static bool ResonanceExists(Resonance r) => ResLeft[(int)r] >= 0 && ResRight[(int)r] >= 0;
    public static Branch ResonanceLeft(Resonance r) => (Branch)Mathf.Max(0, ResLeft[(int)r]);
    public static Branch ResonanceRight(Resonance r) => (Branch)Mathf.Max(0, ResRight[(int)r]);
    public static string ResonanceName(Resonance r)
    {
        switch (r)
        {
            case Resonance.EyeTaste: return GameStrings.T("好物探し", "Craving", "Desejo");
            case Resonance.TasteReach: return GameStrings.T("狙い噛み", "Aimed Bite", "Mordida Certeira");
            case Resonance.ReachSuction: return GameStrings.T("捕食の網", "Feeding Net", "Rede de Caça");
            case Resonance.SuctionBuds: return GameStrings.T("満腹", "Sated", "Saciedade");
            case Resonance.BudsRegrow: return GameStrings.T("連続咀嚼", "Chain Chew", "Mastigação em Cadeia");
            default: return GameStrings.T("止まらない口", "Endless Maw", "Boca Sem Fim");
        }
    }
    public static string ResonanceText(Resonance r)
    {
        switch (r)
        {
            case Resonance.EyeTaste: return GameStrings.T("好物の魔法陣は壁越しに噛める（目と味覚の茎が生えたら）", "Bite favorite circles through walls (once the Eye and Taste stems grow)", "Morda círculos favoritos através das paredes (quando os caules do Olho e do Paladar crescerem)");
            case Resonance.TasteReach: return GameStrings.T("好物には溜めなしで鞭噛み（味覚の茎が生えたら）", "Whip Bite favorites with no charge (once the Taste stem grows)", "Mordida Chicote nos favoritos sem carregar (quando o caule do Paladar crescer)");
            case Resonance.ReachSuction: return GameStrings.T("鞭噛みの首が通った道の弾を全部吸い込む", "Swallows every shot along the path of the Whip Bite", "Engole todos os disparos no caminho da Mordida Chicote");
            case Resonance.SuctionBuds: return GameStrings.T("吸った弾を貯めて、次に撃つ魔法で一緒に撃ち返す（1 発につき 1 発・最大 +3 発）", "Store swallowed shots and fire them back with your next spell (1 per shot, up to +3)", "Guarde os disparos engolidos e devolva-os com o próximo feitiço (1 por disparo, até +3)");
            case Resonance.BudsRegrow: return GameStrings.T("食べるたびに次の噛みが遠く・大きくなる（5 回まで重なる・外すと戻る）", "Each meal makes the next bite longer and bigger (stacks up to 5, resets on a miss)", "Cada refeição deixa a próxima mordida mais longa e maior (acumula até 5, zera ao errar)");
            default: return GameStrings.T("巨大化している間は待ち 0（外しても待たない）", "No wait while giant (not even after a miss)", "Sem espera enquanto gigante (nem depois de errar)");
        }
    }
    /// <summary>開いた共鳴（オフも数える）。</summary>
    public static bool ResonanceOwned(Resonance r) { EnsureLoaded(); return (s_resOwned & (1 << (int)r)) != 0; }
    /// <summary>開いていて、オンで、両側の大輪もオン。</summary>
    public static bool ResonanceOn(Resonance r)
    {
        EnsureLoaded();
        return ResonanceOwned(r) && (s_resOff & (1 << (int)r)) == 0 && ResonanceExists(r)
            && CapstoneOn(ResonanceLeft(r)) && CapstoneOn(ResonanceRight(r));
    }
    public static bool ResonanceSwitchedOff(Resonance r) { EnsureLoaded(); return (s_resOff & (1 << (int)r)) != 0; }
    /// <summary>両側の大輪を取った（オフでもよい）。共鳴を開ける条件。</summary>
    public static bool ResonanceReady(Resonance r) => ResonanceExists(r) && Level(ResonanceLeft(r)) >= CapstoneLevel && Level(ResonanceRight(r)) >= CapstoneLevel;
    public static bool CanOpenResonance(Resonance r) => !ResonanceOwned(r) && ResonanceReady(r) && Points >= ResonanceCost;
    public static int ResonanceOwnedCount { get { EnsureLoaded(); int n = 0; for (int i = 0; i < ResonanceCount; i++) if ((s_resOwned & (1 << i)) != 0) n++; return n; } }
    public static bool TryOpenResonance(Resonance r)
    {
        if (!CanOpenResonance(r)) return false;
        s_resOwned |= 1 << (int)r;   // 使ったポイントは Points が開いた物から計算する（ここで引かない）
        Debug.Log($"[SpellEaterTree] 共鳴「{ResonanceName(r)}」が開いた。残りポイント {Points}");
        MarkChanged(); Changed?.Invoke(); SpellEaterGrowth.NotifyChanged();
        return true;
    }
    public static bool ToggleResonance(Resonance r)
    {
        if (!ResonanceOwned(r)) return false;
        s_resOff ^= 1 << (int)r;
        MarkChanged(); Changed?.Invoke(); SpellEaterGrowth.NotifyChanged();
        return true;
    }

    // ── 頂上「満開」──
    public static string SummitName => GameStrings.T("満開", "Full Bloom", "Florada Plena");
    public static string SummitText => GameStrings.T("千の口: 噛むと口が近くの魔法陣へ勝手に向かう。暴食が 3 個で起きる。巨大化している間は弾が当たらない（全部吸う）", "A Thousand Mouths: when you bite, mouths seek nearby circles on their own. Gluttony triggers at 3. While giant, shots can't hit you (you swallow them all)", "Mil Bocas: ao morder, as bocas buscam sozinhas os círculos próximos. A Gula dispara com 3. Enquanto gigante, os disparos não te acertam (você engole todos)");
    public static bool SummitOwned { get { EnsureLoaded(); return (s_summit & 1) != 0; } }
    public static bool SummitSwitchedOff { get { EnsureLoaded(); return (s_summit & 2) != 0; } }
    public static bool SummitOn => SummitOwned && !SummitSwitchedOff;
    public static bool SummitReady => ResonanceOwnedCount >= SummitNeedResonances;
    public static bool CanOpenSummit => !SummitOwned && SummitReady && Points >= SummitCost;
    public static bool TryOpenSummit()
    {
        if (!CanOpenSummit) return false;
        s_summit |= 1;   // ポイントは Points が計算で引く
        Debug.Log($"[SpellEaterTree] 頂上「満開」が咲いた。残りポイント {Points}");
        MarkChanged(); Changed?.Invoke(); SpellEaterGrowth.NotifyChanged();
        return true;
    }
    public static bool ToggleSummit()
    {
        if (!SummitOwned) return false;
        s_summit ^= 2;
        MarkChanged(); Changed?.Invoke(); SpellEaterGrowth.NotifyChanged();
        return true;
    }
    /// <summary>暴食に要る数（満開で減る）。</summary>
    public static int GluttonyNeedNow => SummitOn ? GluttonyNeedSummit : GluttonyNeed;

    /// <summary>次のポイントまでに要るスペルイーター強化（レベルが上がるほど重い）。</summary>
    public static int NeedForPoint(int level) => 3 + level;

    // ── 状態（ずっと残る。入れ物はスロットのセーブ。Import で入り、Export で出す）──
    static readonly int[] s_level = new int[BranchCount];
    // 取った節のオン・オフ（本人 16:58「ダブルクリックするとオフにできる。ポイントは帰ってこない」17:12「段ごとにばらばら」）。
    // bit (lv-1) が立っている段はオフ。効き目は「オンの段の数」（段ごとにばらばらに切れるので、数で数える）
    static readonly int[] s_offMask = new int[BranchCount];
    // 使っていないポイントは持たない（Points が earned + pointAdjust − 使った分 で毎回導く）
    static int s_earned;      // もらったポイントの合計（＝レベル）
    static int s_progress;    // 次のポイントまでの強化
    static int s_pointAdjust; // 帳尻の補正（符号付き）。旧データの未使用ポイントを保つ・DebugGivePoints 以外では動かない
    static int s_resOwned, s_resOff;   // 共鳴（bit = Resonance）
    static int s_summit;               // 頂上（bit0 取った・bit1 オフ）
    static int s_reloading;

    public static event Action Changed;
    /// <summary>ポイントが入った（輪が一周した）。Import / ResetToEmpty では鳴らさない。</summary>
    public static event Action PointGained;

    /// <summary>Import / ResetToEmpty の最中だけ true。Changed の聞き手が「読み込みでまとめて変わった」と分かるための印。</summary>
    public static bool IsReloading => s_reloading > 0;

    /// <summary>読み込みで使ったポイントが足りなくなり、枝を返した（respec した）。UI はまだ無い。見たら聞き手が false に戻す。</summary>
    public static bool RespecHappened;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Changed = null; PointGained = null; RespecHappened = false;
        ResetToEmpty(false);   // ドメインリロードが切ってあっても、前の再生の中身を持ち越さない
    }

    /// <summary>取った段の数（オフの段も数える）。次に解放できるのは Level+1 段目。</summary>
    public static int Level(Branch b) { EnsureLoaded(); return s_level[(int)b]; }
    /// <summary>lv 段目（1 から）を取っていて、オンになっている。</summary>
    public static bool IsOn(Branch b, int lv) { EnsureLoaded(); int i = (int)b; return lv >= 1 && lv <= s_level[i] && (s_offMask[i] & (1 << (lv - 1))) == 0; }
    /// <summary>効いている段の数（＝取った段のうちオンの数）。効き目はこの段の値になる。</summary>
    public static int EffectiveLevel(Branch b)
    {
        EnsureLoaded();
        int n = 0;
        int top = Mathf.Min(s_level[(int)b], MaxLevelPerBranch);   // 大輪は数字を増やさない
        for (int lv = 1; lv <= top; lv++) if (IsOn(b, lv)) n++;
        return n;
    }
    public static bool AnyOff(Branch b) { EnsureLoaded(); return EffectiveLevel(b) < s_level[(int)b]; }
    /// <summary>取った lv 段目のオン・オフを切り替える。ポイントは戻らない。</summary>
    public static bool ToggleNode(Branch b, int lv)
    {
        EnsureLoaded();
        int i = (int)b;
        if (lv < 1 || lv > s_level[i]) return false;
        s_offMask[i] ^= 1 << (lv - 1);
        Debug.Log($"[SpellEaterTree] {BranchName(b)} {lv} 段目を{(IsOn(b, lv) ? "オン" : "オフ")}（効き目 {EffectText(b, EffectiveLevel(b))}）");
        MarkChanged();
        Changed?.Invoke(); SpellEaterGrowth.NotifyChanged();
        return true;
    }
    /// <summary>使っていないポイント = もらった + 補正 − 使った分（枝・共鳴・頂上の値段を今の表で足したもの）。持たずに毎回導く。</summary>
    public static int Points { get { EnsureLoaded(); return s_earned + s_pointAdjust - SpentNow(); } }

    /// <summary>今の枝・共鳴・頂上に使った分のポイント（今の値段の表から計算）。</summary>
    static int SpentNow() => SpentFor(s_level, s_resOwned, s_summit);

    static int SpentFor(int[] levels, int resOwned, int summit)
    {
        int spent = 0;
        for (int i = 0; i < BranchCount; i++)
            for (int lv = 1; lv <= levels[i]; lv++) spent += CostOf(lv);
        for (int r = 0; r < ResonanceCount; r++) if ((resOwned & (1 << r)) != 0) spent += ResonanceCost;
        if ((summit & 1) != 0) spent += SummitCost;
        return spent;
    }
    public static int EaterLevel { get { EnsureLoaded(); return s_earned; } }
    public static int Progress { get { EnsureLoaded(); return s_progress; } }
    public static int NeedForNext { get { EnsureLoaded(); return NeedForPoint(s_earned); } }
    /// <summary>全部の枝が最大（それ以上ポイントを使えない）。輪はもう回らず、強化は魔力に変わる。</summary>
    public static bool AllMaxed
    {
        get
        {
            EnsureLoaded();
            for (int i = 0; i < BranchCount; i++) if (s_level[i] < CapstoneLevel) return false;
            for (int r = 0; r < ResonanceCount; r++) if (ResonanceExists((Resonance)r) && !ResonanceOwned((Resonance)r)) return false;
            return SummitOwned;
        }
    }
    /// <summary>使える枝の段の残り（使っていないポイントも数える）。0 なら、もうポイントをもらっても使い道が無い。</summary>
    public static int RemainingRaises
    {
        get
        {
            EnsureLoaded();
            int left = 0;   // 残りの節を全部取るのに要るポイント
            for (int i = 0; i < BranchCount; i++)
                for (int lv = s_level[i] + 1; lv <= CapstoneLevel; lv++) left += CostOf(lv);
            for (int r = 0; r < ResonanceCount; r++) if (ResonanceExists((Resonance)r) && (s_resOwned & (1 << r)) == 0) left += ResonanceCost;
            if ((s_summit & 1) == 0) left += SummitCost;
            return Mathf.Max(0, left - Points);
        }
    }

    // ── 効き目（今の段）──
    /// <summary>エディタの調整タブ（DIMAZE/スペルイーター/長さの調整）が入れる値。-1 = 枝の値を使う。ビルドでは誰も書かないので常に -1。</summary>
    public static float DebugReachScale = -1f;
    public static float DebugSuctionRadius = -1f;
    public static float ReachScale => DebugReachScale >= 0f ? DebugReachScale : ReachScaleByLevel[EffectiveLevel(Branch.Reach)] * RunBoons.ReachMul();   // ラン中の恵み「長い首」
    public static float SizeScale => SizeScaleByLevel[EffectiveLevel(Branch.Reach)] * RunBoons.SizeMul();   // 「大口」
    public static float SuctionRadius => DebugSuctionRadius >= 0f ? DebugSuctionRadius : SuctionRadiusByLevel[EffectiveLevel(Branch.Suction)] + RunBoons.SuctionBonus();   // 「強い吸い込み」
    // 範囲を伸ばした分だけ速くする（2026-11-19 夜。口が開いている 1.5 秒の間に端からでも届くように。端から約 1 秒）
    public static float SuctionSpeed => SuctionSpeedByLevel[EffectiveLevel(Branch.Suction)] * Mathf.Max(1f, SuctionRadius / 5f);
    public static int Buds => BudsByLevel[EffectiveLevel(Branch.Buds)];

    // ── 口の数（2026-11-13 夜・本人 21:36「蕾が増えるごとに開く口が増える」）──
    // 口の数 = つぼみの数（1〜4）。2 つ目からは首の根元から扇に広がって同時に開く。口が多いほど 1 つ 1 つは少し小さい
    public static int MouthCount => Mathf.Clamp(Buds, 1, MouthAngles.Length);
    /// <summary>口の向き（1 つ目＝狙った向き、2 つ目以降は横へ。度）。</summary>
    public static readonly float[] MouthAngles = { 0f, 20f, -20f, 40f };
    public static float MouthScale(int n) => n <= 1 ? 1f : n == 2 ? 0.95f : n == 3 ? 0.88f : 0.8f;
    /// <summary>口の扇のいちばん外の角度（判定の幅を広げるのに使う）。</summary>
    public static float MouthFanHalfAngle(int n)
    {
        float m = 0f;
        for (int i = 0; i < Mathf.Min(n, MouthAngles.Length); i++) m = Mathf.Max(m, Mathf.Abs(MouthAngles[i]));
        return m;
    }
    public static float MissCooldownSeconds => RunBoons.ApplyMissCooldown(MissCooldownByLevel[EffectiveLevel(Branch.Mouth)]);   // 「早い生え直し」
    /// <summary>胃袋の効いている段（0〜3）。</summary>
    public static int StomachLevel => EffectiveLevel(Branch.Stomach);

    /// <summary>枝の名前・今の効き目・次の段の効き目（画面用）。</summary>
    public static string BranchName(Branch b)
    {
        switch (b)
        {
            case Branch.Reach: return GameStrings.T("長さ", "Reach", "Alcance");
            case Branch.Suction: return GameStrings.T("吸い込み", "Suction", "Sucção");
            case Branch.Buds: return GameStrings.T("つぼみ", "Buds", "Botões");
            case Branch.Stomach: return GameStrings.T("胃袋", "Stomach", "Estômago");
            default: return GameStrings.T("生え直し", "Regrow", "Rebrota");   // 外した後の待ち（「口」だと何が伸びるか分からない）
        }
    }

    public static string EffectText(Branch b, int level)
    {
        if (level >= CapstoneLevel) return BloomLabel(CapstoneName(b)) + ": " + CapstoneText(b);
        level = Mathf.Clamp(level, 0, MaxLevelPerBranch);
        switch (b)
        {
            case Branch.Reach: return level == 0 ? GameStrings.T("手のひらの上（つぼみくらい）", "In your palm (bud-sized)", "Na palma da mão (do tamanho de um botão)")
                : GameStrings.T("届く距離 ×{0}・口の大きさ ×{1}", "Reach ×{0}, mouth size ×{1}", "Alcance ×{0}, tamanho da boca ×{1}").Replace("{0}", ReachScaleByLevel[level].ToString("0.0#")).Replace("{1}", SizeScaleByLevel[level].ToString("0.0#"));
            case Branch.Suction: return GameStrings.T("軽い物を {0}m から引き寄せる", "Pulls in light things from {0} m", "Puxa coisas leves de {0} m").Replace("{0}", SuctionRadiusByLevel[level].ToString("0.#"));
            case Branch.Buds: return GameStrings.T("持てる魔法 {0} つ・口が {0} つ", "Holds {0} spells, {0} mouths", "Guarda {0} feitiços, {0} bocas").Replace("{0}", BudsByLevel[level].ToString());
            case Branch.Stomach:
                if (level == 0) return StomachUnlocked ? GameStrings.T("まだ空っぽ", "Still empty", "Ainda vazio") : StomachGrowHint();
                return GameStrings.T("弾の魔力 ×{0}", "Mana from shots ×{0}", "Mana dos disparos ×{0}").Replace("{0}", StomachBulletManaMul.ToString("0.##"))
                    + (level >= 2 ? GameStrings.T("・食べても口が閉じない（食べるたび +{0} 秒・最大 +{1} 秒）", ", mouth stays open as you eat (+{0} s per meal, up to +{1} s)", ", a boca não fecha ao devorar (+{0} s por refeição, até +{1} s)").Replace("{0}", StomachExtendPerAbsorb.ToString("0.#")).Replace("{1}", StomachExtendMax.ToString("0")) : "")
                    + (level >= 3 ? GameStrings.T("・食べるたびに魔力が少し戻る", ", each meal restores a little mana", ", cada refeição recupera um pouco de mana") : "");
            default: return GameStrings.T("外した後の待ち {0} 秒", "Wait after a miss: {0} s", "Espera após errar: {0} s").Replace("{0}", MissCooldownByLevel[level].ToString("0.#"));
        }
    }

    /// <summary>「大輪「名前」」の言い方（英語・ポルトガル語は「Bloom: 名前」）。</summary>
    public static string BloomLabel(string name) => GameStrings.T("大輪「" + name + "」", "Bloom: " + name, "Flor: " + name);

    /// <summary>胃袋がまだ生えていないときの一行。</summary>
    public static string StomachGrowHint() => GameStrings.T("図鑑で {0} 種類食べると生える（今 {1}）", "Grows once you've eaten {0} kinds in the Codex (now {1})", "Cresce quando você tiver devorado {0} tipos no Códice (agora {1})").Replace("{0}", StomachUnlockKinds.ToString()).Replace("{1}", SpellCodex.EatenKinds.ToString());

    /// <summary>次の節に要るポイント（もう伸びなければ 0）。</summary>
    public static int NextCost(Branch b) { EnsureLoaded(); int l = s_level[(int)b]; return l >= CapstoneLevel ? 0 : CostOf(l + 1); }
    public static bool CanRaise(Branch b) { int c = NextCost(b); return c > 0 && Points >= c && BranchUnlocked(b) && BranchReachable(b); }

    /// <summary>ポイントを使って枝を 1 段伸ばす（大輪は 2）。</summary>
    public static bool TryRaise(Branch b)
    {
        EnsureLoaded();
        int i = (int)b;
        if (s_level[i] >= CapstoneLevel) return false;
        if (!BranchUnlocked(b) || !BranchReachable(b)) return false;
        int cost = CostOf(s_level[i] + 1);
        if (Points < cost) return false;
        s_level[i]++;   // 使ったポイントは Points が段から計算する（ここで引かない）
        Debug.Log($"[SpellEaterTree] {BranchName(b)} を {s_level[i]} 段に（{EffectText(b, s_level[i])}）。残りポイント {Points}");
        MarkChanged();
        Changed?.Invoke(); SpellEaterGrowth.NotifyChanged();
        return true;
    }

    /// <summary>
    /// スペルイーター強化が入った（<see cref="SpellEaterGrowth.AddNutrient"/> から）。輪が一周したらポイント +1。
    /// 戻り値: 使い道が無くてあふれた強化（魔力に変える分）。
    /// </summary>
    public static int AddProgress(int amount)
    {
        EnsureLoaded();
        int overflow = 0;
        bool gained = false;
        for (int n = 0; n < amount; n++)
        {
            if (RemainingRaises <= 0) { overflow++; continue; }
            s_progress++;
            if (s_progress >= NeedForPoint(s_earned))
            {
                s_progress = 0;
                s_earned++;   // ポイントは Points が earned から導く（+1 になる）
                gained = true;
                Debug.Log($"[SpellEaterTree] レベル {s_earned}（ポイント +1 → {Points}）");
            }
        }
        MarkChanged();
        if (gained) PointGained?.Invoke();
        Changed?.Invoke(); SpellEaterGrowth.NotifyChanged();
        return overflow;
    }

    // ── 残す ──
    // 以前は PlayerPrefs から初回に読んでいた。今は状態が空で始まり、Import だけが中身を入れる（呼び口は残してある）
    static void EnsureLoaded() { }

    /// <summary>ディスクには書かない（書き出しは SaveCheckpoint が <see cref="Export"/> で行う）。変わった印の置き場。</summary>
    static void MarkChanged() { }

    static int ParseInt(string s) => int.TryParse(s, out int v) ? v : 0;

    // ── セーブとのやり取り ──
    /// <summary>今の選びを保存用にして返す（コピー）。使っていないポイントは入れない。</summary>
    public static SpellEaterSaveData Export() => BuildSave(s_level, s_offMask, s_resOwned, s_resOff, s_summit, s_earned, s_progress, s_pointAdjust);

    static SpellEaterSaveData BuildSave(int[] levels, int[] offMasks, int resOwned, int resOff, int summit, int earned, int progress, int pointAdjust)
    {
        var d = new SpellEaterSaveData { earned = earned, progress = progress, pointAdjust = pointAdjust, summitOwned = (summit & 1) != 0, summitOff = (summit & 2) != 0 };
        for (int i = 0; i < BranchCount; i++)
        {
            if (levels[i] <= 0) continue;   // 取っていない枝は書かない（無い = 0 段）
            d.branches.Add(new SpellEaterBranchSave { id = BranchIds[i], level = levels[i], offMask = offMasks[i] & ((1 << levels[i]) - 1) });
        }
        for (int r = 0; r < ResonanceCount; r++)
        {
            if ((resOwned & (1 << r)) == 0) continue;
            d.resonances.Add(ResonanceIds[r]);
            if ((resOff & (1 << r)) != 0) d.resonancesOff.Add(ResonanceIds[r]);
        }
        return d;
    }

    /// <summary>
    /// セーブから入れる。整える: null → 空、知らない id は無視（まとめて警告 1 回）、無い枝は 0 段、段は 0〜大輪、
    /// オフは取った段の分だけ、progress は 0〜次のポイントの手前。取れる順番や開く条件は<b>調べない</b>。
    /// 使ったポイントがもらった分を超えていたら枝・共鳴・頂上を全部返す（respec・<see cref="RespecHappened"/>）。
    /// <see cref="Changed"/> は鳴らすが <see cref="PointGained"/> は鳴らさない。
    /// </summary>
    public static void Import(SpellEaterSaveData data)
    {
        s_reloading++;
        try
        {
            ClearState();
            if (data != null)
            {
                s_earned = Mathf.Max(0, data.earned);
                s_pointAdjust = data.pointAdjust;
                var unknown = new System.Collections.Generic.List<string>();

                if (data.branches != null)
                {
                    for (int k = 0; k < data.branches.Count; k++)
                    {
                        SpellEaterBranchSave bs = data.branches[k];
                        if (bs == null) continue;
                        int i = IndexOfId(BranchIds, bs.id);
                        if (i < 0) { unknown.Add("branch:" + (bs.id ?? "(null)")); continue; }
                        int lv = Mathf.Clamp(bs.level, 0, CapstoneLevel);
                        if (lv > s_level[i]) s_level[i] = lv;   // 同じ id が 2 つあれば高い方
                        s_offMask[i] |= bs.offMask;
                    }
                    for (int i = 0; i < BranchCount; i++) s_offMask[i] &= (1 << s_level[i]) - 1;   // オフは取った段だけ
                }

                if (data.resonances != null)
                    for (int k = 0; k < data.resonances.Count; k++)
                    {
                        int r = IndexOfId(ResonanceIds, data.resonances[k]);
                        if (r < 0) unknown.Add("resonance:" + (data.resonances[k] ?? "(null)")); else s_resOwned |= 1 << r;
                    }
                if (data.resonancesOff != null)
                    for (int k = 0; k < data.resonancesOff.Count; k++)
                    {
                        int r = IndexOfId(ResonanceIds, data.resonancesOff[k]);
                        if (r < 0) unknown.Add("resonanceOff:" + (data.resonancesOff[k] ?? "(null)")); else s_resOff |= 1 << r;
                    }
                s_resOff &= s_resOwned;   // オフは開けた共鳴だけ

                if (data.summitOwned) s_summit |= 1;
                if (data.summitOwned && data.summitOff) s_summit |= 2;

                // 輪の溜まりは 0〜次のポイントの手前（NeedForPoint は 3 以上なので範囲は空にならない）
                s_progress = Mathf.Clamp(data.progress, 0, NeedForPoint(s_earned) - 1);

                if (unknown.Count > 0)
                    Debug.LogWarning("[SpellEaterTree] セーブに知らない id があったので無視した: " + string.Join(", ", unknown));

                if (Points < 0)
                {
                    // 値段が上がった・データが書き換えられた等で、使った分がもらった分を超えた。枝を返す
                    for (int i = 0; i < BranchCount; i++) { s_level[i] = 0; s_offMask[i] = 0; }
                    s_resOwned = s_resOff = s_summit = 0;
                    if (Points < 0) s_pointAdjust = -s_earned;   // まだ負（補正が大きく負）なら、ポイント 0 になるよう補正する
                    RespecHappened = true;
                    Debug.LogWarning("[SpellEaterTree] 使ったポイントがもらった分を超えていたので、枝を全部返した（respec）。レベル " + s_earned + "・ポイント " + Points);
                }
            }
            // 聞き手が投げても読み込みは止めない。PointGained は鳴らさない（読み込みはレベルアップではない）
            try { Changed?.Invoke(); SpellEaterGrowth.NotifyChanged(); }
            catch (Exception e) { Debug.LogException(e); }
        }
        finally { s_reloading--; }
    }

    static int IndexOfId(string[] table, string id)
    {
        if (string.IsNullOrEmpty(id)) return -1;
        for (int i = 0; i < table.Length; i++) if (table[i] == id) return i;
        return -1;
    }

    /// <summary>空にする（スロットが無くなったとき・新しいスロットの前）。<see cref="Changed"/> は鳴らすが <see cref="PointGained"/> は鳴らさない。</summary>
    public static void ResetToEmpty() => ResetToEmpty(true);

    static void ResetToEmpty(bool notify)
    {
        s_reloading++;
        try
        {
            ClearState();
            if (notify)
            {
                // 聞き手が投げても止めない
                try { Changed?.Invoke(); SpellEaterGrowth.NotifyChanged(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }
        finally { s_reloading--; }
    }

    static void ClearState()
    {
        for (int i = 0; i < BranchCount; i++) { s_level[i] = 0; s_offMask[i] = 0; }
        s_earned = s_progress = s_pointAdjust = 0;
        s_resOwned = s_resOff = s_summit = 0;
    }

    /// <summary>
    /// 旧セーブ（v4 以前・PlayerPrefs の 16 個の整数）を読む。純粋な関数（何も書かない）。null・短い（7 個未満）なら空。
    /// 並び: 長さ・吸い込み・つぼみ・生え直しの段, ポイント, レベル, 輪, 4 本のオフ, 胃袋の段, 胃袋のオフ, 共鳴, 共鳴のオフ, 頂上
    /// （11-13 の 4 本の並びの後ろに足した。前のセーブはそのまま読める）。
    /// 使っていないポイントが旧データの値と同じになるよう、pointAdjust = 旧ポイント − (earned − 使った分)（符号付き・下限なし）。
    /// </summary>
    public static SpellEaterSaveData ParseLegacyCsv(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return new SpellEaterSaveData();
        string[] p = raw.Split(',');
        if (p.Length < 7) return new SpellEaterSaveData();
        var level = new int[BranchCount];
        var off = new int[BranchCount];
        int resOwned = 0, resOff = 0, summit = 0;
        for (int i = 0; i < 4; i++) level[i] = Mathf.Clamp(ParseInt(p[i]), 0, CapstoneLevel);
        int legacyPoints = Mathf.Max(0, ParseInt(p[4]));
        int earned = Mathf.Max(0, ParseInt(p[5]));
        int progress = Mathf.Max(0, ParseInt(p[6]));
        for (int i = 0; i < 4 && 7 + i < p.Length; i++) off[i] = ParseInt(p[7 + i]) & 15;
        if (p.Length > 11) level[4] = Mathf.Clamp(ParseInt(p[11]), 0, CapstoneLevel);
        if (p.Length > 12) off[4] = ParseInt(p[12]) & 15;
        if (p.Length > 13) resOwned = ParseInt(p[13]) & 63;
        if (p.Length > 14) resOff = ParseInt(p[14]) & 63;
        if (p.Length > 15) summit = ParseInt(p[15]) & 3;
        int adjust = legacyPoints - (earned - SpentFor(level, resOwned, summit));
        return BuildSave(level, off, resOwned, resOff, summit, earned, progress, adjust);
    }

    // ── 通しチェック・写真用（PlayerPrefs には触れない）──
    /// <summary>今の状態を文字にする（あとで <see cref="DebugRestore"/> で戻す）。中身は <see cref="Export"/> の JSON。</summary>
    public static string DebugSnapshot() => JsonUtility.ToJson(Export());
    /// <summary>空 → 最初の状態。"{" で始まる → JSON（<see cref="DebugSnapshot"/> の物）。それ以外 → 旧 16 個の整数の並び。</summary>
    public static void DebugRestore(string raw)
    {
        if (string.IsNullOrEmpty(raw)) { ResetToEmpty(); return; }
        if (raw.TrimStart().StartsWith("{"))
        {
            SpellEaterSaveData d = null;
            try { d = JsonUtility.FromJson<SpellEaterSaveData>(raw); }
            catch (Exception e) { Debug.LogWarning("[SpellEaterTree] DebugRestore: JSON が読めない: " + e.Message); }
            if (d == null) ResetToEmpty(); else Import(d);
            return;
        }
        Import(ParseLegacyCsv(raw));
    }
    /// <summary>最初の状態（全部 0 段・ポイント 0）にする。</summary>
    public static void DebugReset() => DebugRestore("");
    /// <summary>ポイントを n もらったことにする（レベルも n 上がる＝ earned に足す。使っていないポイントも n 増える）。</summary>
    public static void DebugGivePoints(int n) { EnsureLoaded(); s_earned += n; MarkChanged(); Changed?.Invoke(); SpellEaterGrowth.NotifyChanged(); }
}
