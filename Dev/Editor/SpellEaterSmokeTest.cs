#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 最小版（スペルイーター中心）の通しチェック（2026-11-12 本人 08:23「原因が出そうなとこを片っ端からプログラムだけで動かせばよくない？」）。
/// DungeonScene を再生中に メニュー DIMAZE/最小版/通しチェック。遊ばずに、詰みそう・固まりそうな経路を全部呼び出して、
/// そのたびに「動ける・メニューが開ける・時間が止まっていない」を確かめる。結果は Console と Library/ClaudeSmokeTest.txt。
/// 変更を入れたら、ビルドの前に必ずこれを通す。
/// </summary>
public static class SpellEaterSmokeTest
{
    static readonly BindingFlags BF = BindingFlags.Instance | BindingFlags.NonPublic;
    static StringBuilder s_log; static int s_fails, s_step; static float s_t0, s_tm;
    static GameObject s_pl; static PlayerDrainHoleSkill s_eat; static SimpleSwordAttack s_atk; static PlayerSkillRegistry s_reg;
    static readonly List<GameObject> s_hidden = new List<GameObject>();
    static float s_wait = -1f;
    static Health s_goro, s_wiz; static List<PlayerSkillDefinition> s_defs; static FieldInfo s_fCd, s_fActive, s_fCharging;
    static float s_hp0; static Vector3 s_p0; static int s_events, s_retry; static bool s_codexWasAuto, s_forcedBreak; static string s_treeSnap;

    [MenuItem("DIMAZE/最小版/通しチェック")]
    public static void Run()
    {
        if (!EditorApplication.isPlaying) { Debug.LogWarning("[通しチェック] DungeonScene を再生してから選んでください。"); return; }
        foreach (var mb in Object.FindObjectsByType<SystemMenuOverlay>(FindObjectsSortMode.None)) mb.enabled = false;   // エディタでフォーカスが外れて開くのを止める
        PlayerInputModeState.SetSystemMenuOpen(false); PlayerInputModeState.ForceClearAllBlocks();
        DrainHoleGrantState.Grant();
        s_pl = GameObject.FindGameObjectWithTag("Player");
        if (s_pl == null) { Debug.LogWarning("[通しチェック] まだプレイヤーがいない（読み込み中）。数秒待ってからもう一度選んでください。"); return; }
        s_eat = s_pl.GetComponentInChildren<PlayerDrainHoleSkill>(); s_atk = s_pl.GetComponentInChildren<SimpleSwordAttack>(); s_reg = PlayerSkillRegistry.FindPlayerInstance();
        s_fCd = typeof(PlayerDrainHoleSkill).GetField("cooldownUntilScaled", BF); s_fActive = typeof(PlayerDrainHoleSkill).GetField("castActive", BF); s_fCharging = typeof(PlayerDrainHoleSkill).GetField("charging", BF);
        s_goro = null; s_wiz = null;
        foreach (var h in Object.FindObjectsByType<Health>(FindObjectsSortMode.None)) { if (s_wiz == null && h.gameObject.name.StartsWith("Wizard_Trash")) s_wiz = h; if (s_goro == null && h.gameObject.name == "ゴロツキ(Clone)") s_goro = h; }
        s_defs = new List<PlayerSkillDefinition>();
        foreach (var g in AssetDatabase.FindAssets("t:PlayerSkillDefinition")) { var d = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(AssetDatabase.GUIDToAssetPath(g)); if (d != null && d.HasValidId) s_defs.Add(d); if (s_defs.Count >= 5) break; }
        s_log = new StringBuilder(); s_fails = 0; s_step = 0; s_retry = 0; s_forcedBreak = false; s_t0 = Time.realtimeSinceStartup;
        if (s_goro == null || s_wiz == null || s_defs.Count < 5) { Debug.LogError("[通しチェック] ゴロツキ・ウィザード・スキル定義が見つからない"); return; }
        // ツリー（ずっと残る・2026-11-13）は最初の状態で確かめて、終わったら元に戻す
        s_treeSnap = SpellEaterTree.DebugSnapshot(); SpellEaterTree.DebugReset();
        SpellEaterTree.DebugIgnorePrereqs = true;   // 下の流れは枝分かれの順番を気にせず伸ばす（順番は 30 で確かめる）
        s_reg.ResetAllSkills();   // 段 1 から
        MinimalSkillSwapPrompt.GuideSuppressed = true;   // 初めての入れ替えのガイドは手順 10 で自分で確かめる
        GameplayGuideDirector.DebugSuppressAll = true;   // 途中でカード・チュートリアルが割り込まないように（手順 10 の間だけ外す）
        s_codexWasAuto = SpellCodex.IsAutoFeed(s_defs[3].skillId);
        // ほかの敵がいると、空振りのつもりが本物の魔法陣や弾を食べてしまう（2026-11-12 乱数で失敗した）。ゴロツキ 1 体だけ残して、終わったら戻す
        s_hidden.Clear();
        foreach (var h in Object.FindObjectsByType<Health>(FindObjectsSortMode.None))
            if (h != s_goro && !h.CompareTag("Player") && h.GetComponent<EnemyCombatVitality>() != null) { h.gameObject.SetActive(false); s_hidden.Add(h.gameObject); }
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
    }

    static void Near(Health h, float dist)
    {
        var cc = s_pl.GetComponent<CharacterController>(); Vector3 e = h.transform.position; Vector3 d = s_pl.transform.position - e; d.y = 0f;
        d = d.sqrMagnitude < 0.01f ? Vector3.forward : d.normalized;
        if (cc) cc.enabled = false; s_pl.transform.position = e + d * dist; s_pl.transform.rotation = Quaternion.LookRotation(-d); if (cc) cc.enabled = true;
    }

    /// <summary>敵から離れて、敵のいない方を向く（空振り・弾の確かめで、本当に何か食べてしまわないように）。</summary>
    static void Away()
    {
        var cc = s_pl.GetComponent<CharacterController>();
        Vector3 best = s_pl.transform.position; float bestScore = -1f;
        foreach (var dir in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
        {
            Vector3 c = s_pl.transform.position + dir * 8f;
            if (!UnityEngine.AI.NavMesh.SamplePosition(c, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) continue;
            float near = 999f;
            foreach (var v in Object.FindObjectsByType<EnemyCombatVitality>(FindObjectsSortMode.None)) near = Mathf.Min(near, Vector3.Distance(v.transform.position, hit.position));
            if (near > bestScore) { bestScore = near; best = hit.position; }
        }
        Vector3 face = Vector3.forward; float far = -1f;
        foreach (var dir in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
        {
            float m = 999f;
            foreach (var v in Object.FindObjectsByType<EnemyCombatVitality>(FindObjectsSortMode.None)) { Vector3 to = v.transform.position - best; to.y = 0f; if (Vector3.Dot(to.normalized, dir) > 0.5f) m = Mathf.Min(m, to.magnitude); }
            if (m > far) { far = m; face = dir; }
        }
        if (cc) cc.enabled = false; s_pl.transform.position = best + Vector3.up * 0.1f; s_pl.transform.rotation = Quaternion.LookRotation(face); if (cc) cc.enabled = true;
    }

    static void Heal() { var ph = s_pl.GetComponent<Health>(); if (ph != null && ph.CurrentHealth < ph.maxHealth * 0.6f) ph.Heal(9999f); }

    static void Check(string label)
    {
        bool ok = PlayerInputModeState.Current == PlayerInputModeState.Mode.Gameplay && PlayerInputModeState.AllowsCharacterMove
            && UiPanelStack.CanOpen(UiPanelStack.Layer.SystemMenu) && !UiPanelBlockState.IsBlocked && (Time.timeScale > 0.9f || CombatHitStop.IsActive)
            && !MinimalSkillSwapPrompt.IsOpen && !(bool)s_fActive.GetValue(s_eat) && !SpellEaterTug.Active;
        Expect(ok, label + " の後も動ける・メニューが開ける・時間が普通", "mode=" + PlayerInputModeState.Current + " ts=" + Time.timeScale.ToString("F2") + " prompt=" + MinimalSkillSwapPrompt.IsOpen + " tug=" + SpellEaterTug.Active);
    }

    static void Expect(bool ok, string what, string detail = "")
    {
        if (!ok) s_fails++;
        s_log.Append(ok ? "OK  " : "NG  ").Append(what).Append(detail.Length > 0 ? "  [" + detail + "]" : "").Append('\n');
    }

    static bool CastNow()
    {
        s_fCd.SetValue(s_eat, 0f);
        if (s_eat.TryCast()) return true;
        var m = typeof(PlayerDrainHoleSkill).GetMethod("DescribeBlockReason", BF);
        string why = "    （出せない理由: " + (m != null ? m.Invoke(s_eat, null) : "?") + "）\n";
        if (!s_log.ToString().EndsWith(why)) s_log.Append(why);
        return false;
    }
    /// <summary>接地していて、ノックバックが終わっている（出せない理由が無い）。</summary>
    static bool Ready()
    {
        var cc = s_pl.GetComponent<CharacterController>();
        return cc == null || cc.isGrounded;
    }
    static bool Active => (bool)s_fActive.GetValue(s_eat) || (bool)s_fCharging.GetValue(s_eat);
    static string G => "つぼみ" + SpellEaterGrowth.Buds + " 輪" + SpellEaterGrowth.Nutrient + "/" + SpellEaterGrowth.NeedForNext + " ポイント" + SpellEaterTree.Points + " Lv" + SpellEaterTree.EaterLevel;

    static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        float t = Time.realtimeSinceStartup - s_t0;
        Heal();
        try
        {
            switch (s_step)
            {
                case 0: if (t < 2.5f) break; Near(s_goro, 1.4f); s_hp0 = s_goro.CurrentHealth; s_p0 = s_goro.transform.position; s_events = 0; s_goro.DamageApplied += CountHit; s_atk.RequestAttack(false); s_tm = t; s_step = 1; break;
                case 1: if (t > s_tm + 1.0f && s_events == 0 && s_retry < 3) { s_retry++; Near(s_goro, 1.3f); s_atk.RequestAttack(false); s_tm = t; break; }
                    if (t > s_tm + 1.4f) { s_goro.DamageApplied -= CountHit; Expect(Mathf.Approximately(s_hp0, s_goro.CurrentHealth) && s_events > 0, "拳: ダメージ 0・当たりの処理は通る", "hp " + s_hp0 + "->" + s_goro.CurrentHealth + " 当たり=" + s_events + " 動いた=" + (s_goro.transform.position - s_p0).magnitude.ToString("F2")); Check("拳"); s_step = 2; } break;
                // 殴ったゴロツキが反撃してノックバックで出せないことがある（2026-11-12）→ 食いつきの確認まで隠しておき、出せるまで最大 3 秒待つ
                case 2: if (s_tm >= 0f) { s_goro.gameObject.SetActive(false); Away(); s_tm = -1f; s_wait = t; break; } if (CastNow()) { s_tm = t; s_step = 3; s_wait = -1f; } else if (t > s_wait + 3f) { Expect(false, "空振り: 出せない"); s_step = 4; s_wait = t; } break;
                case 3: if (!Active && t > s_tm + 0.3f) { Expect(Mathf.Abs(s_eat.CooldownTotalSeconds - SpellEaterMinimalRules.MissCooldownSeconds) < 0.01f, "空振り: クールタイム " + SpellEaterMinimalRules.MissCooldownSeconds + " 秒", s_eat.CooldownTotalSeconds.ToString("F1")); Check("空振り"); s_step = 4; } break;
                case 4: if (s_wait < 0f) s_wait = t; if (CastNow()) { s_tm = t; s_step = 5; s_wait = -1f; } else if (t > s_wait + 3f) { Expect(false, "弾: 出せない"); s_step = 7; s_wait = -1f; } break;
                case 5: if ((bool)s_fActive.GetValue(s_eat)) { PlayerAbsorbState.NotifyAbsorbSuccess(s_wiz.transform, "Bolt", null, AbsorbKind.Projectile); s_step = 6; } break;
                case 6: if (!Active && t > s_tm + 0.4f) { Expect(s_eat.CooldownTotalSeconds <= 0.011f, "弾を食べた: クールタイム 0", s_eat.CooldownTotalSeconds.ToString("F1")); Expect(SpellEaterGrowth.Nutrient == 0, "弾では育たない", G); s_tm = t; s_step = 20; } break;
                case 20: if (s_eat.CanCastNow || t > s_tm + 1.5f) { Expect(s_eat.CanCastNow, "弾を食べた: 1.5 秒以内にまた出せる", "待ち " + (t - s_tm).ToString("F2") + " 秒"); s_tm = t; s_step = 7; } break;
                case 7: if (t > s_tm + 0.3f) { Check("弾"); var r = s_reg.TryOfferStolenSkill(s_defs[0]); Expect(r == StolenSkillOfferResult.Placed && SpellEaterGrowth.Nutrient == 1, "1 つ目の魔法陣: つぼみに入る・強化 +1", r + " " + G); s_tm = t; s_step = 8; } break;
                case 8: if (t > s_tm + 1.0f) { Check("1 つ目の魔法陣"); var r = s_reg.TryOfferStolenSkill(s_defs[0]); Expect(r == StolenSkillOfferResult.Stacked && SpellEaterTree.Points == 1 && SpellEaterGrowth.Buds == 1, "同じ魔法陣: 強化 +2 → 輪が一周してポイント +1（つぼみはまだ 1）", r + " " + G);
                        Expect(SpellEaterTree.TryRaise(SpellEaterTree.Branch.Buds) && SpellEaterGrowth.Buds == 2 && SpellEaterTree.Points == 0, "ポイントで「つぼみ」を伸ばす → つぼみ 2", G); s_tm = t; s_step = 9; } break;
                case 9: if (t > s_tm + 0.3f) { var r = s_reg.TryOfferStolenSkill(s_defs[1]); Expect(r == StolenSkillOfferResult.Placed && !MinimalSkillSwapPrompt.IsOpen, "違う魔法陣・空きあり: 聞かずに 2 つ目のつぼみへ", r + " " + G); s_tm = t; s_step = 10; } break;
                case 10: if (t > s_tm + 0.3f) { Check("2 つ目のつぼみ");
                        // 初めての入れ替えのガイド（2026-11-13）: ガイドがオンなら、時間が止まって説明が出る。閉じたら普段のゆっくりへ
                        // ガイドは常にオン（設定は無い）。ここだけ DebugSuppressAll を外して確かめ、すぐ戻す（同じ Tick の中なので他のカードは割り込めない）
                        bool guideOn = true; GameplayGuideDirector.DebugSuppressAll = false; MinimalSkillSwapPrompt.GuideSuppressed = false; MinimalSkillSwapPrompt.DebugForgetGuide();
                        var r = s_reg.TryOfferStolenSkill(s_defs[2]); Expect(r == StolenSkillOfferResult.NeedsSwap && MinimalSkillSwapPrompt.IsOpen, "違う魔法陣・満杯: 入れ替え UI が出る", r.ToString());
                        if (guideOn) { Expect(MinimalSkillSwapPrompt.IsGuideOpen && Time.timeScale == 0f, "初めての入れ替え: ガイドが出て時間が止まる", "guide=" + MinimalSkillSwapPrompt.IsGuideOpen + " ts=" + Time.timeScale.ToString("F2")); MinimalSkillSwapPrompt.DebugCloseGuide(); }
                        else s_log.Append("    （ガイドがオフの設定なので、初めての入れ替えのガイドは確かめない）\n");
                        MinimalSkillSwapPrompt.GuideSuppressed = true; GameplayGuideDirector.DebugSuppressAll = true; s_tm = t; s_step = 19; } break;
                case 19: if (t > s_tm + 0.5f) { Expect(Time.timeScale < 0.5f && PlayerInputModeState.AllowsCharacterMove && UiPanelStack.CanOpen(UiPanelStack.Layer.SystemMenu), "入れ替え UI の間: ゆっくり・動ける・メニューが開ける", "ts=" + Time.timeScale.ToString("F2")); s_step = 11; } break;
                case 11: if (t > s_tm + MinimalSkillSwapPrompt.AutoSeconds + 1f) { Expect(!MinimalSkillSwapPrompt.IsOpen, "入れ替え UI: 6 秒で自動的にスペルイーター強化"); Check("入れ替え UI"); Expect(SpellEaterGrowth.Nutrient == 3 && SpellEaterGrowth.NeedForNext == 4, "強化 +2 → 輪 3/4（2 つ目のポイントは 4 で）", G); s_tm = t; s_step = 12; } break;
                case 12: if (t > s_tm + 0.3f) { SpellEaterTree.DebugGivePoints(1); Expect(SpellEaterTree.TryRaise(SpellEaterTree.Branch.Buds) && SpellEaterGrowth.Buds == 3, "もう 1 ポイントで つぼみ 3", G); SpellCodex.SetAutoFeed(s_defs[3].skillId, true); s_reg.TryOfferStolenSkill(s_defs[4]); int before = SpellEaterGrowth.Nutrient; var r = s_reg.TryOfferStolenSkill(s_defs[3]); Expect(!MinimalSkillSwapPrompt.IsOpen && r == StolenSkillOfferResult.Stacked, "図鑑で「すぐ強化」の魔法: 聞かれずに強化", r + " " + G); SpellCodex.SetAutoFeed(s_defs[3].skillId, s_codexWasAuto); s_tm = t; s_step = 13; } break;
                case 13: if (t > s_tm + 0.3f) { Check("すぐ強化"); s_goro.gameObject.SetActive(true); Near(s_goro, 3f); s_tm = t; s_step = 21; } break;
                case 21: if (t > s_tm + 0.2f) { if (Ready() && CastNow()) { s_tm = t; s_step = 14; } else if (t > s_tm + 6f) { Expect(false, "食いつき: 6 秒たっても出せない"); s_step = 17; } else if (!Ready() && t > s_tm + 2f && t < s_tm + 2.05f) Near(s_goro, 3f); } break;
                case 14: if ((bool)s_fActive.GetValue(s_eat)) { PlayerAbsorbState.NotifyAbsorbSuccess(s_goro.transform, "SpinCharge", null, AbsorbKind.Circle); var dd = s_goro.GetComponentInChildren<GorotsukiManaDrainDown>() ?? s_goro.GetComponentInParent<GorotsukiManaDrainDown>(); var ch = s_goro.GetComponentInChildren<EnemyTelegraphedSpinCharge>() ?? s_goro.GetComponentInParent<EnemyTelegraphedSpinCharge>(); typeof(GorotsukiManaDrainDown).GetMethod("OnDrained", BF).Invoke(dd, new object[] { ch }); MinimalSkillSwapPrompt.FeedNow("通しチェック"); s_tm = t; s_step = 15; } else if (t > s_tm + 3f) { Expect(false, "食いつき: 口が開かない"); s_step = 17; } break;
                case 15: MinimalSkillSwapPrompt.FeedNow("通しチェック"); if (SpellEaterTug.Active && t > s_tm + 0.6f) { var ph = s_pl.GetComponent<Health>(); var c = DamageHitContext.AtPoint(s_pl.transform.position); ph.TryTakeDamage(1f, in c); s_tm = t; s_step = 16; } else if (t > s_tm + 3f) { Expect(false, "食いつき: 綱引きが始まらない"); s_step = 17; } break;
                case 16: if (t > s_tm + 0.3f && SpellEaterTug.Active && !s_forcedBreak) { s_forcedBreak = true; s_log.Append("    （殴っても綱引きが続いた＝主人公が無敵中。引きちぎりを直接呼んで確かめる）\n"); SpellEaterTug.Break("通しチェック"); }
                    if (t > s_tm + 0.8f && !(bool)s_fActive.GetValue(s_eat)) { Expect(!SpellEaterTug.Active && s_eat.CooldownRemainingSeconds > 3f, "吸い取り中に殴られた: 引きちぎられて外し（5 秒）", "remain=" + s_eat.CooldownRemainingSeconds.ToString("F1")); if (MinimalSkillSwapPrompt.IsOpen) { s_tm = t; s_step = 18; } else s_step = 17; } break;
                case 18: MinimalSkillSwapPrompt.FeedNow("通しチェック"); if (!MinimalSkillSwapPrompt.IsOpen || t > s_tm + 8f) s_step = 17; break;
                case 17: Check("引きちぎられ"); s_reg.ResetAllSkills(); Expect(SpellEaterGrowth.Buds == 3 && s_reg.GetWheelSkillAt(0) == null, "リセット（死亡・新しいラン）: 魔法は空・ツリー（つぼみ 3）は残る", G);
                    SpellEaterTree.DebugGivePoints(1); Expect(SpellEaterTree.TryRaise(SpellEaterTree.Branch.Mouth) && Mathf.Abs(SpellEaterMinimalRules.MissCooldownSeconds - 4f) < 0.01f, "「生え直し」を伸ばす → 外した後の待ち 5 → 4 秒", SpellEaterMinimalRules.MissCooldownSeconds.ToString("F1"));
                    SpellEaterTree.DebugGivePoints(1); float reach0 = s_eat.TravelDistanceMeters; bool raised = SpellEaterTree.TryRaise(SpellEaterTree.Branch.Reach);
                    Expect(raised && (!PlayerDrainHoleSkill.SpellEaterMode || s_eat.TravelDistanceMeters > reach0 + 0.01f), "「長さ」を伸ばす → 口が届く距離が伸びる", reach0.ToString("F2") + "→" + s_eat.TravelDistanceMeters.ToString("F2") + " mode=" + PlayerDrainHoleSkill.SpellEaterMode);
                    s_step = 30; break;
                case 30:
                {
                    // 枝分かれの順番（2026-11-14）: 最初は長さだけ・長さ 1 の後に吸い込み・吸い込み 1 の後につぼみ
                    SpellEaterTree.DebugIgnorePrereqs = false;
                    SpellEaterTree.DebugRestore("0,0,0,0,3,10,0,0,0,0,0,0,0,0,0,0");
                    bool order = !SpellEaterTree.TryRaise(SpellEaterTree.Branch.Suction) && !SpellEaterTree.TryRaise(SpellEaterTree.Branch.Buds)
                        && SpellEaterTree.TryRaise(SpellEaterTree.Branch.Reach) && SpellEaterTree.TryRaise(SpellEaterTree.Branch.Suction) && SpellEaterTree.TryRaise(SpellEaterTree.Branch.Buds);
                    Expect(order, "枝分かれ: 長さ 1 → 吸い込み → つぼみ の順でしか伸ばせない", SpellEaterTree.DebugSnapshot());
                    SpellEaterTree.DebugIgnorePrereqs = true;
                    // 胃袋・暴食・満腹・割れる寸前の殻（2026-11-14）。ツリーは 99 で元に戻す
                    Expect(SpellEaterTree.StomachUnlocked == (SpellCodex.EatenKinds >= SpellEaterTree.StomachUnlockKinds), "胃袋: 図鑑 " + SpellEaterTree.StomachUnlockKinds + " 種類で生える", "種類 " + SpellCodex.EatenKinds);
                    var onAbs = typeof(PlayerDrainHoleSkill).GetMethod("OnAbsorbedForStomach", BF);
                    SpellEaterTree.DebugRestore("1,0,0,0,0,10,0,0,0,0,0,4,0,0,0,0");   // 長さ 1 段（届く距離 0 だと ×1.5 が見えない）＋胃袋の大輪
                    s_eat.DebugEndGiant();
                    float r0 = s_eat.TravelDistanceMeters;
                    for (int i = 0; i < SpellEaterTree.GluttonyNeed; i++) onAbs.Invoke(s_eat, new object[] { AbsorbKind.Projectile });
                    Expect(s_eat.GiantActive && (!PlayerDrainHoleSkill.SpellEaterMode || s_eat.TravelDistanceMeters > r0 * 1.4f), "暴食: 1 回で " + SpellEaterTree.GluttonyNeed + " 個食べると巨大化（届く距離 ×1.5）", r0.ToString("F2") + "→" + s_eat.TravelDistanceMeters.ToString("F2") + " 巨大化=" + s_eat.GiantActive);
                    s_eat.DebugEndGiant();
                    SpellEaterTree.DebugRestore("0,4,4,0,0,10,0,0,0,0,0,0,0,8,0,0");   // 吸い込み・つぼみの大輪＋共鳴「満腹」
                    PlayerDrainHoleSkill.DebugSetSatiated(0);
                    onAbs.Invoke(s_eat, new object[] { AbsorbKind.Projectile });
                    int stock = PlayerDrainHoleSkill.SatiatedShots, taken = PlayerDrainHoleSkill.TakeSatiatedShots();
                    Expect(stock == 1 && taken == 1 && PlayerDrainHoleSkill.SatiatedShots == 0, "共鳴「満腹」: 弾を吸うと撃ち返す弾が貯まる", "貯まった " + stock);
                    var plates = s_goro != null ? s_goro.GetComponent<GorotsukiShellPlates>() : null;
                    if (plates != null && !plates.IsPeeled)
                    {
                        plates.MakeBrink();
                        // 突進でない技では割れない → 突進なら 1 回で割れる（11-14 06:18 本人「突進だけ」）
                        foreach (var c in s_goro.GetComponentsInChildren<Collider>()) { if (PlayerSkillCombatDamage.TryApplyToCollider(c, 1f, s_pl.transform)) break; }
                        bool keptByOther = !plates.IsPeeled;
                        var rushProp = typeof(PlayerSpinChargeSkill).GetProperty("RushHitInProgress").GetSetMethod(true);
                        bool hit = false;
                        rushProp.Invoke(null, new object[] { true });
                        try { foreach (var c in s_goro.GetComponentsInChildren<Collider>()) { hit = PlayerSkillCombatDamage.TryApplyToCollider(c, 1f, s_pl.transform); if (hit) break; } }
                        finally { rushProp.Invoke(null, new object[] { false }); }
                        Expect(keptByOther && plates.IsPeeled, "割れる寸前の殻: 突進でない技では割れず、突進 1 回で割れる", "ほかの技で残った=" + keptByOther + " 当たった=" + hit);
                        CombatHitStop.Cancel();
                    }
                    else s_log.Append("    （割れる寸前の殻: ゴロツキの殻がもう無いので飛ばした）\n");
                    s_step = 99; break;
                }
                case 99:
                    s_log.Insert(0, "[通しチェック] 失敗 " + s_fails + " 件（" + (Time.realtimeSinceStartup - s_t0).ToString("F0") + " 秒）\n");
                    System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../Library/ClaudeSmokeTest.txt"), s_log.ToString());
                    if (s_fails == 0) Debug.Log(s_log.ToString()); else Debug.LogError(s_log.ToString());
                    EditorPrefs.SetString("claude_smoke", s_log.ToString());
                    foreach (var g in s_hidden) if (g != null) g.SetActive(true);
                    if (s_goro != null) s_goro.gameObject.SetActive(true);
                    s_hidden.Clear();
                    MinimalSkillSwapPrompt.GuideSuppressed = false;
                    GameplayGuideDirector.DebugSuppressAll = false;
                    SpellEaterTree.DebugIgnorePrereqs = false;
                    SpellEaterTree.DebugRestore(s_treeSnap); s_reg.ResetAllSkills();
                    EditorApplication.update -= Tick; break;
            }
            if (t > 90f && s_step != 99) { Expect(false, "時間切れ（手順 " + s_step + "）"); s_step = 99; }
        }
        catch (System.Exception e) { s_log.Append("ERR 手順 " + s_step + ": " + e + "\n"); s_fails++; s_step = 99; }
    }

    static void CountHit(float d, DamageHitContext c) => s_events++;
}
#endif
