using System.Collections.Generic;
using UnityEngine;

/// <summary>オートエイムが狙う物の種類（2026-11-19）。</summary>
public enum AutoAimKind
{
    MagicCircle,
    Projectile,
    MagicWall,
    Soul,
    Fairy,
}

/// <summary>
/// オートエイムの選び方（2026-11-19）。シーンの物は触らない、数字だけの決まり。テストしやすいよう分けてある。
/// 向きは関係ない（周り 360 度）。まず種類の優先順、同じ種類なら近い物。
/// </summary>
public static class SpellEaterAutoAimRules
{
    public struct Candidate
    {
        public AutoAimKind kind;
        /// <summary>口の起点からの距離（m）。</summary>
        public float distance;
        /// <summary>その種類の届く距離の中か。</summary>
        public bool inRange;
        /// <summary>間に壁が無いか。</summary>
        public bool visible;
    }

    /// <summary>優先順（小さいほど先）。魔法陣・詠唱中の敵 &gt; 弾 &gt; 魔法の壁 &gt; 属性の魂 &gt; 妖精。</summary>
    public static int Priority(AutoAimKind kind)
    {
        switch (kind)
        {
            case AutoAimKind.MagicCircle: return 0;
            case AutoAimKind.Projectile: return 1;
            case AutoAimKind.MagicWall: return 2;
            case AutoAimKind.Soul: return 3;
            case AutoAimKind.Fairy: return 4;
            default: return 9;
        }
    }

    /// <summary>選ばれる候補の番号。届かない・見えない物は除く。無ければ -1。</summary>
    public static int Pick(IReadOnlyList<Candidate> list)
    {
        if (list == null)
            return -1;
        int best = -1;
        for (int i = 0; i < list.Count; i++)
        {
            Candidate c = list[i];
            if (!c.inRange || !c.visible)
                continue;
            if (best < 0)
            {
                best = i;
                continue;
            }
            Candidate b = list[best];
            int pc = Priority(c.kind), pb = Priority(b.kind);
            if (pc < pb || (pc == pb && c.distance < b.distance))
                best = i;
        }
        return best;
    }

    /// <summary>向きの上下を ±maxPitchDegrees に収める。長さ 0 のときは 0 を返す。</summary>
    public static Vector3 ClampPitch(Vector3 dir, float maxPitchDegrees)
    {
        float len = dir.magnitude;
        if (len < 1e-6f)
            return Vector3.zero;
        Vector3 d = dir / len;
        float limit = Mathf.Clamp(maxPitchDegrees, 0f, 89f);
        float pitch = Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg;
        if (Mathf.Abs(pitch) <= limit)
            return d;
        Vector3 flat = new Vector3(d.x, 0f, d.z);
        if (flat.sqrMagnitude < 1e-6f)
            flat = Vector3.forward;
        flat.Normalize();
        float r = Mathf.Sign(pitch) * limit * Mathf.Deg2Rad;
        return (flat * Mathf.Cos(r) + Vector3.up * Mathf.Sin(r)).normalized;
    }
}

/// <summary>
/// スペルイーター（PlayerDrainHoleSkill）の「オートエイム」（2026-11-19）。
/// 本人「狙ってから口に入れるのは二度手間。届く範囲で右クリックしたら食べてほしい」。
/// 押した時と口を出した時に、届く範囲の食べられる物（吸える魔法・妖精・属性の魂）から 1 つ選んで、口をそちらへ向ける。
/// 口が出ている間は、その物の動きに口の向きを追わせる。何も無ければ前のまま（照準の先へ出る・視点で口を動かせる）。
/// </summary>
public sealed partial class PlayerDrainHoleSkill
{
    [Header("オートエイム 2026-11-19")]
    [Tooltip("ON: 届く範囲の食べられる物へ、口を自動で向ける。OFF で前のまま（照準の先へ出る＋視点で口を動かす）。")]
    [SerializeField] bool autoAim = true;
    [Tooltip("勝手に吸いに行く向きの幅（度・全体）。カメラの前を中心にした扇。360 で周り全部。2026-11-19 本人「前方にしようか。70°くらい」")]
    [SerializeField, Range(10f, 360f)] float autoAimConeDegrees = 70f;
    [Tooltip("飛んでくる弾を、何秒先まで見越して狙うか（秒）。口が開いている時間くらい。")]
    [SerializeField] float autoAimProjectileLeadSeconds = 0.42f;
    [Tooltip("口が届く距離に足す余裕（m）。")]
    [SerializeField] float autoAimReachMargin = 0.6f;
    [Tooltip("口が出ている間、狙った物を追う速さ（度/秒）。")]
    [SerializeField] float autoAimTrackDegreesPerSecond = 720f;
    [Tooltip("狙う向きの上下の限界（度）。妖精は宙に浮くので、照準の上限（SpellEaterMaxUpPitch）は使わない。")]
    [SerializeField] float autoAimMaxPitchDegrees = 65f;
    [Tooltip("手から物までの間の壁を調べるレイヤー。自分の体と、狙う物自身は壁として数えない。")]
    [SerializeField] LayerMask autoAimSightMask = ~0;

    // 表示用の候補（0.05 秒ごとに引き直す）
    float _autoAimNearest = float.PositiveInfinity;
    bool _autoAimHas;
    Component _autoAimSourceCache;
    Vector3 _autoAimPointCache;
    float _autoAimRefreshAt = -1f;
    float _autoAimPromptRetryAt = -1f;

    // この 1 回の発動で狙っている物
    bool _autoAimLocked;
    Component _autoAimCastSource;
    Vector3 _autoAimCastPoint;
    int _autoAimTrackFrame = -1;

    readonly List<SpellEaterAutoAimRules.Candidate> _autoAimCands = new List<SpellEaterAutoAimRules.Candidate>();
    readonly List<Vector3> _autoAimPts = new List<Vector3>();
    readonly List<Component> _autoAimSrcs = new List<Component>();
    static readonly RaycastHit[] s_autoAimHits = new RaycastHit[16];
    static readonly List<Object> s_autoAimThreats = new List<Object>();

    // ── 表示側（UI）が読む口 ──────────────────

    /// <summary>口が直接届く半径（m）。魔法陣・詠唱中の敵・弾・魔法の壁に使う。口の起点からの 3D 距離。</summary>
    public float AutoAimBiteRadius =>
        EffectiveTravelDistance + endSize.z + Mathf.Max(0f, autoAimReachMargin);

    /// <summary>吸い込みで届く半径（m）。妖精・属性の魂に使う（口が引き寄せる）。</summary>
    public float AutoAimSuctionRadius => AutoAimBiteRadius + SpellEaterTree.SuctionRadius;

    /// <summary>オートエイムが ON か。</summary>
    public bool AutoAimEnabled => autoAim;

    /// <summary>プレイヤーが倒れているか（案内の輪を消す用）。</summary>
    public bool AutoAimOwnerDead => playerHealth != null && playerHealth.IsDead;

    /// <summary>半径に関係なく、一番近い食べられる物までの距離（m）。無ければ無限大。0.05 秒ごとの更新。</summary>
    public float AutoAimNearestEatableDistance => _autoAimNearest;

    /// <summary>届く範囲に狙う物があるか（クールダウン中でも true になる。案内の輪用）。</summary>
    public bool AutoAimTargetInRange => autoAim && _autoAimHas && _autoAimSourceCache != null;

    /// <summary>今押せば、自動で向く先があるか。使える・溜め中でない・出ていない・クールダウンが終わっている時だけ true。</summary>
    public bool HasAutoAimTarget =>
        AutoAimTargetInRange
        && isActiveAndEnabled && IsUsable && !charging && !castActive && Time.time >= cooldownUntilScaled;

    /// <summary>狙う点（物が動いていれば今の位置）。</summary>
    public Vector3 AutoAimPoint =>
        _autoAimSourceCache != null && TryGetAutoAimPoint(_autoAimSourceCache, out Vector3 p, out _)
            ? p
            : _autoAimPointCache;

    /// <summary>狙う物。</summary>
    public Component AutoAimSource => _autoAimSourceCache;

    // ── 毎フレーム（Update から）──────────────

    void TickAutoAim()
    {
        if (!autoAim || !isActiveAndEnabled || !IsUsable)
        {
            _autoAimHas = false;
            _autoAimNearest = float.PositiveInfinity;
            return;
        }

        // 範囲の輪（見える範囲）も、これだけで作る
        if (SpellEaterRangeRing.Enabled)
            SpellEaterRangeRing.Ensure(this);

        // 案内のキー表示は、これだけを使っているときも出す必要がある（杭が無いと作られない）
        if (MagicStakeBitePrompt.ShowAutoAim && !MagicStakeBitePrompt.Exists && Time.unscaledTime >= _autoAimPromptRetryAt)
        {
            _autoAimPromptRetryAt = Time.unscaledTime + 1f;
            MagicStakeBitePrompt.Ensure();
        }

        if (charging || castActive)
        {
            _autoAimHas = false;
            return;
        }

        if (Time.unscaledTime < _autoAimRefreshAt)
            return;
        _autoAimRefreshAt = Time.unscaledTime + 0.05f;

        if (PlayerInputModeState.IsCinematicBlockActive || !PlayerInputModeState.AllowsCombatInput)
        {
            _autoAimHas = false;
            _autoAimNearest = float.PositiveInfinity;
            return;
        }

        _autoAimHas = TryFindAutoAimTarget(out _autoAimPointCache, out _autoAimSourceCache);
    }

    /// <summary>
    /// 軽い物（妖精・魂）を口へ引き寄せられる距離か。オートエイムが ON なら、足元の点線の弧と同じ距離（手から測る）。
    /// 前は口の箱の中心から「吸い込み」の半径で測っていて、弧の端にある物は狙うのに引き寄せられなかった。OFF なら前のまま。
    /// </summary>
    public bool IsWithinSuction(Vector3 p, out float distance, out float radius)
    {
        if (autoAim)
        {
            radius = AutoAimSuctionRadius;
            distance = (p - ResolveHandWorldPosition()).magnitude;
        }
        else
        {
            radius = SpellEaterTree.SuctionRadius;
            distance = (p - currentBoxCenter).magnitude;
        }
        return distance < radius;
    }

    /// <summary>扇の幅（度・全体）。</summary>
    /// <summary>エディタの調整タブが入れる値。-1 = 設定の値を使う。</summary>
    public static float DebugConeDegrees = -1f;
    float ConeDeg => DebugConeDegrees > 0f ? DebugConeDegrees : autoAimConeDegrees;
    public float AutoAimConeDegrees => ConeDeg;

    /// <summary>扇の真ん中の向き（水平）。カメラの前。カメラが無ければ体の前。</summary>
    public Vector3 AutoAimForward
    {
        get
        {
            Camera cam = aimCamera != null ? aimCamera : Camera.main;
            Vector3 f = cam != null ? cam.transform.forward : transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) { f = transform.forward; f.y = 0f; }
            return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
        }
    }

    /// <summary>その点が扇の中か（水平の向きだけで見る。足元すぐの物は向きを問わない）。</summary>
    bool InAutoAimCone(Vector3 p)
    {
        if (ConeDeg >= 359f) return true;
        Vector3 to = p - transform.position; to.y = 0f;
        if (to.sqrMagnitude < 0.35f * 0.35f) return true;
        return Vector3.Angle(AutoAimForward, to) <= ConeDeg * 0.5f;
    }

    // ── 探す ──────────────────────────────────

    /// <summary>
    /// 届く範囲で、今食べられる物から 1 つ選ぶ。
    /// 候補: 吸える魔法（魔法陣の溜め・弾・魔法の壁）／食べられる妖精／属性の魂。
    /// </summary>
    public bool TryFindAutoAimTarget(out Vector3 point, out Component source)
    {
        point = default;
        source = null;
        if (!autoAim)
            return false;

        Vector3 origin = ResolveHandWorldPosition();
        float biteR = AutoAimBiteRadius;
        float suctionR = AutoAimSuctionRadius;
        _autoAimNearest = float.PositiveInfinity;

        _autoAimCands.Clear();
        _autoAimPts.Clear();
        _autoAimSrcs.Clear();

        // a. 脅威の合図に載っている物（SpellEaterVisual.TryFindNearAbsorbable と同じ出どころ）
        if (AbsorbableThreatSignal.IsActive)
        {
            AbsorbableThreatSignal.CopySources(s_autoAimThreats);
            for (int i = 0; i < s_autoAimThreats.Count; i++)
                AddAutoAimCandidate(s_autoAimThreats[i] as Component, origin, biteR, suctionR);
        }

        // b. 食べられる妖精（漂っている物だけ。吸われ中・食べた後は除く）
        IReadOnlyList<DungeonGen.DrainFairy> fairies = DungeonGen.DrainFairy.All;
        for (int i = 0; i < fairies.Count; i++)
        {
            DungeonGen.DrainFairy f = fairies[i];
            if (f == null || !f.isActiveAndEnabled || !f.IsHovering)
                continue;
            AddAutoAimCandidate(f, origin, biteR, suctionR);
        }

        // c. 属性の魂（スペルイーターで食べる設定のときだけ）
        if (ElementSoulPickup.EatWithSpellEater)
        {
            IReadOnlyList<ElementSoulPickup> souls = ElementSoulPickup.Active;
            for (int i = 0; i < souls.Count; i++)
            {
                ElementSoulPickup s = souls[i];
                if (s == null || !s.isActiveAndEnabled || !s.IsArmed)
                    continue;
                AddAutoAimCandidate(s, origin, biteR, suctionR);
            }
        }

        int idx = SpellEaterAutoAimRules.Pick(_autoAimCands);
        if (idx < 0)
            return false;
        point = _autoAimPts[idx];
        source = _autoAimSrcs[idx];
        return true;
    }

    void AddAutoAimCandidate(Component c, Vector3 origin, float biteR, float suctionR)
    {
        if (c == null || !c.gameObject.activeInHierarchy)
            return;
        // 今食べた物は次の狙いにしない（つぼみの数だけ食べる時）
        if (_autoAimExcludeRoot != null
            && (c.transform == _autoAimExcludeRoot || c.transform.IsChildOf(_autoAimExcludeRoot) || _autoAimExcludeRoot.IsChildOf(c.transform)))
            return;
        if (!TryGetAutoAimPoint(c, out Vector3 p, out AutoAimKind kind))
            return;
        // つぼみを使い切った後は、軽い物（妖精・魂）だけを次の狙いにする
        if (_autoAimLightOnly && kind != AutoAimKind.Soul && kind != AutoAimKind.Fairy)
            return;

        // 前の扇の中だけ（2026-11-19）。妖精と魂は口が引き寄せるので、吸い込みの半径まで
        float dist = (p - origin).magnitude;
        if (dist < _autoAimNearest)
            _autoAimNearest = dist;
        float range = kind == AutoAimKind.Soul || kind == AutoAimKind.Fairy ? suctionR : biteR;
        bool inRange = dist <= range && InAutoAimCone(p);
        // 飛んでくる弾: 今は遠くても、口が開いている間（autoAimProjectileLeadSeconds）に口の届く所を通るなら「今押せば吸える」
        // 前は口の届く 1.2m に入ってからしか狙わず、7.5m/秒の弾は押した時にはもう当たっていた（2026-11-19）
        if (!inRange && kind == AutoAimKind.Projectile && c is EnemyRangedProjectile proj && InAutoAimCone(p))
        {
            Vector3 v = proj.BladeCutVelocity;
            float v2 = v.sqrMagnitude;
            if (v2 > 0.25f)
            {
                Vector3 rel = p - origin;
                float tc = Mathf.Clamp(-Vector3.Dot(rel, v) / v2, 0f, Mathf.Max(0.05f, autoAimProjectileLeadSeconds));
                inRange = Vector3.Dot(rel, v) < 0f && (rel + v * tc).magnitude <= biteR + 0.25f;
            }
        }
        bool visible = inRange && HasAutoAimSight(origin, p, c);

        _autoAimCands.Add(new SpellEaterAutoAimRules.Candidate
        {
            distance = dist,
            kind = kind,
            inRange = inRange,
            visible = visible,
        });
        _autoAimPts.Add(p);
        _autoAimSrcs.Add(c);
    }

    /// <summary>物ごとの狙う点と種類。知らない種類は false（食べられると分からない物は狙わない）。</summary>
    static bool TryGetAutoAimPoint(Component c, out Vector3 point, out AutoAimKind kind)
    {
        point = default;
        kind = AutoAimKind.Projectile;
        if (c == null)
            return false;

        if (c is EnemyRangedProjectile)
        {
            point = c.transform.position;
            kind = AutoAimKind.Projectile;
            return true;
        }
        if (c is MagicWall wall)
        {
            point = wall.AutoAimPoint;
            kind = AutoAimKind.MagicWall;
            return true;
        }
        if (c is EnemySkillRewardOnDeath)
        {
            // 詠唱中の敵: 魔法陣が見えていればその中心、無ければ体の少し上
            MagicCircleController circle = c.GetComponentInChildren<MagicCircleController>(true);
            point = circle != null && circle.IsVisible && !circle.IsCarried
                ? circle.CenterWorld
                : c.transform.position + Vector3.up * 0.8f;
            kind = AutoAimKind.MagicCircle;
            return true;
        }
        if (c is DungeonGen.DrainFairy)
        {
            point = c.transform.position;
            kind = AutoAimKind.Fairy;
            return true;
        }
        if (c is ElementSoulPickup soul)
        {
            point = soul.AimPoint;
            kind = AutoAimKind.Soul;
            return true;
        }
        return false;
    }

    /// <summary>手から物までの間に壁が無いか（物の手前 0.3m まで見る）。自分の体と、その物自身は壁にしない。</summary>
    bool HasAutoAimSight(Vector3 from, Vector3 to, Component self)
    {
        Vector3 d = to - from;
        float dist = d.magnitude;
        if (dist <= 0.5f)
            return true;
        int n = Physics.RaycastNonAlloc(from, d / dist, s_autoAimHits, dist - 0.3f,
            autoAimSightMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider col = s_autoAimHits[i].collider;
            if (col == null)
                continue;
            if (col.transform.IsChildOf(transform) || col.CompareTag("Player") || col.GetComponentInParent<PlayerDrainHoleSkill>() != null)
                continue;
            if (self != null && col.transform.IsChildOf(self.transform))
                continue;
            return false;
        }
        return true;
    }

    // ── 向ける ────────────────────────────────

    /// <summary>手から点への向き。上下は autoAimMaxPitchDegrees まで。</summary>
    Quaternion AutoAimRotation(Vector3 from, Vector3 to)
    {
        Vector3 dir = SpellEaterAutoAimRules.ClampPitch(to - from, autoAimMaxPitchDegrees);
        if (dir.sqrMagnitude < 1e-6f)
        {
            dir = transform.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f)
                dir = Vector3.forward;
        }
        return Quaternion.LookRotation(dir, Vector3.up);
    }

    /// <summary>押した瞬間の狙い（TryBeginCharge から）。狙う物があればそちらへ、無ければ前のまま照準の先へ。</summary>
    Quaternion ResolveCastRotationAutoAim(Vector3 hand)
    {
        _autoAimLocked = false;
        _autoAimCastSource = null;
        if (autoAim && TryFindAutoAimTarget(out Vector3 point, out Component source))
        {
            _autoAimLocked = true;
            _autoAimCastSource = source;
            _autoAimCastPoint = point;
            return AutoAimRotation(hand, point);
        }
        return ResolveCastRotation(hand);
    }

    // ── つぼみの数だけ食べる（2026-11-20 本人「範囲内に複数魔法があった時、蕾が2個だと2こ吸えるようにしたい」）──
    /// <summary>ON: 1 回の発動で、つぼみの数まで食べる。1 個食べたら、扇の中の次の物へ狙いを移す。</summary>
    public static bool BudMultiEat = true;
    /// <summary>次の物を食べに行く間、口を開けておく長さ（秒）。</summary>
    public static float BudMultiEatSeconds = 0.8f;
    /// <summary>ON: 妖精・魂はつぼみの数に数えず、扇の中にある限りいくつでも食べる。</summary>
    public static bool LightUnlimited = true;
    /// <summary>軽い物を続けて食べている時、口を開けていられる上限（秒。普段は寿命 + 1 秒）。</summary>
    public static float LightChainMaxSeconds = 5f;
    public static bool IsLightEatable(Component c) => c is DungeonGen.DrainFairy || c is ElementSoulPickup;
    int _eatsThisCast;
    Transform _autoAimExcludeRoot;
    bool _autoAimLightOnly;
    float _lightChainUntilUnscaled;

    /// <summary>
    /// 1 個食べた直後に呼ぶ。つぼみがまだ残っていて、扇の中に食べられる物が他にあれば、そちらへ狙いを移して true。
    /// 判定は本体の箱が向き直って取る。見た目は、次のつぼみがその物へ首を伸ばす。
    /// </summary>
    bool TryRetargetForNextBud(Transform eatenRoot)
    {
        if (!BudMultiEat || !autoAim || !SpellEaterMinimalRules.Enabled)
            return false;
        // 軽い物（妖精・魂）はいくつでも食べる（11-20 本人「妖精とかの軽いものはいくらでも吸えるようにしよう」）。
        // つぼみの数で数えるのは重い物（弾・壁）だけ。つぼみを使い切っても、軽い物が扇の中にあれば食べ続ける
        bool budsLeft = _eatsThisCast < SpellEaterTree.MouthCount;
        if (!budsLeft && !LightUnlimited)
            return false;
        _autoAimExcludeRoot = eatenRoot;
        _autoAimLightOnly = !budsLeft;
        bool found = TryFindAutoAimTarget(out Vector3 point, out Component source);
        _autoAimExcludeRoot = null;
        _autoAimLightOnly = false;
        if (!found || source == null)
            return false;
        if (IsLightEatable(source))
            _lightChainUntilUnscaled = Time.unscaledTime + BudMultiEatSeconds;

        _autoAimLocked = true;
        _autoAimCastSource = source;
        _autoAimCastPoint = point;
        steerActive = false;
        Component lockSrc = source;
        Vector3 lockAt = point;
        System.Func<Vector3> at = () => lockSrc != null && lockSrc.gameObject.activeInHierarchy && TryGetAutoAimPoint(lockSrc, out Vector3 lp, out _) ? lp : lockAt;
        SpellEaterSuctionFx.LockOn(() => castActive ? currentBoxCenter : ResolveHandWorldPosition(), at);
        SpellEaterExtraMouths.AimBudAt(Mathf.Clamp(_eatsThisCast, 1, 3), at, BudMultiEatSeconds);
        return true;
    }

    /// <summary>口を出す瞬間の狙い（FireFromCharge から）。引き直して、見つかればそちらへ。見つからなければ押した時の向きのまま。</summary>
    Quaternion ApplyAutoAimAtFire(Quaternion rotation, Vector3 hand)
    {
        if (autoAim && TryFindAutoAimTarget(out Vector3 point, out Component source))
        {
            _autoAimLocked = true;
            _autoAimCastSource = source;
            _autoAimCastPoint = point;
            steerActive = false;   // 狙う物がある間は視点で口を動かさない（カメラは自由）
            // 「あれを食べに行く」の印（2026-11-19）: 口から物へ光の線が走り、物の上で輪がすぼまる
            Component lockSrc = source;
            Vector3 lockAt = point;
            SpellEaterSuctionFx.LockOn(
                () => castActive ? currentBoxCenter : ResolveHandWorldPosition(),
                () => lockSrc != null && lockSrc.gameObject.activeInHierarchy && TryGetAutoAimPoint(lockSrc, out Vector3 lp, out _) ? lp : lockAt);
            return AutoAimRotation(hand, point);
        }
        _autoAimLocked = false;
        _autoAimCastSource = null;
        return rotation;
    }

    /// <summary>
    /// 口が出ている間、狙った物の今の位置へ向きを追わせる。毎フレーム（LateUpdate・TickFollowAim）から呼んでよい（同じフレームは 1 回だけ回る）。
    /// 狙っているなら true（呼んだ側は自分の向きの更新をやめる）。狙っていない・OFF なら false で何もしない。
    /// </summary>
    bool TickAutoAimTrack()
    {
        if (!_autoAimLocked || !castActive)
            return false;
        if (_autoAimTrackFrame == Time.frameCount)
            return true;
        _autoAimTrackFrame = Time.frameCount;

        Vector3 hand = ResolveHandWorldPosition();
        // 物が消えたら、最後の位置を向いたまま
        if (_autoAimCastSource != null && _autoAimCastSource.gameObject.activeInHierarchy
            && TryGetAutoAimPoint(_autoAimCastSource, out Vector3 p, out _))
            _autoAimCastPoint = p;

        Quaternion target = AutoAimRotation(hand, _autoAimCastPoint);
        float step = Mathf.Max(0f, autoAimTrackDegreesPerSecond) * Time.unscaledDeltaTime;   // 口の動きは実時間
        castRotation = Quaternion.RotateTowards(castRotation, target, step);
        castOriginWorld = hand + castRotation * Vector3.forward * handForwardOffset;

        // 口が吸い込んでいる風（2026-11-19）: 狙った物の方から口へ、細い筋が渦を巻いて流れ込む
        float reach = Mathf.Clamp((_autoAimCastPoint - currentBoxCenter).magnitude, 1.2f, AutoAimSuctionRadius);
        SpellEaterSuctionFx.Ambient(() => currentBoxCenter, castRotation * Vector3.forward, reach, Time.unscaledDeltaTime, ref _autoAimWindAccum);
        return true;
    }

    float _autoAimWindAccum;
}
