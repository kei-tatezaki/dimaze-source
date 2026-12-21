using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 層の区切り（2026-11-14。設計: design/層ごとの変化と無限の塔_設計_1113.md）。
    /// 1 区切り＝ボス層の間隔（製品 5 層・体験版 3 層。<see cref="DungeonBossFloorRule.Interval"/>）。区切りごとに「増える物」が 1 つずつあり、
    /// 深くなるほど「つまみ」（1 部屋の敵の数・層の性質）が上がる。敵の HP は上げない。
    ///
    /// <list type="bullet">
    /// <item>区切り 1（1〜5 層）: 今のまま。足す物なし（体験版の 1〜3 層は何も変わらない）</item>
    /// <item>区切り 2（6〜10 層）: 新しい敵＝バンジャ（本人 11-13 決定）。バンジャの部屋の型（盾・使い分け・総合）は区切り 2 から。
    /// 区切りの最初の層の 1 つ目の戦闘部屋は必ず「盾」（初めて会う敵を入口の近くで）。
    /// 層の性質は 1 つ（最初の層とボス層・体験版は無し。飢えは 8 層目以降）</item>
    /// <item>区切り 3〜: 1 部屋 +1 体、層の性質 1 つ（霧・早口）。区切り 6〜は性質 2 つ・+2 体（上限 +3）</item>
    /// </list>
    /// 到着カードに「新しく出る」「この層の性質」を出す（<see cref="ArrivalNews"/>）。
    /// 戻す: <see cref="Enabled"/> = false で今までの層の作り（バンジャは 4 層目から・数も性質も無し）。
    /// </summary>
    public static class FloorSectionPlan
    {
        public static bool Enabled = true;

        public struct Section
        {
            public string newRoom, newMaterial;   // 設計のメモ（画面には出さない）
            public string[] newEnemy, newSpells;   // 到着カードに出す { 日本語, 英語, ポルトガル語 }。固有の名前は英語のまま
            public int extraEnemies;   // 1 部屋に足す数（区切りの最初の層＝慣らしは 1 少ない）
            public int traitCount;     // 層の性質の数
            public string[] unlockTemplates;   // この区切りから出る部屋の型
            public string firstRoomTemplate;   // 区切りの最初の層の 1 つ目の戦闘部屋（新しい敵の顔見せ）
        }

        /// <summary>区切りの表（叩き台。設計 §2.1）。表より深い区切りは最後の行のつまみを伸ばす（無限）。</summary>
        static readonly Section[] Table =
        {
            new Section { newEnemy = L("ゴロツキ・ウィザード・見張り", "Gorotsuki, Wizard, Watcher", "Gorotsuki, Wizard, Watcher"), newSpells = L("火球・氷槍・突進・眼光", "Fireball, Ice Spear, Charge, Gaze Laser", "Bola de Fogo, Lança de Gelo, Investida, Raio Ocular"), newRoom = "平らな部屋・檻の間", newMaterial = "ゴロツキの殻・虚ろの核" },
            new Section { newEnemy = L("バンジャ", "Banja", "Banja"), newSpells = L("範囲斬撃・魔力斬撃", "Whirl Slash, Arcane Slash", "Corte Giratório, Corte Arcano"), newRoom = "柱のある部屋", newMaterial = "バンジャの晶面・長刀", traitCount = 1,   // 性質は最初の層以外（体験版は出さない。FloorTraits.RollTraits）
                          unlockTemplates = new[] { "shield", "split", "all" }, firstRoomTemplate = "shield" },
            new Section { newEnemy = L("子ゴロツキの群れ", "Gorotsuki Pups (swarm)", "Filhotes de Gorotsuki (bando)"), newSpells = L("三連氷槍・狂化", "Triple Ice Spear, Berserk", "Lança de Gelo Tripla, Fúria"), newRoom = "高低差のある部屋", newMaterial = "群れの牙", extraEnemies = 1, traitCount = 1 },
            new Section { newEnemy = L("炎・氷・風の敵", "Fire, ice and wind foes", "Inimigos de fogo, gelo e vento"), newSpells = L("突風・炎・氷の突進", "Gale Rush, Flame Rush, Frost Rush", "Investida do Vendaval, Investida Flamejante, Investida Gélida"), newRoom = "霊廟", newMaterial = "属性の結晶", extraEnemies = 1, traitCount = 1 },
        };

        static string[] L(string ja, string en, string pt) => new[] { ja, en, pt };
        static string Pick(string[] t) => t == null || t.Length < 3 ? "" : GameStrings.T(t[0], t[1], t[2]);

        public static int SectionLength
        {
            get { int n = DungeonBossFloorRule.Interval; return n > 0 ? n : DungeonBossFloorRule.DefaultInterval; }
        }

        /// <summary>何区切り目か（0 始まり）。</summary>
        public static int SectionOf(int depth) => depth < 0 ? 0 : depth / SectionLength;
        public static int IndexInSection(int depth) => depth < 0 ? 0 : depth % SectionLength;
        public static bool IsFirstOfSection(int depth) => IndexInSection(depth) == 0;

        public static Section Get(int section)
        {
            if (section < Table.Length) return Table[Mathf.Max(0, section)];
            var last = Table[Table.Length - 1];
            int beyond = section - (Table.Length - 1);
            return new Section
            {
                newEnemy = null, newSpells = null, newRoom = "", newMaterial = "",
                extraEnemies = Mathf.Min(3, last.extraEnemies + (beyond + 1) / 2),
                traitCount = Mathf.Min(3, section >= 5 ? 2 + (section >= 8 ? 1 : 0) : last.traitCount),
            };
        }

        /// <summary>この層で 1 部屋に足す敵の数（区切りの最初の層は 1 少ない＝慣らし）。</summary>
        public static int ExtraEnemiesAt(int depth)
        {
            if (!Enabled || DungeonBossFloorRule.IsBossDepth(depth)) return 0;
            int n = Get(SectionOf(depth)).extraEnemies;
            if (IsFirstOfSection(depth)) n--;
            return Mathf.Max(0, n);
        }

        /// <summary>この部屋の型がこの層で出てよいか（その型を解く区切りより前なら出さない）。</summary>
        public static bool TemplateAllowed(string templateId, int depth)
        {
            if (!Enabled || string.IsNullOrEmpty(templateId)) return true;
            for (int s = 0; s < Table.Length; s++)
            {
                var u = Table[s].unlockTemplates;
                if (u == null || System.Array.IndexOf(u, templateId) < 0) continue;
                return SectionOf(depth) >= s;
            }
            return true;
        }

        /// <summary>区切りの最初の層の 1 つ目の戦闘部屋を、新しい敵の顔見せの型にする。無ければ null。</summary>
        public static string GuaranteedTemplate(int depth, int battleRoomIndex)
        {
            if (!Enabled || battleRoomIndex != 1 || !IsFirstOfSection(depth)) return null;
            int s = SectionOf(depth);
            return s < Table.Length ? Table[s].firstRoomTemplate : null;
        }

        /// <summary>部屋の敵の一覧に、つまみの分だけ足す（今いる敵から写す）。</summary>
        public static void ApplyToRoster(List<GameObject> roster, int depth)
        {
            int extra = ExtraEnemiesAt(depth);
            if (roster == null || roster.Count == 0) return;
            extra += FloorTraits.SwarmExtraCount(depth, roster.Count);   // 群れの層: 敵 ×1.4
            if (extra <= 0) return;
            var src = new List<GameObject>(roster);
            src.RemoveAll(g => g == null);
            if (src.Count == 0) return;
            for (int i = 0; i < extra; i++) roster.Add(src[Random.Range(0, src.Count)]);
            Debug.Log($"[区切り] depth={depth}（区切り {SectionOf(depth) + 1}）: 1 部屋 +{extra} 体");
        }

        /// <summary>到着カードの下に出す一行（無ければ空）。区切りの最初の層で「新しく出る」、性質がある層は性質。</summary>
        public static string ArrivalNews(int depth)
        {
            if (!Enabled || depth < 0) return "";
            var parts = new List<string>();
            int s = SectionOf(depth);
            if (s > 0 && IsFirstOfSection(depth))
            {
                var sec = Get(s);
                string ne = Pick(sec.newEnemy), ns = Pick(sec.newSpells);
                if (!string.IsNullOrEmpty(ne)) parts.Add(GameStrings.T("新しく出る: ", "New foes: ", "Novos inimigos: ") + ne);
                if (!string.IsNullOrEmpty(ns)) parts.Add(GameStrings.T("新しい魔法陣: ", "New circles: ", "Novos círculos: ") + ns);
            }
            string traits = FloorTraits.Describe(depth);
            if (traits.Length > 0) parts.Add(GameStrings.T("層の性質: ", "Floor trait: ", "Efeito do andar: ") + traits);
            return string.Join(GameStrings.T("　／　", "   /   ", "   /   "), parts);
        }
    }

    /// <summary>
    /// 層の性質（設計 §3.1）。手の動かし方が変わる物だけ。区切り 3 から 1 つ、区切り 6 から 2 つ以上、くじで。
    /// 今あるのは 霧（遠くが見えない）と 早口（ウィザードの詠唱が 1.5 倍速い）の 2 つ。ほか（殻の層・暗闇・群れ・飢え）は後で。
    /// </summary>
    public static class FloorTraits
    {
        // 末尾に足す（番号を変えない）。殻の層・群れの層・飢えの層は 2026-11-18 追加
        public enum Trait { Fog, FastCast, ShellLayer, Swarm, Hunger }
        public static float FastCastMultiplier = 1.5f;

        // ── 新しい 3 つの性質の数値 ──
        /// <summary>殻の層: 殻が付いている間のダメージ倍率にさらに掛ける（0.7 × 0.6 ＝ 0.42）。</summary>
        public const float ShellLayerDamageScale = 0.6f;
        /// <summary>群れの層: 1 部屋の敵の数の倍率と、敵 1 体の HP 倍率。</summary>
        public const float SwarmCountScale = 1.4f;
        public const float SwarmEnemyHpScale = 0.8f;
        /// <summary>飢えの層: 魔力が毎秒これだけ減る（自然に抜ける）。代わりに食べた魔力が増える。</summary>
        public const float HungerManaDecayPerSecond = 1f;
        public const float HungerAbsorbGainScale = 1.5f;

        public static float ShellLayerDamageScaleFor(Trait t) => t == Trait.ShellLayer ? ShellLayerDamageScale : 1f;
        public static float EnemyHpScaleFor(Trait t) => t == Trait.Swarm ? SwarmEnemyHpScale : 1f;
        public static float ManaDecayPerSecondFor(Trait t) => t == Trait.Hunger ? HungerManaDecayPerSecond : 0f;
        public static float AbsorbGainScaleFor(Trait t) => t == Trait.Hunger ? HungerAbsorbGainScale : 1f;

        /// <summary>群れの層で足す敵の数（元の数 × 0.4 を四捨五入、最低 1）。元が 0 なら 0。</summary>
        public static int SwarmExtraCountFor(int baseCount)
        {
            if (baseCount <= 0) return 0;
            return Mathf.Max(1, Mathf.RoundToInt(baseCount * (SwarmCountScale - 1f)));
        }

        public static int SwarmExtraCount(int depth, int baseCount)
        {
            if (!HasTrait(depth, Trait.Swarm)) return 0;
            return SwarmExtraCountFor(baseCount);
        }

        public static bool HasTrait(int depth, Trait t)
        {
            var l = At(depth);
            for (int i = 0; i < l.Count; i++) if (l[i] == t) return true;
            return false;
        }

        // 今の層の効果（Apply が入れる。層が変わる・ランが終わる＝depth &lt; 0 で全部 1 / 0 に戻る）
        public static float ShellDamageMul { get; private set; } = 1f;
        public static float EnemyHpMul { get; private set; } = 1f;
        public static float ManaDecayPerSecond { get; private set; }
        public static float AbsorbGainMul { get; private set; } = 1f;

        /// <summary>生まれた敵の最大 HP に層の倍率を掛ける（群れの層で −20%）。EnemyPrefabInstantiate から呼ぶ。</summary>
        public static void ApplyEnemyHp(GameObject enemy)
        {
            if (enemy == null || Mathf.Approximately(EnemyHpMul, 1f)) return;
            // 非アクティブな子に掛けると Awake で戻るので、ルートか最初の 1 つだけ
            var h = enemy.GetComponent<Health>();
            if (h == null) h = enemy.GetComponentInChildren<Health>();
            if (h == null || h.CompareTag("Player")) return;
            h.maxHealth = Mathf.Max(1f, Mathf.Round(h.maxHealth * EnemyHpMul));
            h.ResetHealthToMax();
        }

        /// <summary>ウィザードの詠唱の速さの倍率（早口の層で 1.5、ふだん 1）。</summary>
        public static float CastSpeedMul { get; private set; } = 1f;
        public static bool FogOn { get; private set; }

        static readonly Dictionary<int, List<Trait>> s_byDepth = new Dictionary<int, List<Trait>>();
        static int s_appliedDepth = int.MinValue;

        /// <summary>確かめる用: 次に決める層の性質をこれに固定する（null で くじ）。</summary>
        public static List<Trait> DebugForce;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            s_byDepth.Clear(); s_appliedDepth = int.MinValue; CastSpeedMul = 1f; FogOn = false; Dimaze.Look.DimazeLookController.TraitFog = false;
            ResetEffects();
            RunGoal.Changed -= OnDepthChanged;
            RunGoal.Changed += OnDepthChanged;
        }

        static void OnDepthChanged() => Apply(RunGoal.Depth);

        public static IReadOnlyList<Trait> At(int depth)
        {
            if (!FloorSectionPlan.Enabled || depth < 0 || DungeonBossFloorRule.IsBossDepth(depth)) return System.Array.Empty<Trait>();
            if (s_byDepth.TryGetValue(depth, out var list)) return list;
            if (DebugForce != null) list = new List<Trait>(DebugForce);
            else list = RollTraits(depth, new System.Random(Random.Range(0, int.MaxValue)));
            s_byDepth[depth] = list;
            return list;
        }

        /// <summary>飢えの層が抽選に入る最初の深さ（0 始まり。8 層目以降）。</summary>
        public const int HungerMinDepth = 7;

        /// <summary>
        /// その層の性質のくじ（純粋関数）。ボス層・Enabled=false は空。区切り 2（6〜10 層）は 1 つだが、
        /// 区切りの最初の層は空・体験版は空。飢えは depth が <see cref="HungerMinDepth"/> 以上でだけ入る。
        /// </summary>
        public static List<Trait> RollTraits(int depth, System.Random rng)
        {
            var list = new List<Trait>();
            if (!FloorSectionPlan.Enabled || depth < 0 || DungeonBossFloorRule.IsBossDepth(depth)) return list;
            int section = FloorSectionPlan.SectionOf(depth);
            int n = FloorSectionPlan.Get(section).traitCount;
            if (section == 1)
            {
                if (IsDemoLike()) return list;   // 体験版の 1〜3 層に性質を出さない
                if (FloorSectionPlan.IsFirstOfSection(depth)) return list;   // 区切りの最初の層は性質なし
            }
            if (rng == null) rng = new System.Random();
            var pool = new List<Trait> { Trait.Fog, Trait.FastCast, Trait.ShellLayer, Trait.Swarm };
            if (depth >= HungerMinDepth) pool.Add(Trait.Hunger);
            for (int i = 0; i < n && pool.Count > 0; i++) { int k = rng.Next(pool.Count); list.Add(pool[k]); pool.RemoveAt(k); }
            return list;
        }

        /// <summary>体験版（ボス層の間隔が体験版の値）か。</summary>
        public static bool IsDemoLike() => LocalFileSaveBackend.IsDemoBuild || DungeonBossFloorRule.DemoInterval > 0;

        public static string Name(Trait t)
        {
            switch (t)
            {
                case Trait.Fog: return GameStrings.T("霧（遠くが見えない）", "Fog (can't see far)", "Névoa (não dá para ver longe)");
                case Trait.ShellLayer: return GameStrings.T("殻の層（殻の上からの攻撃が通りにくい）", "Shell Floor (shelled foes take less damage)", "Andar dos Cascos (golpes no casco causam menos dano)");
                case Trait.Swarm: return GameStrings.T("群れの層（敵が増える・体は脆い）", "Swarm Floor (more foes, each frailer)", "Andar do Bando (mais inimigos, mais frágeis)");
                case Trait.Hunger: return GameStrings.T("飢えの層（魔力が抜ける・食べた魔力が増える）", "Hunger Floor (mana drains; eating gives more mana)", "Andar da Fome (a mana se esvai; devorar dá mais mana)");
                default: return GameStrings.T("早口（詠唱が速い）", "Quick Tongues (faster casting)", "Língua Rápida (conjuração mais rápida)");
            }
        }

        public static string Describe(int depth)
        {
            var l = At(depth);
            if (l.Count == 0) return "";
            var names = new string[l.Count];
            for (int i = 0; i < l.Count; i++) names[i] = Name(l[i]);
            return string.Join(GameStrings.T("・", ", ", ", "), names);
        }

        /// <summary>層に着いた時（RunGoal が変わった時）に呼ばれる。ダンジョンの外（depth &lt; 0）では全部戻す。</summary>
        public static void Apply(int depth)
        {
            if (depth == s_appliedDepth) return;
            s_appliedDepth = depth;
            if (depth <= 0) s_byDepth.Clear();   // 新しいラン
            var l = new List<Trait>(At(depth));
            CastSpeedMul = l.Contains(Trait.FastCast) ? FastCastMultiplier : 1f;
            SetFog(l.Contains(Trait.Fog));
            ResetEffects();
            for (int i = 0; i < l.Count; i++)
            {
                ShellDamageMul *= ShellLayerDamageScaleFor(l[i]);
                EnemyHpMul *= EnemyHpScaleFor(l[i]);
                ManaDecayPerSecond += ManaDecayPerSecondFor(l[i]);
                AbsorbGainMul *= AbsorbGainScaleFor(l[i]);
            }
            if (l.Count > 0) Debug.Log("[区切り] depth=" + depth + " の性質: " + Describe(depth));
        }

        static void ResetEffects()
        {
            ShellDamageMul = 1f; EnemyHpMul = 1f; ManaDecayPerSecond = 0f; AbsorbGainMul = 1f;
        }

        static void SetFog(bool on)
        {
            // このゲームの霧は全画面の高さ霧（DimazeLookController）。RenderSettings.fog は効かなかった（11-14 写真で確かめた）
            Dimaze.Look.DimazeLookController.TraitFog = on;
            FogOn = on;
        }
    }
}
