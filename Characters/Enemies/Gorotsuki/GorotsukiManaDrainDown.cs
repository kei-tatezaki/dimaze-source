using UnityEngine;

/// <summary>
/// 突進の魔力（魔法陣・突進の体）を吸い尽くされたら、仰向けにひっくり返ってダウンする（2026-11-10）。
///
/// 本人「魔法陣を吸ったら、その敵の魔力を吸い尽くすってのはどう？」
///     「吸い尽くしたら一定時間ダウンするとかでいいんじゃない？ごろつきなら仰向けになってダメージが通りやすくなるとか」
///
/// 流れ（問い → 答え → ご褒美）
///   魔法陣が出る（問い）→ スペルイーターで食う（答え）→ 魔力が空になって仰向けにダウン、ダメージ 2 倍（ご褒美）
///   → 起き上がっても、魔力が戻るまで突進（魔法）は使えない。噛みつき・叩きつけで来る
///
/// ダウンそのもの（被ダメージ倍率・ヒットストップ・移動の停止）は <see cref="EnemyDownStateController"/> に任せ、
/// ここは「ひっくり返る見た目」と「魔力の封印」だけを受け持つ。
///
/// 本人（12:29）「今丸まってダウンするけど、それだとさらに固くなるんじゃないか？だからまるまるのはなくして欲しい。死んだら固まって灰になる様にしよう」
///   → ゴロツキのダウンは<b>どれも</b>（ダウンのゲージで倒れたときも）丸まるクリップをやめて仰向けにする（UseProceduralDown）。
///   → 死んだら死亡モーション（丸まる）を流さず、その場の姿で固まって灰になる（EnemyCombatVitality.FreezeAndAshOnDeath）。
/// 本人（12:48）「なんで突進の時回転してるの？勝手に回転させないで」「吸われる演出をちゃんと作ろう」→「しぼむ＋もがく」
///   → 突進は丸まって回らず、そのままの姿で（EnemyTelegraphedSpinCharge.UseUprightPose）。
///   → 吸われる演出: 魔力が体から光の粒になって口へ流れ込む（drainSeconds）。その間、体は震えながらしぼむ。
///     最後の一滴が抜けたところで弾かれて仰向けに。魔力が戻るまで体はくすんだまま、戻るときに光が走る。
/// ひっくり返すのは骨の親（Armature）だけ。本体を回すとナビと向きが狂う（回転叩きつけと同じやり方）。
/// 仰向けの間も Animator は待機を流すので、足が上でもぞもぞ動いて見える。
/// </summary>
[DisallowMultipleComponent]
public sealed class GorotsukiManaDrainDown : MonoBehaviour, IDamageAmountModifier
{
    [Header("固さ（2026-11-11 本人「じゃあその分通常を固くするか」）")]
    [Tooltip("魔力がある間（普段）に受けるダメージの倍率。吸われて魔力が切れている間（magicLockSeconds）は 1、目を回している間はダウンの 2 倍。殻の倍率（GorotsukiShellPlates）とは掛け算。")]
    [SerializeField, Range(0.1f, 1f)] float normalDamageMultiplier = 0.5f;
    [Header("効いていない手応え（2026-11-11 本人「全く入ってない時の UI はないよね」→ おすすめ: 弾かれる＋灰色の数字＋魔力が脈打つ）")]
    [Tooltip("固い間に剣が当たると、白い火花・軽い「カキン」・剣が跳ね返る（主人公がのけぞって少し押し戻される）・甲羅の縁が光る。")]
    [SerializeField] bool resistFeedback = false;   // 2026-11-11 本人「火花もいらない。ダメージUIだけでいいよ」→ 既定 OFF（灰色の数字だけ残す）
    [SerializeField, Min(0f)] float resistPushBackSpeed = 2.4f;
    [SerializeField, Range(0f, 1f)] float resistBodyRecoil = 0.6f;
    [SerializeField, Range(0f, 1f)] float resistClankVolume = 0.55f;
    [Tooltip("効かない一撃が、この秒数の間にこの回数続いたら、体の魔力が青緑に脈打つ（剣ではなく魔力を吸え、の合図）。\n"
        + "2026-11-11 本人「なんで殴った時謎の粒が出てるの？」→ 合図として読めなかったので既定は OFF。魔法陣が出たときの「Drain it!」の案内に任せる。")]
    [SerializeField] bool manaHint = false;
    [SerializeField, Min(1)] int hintHits = 3;
    [SerializeField, Min(0.2f)] float hintWindowSeconds = 2f;
    [SerializeField, Min(0f)] float hintCooldownSeconds = 3f;

    [Tooltip("魔力を吸い尽くされたとき、目を回してふらふらしている秒数。明けたら魔力の要らない攻撃（噛みつき・叩きつけ）で来る。")]
    [SerializeField, Min(0.5f)] float downSeconds = 2f;   // 2026-11-11 本人「少しダウンしてから普通に魔力がない攻撃をする様にしよう」→ 3.5 から短く
    [Tooltip("ON: ダウンのゲージで倒れたときは仰向けにひっくり返る（前の動き）。OFF: どのダウンも立ったまま目を回す（2026-11-12 本人「ダウンは基本？でくるくる。逆さまになったり縮む必要はない」）")]
    [SerializeField] bool bellyUpOnDown = false;
    [Tooltip("ダウンのゲージで倒れたとき（普通のダウン）に仰向けでいる秒数。")]
    [SerializeField, Min(0.5f)] float normalDownSeconds = 3f;
    [Tooltip("吸い尽くされてから魔力が戻る（突進できる）までの秒数。ダウンの時間を含む。")]
    [SerializeField, Min(0f)] float magicLockSeconds = 8f;
    [Tooltip("ひっくり返る速さ（秒）。")]
    [SerializeField, Min(0.05f)] float flipSeconds = 0.38f;
    [Tooltip("起き上がる速さ（秒）。")]
    [SerializeField, Min(0.05f)] float unflipSeconds = 0.35f;
    [Tooltip("ひっくり返るときの跳ね（m）。")]
    [SerializeField, Min(0f)] float flipHop = 0.45f;
    [Tooltip("仰向けの間、左右に揺れる角度（度）。もがいている感じ。")]
    [SerializeField, Min(0f)] float rockDegrees = 10f;
    [SerializeField, Min(0f)] float rockHz = 2.6f;
    [SerializeField] string visualName = "Armature";
    [SerializeField] AudioClip flipClip;
    [SerializeField, Range(0f, 1f)] float flipVolume = 0.8f;

    [Header("吸い尽くされた後: 目を回す（2026-11-11 本人「すっただけで上向くのはおかしくないか？」→ 案 3「目を回してふらふら立つ」）")]
    [Tooltip("ふらふらと円を描いて揺れる傾き（度）。")]
    [SerializeField, Min(0f)] float dizzyTiltDegrees = 11f;
    [SerializeField, Min(0.1f)] float dizzyHz = 1.1f;
    [Tooltip("頭の上を回る星の数・回る速さ（回/秒）・輪の半径（m）。")]
    [SerializeField, Range(1, 6)] int dizzyStarCount = 3;
    [SerializeField, Min(0.1f)] float dizzyStarSpin = 1.4f;
    [SerializeField, Min(0.05f)] float dizzyStarRadius = 0.38f;
    [SerializeField] Color dizzyStarColor = new Color(1f, 0.88f, 0.35f, 1f);

    [Header("吸われる演出（しぼむ＋もがく）")]
    [Tooltip("魔力が体から抜けていく秒数。この間は震えながらしぼみ、終わったら仰向けに弾かれる。")]
    [SerializeField, Min(0.1f)] float drainSeconds = 0.9f;
    [Tooltip("魔力の粒が体を出て、魔法陣の位置を通って口へ入るまでの秒数（実時間）。2026-11-10 本人「魔方陣の後ろに魔力が吸い付いてく感じね」")]
    [SerializeField, Range(0.15f, 1.5f)] float trailFlySeconds = 0.4f;
    [Tooltip("魔力の粒が出る、体の真ん中からの広がり（m）")]
    [SerializeField, Range(0.05f, 1.5f)] float trailRadius = 0.45f;
    [Tooltip("止めが解けてから魔力が流れ始めるまで（秒）。魔法陣の粒が先に口へ向かい、その後ろを追いかけるように少し遅らせる")]
    [SerializeField, Range(0f, 0.6f)] float trailDelaySeconds = 0.15f;
    [Tooltip("しぼみきった大きさ（元の何倍）。")]
    [SerializeField, Range(0.5f, 1f)] float shrinkTo = 1f;   // 2026-11-12 本人「縮むのはいらない。縮んだまま動き始めたりする」→ 0.8 から 1（縮まない）
    [Tooltip("震えの大きさ（骨の親の単位）。")]
    [SerializeField, Min(0f)] float trembleAmount = 0.035f;
    [SerializeField, Min(1f)] float trembleHz = 28f;
    [Tooltip("抜けていく魔力の粒の色。")]
    [SerializeField] Color manaColor = new Color(0.45f, 1f, 0.9f, 1f);
    [Tooltip("魔力が空の間の体の明るさ（1 = そのまま）。")]
    [SerializeField, Range(0.2f, 1f)] float drainedBrightness = 0.5f;
    [Tooltip("魔力が戻る前の何秒で、明るさを戻し始めるか。")]
    [SerializeField, Min(0.1f)] float recoverFadeSeconds = 1.5f;
    [SerializeField] string drainSfxResource = "Mana/SFX_Mana_Absorb";
    [Header("ヒットストップ")]
    [Tooltip("スペルイーターが魔法陣に食いついた瞬間に止める秒数（実時間）。吸い始めるのは止めが解けてから。")]
    [SerializeField, Min(0f)] float catchFreezeSeconds = 0.3f;
    [Tooltip("食いついた瞬間に画面ごと止める秒数（実時間）。その瞬間の絵を貼って見せる。")]
    [SerializeField, Min(0f)] float freezeFrameSeconds = 0.26f;   // 14:48 本人「なんか早すぎるよ」→ 0.13 から倍に
    [Tooltip("魔力が抜けきって仰向けに弾かれる瞬間のカメラの揺れ（m）。止めはしない。")]
    [SerializeField, Min(0f)] float popCameraKick = 0.12f;
    [SerializeField, Range(0f, 1f)] float drainSfxVolume = 0.9f;

    EnemyTelegraphedSpinCharge _charge;
    EnemyDownStateController _down;
    Health _health;
    GorotsukiCombatAI _aiSleep;   // 眠っている間は軸の高さを測らない（伏せた姿で測ってしまう・2026-11-13 見回り）
    Transform _visual;
    Quaternion _baseRot;
    Vector3 _basePos;
    Vector3 _centerLocal;
    float _flipK;          // 0 = 普通、1 = 仰向け
    float _downStart = -99f;
    bool _active;
    Vector3 _baseScale = Vector3.one;
    float _drainStart = -99f, _drainEnd = -99f, _popStart = -99f;
    float _lockEnd = -99f;
    bool _dulled;
    SkinnedMeshRenderer _smr;
    MaterialPropertyBlock _mpb;
    Color _matBaseColor = Color.white;
    float _matRim = 1f;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int RimId = Shader.PropertyToID("_RimIntensity");
    static PlayerDrainHoleSkill s_hole;
    static float s_normalTimeScale = 1f;   // 止めていないときの速さ（この部屋の速さ 1.25 など）。止めの後に戻す先
    static AudioClip s_drainClip;

    public bool IsBellyUp => _active;
    /// <summary>吸い尽くされて目を回している最中。</summary>
    public bool IsDizzy => _dizzyNow;
    bool _dizzyDown;    // 今のダウンは吸い尽くされたもの（仰向けにせず目を回す）
    bool _dizzyNow;
    float _dizzyStart;
    Transform _stars;
    static Material s_starMat;

    void Awake()
    {
        _aiSleep = GetComponentInParent<GorotsukiCombatAI>();
        _charge = this.GetComponentOrNull<EnemyTelegraphedSpinCharge>() ?? GetComponentInChildren<EnemyTelegraphedSpinCharge>(true);
        _down = GetComponent<EnemyDownStateController>();
        _health = GetComponent<Health>();
        if (_down != null)
        {
            _down.UseProceduralDown(normalDownSeconds);
            // 2026-11-18 本人「ごろつきだと殻が割れるとクリティカル」: ごろつきはダウンしただけでは会心にしない（会心は殻が割れた後 = GorotsukiShellPlates）
            _down.CriticalWhileDowned = false;
        }
        var vit = GetComponent<EnemyCombatVitality>();
        if (vit != null)
            vit.FreezeAndAshOnDeath = true;
        if (_charge != null)
            _charge.UseUprightPose();
        // 実行中に足される部品なので、体力側のダメージ倍率の一覧を取り直す
        if (_health != null)
            _health.ReresolveDamageGuards();
        _smr = GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (_smr != null && _smr.sharedMaterial != null)
        {
            if (_smr.sharedMaterial.HasProperty(BaseColorId)) _matBaseColor = _smr.sharedMaterial.GetColor(BaseColorId);
            if (_smr.sharedMaterial.HasProperty(RimId)) _matRim = _smr.sharedMaterial.GetFloat(RimId);
        }
        _visual = !string.IsNullOrEmpty(visualName) ? transform.Find(visualName) : null;
        if (_visual != null)
        {
            _baseRot = _visual.localRotation;
            _basePos = _visual.localPosition;
            _baseScale = _visual.localScale;
            SkinnedMeshRenderer smr = GetComponentInChildren<SkinnedMeshRenderer>(true);
            Vector3 centerWorld = smr != null ? smr.bounds.center : transform.position + Vector3.up * 0.5f;
            _centerLocal = _visual.parent.InverseTransformPoint(centerWorld);
            _centerLocal.x = 0f;
            _centerLocal.z = 0f;
        }
    }

    void OnEnable()
    {
        if (_charge != null) { _charge.ManaDrained += OnDrained; _charge.WallCrashed += OnWallCrashed; }
    }

    // ── 壁に激突・落下攻撃でも目を回す（2026-11-12 本人「壁に激突した時も？でくるくる」「上からの落下攻撃でもくるくる」）──
    float _extraDizzyUntil = -99f;
    void OnWallCrashed(EnemyTelegraphedSpinCharge c, float seconds) => PlayDizzy(seconds);

    /// <summary>この秒数だけ目を回す見た目（頭の上の星・ふらふら）。止める（よろけ）のは呼ぶ側。</summary>
    public void PlayDizzy(float seconds)
    {
        if (_health != null && _health.IsDead) return;
        _extraDizzyUntil = Mathf.Max(_extraDizzyUntil, Time.time + Mathf.Max(0.2f, seconds));
    }

    void OnDisable()
    {
        if (_charge != null) { _charge.ManaDrained -= OnDrained; _charge.WallCrashed -= OnWallCrashed; }
        if (SpellEaterTug.Active && SpellEaterTug.Enemy == transform) SpellEaterTug.Stop();
        _extraDizzyUntil = -99f;
        _active = false;
        _flipK = 0f;
        _drainEnd = -99f;
        _dizzyDown = false;
        _dizzyNow = false;
        _dizzyTilt = 0f;
        TickStars(false);
        Apply(0f, 0f, 1f, Vector3.zero);
        SetDull(0f, 0f);
    }

    void OnDrained(EnemyTelegraphedSpinCharge c)
    {
        if (_health != null && _health.IsDead)
            return;
        c.MagicLockedUntil = Time.time + magicLockSeconds;
        _lockEnd = c.MagicLockedUntil;
        _dizzyDown = true;
        _drainStart = Time.time;
        _drainEnd = Time.time + drainSeconds;
        // ダウンは食いつかれた瞬間から（その場で止まる）。仰向けになるのは抜けきってから。
        // ダウン側の止め・演出は出さない（下の「食いついた瞬間の止め」と二重にしない）
        // 2026-11-18 本人「ごろつきの魔力を吸うと全部クリティカルになるから直して」→ 目を回している間はダメージ 2 倍（会心）にしない。
        // 魔力が無い間は固さが外れて等倍で通る（普段は 0.5 倍）。2 倍になるのは、ダウンのゲージで倒した時だけ。
        // ここで止めるのは「魔力切れ」の目回し（IsManaDepleted）。ダウンの報酬ではない。
        if (_down != null)
            _down.BeginScriptedDown(drainSeconds + downSeconds, presentation: false, damageBonus: false);
        // 本人（13:22）「吸う前にスペルイーターが当たった瞬間にヒットストップを入れるんだよ」
        // → 食いついた瞬間に世界を止める（実時間 catchFreezeSeconds）。敵は震え、カメラは食いついた所へ突っ込む。
        //   吸う（粒が流れ出す・音・しぼむ）のは止めが解けてから。しぼむのはゲームの時間で進むので、止めの間はほぼ進まない
        Vector3 center = BodyCenterWorld();
        // 世界を止めるのはスペルイーター側（PlayerDrainHoleSkill の吸えた瞬間の止め。魔法陣の強さは Player.prefab の
        // AbsorbFeelSettings.circle.hitStopSeconds = 0.16 秒）。ここでも止めると、同じ瞬間に 2 つの仕組みが timeScale を取り合い、
        // 先に終わった方が速さを戻して止めが 2 コマで切れた（実測）。ここは敵の震え・カメラの突っ込み・吸い始めの遅らせだけ
        HitImpactPresentation.Play(HitImpactPresentation.Weight.Down, transform, center);
        // 本人（14:27）「吸った瞬間止めてなくない？？」: 世界の止めだけでは、実時間で動くスペルイーター・粒・主人公が動き続けて
        // 止まって見えない。食いついた瞬間の画面を写して貼り、画面ごと止める
        if (freezeFrameSeconds > 0f)
            FreezeFrameOverlay.Play(freezeFrameSeconds);
        EnemyHitFreeze.Play(transform, catchFreezeSeconds + 0.05f, 0.07f);
        // 吸い終わるまでスペルイーター（掃除機から出ている渦）を噛みつかせたままにする。閉じきる瞬間が吸い終わり（仰向けに弾かれる瞬間）
        SpellEaterVisual.Latch(catchFreezeSeconds, drainSeconds);
        StartCoroutine(CoDrainAfterFreeze(center));
        Debug.Log($"[DrainDown] {name}: 魔力を吸い尽くされた → 仰向けダウン {downSeconds:0.#} 秒・突進の封印 {magicLockSeconds:0.#} 秒", this);
    }

    void LateUpdate()
    {
        if (Time.timeScale >= 0.9f && !CombatHitStop.IsActive)
            s_normalTimeScale = Time.timeScale;
        if (_visual == null)
            return;
        if (_health != null && _health.IsDead)
        {
            if (SpellEaterTug.Active && SpellEaterTug.Enemy == transform) SpellEaterTug.Stop();   // 吸っている最中に死んだ: 綱引きを終える（ずっと続いていた・2026-11-13 見回り）
            TickStars(false);   // 星は消す
            return;   // 死んだらその場の姿のまま固まる（灰になるまで動かさない）
        }
        TickTug();
        bool downed = _down != null && _down.IsDowned;
        if (downed && !_active)
            _downStart = Time.time;
        // 軸の高さは、ふだんの姿（突進の溜めで丸まっていない・倒れていない）のときに測っておく。
        // 吸われるのは突進の溜めの最中なので、その瞬間に測ると丸まった小さい体で測ってしまい、仰向けが 0.6m 浮いた
        if (_measured < 3 && !downed && !(_aiSleep != null && _aiSleep.IsSleeping) && _flipK <= 0f && Time.time >= _nextMeasure && (_charge == null || !_charge.IsBusy))
        {
            _nextMeasure = Time.time + 1.5f;
            MeasurePivot();
        }
        bool tugMine = SpellEaterTug.Active && SpellEaterTug.Enemy == transform;
        bool draining = downed && (tugMine ? SpellEaterTug.Pulling : Time.time < _drainEnd);
        bool wasDraining = _wasDraining;
        _wasDraining = draining;
        if (wasDraining && !draining && downed)
        {
            // 最後の一滴が抜けた: 弾かれて仰向けへ。
            // ここでは止めない（本人 14:17「なんか吸ってから止めてない？」）。止めるのはスペルイーターが食いついた瞬間だけ。
            // 弾かれた手応えはカメラの小さな揺れだけ
            _popStart = Time.time;
            if (popCameraKick > 0f && Camera.main != null)
                GameplayCameraShake.Kick(BodyCenterWorld() - Camera.main.transform.position, popCameraKick, 0.16f);
            if (flipClip != null && !_dizzyDown)
                GameSfx.PlayAtPoint(flipClip, transform.position + Vector3.up * 0.5f, flipVolume);
        }
        if (!downed) _dizzyDown = false;
        // 吸い尽くされたダウンは仰向けにせず、立ったまま目を回す。ダウンのゲージで倒れたときだけ仰向け
        _active = bellyUpOnDown && downed && !draining && !_dizzyDown;
        bool dizzy = (downed && !draining && (_dizzyDown || !bellyUpOnDown)) || (Time.time < _extraDizzyUntil && !_active && !draining);
        if (dizzy && !_dizzyNow && !_dizzyDown && downed)
            EnemyConfusedMark.Show(transform);   // 吸われた以外のダウン（殻が割れた・ダウンのゲージ）でも「？」
        if (dizzy && !_dizzyNow) _dizzyStart = Time.time;
        _dizzyNow = dizzy;
        TickStars(dizzy);

        UpdateDull();

        // 吸われている間: 震えながらしぼむ
        float shrink = 1f;
        Vector3 jitter = Vector3.zero;
        if (draining)
        {
            float u = tugMine ? Mathf.Clamp01(SpellEaterTug.Elapsed / Mathf.Max(0.01f, SpellEaterTug.Duration))
                : Mathf.Clamp01((Time.time - _drainStart) / Mathf.Max(0.01f, drainSeconds));
            shrink = Mathf.Lerp(1f, shrinkTo, 1f - (1f - u) * (1f - u));
            float a = trembleAmount * (0.4f + 0.6f * u);
            float t = Time.time * trembleHz;
            jitter = new Vector3(Mathf.Sin(t * 6.283f) * a, Mathf.Sin(t * 4.71f + 1.3f) * a * 0.5f, Mathf.Cos(t * 5.53f) * a);
        }
        else if (Time.time - _popStart < 0.3f)
        {
            // 弾かれた: しぼんだ体がふくらみ直す（少し行き過ぎて戻る）
            float u = Mathf.Clamp01((Time.time - _popStart) / 0.3f);
            shrink = Mathf.Lerp(shrinkTo, 1f, EaseOutBack(u));
        }

        float target = _active ? 1f : 0f;
        float speed = 1f / (_active ? flipSeconds : unflipSeconds);
        float prev = _flipK;
        _flipK = Mathf.MoveTowards(_flipK, target, speed * Time.deltaTime);
        bool scaling = draining || Time.time - _popStart < 0.3f || Mathf.Abs(_tugLean) > 0.01f || dizzy || _dizzyTilt > 0.01f;
        // 目を回す: 円を描いてふらふら揺れる（立ち上がりと終わりはなめらかに）
        float dizzyK = dizzy ? Mathf.Clamp01((Time.time - _dizzyStart) / 0.25f) : 0f;
        _dizzyTilt = Mathf.MoveTowards(_dizzyTilt, dizzyK * dizzyTiltDegrees, 60f * Time.deltaTime);
        _dizzyPhase += Time.deltaTime * dizzyHz * Mathf.PI * 2f;
        if (_flipK <= 0f && prev <= 0f && !scaling)
        {
            if (_scaleDirty) { _visual.localScale = _baseScale; _scaleDirty = false; }
            return;   // 何もしていない間は骨の親に触らない（回転叩きつけ・跳ね逃げが使う）
        }

        float k = _flipK * _flipK * (3f - 2f * _flipK);
        float rock = _active && _flipK >= 1f ? Mathf.Sin((Time.time - _downStart) * rockHz * Mathf.PI * 2f) * rockDegrees : 0f;
        // 跳ね: ひっくり返る途中・戻る途中だけ浮く
        float hop = Mathf.Sin(Mathf.Clamp01(_flipK) * Mathf.PI) * flipHop;
        // 仰向けになりきった最初のフレームで、体の一番下を測って床に着くように下げる（軸の推定のずれを、測った値で消す）
        if (_active && _flipK >= 1f && !_restMeasured)
        {
            _restMeasured = true;
            Apply(180f, 0f, 1f, Vector3.zero);
            float min = LowestPointAboveRoot();
            if (!float.IsNaN(min))
                _restOffsetLocal = -(min + 0.04f) / Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.y));
        }
        if (!_active && _flipK <= 0f)
            _restMeasured = false;
        Apply(180f * k + rock, hop + _restOffsetLocal * k, shrink, jitter);
    }

    System.Collections.IEnumerator CoDrainAfterFreeze(Vector3 center)
    {
        if (catchFreezeSeconds > 0f)
            yield return HitStopClock.Wait(catchFreezeSeconds);   // 画面ごと止める時計と揃える（コマ撮りでも同じ長さ）
        // 止めの間に進んだぶんを詰める（吸う時間を止めの後から数える）
        _drainStart = Time.time;
        _drainEnd = Time.time + drainSeconds;
        // 綱引きを始める（逃げようとして踏ん張る → 引き戻される、を吸い終わりまで）
        SpellEaterTug.Begin(transform, drainSeconds);
        // 魔力が光の粒になって口へ流れ込む
        PlayerDrainHoleSkill hole = ResolveHole();
        // 本人（15:18）「魔方陣の後ろに魔力が吸い付いてく感じね」: 先に吸われていく魔法陣の位置を通して流す（体→魔法陣→口が一本に見える）
        bool viaCircle = Time.unscaledTime - AbsorbDissolveFx.LastPointsTime < catchFreezeSeconds + 1f;
        if (hole != null && viaCircle)
            hole.PlayAbsorbTrail(BodyCenterWorld, trailRadius, AbsorbDissolveFx.LastPointsCenter, manaColor, trailDelaySeconds,
                Mathf.Max(0.2f, drainSeconds - trailDelaySeconds - trailFlySeconds * 0.6f), trailFlySeconds);   // 最後の粒が口に入る頃に吸い終わる
        else if (hole != null)
            hole.PlayAbsorbDissolve(BodyCenterWorld(), 0.9f, manaColor, 0f, drainSeconds * 0.85f);
        if (s_drainClip == null && !string.IsNullOrEmpty(drainSfxResource))
            s_drainClip = Resources.Load<AudioClip>(drainSfxResource);
        if (s_drainClip != null)
            GameSfx.PlayAtPoint(s_drainClip, center, drainSfxVolume);
    }

    bool _wasDraining;
    bool _scaleDirty;
    Vector3 _tugApplied;
    float _dizzyTilt, _dizzyPhase;
    float _tugLean;   // 引っ張られまいと反る角度（度、+ で主人公と逆へ）
    Vector3 _tugAway;
    UnityEngine.AI.NavMeshAgent _agent;

    /// <summary>
    /// 綱引き（2026-11-11）: 吸われている間、主人公から逃げようとぐいっと踏ん張り、引き戻される。最後は主人公側へ引っこ抜かれる。
    /// 体は NavMesh の上だけを動く（壁で止まる）。
    /// </summary>
    void TickTug()
    {
        if (!SpellEaterTug.Active || SpellEaterTug.Enemy != transform)
        {
            _tugApplied = Vector3.zero;
            _tugLean = Mathf.MoveTowards(_tugLean, 0f, 120f * Time.deltaTime);
            return;
        }
        SpellEaterTug.Tick(transform);
        // 吸い終わり（引っこ抜き）はスペルイーターの時計で決める。世界の時間が止まっていても、渦が閉じる瞬間に弾かれる
        if (!SpellEaterTug.Pulling) _drainEnd = Mathf.Min(_drainEnd, Time.time);
        if (!SpellEaterTug.Active) { _tugApplied = Vector3.zero; return; }
        Vector3 off = SpellEaterTug.OffsetAt(SpellEaterTug.Elapsed);
        Vector3 delta = off - _tugApplied;
        delta.y = 0f;
        if (delta.sqrMagnitude > 1e-8f)
        {
            if (_agent == null) _agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh) _agent.Move(delta);
            else transform.position += delta;
        }
        _tugApplied = off;
        _tugAway = SpellEaterTug.Away;
        float target = SpellEaterTug.Tension > 0f ? 18f * SpellEaterTug.Tension : 6f * SpellEaterTug.Tension;
        _tugLean = Mathf.MoveTowards(_tugLean, target, 260f * Time.deltaTime);
    }

    static float EaseOutBack(float u)
    {
        const float c1 = 1.9f, c3 = c1 + 1f;
        float x = u - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }

    Vector3 BodyCenterWorld()
    {
        if (_visual != null)
            return _visual.parent.TransformPoint(_centerLocal);
        return transform.position + Vector3.up * 0.6f;
    }

    static PlayerDrainHoleSkill ResolveHole()
    {
        if (s_hole == null || !s_hole.isActiveAndEnabled)
            s_hole = FindFirstObjectByType<PlayerDrainHoleSkill>();
        return s_hole;
    }

    /// <summary>魔力が空の間は体をくすませ、戻る前の recoverFadeSeconds で明るさを戻す。戻りきった瞬間に縁の光が一度走る。</summary>
    void UpdateDull()
    {
        float now = Time.time;
        if (now < _lockEnd)
        {
            float into = Mathf.Clamp01((now - _drainStart) / Mathf.Max(0.01f, drainSeconds));   // 吸われるにつれてくすむ
            float back = Mathf.Clamp01((_lockEnd - now) / recoverFadeSeconds);                 // 戻る前に明るさが戻る
            float dull = into * back;
            SetDull(dull, 0f);
            _dulled = true;
        }
        else if (_dulled)
        {
            float since = now - _lockEnd;
            if (since < 0.35f)
                SetDull(0f, Mathf.Sin(since / 0.35f * Mathf.PI));   // 魔力が戻った光
            else
            {
                SetDull(0f, 0f);
                _dulled = false;
            }
        }
        else if (_resistFlash > 0.001f || _hintFlash > 0.001f)
        {
            // 弾いた（縁が白く光る）・魔力の合図（縁が強く光る）
            SetDull(0f, Mathf.Max(_resistFlash * 0.35f, _hintFlash));
            _flashDirty = true;
        }
        else if (_flashDirty)
        {
            SetDull(0f, 0f);
            _flashDirty = false;
        }
        _resistFlash = Mathf.MoveTowards(_resistFlash, 0f, Time.deltaTime / 0.15f);
        _hintFlash = Mathf.MoveTowards(_hintFlash, 0f, Time.deltaTime / 0.28f);
    }

    void SetDull(float dull01, float flash01)
    {
        if (_smr == null)
            return;
        if (_mpb == null) _mpb = new MaterialPropertyBlock();
        _smr.GetPropertyBlock(_mpb);
        float b = Mathf.Lerp(1f, drainedBrightness, dull01);
        Color c = _matBaseColor * b; c.a = _matBaseColor.a;
        _mpb.SetColor(BaseColorId, c);
        _mpb.SetFloat(RimId, Mathf.Lerp(_matRim, 0.05f, dull01) + flash01 * 4f);
        _smr.SetPropertyBlock(_mpb);
    }

    bool _restMeasured;
    float _restOffsetLocal;

    float LowestPointAboveRoot()
    {
        SkinnedMeshRenderer smr = GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (smr == null) return float.NaN;
        if (_bake == null) _bake = new Mesh();
        smr.BakeMesh(_bake, true);
        var verts = _bake.vertices;
        if (verts.Length == 0) return float.NaN;
        Matrix4x4 m = smr.transform.localToWorldMatrix;
        float minY = float.MaxValue;
        for (int i = 0; i < verts.Length; i += 2)
        {
            float y = m.MultiplyPoint3x4(verts[i]).y;
            if (y < minY) minY = y;
        }
        // 呼ぶ側で Apply(180, 0)（跳ね・下げなし）にしてから測っている
        return minY - transform.position.y;
    }

    Mesh _bake;
    float _nextMeasure;
    int _measured;          // 3 回測ったら止める（重いので）。一番高い姿の真ん中を使う
    float _bestHeight = -1f;

    /// <summary>
    /// 回す軸の高さを、今の体の本当の高さ（メッシュを焼いて測る）の真ん中にする。
    /// SkinnedMeshRenderer.bounds は余白込みで大きく、それで決めると仰向けの体が床に 0.4m 沈んだ（2026-11-10 測定）。
    /// とげの分だけ少し下げて、甲羅の背中が床に着くようにする。
    /// </summary>
    void MeasurePivot()
    {
        SkinnedMeshRenderer smr = GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (smr == null || _visual == null)
            return;
        if (_bake == null) _bake = new Mesh();
        smr.BakeMesh(_bake, true);
        var verts = _bake.vertices;
        if (verts.Length == 0)
            return;
        float minY = float.MaxValue, maxY = float.MinValue;
        Matrix4x4 m = smr.transform.localToWorldMatrix;
        for (int i = 0; i < verts.Length; i += 3)
        {
            float y = m.MultiplyPoint3x4(verts[i]).y;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        _measured++;
        float h = maxY - minY;
        if (h <= _bestHeight)
            return;
        _bestHeight = h;
        float centerWorldY = (minY + maxY) * 0.5f - 0.06f;
        Vector3 local = _visual.parent.InverseTransformPoint(new Vector3(transform.position.x, centerWorldY, transform.position.z));
        _centerLocal = new Vector3(0f, local.y, 0f);
    }

    void OnDestroy()
    {
        if (_stars != null) Destroy(_stars.gameObject);
        if (_bake != null) Destroy(_bake);
    }

    /// <summary>魔力切れ（吸い尽くされて魔力が戻るまで）。ダウンとは別の状態: 固さが外れ、魔法（突進）が使えない。会心にはならない。</summary>
    public bool IsManaDepleted => Time.time < _lockEnd;

    /// <summary>
    /// 魔力がある間は固い。吸われて魔力が切れている間・ダウン中は普通に通す（魔力を吸った目回しは会心にならない）。
    /// 会心の一撃（殻が割れた後など）は固さを無視して通す（2026-11-18）。灰色の「弾かれた」数字も出さない。
    /// </summary>
    public float ModifyIncomingDamage(float amount, in DamageHitContext context)
    {
        if (amount <= 0f || context.IsDamageOverTime) return amount;
        if (context.IsCritical) return amount;
        bool downed = _down != null && _down.IsDowned;
        bool drained = Time.time < _lockEnd;
        if (downed || drained) return amount;
        if (IsFromPlayer(context))
        {
            DamageResistMark.Mark(_health);   // ダメージ数字を灰色・小さく・沈ませる
            if (resistFeedback && !context.IsSkillDamage)
                OnResistedHit(context);
        }
        return amount * normalDamageMultiplier;
    }

    static bool IsFromPlayer(in DamageHitContext context)
    {
        Transform src = context.DamageSource;
        if (src == null) return false;
        return src.CompareTag("Player") || src.root.CompareTag("Player");
    }

    float _nextResistFx, _resistFlash, _hintFlash, _nextHint;
    readonly System.Collections.Generic.Queue<float> _resistTimes = new System.Collections.Generic.Queue<float>();
    bool _flashDirty;
    static Material s_sparkMat, s_dotMat;
    static AudioClip s_clank;
    static bool s_resolvedShellRefs;

    /// <summary>固い間に剣が当たった: 弾かれる。続いたら魔力が脈打つ。</summary>
    void OnResistedHit(in DamageHitContext context)
    {
        float now = Time.time;
        _resistTimes.Enqueue(now);
        while (_resistTimes.Count > 0 && now - _resistTimes.Peek() > hintWindowSeconds) _resistTimes.Dequeue();
        if (manaHint && _resistTimes.Count >= hintHits && now >= _nextHint)
        {
            _nextHint = now + hintCooldownSeconds;
            _resistTimes.Clear();
            StartCoroutine(CoManaHint());
        }

        if (now < _nextResistFx) return;
        _nextResistFx = now + 0.1f;
        ResolveShellRefs();
        Vector3 pos = context.WorldHitPoint ?? BodyCenterWorld();
        Transform player = context.DamageSource != null ? context.DamageSource.root : null;
        Vector3 toPlayer = player != null ? player.position - transform.position : -transform.forward;
        toPlayer.y = 0f;
        toPlayer = toPlayer.sqrMagnitude > 1e-4f ? toPlayer.normalized : -transform.forward;

        // 白い火花（殻の弾きと同じ材質・色は白っぽく）
        if (s_sparkMat != null)
            HeavyImpactFx.Sparks(pos, (toPlayer + Vector3.up * 0.4f).normalized, s_sparkMat, 14, new Color(3.2f, 3.2f, 3.6f, 1f));
        // 軽い「カキン」（殻の弾きの音を高く小さく）
        PlayClip(s_clank, pos, resistClankVolume, Random.Range(1.25f, 1.4f));
        // 剣が跳ね返る: 上半身がのけぞり、少し押し戻される
        if (player != null)
        {
            var body = player.GetComponentInChildren<PlayerProceduralBodyMotion>();
            if (body != null && resistBodyRecoil > 0f) body.ApplyHitRecoil(toPlayer, resistBodyRecoil);
            var pc = player.GetComponent<SimplePlayerController>();
            if (pc != null && resistPushBackSpeed > 0f) pc.ApplySwordHitRecoil(toPlayer, resistPushBackSpeed);
        }
        // 甲羅の縁が一瞬白く光る
        _resistFlash = 1f;
    }

    /// <summary>剣ではなく魔力を吸え、の合図: 体の魔力が青緑に 2 回脈打ち、粒が立ちのぼる。</summary>
    System.Collections.IEnumerator CoManaHint()
    {
        for (int k = 0; k < 2; k++)
        {
            _hintFlash = 1f;
            ManaPuff(BodyCenterWorld());
            yield return new WaitForSeconds(0.32f);
        }
    }

    void ManaPuff(Vector3 center)
    {
        var go = new GameObject("ManaHintPuff");
        go.transform.position = center;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.17f);
        main.startColor = new Color(manaColor.r, manaColor.g, manaColor.b, 1f);
        main.gravityModifier = -0.25f;   // ふわっと立ちのぼる
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 64;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.55f;
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = DotMaterial();
        ps.Play();
        ps.Emit(30);
        Destroy(go, 1.4f);
    }

    static Material DotMaterial()
    {
        if (s_dotMat != null) return s_dotMat;
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        var m = new Material(sh) { name = "ManaHintDot (runtime)", hideFlags = HideFlags.DontSave };
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3100;
        const int N = 32;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
            px[y * N + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Exp(-(dx * dx + dy * dy) * 6f) * 1.1f));
        }
        tex.SetPixels(px); tex.Apply();
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", new Color(2.4f, 2.4f, 2.4f, 1f));
        s_dotMat = m;
        return m;
    }

    void ResolveShellRefs()
    {
        if (s_resolvedShellRefs) return;
        var guard = GetComponent<GorotsukiShellGuard>();
        if (guard == null) return;
        s_resolvedShellRefs = true;
        var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        s_sparkMat = typeof(GorotsukiShellGuard).GetField("sparkMaterial", bf)?.GetValue(guard) as Material;
        s_clank = typeof(GorotsukiShellGuard).GetField("deflectClip", bf)?.GetValue(guard) as AudioClip;
    }

    static void PlayClip(AudioClip clip, Vector3 at, float volume, float pitch)
    {
        if (clip == null || volume <= 0f) return;
        var go = new GameObject("ResistSfx");
        go.transform.position = at;
        var src = go.AddComponent<AudioSource>();
        src.clip = clip; src.volume = volume; src.pitch = pitch;
        src.spatialBlend = 1f; src.minDistance = 3f; src.maxDistance = 30f;
        src.Play();
        Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 0.1f);
    }

    /// <summary>頭の上を回る星（目を回している間だけ）。絵はコードで描いた星を、加算で光らせる。</summary>
    void TickStars(bool on)
    {
        if (!on)
        {
            if (_stars != null) { Destroy(_stars.gameObject); _stars = null; }
            return;
        }
        if (_stars == null)
        {
            _stars = new GameObject("DizzyStars").transform;
            Material m = StarMaterial(dizzyStarColor);
            for (int i = 0; i < dizzyStarCount; i++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = "Star" + i;
                Destroy(q.GetComponent<Collider>());
                var r = q.GetComponent<MeshRenderer>();
                r.sharedMaterial = m;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                q.transform.SetParent(_stars, false);
                q.transform.localScale = Vector3.one * 0.24f;
            }
        }
        float headY = _bestHeight > 0f ? _bestHeight : 1.1f;
        float k = Mathf.Clamp01((Time.time - _dizzyStart) / 0.2f);
        // 頭のすぐ上（測った背の高さの 8 割 ＋ 少し）。最初は背の高さ＋0.25m にしていて、体力バーの近くまで浮いていた
        _stars.position = transform.position + Vector3.up * (headY * 0.8f + 0.12f + 0.04f * Mathf.Sin(Time.time * 5f));
        Camera cam = Camera.main;
        float spin = Time.time * dizzyStarSpin * Mathf.PI * 2f;
        int n = _stars.childCount;
        for (int i = 0; i < n; i++)
        {
            Transform c = _stars.GetChild(i);
            float a = spin + i * Mathf.PI * 2f / n;
            c.localPosition = new Vector3(Mathf.Cos(a) * dizzyStarRadius, 0.05f * Mathf.Sin(a * 2f), Mathf.Sin(a) * dizzyStarRadius);
            c.localScale = Vector3.one * 0.34f * k * (0.85f + 0.15f * Mathf.Sin(Time.time * 9f + i));
            if (cam != null) c.rotation = Quaternion.LookRotation(c.position - cam.transform.position, cam.transform.up) * Quaternion.Euler(0f, 0f, Time.time * 200f + i * 40f);
        }
    }

    static Material StarMaterial(Color color)
    {
        if (s_starMat != null) return s_starMat;
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var m = new Material(sh) { name = "DizzyStar (runtime)", hideFlags = HideFlags.DontSave };
        if (m.HasProperty("_Surface"))
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 2f);   // 加算
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        }
        m.renderQueue = 3100;
        var tex = StarTexture();
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        m.mainTexture = tex;
        Color c = color * 3.2f; c.a = 1f;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        m.color = c;
        s_starMat = m;
        return m;
    }

    /// <summary>5 つの角の星（縁がやわらかく光る）。</summary>
    static Texture2D StarTexture()
    {
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "DizzyStar", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx) + Mathf.PI * 0.5f;
                // 星の外形: 角度で半径が 0.42〜0.95 を行き来する
                float f = Mathf.Abs(Mathf.Repeat(ang / (Mathf.PI * 2f) * 5f, 1f) - 0.5f) * 2f;   // 0 = 角の先、1 = 谷
                float edge = Mathf.Lerp(0.95f, 0.42f, f);
                float a = Mathf.Clamp01((edge - r) / 0.08f);
                float glow = Mathf.Clamp01(1f - r) * 0.35f;
                px[y * N + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a + glow));
            }
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }

    void Apply(float rollDeg, float hop, float scale, Vector3 jitter)
    {
        if (_visual == null)
            return;
        Quaternion q = Quaternion.AngleAxis(rollDeg, Vector3.forward);
        // 綱引き: 主人公と逆へ反る（体の真ん中を軸に）。ワールドの軸を骨の親の親の向きへ直す
        if (Mathf.Abs(_tugLean) > 0.01f && _tugAway.sqrMagnitude > 0.5f && _visual.parent != null)
        {
            Vector3 axisW = Vector3.Cross(Vector3.up, _tugAway);
            Vector3 axisL = _visual.parent.InverseTransformDirection(axisW);
            q = Quaternion.AngleAxis(_tugLean, axisL) * q;
        }
        // 目を回す: 傾く向きがぐるぐる回る（ふらふら）
        if (_dizzyTilt > 0.01f && _visual.parent != null)
        {
            Vector3 axisW = new Vector3(Mathf.Cos(_dizzyPhase), 0f, Mathf.Sin(_dizzyPhase));
            Vector3 axisL = _visual.parent.InverseTransformDirection(axisW);
            float wob = _dizzyTilt * (0.85f + 0.15f * Mathf.Sin(_dizzyPhase * 2.3f));
            q = Quaternion.AngleAxis(wob, axisL) * q;
        }
        _visual.localRotation = q * _baseRot;
        // 体の真ん中（_centerLocal）を軸に回す・縮める: p' = C + s·q(p − C)。骨の親は元から少し前・上にずれている（0, 0.27, 0.5）ので、それごと回す
        _visual.localPosition = _centerLocal + q * (_basePos - _centerLocal) * scale + Vector3.up * hop + jitter;
        _visual.localScale = _baseScale * scale;
        _scaleDirty = Mathf.Abs(scale - 1f) > 1e-4f;
    }
}
