using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

/// <summary>
/// スペルイーターを「動きながら・回りながら」出して、起きうる不具合を数字で拾う（2026-11-19 本人「斜めに移動したり、起きうるバグをひたすら検証して？クルクル回ったりね」）。
/// エディタ専用。Play 中に ClaudeEaterStress.RunAll(保存先) を呼ぶと、場面を順番に流して summary.txt に 1 場面 1 行で書く。
/// キーとマウスは InputSystem に直接流す（実際の入力と同じ経路）。終わったら入力の設定を元に戻す。
/// </summary>
public static class ClaudeEaterStress
{
    class Sc
    {
        public string name, kind = "fairy";
        public Key[] keys = new Key[0], keysB;      // keysB があれば flipEvery コマごとに入れ替える
        public int flipEvery;
        public float lookPx;                         // 毎コマのマウス横移動（ピクセル）。カメラを回す
        public int lookFlipEvery;                    // 0 = 同じ向きに回し続ける
        public int level;                            // 長さの枝の段
        public Vector3 off = new Vector3(0.4f, 1.15f, 2.4f);
        public Key tapKey = Key.None; public int tapAt = 46;   // 途中で 1 回押すキー
        public bool attackAt;                        // 途中で左クリック
        public int presses = 1;
    }

    static readonly List<Sc> s_queue = new List<Sc>();
    static Sc s_cur;
    static int s_frame, s_endFrame;
    static float s_lookSum;
    static readonly List<float> s_lookLog = new List<float>();
    static float s_prevRealtime, s_castSeconds;
    static string s_pressNote = "", s_preNote = "";
    /// <summary>押す直前に「出せるか・出せない理由」を読む。</summary>
    static string BlockNote()
    {
        const BindingFlags bf = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var can = typeof(PlayerDrainHoleSkill).GetProperty("CanCastNow", bf);
        var why = typeof(PlayerDrainHoleSkill).GetMethod("DescribeBlockReason", bf);
        string r = "pre can=" + (can != null ? can.GetValue(s_hole, null) : "?");
        try { if (why != null && why.GetParameters().Length == 0) r += " why=" + why.Invoke(s_hole, null); } catch { }
        return r;
    }
    /// <summary>押した直後の様子（口が出なかった・食べ損ねた理由を後で読むため）。</summary>
    static string PressNote()
    {
        var sb = new StringBuilder();
        sb.Append("net=").Append(s_hole.IsNetActive ? 1 : 0)
          .Append(" aim=").Append(s_hole.HasAutoAimTarget ? 1 : 0)
          .Append(" inRange=").Append(s_hole.AutoAimTargetInRange ? 1 : 0)
          .Append(" nearest=").Append(s_hole.AutoAimNearestEatableDistance.ToString("0.0"));
        foreach (string n in new[] { "cooldownRemaining", "CooldownRemaining", "_cooldownUntil", "cooldownUntilUnscaled", "nextCastAllowedTime" })
        {
            var f = typeof(PlayerDrainHoleSkill).GetField(n, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (f != null) sb.Append(" ").Append(n).Append("=").Append(f.GetValue(s_hole));
        }
        var sp = Object.FindFirstObjectByType<SimplePlayerController>();
        if (sp != null) sb.Append(" grounded=").Append(sp.GetComponent<CharacterController>() != null && sp.GetComponent<CharacterController>().isGrounded ? 1 : 0);
        sb.Append(" busy=").Append(ClaudeEaterCapture.Busy ? 1 : 0);
        return sb.ToString();
    }
    static string s_dir;
    static StringBuilder s_sum;
    public static bool Running { get; private set; }
    public static string Status = "";

    // 測る物
    static PlayerDrainHoleSkill s_hole;
    static SpellEaterVisual s_vis;
    static FieldInfo s_fState, s_fT, s_fMouth, s_fMouthFrame, s_fHand;
    static Vector3 s_prevMouth, s_prevHand; static bool s_hasPrev; static string s_prevState;
    static float s_prevYaw; static bool s_hasYaw;
    static float m_maxNeck, m_maxJump, m_maxYawStep, m_yawSum, m_maxCamOff, m_maxBehind;
    static int m_castFrames, m_eatFrames, m_behindFrames, m_jumpFrames, m_nan, m_errors, m_stuckFrames;
    static bool m_ate, m_sawCast;
    static string m_firstError;
    static InputSettings.EditorInputBehaviorInPlayMode s_savedEditorBehavior;
    static InputSettings.BackgroundBehavior s_savedBackground;

    public static string RunAll(string dir, string only = null)
    {
        if (!EditorApplication.isPlaying) return "not playing";
        if (Running) return "already running";
        s_dir = dir;
        System.IO.Directory.CreateDirectory(dir);
        s_queue.Clear();
        Build();
        if (!string.IsNullOrEmpty(only)) s_queue.RemoveAll(s => !s.name.Contains(only));
        s_sum = new StringBuilder();
        s_savedEditorBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
        s_savedBackground = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        s_hole = Object.FindFirstObjectByType<PlayerDrainHoleSkill>();
        s_vis = Object.FindFirstObjectByType<SpellEaterVisual>();
        const BindingFlags bf = BindingFlags.NonPublic | BindingFlags.Instance;
        s_fState = typeof(SpellEaterVisual).GetField("_state", bf);
        s_fT = typeof(SpellEaterVisual).GetField("_t", bf);
        s_fMouth = typeof(SpellEaterVisual).GetField("_mouthWorld", bf);
        s_fMouthFrame = typeof(SpellEaterVisual).GetField("_mouthFrame", bf);
        s_fHand = typeof(SpellEaterVisual).GetField("_hand", bf);
        s_cur = null;
        Running = true;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
        return "queued " + s_queue.Count;
    }

    static void Build()
    {
        Key W = Key.W, A = Key.A, S = Key.S, D = Key.D;
        foreach (int lv in new[] { 0, 2 })
        {
            string p = "L" + lv + "_";
            float z = lv == 0 ? 2.2f : 5.5f;
            s_queue.Add(new Sc { name = p + "still", level = lv, off = new Vector3(0.3f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "diag_WD", level = lv, keys = new[] { W, D }, off = new Vector3(3.2f, 1.15f, z + 3.2f) });
            s_queue.Add(new Sc { name = p + "diag_SA", level = lv, keys = new[] { S, A }, off = new Vector3(-3.0f, 1.15f, z - 3.0f) });
            s_queue.Add(new Sc { name = p + "back_S", level = lv, keys = new[] { S }, off = new Vector3(0.3f, 1.15f, z - 3.5f) });
            s_queue.Add(new Sc { name = p + "zigzag_AD", level = lv, keys = new[] { A }, keysB = new[] { D }, flipEvery = 5, off = new Vector3(0.3f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "circle_keys", level = lv, keys = new[] { W }, keysB = new[] { D }, flipEvery = 3, off = new Vector3(1.5f, 1.15f, z + 1.5f) });
            s_queue.Add(new Sc { name = p + "spin_cam", level = lv, lookPx = 45f, off = new Vector3(0.3f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "spin_cam_fast", level = lv, lookPx = 140f, off = new Vector3(0.3f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "spin_cam_run_W", level = lv, lookPx = 60f, keys = new[] { W }, off = new Vector3(0.3f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "shake_cam", level = lv, lookPx = 90f, lookFlipEvery = 3, keys = new[] { D }, off = new Vector3(3.2f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "whiff_spin_run", level = lv, kind = "none", lookPx = 80f, keys = new[] { W, A } });
            s_queue.Add(new Sc { name = p + "space_mid", level = lv, keys = new[] { W }, tapKey = Key.Space, off = new Vector3(0.3f, 1.15f, z + 4f) });
            s_queue.Add(new Sc { name = p + "slide_mid", level = lv, keys = new[] { W }, tapKey = Key.LeftCtrl, off = new Vector3(0.3f, 1.15f, z + 4f) });
            s_queue.Add(new Sc { name = p + "sprint_diag", level = lv, keys = new[] { W, D, Key.LeftShift }, off = new Vector3(4f, 1.15f, z + 4f) });
            s_queue.Add(new Sc { name = p + "attack_mid", level = lv, keys = new[] { D }, attackAt = true, off = new Vector3(3.2f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "double_press_run", level = lv, keys = new[] { D }, presses = 3, off = new Vector3(3.2f, 1.15f, z) });
            s_queue.Add(new Sc { name = p + "soul_diag", level = lv, kind = "soul_ice", keys = new[] { W, A }, off = new Vector3(-3.2f, 1.15f, z + 3.2f) });
        }
    }

    static void OnLog(string msg, string stack, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
        if (msg.Contains("NavMesh")) return;
        m_errors++;
        if (m_firstError == null) m_firstError = msg.Length > 110 ? msg.Substring(0, 110) : msg;
    }

    static void ResetMetrics()
    {
        m_maxNeck = m_maxJump = m_maxYawStep = m_yawSum = m_maxCamOff = m_maxBehind = 0f;
        m_castFrames = m_eatFrames = m_behindFrames = m_jumpFrames = m_nan = m_errors = m_stuckFrames = 0;
        m_ate = m_sawCast = false; m_firstError = null; s_hasPrev = false; s_hasYaw = false; s_prevState = null;
        s_lookLog.Clear(); s_castSeconds = 0f; s_pressNote = s_preNote = "";
    }

    static void ReleaseAll()
    {
        if (Keyboard.current != null) InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
        if (Mouse.current != null) InputSystem.QueueStateEvent(Mouse.current, new MouseState());
    }

    static void Finish(string why)
    {
        ReleaseAll();
        InputSystem.settings.editorInputBehaviorInPlayMode = s_savedEditorBehavior;
        InputSystem.settings.backgroundBehavior = s_savedBackground;
        Application.logMessageReceived -= OnLog;
        EditorApplication.update -= Tick;
        Running = false;
        Status = why;
        if (s_sum != null && s_dir != null) System.IO.File.WriteAllText(s_dir + "/summary.txt", s_sum + "END " + why + "\n");
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying || s_hole == null || s_vis == null) { Finish("stopped"); return; }
        if (s_cur == null)
        {
            if (ClaudeEaterCapture.Busy) return;
            if (s_queue.Count == 0) { Finish("done"); return; }
            s_cur = s_queue[0]; s_queue.RemoveAt(0);
            var fl = typeof(SpellEaterTree).GetField("s_level", BindingFlags.NonPublic | BindingFlags.Static);
            var arr = fl != null ? fl.GetValue(null) as int[] : null;
            if (arr != null) arr[0] = s_cur.level;
            ClaudeEaterCapture.SpawnOffset = s_cur.off;
            ClaudeEaterCapture.Presses = s_cur.presses;
            ClaudeEaterCapture.PressGap = 0.35f;
            ResetMetrics();
            string r = ClaudeEaterCapture.Run(s_cur.kind, s_dir + "/" + s_cur.name, 4.2f, s_cur.kind.StartsWith("soul") ? 2.1f : 1.6f);
            s_frame = 0; s_endFrame = -1;
            Status = s_cur.name + " " + r;
            return;
        }
        s_frame++;
        int castAt = s_cur.kind.StartsWith("soul") ? 46 : 37;   // 撮影の道具が押すコマ（数えた値）
        int from = castAt - 14, to = castAt + 62;
        // ── 入力 ──
        if (Keyboard.current != null)
        {
            var ks = new KeyboardState();
            if (s_frame >= from && s_frame <= to)
            {
                Key[] set = s_cur.keys;
                if (s_cur.keysB != null && s_cur.flipEvery > 0 && ((s_frame / s_cur.flipEvery) & 1) == 1) set = s_cur.keysB;
                foreach (Key k in set) ks.Set(k, true);
                if (s_cur.tapKey != Key.None && s_frame >= castAt + 6 && s_frame <= castAt + 9) ks.Set(s_cur.tapKey, true);
            }
            InputSystem.QueueStateEvent(Keyboard.current, ks);
        }
        if (Mouse.current != null)
        {
            var ms = new MouseState();
            if (s_frame >= from && s_frame <= to && s_cur.lookPx != 0f)
            {
                float sgn = s_cur.lookFlipEvery > 0 && ((s_frame / s_cur.lookFlipEvery) & 1) == 1 ? -1f : 1f;
                ms.delta = new Vector2(s_cur.lookPx * sgn, 0f);
                s_lookSum += s_cur.lookPx * sgn;
                s_lookLog.Add(s_cur.lookPx * sgn);
            }
            // 回したカメラを元の向きへ戻す: 流した動きを、同じ大きさで逆向きに流し直す（まとめて戻すと 1 コマの上限に当たって戻りきらなかった）
            else if (s_frame > to && s_lookLog.Count > 0)
            {
                float back = -s_lookLog[s_lookLog.Count - 1];
                s_lookLog.RemoveAt(s_lookLog.Count - 1);
                ms.delta = new Vector2(back, 0f); s_lookSum += back;
            }
            if (s_cur.attackAt && s_frame >= castAt + 6 && s_frame <= castAt + 8) ms = ms.WithButton(MouseButton.Left, true);
            InputSystem.QueueStateEvent(Mouse.current, ms);
        }
        // ── 測る ──
        Measure();
        if (s_frame == castAt - 3) s_preNote = BlockNote();
        if (s_frame == castAt + 2) s_pressNote = s_preNote + " / " + PressNote();
        // ── 終わり ──
        if (!ClaudeEaterCapture.Busy && s_frame > to + 4 && s_lookLog.Count == 0 && s_endFrame < 0) { s_endFrame = s_frame + 6; ReleaseAll(); }
        if (s_endFrame > 0 && s_frame >= s_endFrame) EndScenario();
        if (s_frame > 400) EndScenario();
    }

    static void Measure()
    {
        string state = s_fState.GetValue(s_vis).ToString();
        bool net = s_hole.IsNetActive, eat = SpellEaterVisual.EatInProgress;
        if (s_hole.AteThisCast) m_ate = true;
        Transform pl = s_hole.transform;
        float yaw = pl.eulerAngles.y;
        if (net || eat)
        {
            m_sawCast = true;
            if (net) m_castFrames++; else m_eatFrames++;
            float rdt = Mathf.Clamp(Time.realtimeSinceStartup - s_prevRealtime, 0.004f, 0.25f);
            s_castSeconds += rdt;
            // 発動の最初の 0.45 秒は「口の方へ振り向く」時間なので別に数える。yawStep は 度/秒
            if (s_hasYaw)
            {
                float dy = Mathf.Abs(Mathf.DeltaAngle(s_prevYaw, yaw));
                float rate = dy / rdt;
                if (rate > m_maxYawStep) m_maxYawStep = rate;
                if (s_castSeconds > 0.45f) m_yawSum += dy;
            }
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 cf = cam.transform.forward; cf.y = 0f; Vector3 bfw = pl.forward; bfw.y = 0f;
                if (cf.sqrMagnitude > 1e-4f) { float off = Vector3.Angle(cf, bfw); if (off > m_maxCamOff) m_maxCamOff = off; }
            }
        }
        s_prevYaw = yaw; s_hasYaw = net || eat;
        if (!(net || eat)) s_castSeconds = 0f;
        s_prevRealtime = Time.realtimeSinceStartup;
        if (state != "Hidden" && Time.frameCount - (int)s_fMouthFrame.GetValue(s_vis) <= 1)
        {
            Vector3 mouth = (Vector3)s_fMouth.GetValue(s_vis);
            Transform hand = s_fHand.GetValue(s_vis) as Transform;
            Vector3 hp = hand != null ? hand.position : pl.position;
            if (float.IsNaN(mouth.x) || float.IsNaN(mouth.y) || float.IsNaN(mouth.z) || float.IsInfinity(mouth.sqrMagnitude)) m_nan++;
            else
            {
                float neck = (mouth - hp).magnitude;
                if (neck > m_maxNeck) m_maxNeck = neck;
                Vector3 nd = mouth - hp; nd.y = 0f; Vector3 bfw = pl.forward; bfw.y = 0f;
                if (nd.sqrMagnitude > 0.09f)
                {
                    float beh = Vector3.Angle(nd, bfw);
                    if (beh > m_maxBehind) m_maxBehind = beh;
                    if (beh > 100f) m_behindFrames++;
                }
                if (s_hasPrev && s_prevState == state)
                {
                    float jump = (mouth - s_prevMouth).magnitude - (hp - s_prevHand).magnitude;
                    if (jump > m_maxJump) m_maxJump = jump;
                    if (jump > 1.5f + 3f * SpellEaterTree.ReachScale * 0.45f) m_jumpFrames++;   // 口が飛び出す速さ（長さに比例）までは普通
                }
                s_prevMouth = mouth; s_prevHand = hp; s_hasPrev = true; s_prevState = state;
            }
        }
        else s_hasPrev = false;
    }

    static void EndScenario()
    {
        string state = s_fState.GetValue(s_vis).ToString();
        float mul = PlayerGameplayGates.GetSustainedSkillMoveSpeedMultiplier();
        Vector3 lockDir; bool locked = PlayerGameplayGates.TryGetBodyFacingLock(out lockDir);
        int leftover = 0;
        foreach (GameObject g in Resources.FindObjectsOfTypeAll<GameObject>())
            if (g.name == "DrainMawAnim" && g.scene.IsValid()) leftover++;
        float reach = 3f * SpellEaterTree.ReachScale;
        var flags = new List<string>();
        if (!m_sawCast) flags.Add("NO_CAST");
        if (m_nan > 0) flags.Add("NAN");
        if (m_errors > 0) flags.Add("ERRORS");
        if (m_maxNeck > reach + 2.6f) flags.Add("NECK_TOO_LONG");
        if (m_jumpFrames > 0) flags.Add("MOUTH_JUMP");
        if (m_behindFrames > 2) flags.Add("MOUTH_BEHIND_BODY");
        if (m_maxYawStep > 900f) flags.Add("BODY_SNAP_TURN");
        if (m_yawSum > 110f) flags.Add("BODY_SPUN");
        if (state != "Hidden") flags.Add("NOT_HIDDEN_AT_END(" + state + ")");
        if (mul < 0.99f) flags.Add("MOVE_STILL_LIMITED");
        if (locked) flags.Add("FACING_STILL_LOCKED");
        if (leftover > 1) flags.Add("LEFTOVER_MESH");
        if (s_cur.kind != "none" && m_eatFrames == 0) flags.Add("did_not_eat");
        s_sum.Append(s_cur.name)
            .Append(" | ate=").Append(m_ate ? 1 : 0)
            .Append(" cast=").Append(m_castFrames).Append(" eat=").Append(m_eatFrames)
            .Append(" neckMax=").Append(m_maxNeck.ToString("0.0")).Append("/").Append(reach.ToString("0.0"))
            .Append(" jumpMax=").Append(m_maxJump.ToString("0.00")).Append("(x").Append(m_jumpFrames).Append(")")
            .Append(" behindMax=").Append(m_maxBehind.ToString("0")).Append("(x").Append(m_behindFrames).Append(")")
            .Append(" yawStep=").Append(m_maxYawStep.ToString("0")).Append(" yawSum=").Append(m_yawSum.ToString("0"))
            .Append(" camOff=").Append(m_maxCamOff.ToString("0"))
            .Append(" err=").Append(m_errors).Append(m_firstError != null ? "[" + m_firstError + "]" : "")
            .Append(" => ").Append(flags.Count == 0 ? "ok" : string.Join(",", flags.ToArray()))
            .Append(flags.Count > 0 ? "  [" + s_pressNote + " | " + (ClaudeEaterCapture.LastNote ?? "").Replace("\n", " ") + "]" : "")
            .Append("\n");
        System.IO.File.WriteAllText(s_dir + "/summary.txt", s_sum.ToString());
        s_cur = null;
    }
}
