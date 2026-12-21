using UnityEngine;

/// <summary>
/// 杖を装備している間だけ呪文モジュールを生やし、攻撃ボタンで撃たせる。
/// 敵側の <see cref="StaffSpellEquipper"/> のプレイヤー版にあたる。
///
/// 責務の切り分け:
///   - 入力・攻撃クールダウン・スタミナ ………………………………………… <see cref="SimpleSwordAttack"/>
///   - 溜め時間・照準・弾道・予兆・何を撃つか ………………………………… <see cref="PlayerStaffSpell"/>（杖が持ち込む）
///   - その2つの橋渡しと、ダメージ・貫通の解決 ……………………………… このクラス
///   - 唱えの絵（上半身レイヤー）・溜め表示の生存管理・唱え中のリスク … このクラス
///
/// <b>照準と弾道を持たない</b>のが肝。杖ごとに弾の出方が変わってよいし、
/// 予兆は呪文自身が答えるほうが実弾とズレようがない。撃ち手が一括で持つと、
/// 杖を持ち替えてもダメージ数値しか変わらない武器になる。
///
/// スキル枠（PlayerSkillRegistry）とは無関係。習得もストックもクールダウンも持たない通常攻撃。
///
/// ── 杖の取引 ──────────────────────────────────────────────
/// 杖は上半身レイヤー（StaffCast）だけで唱える。下半身は歩行のまま残るので、
/// 剣と違って<b>歩きながら撃てる</b>。ただし詠唱が終わるまでの短い窓のあいだ、
///   1. 被弾すると詠唱ごと潰れる（スタミナは戻らない＝撃ち損）
///   2. 移動が大きく鈍る
///   3. 回避もガードもできない
/// という無防備を背負う。以前は「足が止まるだけで、あとは最強」だったのを、
/// 「動けるが、撃つと決めた瞬間から弾が出るまで身を守れない」に置き換えている。
/// 撃った後の後隙は取らない ―― それは「歩きながら撃てる」取り柄と噛み合わない。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-34)] // PlayerEquipmentSync(-35) が装備を反映した直後
public sealed class PlayerStaffSpellCaster : MonoBehaviour
{
    [Header("参照（空なら自動取得）")]
    [SerializeField] UnitStats unitStats;
    [Tooltip("照準の muzzleMode = LaunchAnchor のときだけ使う発射基点。\n"
        + "Auto / BodyFront / LeftShoulder では無視される（銃口は体基準で解決される）。\n"
        + "空なら自身の Transform。")]
    [SerializeField] Transform launchAnchor;
    [Tooltip("照準カメラ。空なら自動解決。")]
    [SerializeField] Camera aimCamera;

    [Header("生成先")]
    [Tooltip("呪文モジュールを生やす親。空なら自身。")]
    [SerializeField] Transform spellModuleParent;

    [Header("予兆の描き方")]
    [Tooltip("溜め中に軌道ラインも引くか。\n\n"
        + "既定は OFF ―― <b>通常攻撃は連打される</b>ので、撃つたびに線が走ると画面が線だらけになり、"
        + "一番読ませたい『どこに落ちるか』がかえって埋もれる。\n"
        + "線はスキルの特権として残しておくと、『今のはスキルだ』も同時に読めるようになる。\n\n"
        + "予兆を出すかどうか自体は呪文プレハブ側（chargedCast.showTelegraph）で決める。")]
    [SerializeField] bool showTelegraphTrajectoryLine = false;

    [Header("唱えモーション（上半身レイヤー）")]
    [Tooltip("唱えを流す Animator レイヤー名。見つからなければ絵だけ出ない（弾は出る）。")]
    [SerializeField] string castLayerName = "StaffCast";
    [Tooltip("そのレイヤーの唱えステートに入る Trigger 名。")]
    [SerializeField] string castTriggerName = "StaffCast";
    [Tooltip("唱えステートの再生速度を入れる Float 名。空なら等速。")]
    [SerializeField] string castSpeedParamName = "StaffCastSpeed";
    [SerializeField, Min(0.001f)] float castLayerFadeInSeconds = 0.06f;
    [SerializeField, Min(0.001f)] float castLayerFadeOutSeconds = 0.18f;

    [Header("詠唱中のリスク")]
    [Tooltip("詠唱中の移動速度倍率。歩けるが鈍る。")]
    [SerializeField, Range(0.1f, 1f)] float castMoveSpeedMultiplier = 0.4f;

    [Tooltip("被弾したら詠唱を中断する。スタミナは戻らないので、撃ち損になる。")]
    [SerializeField] bool cancelCastOnDamage = true;

    [Tooltip("これ未満のダメージでは中断しない。毒床のような常時微ダメージで詠唱が成立しなくなるのを防ぐ。")]
    [SerializeField, Min(0f)] float cancelCastMinDamage = 0.5f;

    GameObject _spawnedModule;
    PlayerStaffSpell _spell;
    ItemData _equippedStaff;

    Animator _animator;
    SimpleSwordAttack _swordAttack;
    Health _health;
    PlayerLocomotionStamina _stamina;

    bool _pendingShot;
    float _pendingShotStartedAtUnscaled;
    float _pendingShotFireAtUnscaled;

    /// <summary>
    /// 基本詠唱を撃たずに引き延ばしている状態（＝スタミナを払って溜めている）。
    ///
    /// 基本詠唱と別のフラグにしてあるのは、両者の<b>止まり方が違う</b>ため。
    /// 基本詠唱は時計で終わるが、溜めは「離す・尽きる・上限」の3つで終わる。
    /// 1つの時刻に押し込むと、離した瞬間に発射時刻を書き換える形になり、
    /// 「いつ撃つか」を持っている場所が毎フレーム動く。
    /// </summary>
    bool _overcharging;
    float _overchargeSeconds;

    /// <summary>連射呪文が撃ち終わるのを待っている（撃ち終わりで唱えモーションを畳む）。</summary>
    bool _awaitingVolleyEnd;

    // 溜め球と予兆。詠唱1回につき1つ持ち、発射でも中断でも必ず捨てる。
    PlayerSkillChargeCastView _chargeView;

    // 魔法陣（呪文が設定を持っているときだけ）。持ち主ごとに 1 つを使い回す。
    MagicCircleController _circle;

    // 絵は詠唱窓より長く残る。弾が出た瞬間にレイヤーを抜くと、
    // 振り上げた腕が途中で消えて「撃った実感」が無くなる。
    float _castVisualUntilUnscaled;
    int _castLayerIndex = -1;
    float _castLayerWeight;

    /// <summary>いま生えている呪文。杖を持っていなければ null。</summary>
    public PlayerStaffSpell ActiveSpell => _spell;

    /// <summary>詠唱中（入力した瞬間 〜 弾が出る瞬間）。ここが杖の無防備な窓。</summary>
    public bool IsCasting => _pendingShot;

    /// <summary>いま溜めている量（0〜1）。UI や VFX が「あとどれだけ伸ばせるか」を出すのに使う。</summary>
    public float Overcharge01 =>
        _overcharging && _spell != null
                        ? ResolveOvercharge01()
            : 0f;

    void Awake()
    {
        if (unitStats == null)
            unitStats = this.GetComponentOrNull<UnitStats>() ?? GetComponentInChildren<UnitStats>(true);
        if (launchAnchor == null)
            launchAnchor = transform;

        _animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        _swordAttack = this.GetComponentOrNull<SimpleSwordAttack>() ?? GetComponentInChildren<SimpleSwordAttack>(true);
        _health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
        _stamina = this.GetComponentOrNull<PlayerLocomotionStamina>()
            ?? GetComponentInChildren<PlayerLocomotionStamina>(true);

        ResolveCastLayer();
    }

    void OnEnable()
    {
        ItemBox.EquipmentChanged += RefreshFromEquipment;
        SimpleSwordAttack.SingleWeaponAttackStarted += OnSingleWeaponAttackStarted;

        if (_health != null)
            _health.DamageApplied += HandleDamageApplied;

        PlayerGameplayGates.IsStaffCasting = () => _pendingShot;
        PlayerGameplayGates.StaffCastMoveSpeedMultiplier = () => castMoveSpeedMultiplier;

        RefreshFromEquipment();
    }

    void OnDisable()
    {
        ItemBox.EquipmentChanged -= RefreshFromEquipment;
        SimpleSwordAttack.SingleWeaponAttackStarted -= OnSingleWeaponAttackStarted;

        if (_health != null)
            _health.DamageApplied -= HandleDamageApplied;

        PlayerGameplayGates.IsStaffCasting = null;
        PlayerGameplayGates.StaffCastMoveSpeedMultiplier = null;

        CancelPendingShot();
        _castVisualUntilUnscaled = 0f;
        ApplyCastLayerWeight(0f);
        ClearSpawnedModule();
    }

    void OnDestroy() => ClearSpawnedModule();

    void Update()
    {
        // 詠唱〜溜め〜連射のあいだは構えカメラを保つ（撃たなくなってから 0.8 秒で戻る）。
        if (_spell != null && _spell.CastStanceCamera && (_pendingShot || _spell.IsFiring))
            SpellCastStanceCamera.Hold();

        // 詠唱・溜め・一斉射の間は体を前（照準の向き）へ向ける。
        if (_spell != null && (_pendingShot || _spell.IsFiring))
            PlayerGameplayGates.RequestCastFacing(0.15f);

        // 一斉射の途中（槍を順に撃っている間）は、槍と槍のあいだも魔法陣を出しておく。撃ち終われば余韻だけで消える。
        if (_spell != null && _spell.IsFiring)
            _circle?.Sustain(0.03f);

        TickCastLayerWeight();
        TickChargeView();
        TickVolleyMotionHold();

        if (!_pendingShot)
            return;

        if (_overcharging)
        {
            TickOvercharge();
            return;
        }

        if (Time.unscaledTime < _pendingShotFireAtUnscaled)
            return;

        // 基本詠唱が満ちた。押し続けていて、スタミナがあり、呪文が溜めを持つなら、
        // ここで撃たずに溜めへ入る。
        if (TryBeginOvercharge())
            return;

        ReleaseShot();
    }

    /// <summary>
    /// 溜めに入れるか。<b>3つ揃ったときだけ。</b>
    /// どれか1つでも欠けたら普通に撃つ ―― 溜められない状況で入力が吸われると、
    /// 「押しているのに撃たない」という一番きつい壊れ方になる。
    /// </summary>
    bool TryBeginOvercharge()
    {
        if (_spell == null || !_spell.UsesOvercharge)
            return false;
        if (_swordAttack == null || !_swordAttack.IsAttackButtonHeld)
            return false;

        // 払えないなら伸ばさない。ここを通してしまうと、0 のまま溜めに入って
        // 次のフレームに強制発動する＝1フレームだけ余計な状態を経由することになる。
        if (_stamina != null && !_stamina.HasStaminaFor(_spell.OverchargeStaminaPerSecond * Time.deltaTime))
            return false;

        _overcharging = true;
        _overchargeSeconds = 0f;
        return true;
    }

    /// <summary>
    /// 溜めを1フレーム進める。終わり方は3つ ―― <b>どれも「撃つ」で終わる</b>。
    ///   離した … 狙って止めた。プレイヤーの意思。
    ///   尽きた … 息切れ。<b>強制発動</b>で「もう伸ばせない」を弾で返す。
    ///   上限   … 溜めきった。これ以上スタミナを注いでも無駄なので勝手に放つ。
    /// 溜めが「止まって固まる」終わり方だけは作らない。何も起きない状態は、
    /// 入力の取りこぼしと区別が付かない。
    /// </summary>
    void TickOvercharge()
    {
        float dt = Time.deltaTime;

        // スタミナは実時間ではなくゲーム時間で払う。スロー中に払い続けると
        // 吸収スローのたびに溜めが割高になり、演出が理不尽に化ける。
        bool sustained = _stamina == null
            || _stamina.TrySpendSustained(_spell.OverchargeStaminaPerSecond, dt);

        _overchargeSeconds += dt;

        // 溜めている間ずっと無防備。ロックを毎フレーム差し戻さないと、
        // 溜めながら回避できる＝リスクを踏み倒せる状態になる。
        _swordAttack?.ExtendSingleWeaponCastLock(0.2f);

        bool released = _swordAttack == null || !_swordAttack.IsAttackButtonHeld;
                // 上限の無い呪文はここでは終わらない。止めるのは「離した」か「尽きた」の2つだけ。
        bool maxed = !_spell.OverchargeUncapped
            && _overchargeSeconds >= _spell.OverchargeMaxSeconds;

        if (released || maxed || !sustained)
            ReleaseShot();
    }

    void ReleaseShot()
    {
        float overcharge = Overcharge01;

        _pendingShot = false;
        _overcharging = false;
        _overchargeSeconds = 0f;

        Fire(overcharge);

        // 連射する呪文は撃ち終わるまで腕を下ろさない。
        // 途中で畳むと「まだ弾が出ているのに構えが解けている」になる。
        if (_spell != null && _spell.IsFiring)
        {
            _awaitingVolleyEnd = true;
            _castVisualUntilUnscaled = Mathf.Max(_castVisualUntilUnscaled, Time.unscaledTime + 0.1f);
            return;
        }

        _swordAttack?.EndSingleWeaponCastMotion();
    }

    /// <summary>連射が終わった瞬間に唱えモーションを畳む。</summary>
    void TickVolleyMotionHold()
    {
        if (!_awaitingVolleyEnd)
            return;

        if (_spell != null && _spell.IsFiring)
        {
            // 撃ち続けている間は絵も攻撃ロックも維持する。
            _castVisualUntilUnscaled = Mathf.Max(_castVisualUntilUnscaled, Time.unscaledTime + 0.1f);
            _swordAttack?.ExtendSingleWeaponCastLock(0.15f);
            return;
        }

        _awaitingVolleyEnd = false;
        _swordAttack?.EndSingleWeaponCastMotion();
    }

    /// <summary>装備が変わったら呪文を生やし直す。冪等なので何度呼んでも安全。</summary>
    public void RefreshFromEquipment()
    {
        ItemData staff = ResolveEquippedStaff();
        if (staff == _equippedStaff && _spawnedModule != null)
            return;

        CancelPendingShot();
        ClearSpawnedModule();
        _equippedStaff = staff;

        if (staff == null)
            return;

        Transform parent = spellModuleParent != null ? spellModuleParent : transform;
        _spawnedModule = Instantiate(staff.staffPlayerSpellPrefab, parent);
        _spawnedModule.name = staff.staffPlayerSpellPrefab.name;
        _spawnedModule.transform.localPosition = Vector3.zero;
        _spawnedModule.transform.localRotation = Quaternion.identity;

        _spell = _spawnedModule.GetComponentOrNull<PlayerStaffSpell>()
            ?? _spawnedModule.GetComponentInChildren<PlayerStaffSpell>(true);

        if (_spell == null)
        {
            Debug.LogWarning(
                "[PlayerStaffSpellCaster] " + staff.itemId +
                " の staffPlayerSpellPrefab に PlayerStaffSpell がありません。", this);
            return;
        }

        // 連射する呪文が弾ごとに狙いを解き直せるようにする。
        // 解くのは呪文自身（＝予兆と同じ式）で、こちらは文脈を作る係だけ。
        _spell.AimContextProvider = BuildAimContext;
    }

    /// <summary>装備枠の武器が「プレイヤー呪文を持った杖」なら返す。それ以外は null。</summary>
    ItemData ResolveEquippedStaff()
    {
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        if (box == null)
            return null;

        ItemData data = box.GetItemData(box.GetEquippedWeaponItemId());
        return data != null && data.HasPlayerStaffSpell ? data : null;
    }

    void OnSingleWeaponAttackStarted(ItemData weapon)
    {
        // 弓など、呪文を持たない単発武器はここで弾く。
        if (_spell == null || weapon == null || weapon != _equippedStaff)
            return;

        AnimationClip castClip = weapon.attackClip1;
        float releaseDelay = _spell.ResolveReleaseDelaySeconds(castClip);

        ChargeCastStaminaTopUp();

        _pendingShot = true;
        _pendingShotStartedAtUnscaled = Time.unscaledTime;
        _pendingShotFireAtUnscaled = _pendingShotStartedAtUnscaled + releaseDelay;

        // 溜め球と予兆。予兆は呪文自身が答えるので、撃ち手はここで表示を作るだけでよい。
        _chargeView?.Dispose();
        _chargeView = PlayerSkillChargeCastView.Create(
            _spell.ChargedCast, _spell, showTelegraphTrajectoryLine);

        BeginMagicCircle();

        // SimpleSwordAttack は「呪文がいつ出るか」を知らないので、こちらから差し戻す。
        // これで発射までのあいだ IsAttackMotionActive が立ち、回避と再攻撃が塞がる。
        _swordAttack?.ExtendSingleWeaponCastLock(releaseDelay);

        BeginCastMotion(castClip, releaseDelay);
    }

    /// <summary>
    /// 呪文が自前の値段（<see cref="PlayerStaffSpell.CastStaminaCost"/>）を持っているとき、
    /// 武器種の既定コストとの<b>差額だけ</b>を追加で取る。
    ///
    /// 差額にするのは二重取りを避けるため。<see cref="SimpleSwordAttack"/> は
    /// ここへ来る前に武器の攻撃コストを既に払っているので、
    /// 呪文の値段をそのまま足すと合計が跳ね上がる。
    /// 差額だけ取れば、合計はちょうど呪文が言い切った値になる。
    ///
    /// <b>足りなくても撃つ。</b>唱えモーションはもう動き出しているので、
    /// ここで止めると「入力は消えたのに何も起きない」になる ――
    /// 削り切って撃たせるほうが息切れとして正しく伝わるし、
    /// 次の1発が撃てないことでちゃんと罰は効く。
    /// </summary>
    void ChargeCastStaminaTopUp()
    {
        if (_stamina == null || _spell == null)
            return;

        float declared = _spell.CastStaminaCost;
        if (declared <= 0f)
            return;

        // ダッシュ攻撃だと武器側が既にこれ以上払っていることがある。その場合は 0。
        float alreadyPaid = _stamina.ResolveAttackCost(WeaponKind.Staff);
        _stamina.SpendUpTo(Mathf.Max(0f, declared - alreadyPaid));
    }

    /// <summary>被弾で詠唱が潰れる。スタミナは払ったままなので、素振りより高くつく。</summary>
    void HandleDamageApplied(float amount, DamageHitContext context)
    {
        if (!cancelCastOnDamage || !_pendingShot || amount < cancelCastMinDamage)
            return;

        CancelPendingShot();

        // 絵も途中で畳む。振りかぶったまま止まると「潰された」ことが読めない。
        _castVisualUntilUnscaled = 0f;
        _swordAttack?.EndSingleWeaponCastMotion();
    }

    void Fire(float overcharge01)
    {
        if (_spell == null)
            return;

        // 照準は撃つ直前に取る（詠唱開始時に固定するとカーソルに追従しない）。
        // 溜め中の予兆と<b>同じ関数</b>を通すので、輪が出ていた所へ必ず飛ぶ。
        PlayerAimPreviewContext context = BuildAimContext();
        if (!_spell.TrySolveAim(in context, out PlayerProjectileAimSolution solution))
            return;

        float damage = _spell.ResolveDamage(unitStats);
        float penetration = unitStats != null ? Mathf.Max(0f, unitStats.Penetration) : 0f;

        // 弾が出るのと同じフレームで溜めを畳む。残すと「もう飛んだのに手元が光っている」になる。
        DisposeChargeView();

        _spell.Cast(transform, in solution, damage, penetration, overcharge01);
    }

    /// <summary>
    /// 照準を解くための撃ち手情報。<b>銃口の決め方も狙点の解き方も呪文が持っている</b>ので、
    /// 撃ち手が渡すのは「誰が・どのカメラで・向きが取れなければ何へ」だけ。
    ///
    /// 以前はここで向きまで解いて呪文へ渡していた。その形だと、呪文が独自に生成点をずらした
    /// 瞬間に予兆と実弾が静かにズレる ―― 実際そうなっていた（足元から解いた向きで、
    /// 1.15m 上から弾を出していた）。解くのを呪文側へ寄せて、ズレる隙間を無くしてある。
    /// </summary>
    PlayerAimPreviewContext BuildAimContext()
    {
        aimCamera = PlayerAimUtility.ResolveAimCamera(aimCamera);

        Vector3 fallback = transform.forward;
        fallback.y = 0f;

        return new PlayerAimPreviewContext(transform, launchAnchor, aimCamera, fallback);
    }

    /// <summary>
    /// 魔法陣を出す（呪文が設定を持っていれば）。位置と向きは呪文の予兆と<b>同じ式</b>から毎フレーム取る ――
    /// 弾の出る銃口と魔法陣の中心がずれない。「撃った」の合図は、弾を出す側（SpawnProjectile）が出す。
    /// </summary>
    void BeginMagicCircle()
    {
        MagicCircleStyle style = _spell != null ? _spell.MagicCircle : null;
        if (style == null)
            return;

        _circle = MagicCircleController.For(transform);
        _circle.Show(style, _spell, BuildAimContext, charging: true, minVisibleSeconds: 0.4f);
    }

    /// <summary>
    /// 溜め球と予兆を<b>毎フレーム解き直す</b>。位置を覚えて動かすのではなく、
    /// 撃つときと同じ式をもう一度通す ―― 溜め中もプレイヤーは歩けるので、
    /// 追従しない予兆はその場で嘘になる。
    /// </summary>
    void TickChargeView()
    {
        if (_chargeView == null)
            return;

        if (!_pendingShot)
        {
            DisposeChargeView();
            return;
        }

        float overcharge = Overcharge01;

        // 予兆の輪も溜めと一緒に太らせる。呪文側が「いまどれだけ溜まっているか」を
        // 知らないと、弾だけ育って輪が据え置きになり、避ける側との約束が破れる。
        if (_spell is PlayerStaffProjectileSpell projectileSpell)
            projectileSpell.PreviewOvercharge01 = overcharge;

        PlayerAimPreviewContext context = BuildAimContext();
        _chargeView.Tick(in context, ResolveChargeProgress01(), overcharge);
        
        // 魔法陣は溜めに応じて回り、明るくなる。
        _circle?.SetCharge(ResolveChargeProgress01() * 0.6f + Mathf.Clamp01(overcharge) * 0.4f);
    }

    /// <summary>溜めの進行（0〜1）。1 で発射＝輪が満ちきった瞬間。</summary>
    float ResolveChargeProgress01()
    {
        // 溜めに入っている＝基本詠唱はもう満ちている。
        if (_overcharging)
            return 1f;

        float total = _pendingShotFireAtUnscaled - _pendingShotStartedAtUnscaled;
        if (total <= 1e-4f)
            return 1f;

        return Mathf.Clamp01((Time.unscaledTime - _pendingShotStartedAtUnscaled) / total);
    }

    void DisposeChargeView()
    {
        _chargeView?.Dispose();
        _chargeView = null;
        _circle?.EndCharge();
    }

    void CancelPendingShot()
    {
        _pendingShot = false;
        _overcharging = false;
        _overchargeSeconds = 0f;
        _pendingShotStartedAtUnscaled = 0f;
        _pendingShotFireAtUnscaled = 0f;

        // 潰された溜めは即座に消す。残ると「溜まっているのに出ない」になり、
        // 予兆を信じて避けた敵側にとっても嘘になる。
        DisposeChargeView();
        _circle?.EndCharge(true);
    }

    // ── 唱えの絵（上半身レイヤー）────────────────────────────────

    void ResolveCastLayer()
    {
        _castLayerIndex = -1;
        if (_animator == null || string.IsNullOrEmpty(castLayerName))
            return;

        for (int i = 0; i < _animator.layerCount; i++)
        {
            if (_animator.GetLayerName(i) != castLayerName)
                continue;

            _castLayerIndex = i;
            _animator.SetLayerWeight(i, 0f);
            return;
        }

        Debug.LogWarning(
            "[PlayerStaffSpellCaster] Animator にレイヤー '" + castLayerName +
            "' がありません。弾は出ますが唱えモーションは再生されません。", this);
    }

    void BeginCastMotion(AnimationClip castClip, float releaseDelay)
    {
        // 振りかぶりが終わる瞬間に弾が出るよう、クリップを溜め時間に合わせて伸縮させる。
        float castSpeed = _spell != null
            ? _spell.ResolveCastAnimationSpeed(castClip, releaseDelay)
            : 1f;

        // 絵は発射より少しだけ長く残す。振り切るところまで見せてから抜く。
        float visualSeconds = castClip != null ? castClip.length / Mathf.Max(0.01f, castSpeed) : releaseDelay * 2f;
        _castVisualUntilUnscaled = Time.unscaledTime + Mathf.Max(releaseDelay, visualSeconds);

        if (_animator == null || _castLayerIndex < 0)
            return;

        if (!string.IsNullOrEmpty(castSpeedParamName))
            _animator.SetFloat(castSpeedParamName, castSpeed);

        if (!string.IsNullOrEmpty(castTriggerName))
        {
            _animator.ResetTrigger(castTriggerName);
            _animator.SetTrigger(castTriggerName);
        }
    }

    void TickCastLayerWeight()
    {
        if (_animator == null || _castLayerIndex < 0)
            return;

        bool wantOn = _pendingShot || Time.unscaledTime < _castVisualUntilUnscaled;
        float fade = wantOn
            ? Mathf.Max(0.001f, castLayerFadeInSeconds)
            : Mathf.Max(0.001f, castLayerFadeOutSeconds);

        float target = wantOn ? 1f : 0f;
        ApplyCastLayerWeight(Mathf.MoveTowards(_castLayerWeight, target, Time.unscaledDeltaTime / fade));
    }

    void ApplyCastLayerWeight(float weight)
    {
        _castLayerWeight = weight;
        if (_animator != null && _castLayerIndex >= 0)
            _animator.SetLayerWeight(_castLayerIndex, weight);
    }

    void ClearSpawnedModule()
    {
        _spell = null;
        _equippedStaff = null;

        if (_spawnedModule == null)
            return;

        if (Application.isPlaying)
            Destroy(_spawnedModule);
        else
            DestroyImmediate(_spawnedModule);

        _spawnedModule = null;
    }


    /// <summary>
    /// 上限の無い呪文で、1 を超えてもこれ以上は伸ばない値。
    ///
    /// <b>これは仕様の上限ではなく、溢れ防止の柵。</b>
    /// 実際はスタミナが先に尽きるのでここには届かないが、何かの拍子で
    /// 消費が 0 になったときに弾が無限に肥大化するのを防ぐ。
    /// </summary>
    const float UncappedOverchargeCeiling = 6f;

    /// <summary>
    /// いまの溜め量。上限ありなら 0〜1、無しなら 1 を超えて伸びる。
    ///
    /// 伸びた値をそのまま渡すのが大事で、ここで 1 に丸めると
    /// 「スタミナは減っているのに弾も予兆も変わらない」になる。
    /// </summary>
    float ResolveOvercharge01()
    {
        float raw = _overchargeSeconds / Mathf.Max(0.05f, _spell.OverchargeMaxSeconds);

        return _spell.OverchargeUncapped
            ? Mathf.Clamp(raw, 0f, UncappedOverchargeCeiling)
            : Mathf.Clamp01(raw);
    }
}
