using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// スペルイーターで吸っている間の「綱引き」（2026-11-11 本人「今スペルイーターで吸ってもずっと直線だから引っ張ってる感じにしたい。
/// ルイージマンションの吸い込みを参考にして」）。
///
/// 吸われている相手は逃げようとする: 主人公から遠ざかる斜め後ろへ「ぐいっ」と踏ん張り（張る）、すぐに引き戻される（緩む）。
/// 吸う時間の中でこれを数回くり返し、一回ごとに少しずつ弱くなる。吸い終わりは逆に主人公側へ引っこ抜かれる。
///   ・相手（GorotsukiManaDrainDown）: <see cref="OffsetAt"/> だけ実際に体を動かし、<see cref="Tension"/> で体を反らす
///   ・スペルイーター（SpellEaterVisual）: 口が相手の体についていき、首が張る（震える）・緩む（たわむ）。引き戻すたびに首をふくらみが走る
///   ・主人公: 逃げられるたびに少し前へ引きずられ、胸を反らして踏ん張る。カメラが小さく揺れる
/// 時計はスペルイーターと同じ実時間（HitStopClock。コマ撮り中は 1 コマ = 1/fps）。世界の時間が止まる演出（初めて覚える等）の間も、
/// スペルイーターの噛みつきと揃って進む（Time.time で数えていたら、止まっている間に綱引きだけ遅れ、渦が帰った後に相手がひっくり返った）。
/// </summary>
public static class SpellEaterTug
{
    /// <summary>綱引きの最中（吸い終わりの引っこ抜きまで）。</summary>
    public static bool Active { get; private set; }
    public static Transform Enemy { get; private set; }
    public static Vector3 EnemyStart { get; private set; }
    /// <summary>主人公から相手への向き（水平）。</summary>
    public static Vector3 Away { get; private set; }
    /// <summary>張り具合。1 = 相手が逃げようとしてピンと張っている、負 = 引き戻してたるんでいる。</summary>
    public static float Tension { get; private set; }
    /// <summary>引き戻した回数（ふくらみを走らせる合図）。</summary>
    public static int Pulls { get; private set; }
    /// <summary>
    /// 主人公が、相手の逃げる向きと逆へ移動キー（スティック）を入れている（2026-11-11 ルイージマンションの「逃げる向きと逆に引け」）。
    /// この間は吸う速さが <see cref="PullRateMultiplier"/> 倍になり、主人公は引きずられずに踏ん張る。
    /// </summary>
    public static bool PlayerPulling { get; private set; }
    /// <summary>今、相手が逃げようとしている向き（水平）。</summary>
    public static Vector3 EscapeDir { get; private set; }
    /// <summary>テスト用: 0 でなければ、移動キーの代わりにこの向き（ワールド・水平）を入れたことにする。</summary>
    public static Vector3 DebugWish;

    // 調整値
    public static float Interval = 0.3f;        // 1 回の「逃げる→引き戻す」の長さの目安（吸う時間で割り切る）
    public static float LurchOutSeconds = 0.11f; // ぐいっと逃げる速さ
    public static float LurchDistance = 0.55f;   // 1 回目に逃げる距離（m）。回を追うごとに弱くなる
    public static float PullBackFraction = 0.72f; // 逃げた距離のうち引き戻す割合（残りは少しずつ離れていく）
    public static float YankDistance = 1.0f;     // 吸い終わりに主人公側へ引っこ抜く距離（m）
    public static float YankSeconds = 0.16f;
    public static float PlayerDragPerLurch = 0.13f; // 逃げられた時に主人公が前へ引きずられる距離（m）
    public static float LeanBackDegrees = 9f;    // 踏ん張って胸を反らす角度
    public static float LeanDraggedDegrees = 14f; // 引きずられて前へ持っていかれる角度
    public static float CameraKick = 0.06f;
    public static float PullRateMultiplier = 2f;  // 逆に引いている間の吸う速さ
    public static float PullDotThreshold = 0.6f;  // 入れた向きと「逃げる向きの逆」のそろい具合（cos。0.6 ≒ 53° 以内なら引けている）
    public static float LeanPullDegrees = 16f;    // 引けている間の反り

    static float s_clock, s_dur;
    /// <summary>綱引きが始まってからの秒数（実時間）。</summary>
    public static float Elapsed => s_clock;
    public static float Duration => s_dur;
    /// <summary>まだ吸っている（引っこ抜く前）。</summary>
    public static bool Pulling => Active && s_clock <= s_dur;
    static int s_n;
    static Vector3[] s_dirs;
    static float[] s_dists;
    static Transform s_player;
    static CharacterController s_cc;
    static Transform s_chest;
    static float s_dragApplied;
    static int s_kicked;

    public static void Begin(Transform enemy, float drainSeconds)
    {
        var p = GameObject.FindGameObjectWithTag("Player");
        s_player = p != null ? p.transform : null;
        s_cc = s_player != null ? s_player.GetComponent<CharacterController>() : null;
        s_chest = s_player != null ? FindDeep(s_player, "chest") : null;
        Enemy = enemy;
        EnemyStart = enemy.position;
        Vector3 away = s_player != null ? enemy.position - s_player.position : enemy.forward;
        away.y = 0f;
        Away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
        s_clock = 0f;
        s_dur = Mathf.Max(0.2f, drainSeconds);
        s_n = Mathf.Max(2, Mathf.RoundToInt(s_dur / Mathf.Max(0.12f, Interval)));
        s_dirs = new Vector3[s_n];
        s_dists = new float[s_n];
        float sign = Random.value < 0.5f ? 1f : -1f;
        for (int i = 0; i < s_n; i++)
        {
            float ang = sign * Random.Range(35f, 60f);   // 右後ろ・左後ろと答えが入れ替わる（真後ろだけでは半分ほどしか引けない）
            sign = -sign;   // 左右に振って暴れる
            s_dirs[i] = Quaternion.AngleAxis(ang, Vector3.up) * Away;
            s_dists[i] = LurchDistance * (1f - 0.4f * i / Mathf.Max(1, s_n - 1)) * Random.Range(0.85f, 1.1f);
        }
        s_dragApplied = 0f;
        s_kicked = 0;
        Pulls = 0;
        Tension = 0f;
        PlayerPulling = false;
        EscapeDir = s_dirs[0];
        Active = true;
        s_hitDuringTug = false;
        HookDamage();
    }

    // ── 引きちぎられ（2026-11-12 本人「どっちも外しでいいんじゃない？敵に引きちぎられたって感じで」）──
    /// <summary>吸い取りの途中で、主人公が殴られた・離れすぎたら引きちぎられて外しになる。</summary>
    public static event System.Action<string> TornOff;
    public static float BreakDistance = 7f;
    /// <summary>直前に引きちぎられた所（ワールド）。</summary>
    public static Vector3 LastBreakPoint { get; private set; }
    /// <summary>直前に引きちぎられた時刻（実時間）。</summary>
    public static float LastBreakTime { get; private set; } = -99f;
    static bool s_hitDuringTug;
    static bool s_damageHooked;

    static void HookDamage()
    {
        if (s_damageHooked) return;
        s_damageHooked = true;
        Health.AnyDamageApplied += (h, dmg, ctx) => { if (Active && h != null && dmg > 0f && h.CompareTag("Player")) s_hitDuringTug = true; };
    }

    /// <summary>引きちぎる（外し扱い）。</summary>
    public static void Break(string reason)
    {
        if (!Active) return;
        Debug.Log("[SpellEaterTug] 引きちぎられた: " + reason);
        // 切れた所（切れ端を散らす・SpellEaterMoodFx）。口が噛んでいた所＝相手の胸のあたり
        LastBreakTime = Time.unscaledTime;
        LastBreakPoint = SpellEaterVisual.TryGetEatingMouth(out Vector3 m) ? m : (Enemy != null ? Enemy.position + Vector3.up * 1.0f : LastBreakPoint);
        Stop();
        try { TornOff?.Invoke(reason); } catch (System.Exception e) { Debug.LogException(e); }
    }

    public static void Stop()
    {
        Active = false;
        Tension = 0f;
        PlayerPulling = false;
        Enemy = null;
    }

    static float EOut(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x) * (1f - x); }
    static float EInOut(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    /// <summary>この時刻の相手の位置のずれ（ワールド・始めの位置から）。吸い終わりの引っこ抜きも含む。</summary>
    public static Vector3 OffsetAt(float t)
    {
        if (s_dirs == null) return Vector3.zero;
        float iv = s_dur / s_n;
        Vector3 off = Vector3.zero;
        for (int i = 0; i < s_n; i++)
        {
            float st = i * iv;
            float outK = EOut((t - st) / LurchOutSeconds);
            float backLen = Mathf.Max(0.05f, iv * 0.85f - LurchOutSeconds);
            float backK = PullBackFraction * EInOut((t - st - LurchOutSeconds) / backLen);
            off += s_dirs[i] * s_dists[i] * (outK - backK);
        }
        if (t > s_dur)
            off -= Away * YankDistance * EOut((t - s_dur) / YankSeconds);
        return off;
    }

    /// <summary>相手から毎フレーム呼ぶ。張り具合・引き戻しの回数・主人公の引きずり・踏ん張り・カメラの揺れを進める。</summary>
    public static void Tick(Transform caller)
    {
        if (!Active || caller != Enemy) return;
        // 最小版: 吸っている間に殴られた・離れすぎた → 引きちぎられる（吸い終わりの引っこ抜きの後は数えない）
        if (SpellEaterMinimalRules.Enabled && s_clock <= s_dur)
        {
            if (s_hitDuringTug) { Break("殴られた"); return; }
            GameObject pl = GameObject.FindGameObjectWithTag("Player");
            if (pl != null && Enemy != null)
            {
                Vector3 d = pl.transform.position - Enemy.position; d.y = 0f;
                if (d.magnitude > BreakDistance) { Break("離れすぎた"); return; }
            }
        }
        // 逆に引いているか（吸っている間だけ）。引けていれば速く吸える
        {
            float iv0 = s_dur / s_n;
            int i0 = Mathf.Clamp(Mathf.FloorToInt(s_clock / iv0), 0, s_n - 1);
            EscapeDir = s_dirs[i0];
            Vector3 wish = ReadWish();
            PlayerPulling = s_clock <= s_dur && wish.sqrMagnitude > 0.09f
                && Vector3.Dot(wish.normalized, -EscapeDir) >= PullDotThreshold;
        }
        s_clock += HitStopClock.Delta * (PlayerPulling ? PullRateMultiplier : 1f);
        float t = s_clock;
        if (t > s_dur + YankSeconds + 0.12f) { Stop(); return; }
        float iv = s_dur / s_n;
        int i = Mathf.Clamp(Mathf.FloorToInt(t / iv), 0, s_n - 1);
        float local = t - i * iv;
        float outPulse = 0f;
        if (t <= s_dur)
        {
            if (local < LurchOutSeconds) { Tension = 1f; outPulse = Mathf.Sin(Mathf.PI * local / LurchOutSeconds); }
            else Tension = Mathf.Lerp(-0.7f, 0f, Mathf.Clamp01((local - LurchOutSeconds) / Mathf.Max(0.05f, iv - LurchOutSeconds)));
            int pulls = t >= LurchOutSeconds ? i + (local >= LurchOutSeconds ? 1 : 0) : 0;
            if (pulls != Pulls) Pulls = pulls;
            if (s_kicked <= i && local < LurchOutSeconds)
            {
                s_kicked = i + 1;
                if (Camera.main != null && CameraKick > 0f) GameplayCameraShake.Kick(Away, CameraKick, 0.12f);
            }
        }
        else
            Tension = -0.4f;   // 引っこ抜いた: 一気に緩む

        // 主人公: 逃げられるたびに前へ引きずられる（戻らない）
        if (s_player != null)
        {
            float drag = 0f;
            for (int k = 0; k < s_n; k++)
                drag += PlayerDragPerLurch * (s_dists[k] / Mathf.Max(0.01f, LurchDistance)) * EOut((t - k * iv) / LurchOutSeconds);
            float d = drag - s_dragApplied;
            if (PlayerPulling) { s_dragApplied = drag; d = 0f; }   // 引けている間は踏ん張って引きずられない
            if (Mathf.Abs(d) > 1e-4f)
            {
                Vector3 delta = Away * d;
                if (s_cc != null && s_cc.enabled) s_cc.Move(delta); else s_player.position += delta;
                s_dragApplied = drag;
            }
            // 踏ん張る: 胸を反らす。引きずられた瞬間だけ前へ持っていかれる（アニメの後に足す）
            if (s_chest != null && t <= s_dur + YankSeconds)
            {
                float lean = PlayerPulling ? -LeanPullDegrees : -LeanBackDegrees + LeanDraggedDegrees * outPulse;
                if (t > s_dur) lean = -LeanBackDegrees * 1.6f * (1f - Mathf.Clamp01((t - s_dur) / (YankSeconds + 0.12f)));   // 引っこ抜いて反り返る
                Vector3 axis = Vector3.Cross(Vector3.up, Away);
                s_chest.rotation = Quaternion.AngleAxis(lean, axis) * s_chest.rotation;
            }
        }
    }

    /// <summary>相手が始めの位置からどれだけ動いたか（スペルイーターの口を相手についていかせる）。</summary>
    public static bool TryGetDisplacement(out Vector3 d)
    {
        if (Active && Enemy != null) { d = Enemy.position - EnemyStart; return true; }
        d = Vector3.zero;
        return false;
    }

    /// <summary>移動キー・左スティックを、カメラから見た水平の向きにする（長さ 0〜1）。</summary>
    static Vector3 ReadWish()
    {
        if (DebugWish.sqrMagnitude > 1e-4f) return DebugWish;
        Vector2 mv = Vector2.zero;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) mv.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) mv.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) mv.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) mv.x -= 1f;
        }
        var gp = Gamepad.current;
        if (gp != null) { Vector2 st = gp.leftStick.ReadValue(); if (st.sqrMagnitude > mv.sqrMagnitude) mv = st; }
        if (mv.sqrMagnitude < 1e-4f) return Vector3.zero;
        mv = Vector2.ClampMagnitude(mv, 1f);
        Transform cam = Camera.main != null ? Camera.main.transform : null;
        Vector3 f = cam != null ? cam.forward : Vector3.forward; f.y = 0f; f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        Vector3 r = Vector3.Cross(Vector3.up, f);
        return f * mv.y + r * mv.x;
    }

    static Transform FindDeep(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }
}
