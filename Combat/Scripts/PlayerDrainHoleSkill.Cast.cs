using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>スペルイーター（PlayerDrainHoleSkill）の「出す」部分: 溜め・発動・構えの維持・中断・終了とクールダウン・バックステップ・移動ロックと上半身レイヤー。フィールドと Unity のイベントは PlayerDrainHoleSkill.cs。</summary>
public sealed partial class PlayerDrainHoleSkill
{
    /// <summary>
    /// 渦を出しながら後ろへ跳ぶ。
    ///
    /// 移動は回避（PlayerDodgeController.DodgeRoutine）と同じ手順に揃えてある。
    /// CharacterController を直接動かし、毎フレーム無効化を確認し、
    /// わずかに下向きを混ぜて段差で浮かないようにする。
    /// 独自に位置を書くと、坂や壁でめり込む。
    ///
    /// 向きは castRotation の後ろ。体はカメラを向いているので、
    /// 結果として「見ている方向の逆へ下がりながら、正面に口を残す」になる。
    /// </summary>
    System.Collections.IEnumerator BackstepRoutine(Vector3 backDirXZ)
    {
        float duration = Mathf.Max(0.05f, backstepSecondsUnscaled);
        float speed = backstepDistanceMeters / duration;
        float end = PlayerAbsorbState.PlayerClockTime + duration;

        while (PlayerAbsorbState.PlayerClockTime < end)
        {
            if (characterController == null
                || !characterController.enabled
                || !characterController.gameObject.activeInHierarchy)
                break;

            float dt = PlayerAbsorbState.PlayerMotionDeltaTime;
            if (dt > 0.0001f)
            {
                Vector3 step = backDirXZ * (speed * dt);
                step.y = -2f * dt;
                characterController.Move(step);
            }

            yield return null;
        }

        backstepRoutine = null;
    }

    void BeginBackstep()
    {
        if (!backstepOnCast || backstepDistanceMeters <= 0.01f)
            return;
        if (characterController == null || !characterController.enabled)
            return;

        Vector3 back = -(castRotation * Vector3.forward);
        back.y = 0f;
        if (back.sqrMagnitude < 1e-6f)
            back = -transform.forward;
        back.Normalize();

        if (backstepRoutine != null)
            StopCoroutine(backstepRoutine);
        backstepRoutine = StartCoroutine(BackstepRoutine(back));
    }

    /// <summary>
    /// ガイド待ちの保険を進める。
    ///
    /// <b>ガイドが再生されている間は数えない。</b>他のビート（「E で調べる」など）が
    /// 先に並んでいると、こちらの番が来るまで数秒かかることがある。
    /// 実時間で一律に数えると、まだ一枚も読んでいないうちに保険が切れて
    /// 「ロックを掛けた意味が無い」状態になる。読んでいる間は時計を止める。
    /// </summary>
    void TickGuideWait()
    {
        if (!lockUntilGuideClosed || !requireGrant || !DrainHoleGrantState.IsGranted)
        {
            guideWaitSeconds = 0f;
            return;
        }

        if (GameplayGuideDirector.IsPlaying)
        {
            guideWaitSeconds = 0f;
            return;
        }

        guideWaitSeconds += Time.unscaledDeltaTime;
    }

    // ─────────────────────────────────────────────
    // 溜め
    // ─────────────────────────────────────────────

    /// <summary>
    /// 溜め開始。ここで<b>クールダウンを確定させる</b>。
    ///
    /// キャンセルしても中断されても戻らない。溜めに入ること自体が支払いなので、
    /// 「とりあえず押しておいて危なければ回避で消す」が最適解にならない。
    /// </summary>
    public bool TryBeginCharge()
    {
        if (!CanCastNow)
        {
            // ガイド待ちだけは無音で落とす。他所から直接叩かれたときも、
            // HUD の「スカッ」を出さない（獲得直後に拒否されたように見えるため）。
            if (IsWaitingForGuide)
                return false;

            Log($"出せない: {DescribeBlockReason()}");
            OnCastRejected?.Invoke();
            return false;
        }

        Vector3 hand = ResolveHandWorldPosition();
        Quaternion rotation = ResolveCastRotationAutoAim(hand);   // オートエイム: 狙う物があればそちらへ（OFF・無ければ照準の先。2026-11-19）

        // 発動コスト。ここまで来た＝出すことが確定した後に払う。
        // はじかれたぶんまで取ると「何も起きていないのに減った」になる。
        if (activationStaminaCost > 0f
            && locomotionStamina != null
            && !locomotionStamina.TrySpend(activationStaminaCost))
        {
            Log("出せない: 発動ぶんのスタミナが足りない。");
            OnCastRejected?.Invoke();
            return false;
        }

        // 前の戻りがまだ続いていたら、そのまま引き継ぐ。
        // 一度消してから作り直すと、腕に還る途中の渦が瞬いて別物に見える。
        returningToHand = false;

        // 回転は毎回 0 から。前回の位相を引き継ぐと、
        // 出るたびに違う角度で始まって「同じ技」に見えなくなる。
        visualSpinDegrees = 0f;
        spinBoost = 0f;
        collapseRollDegrees = 0f;

        charging = true;
        _ateThisCast = false;   // 最小版のクールタイム: この 1 回で何か食べたか（2026-11-12）
        _eatsThisCast = 0;
        SpellEaterExtraMouths.ReleaseBud();
        _tornThisCast = false;
        chargeStartedUnscaled = Time.unscaledTime;
        OnChargeBeganForCapstones();   // 大輪: 鞭噛み・噛み直し（2026-11-13 夜）
        _staminaVisualMul = 1f;
        _staminaPitchMul = 1f;
        _staminaBlinkMul = 1f;
        _staminaTired = 0f;

        // ここで狙いが確定する。以降は溜めが終わるまで一切動かない。
        chargeAimRotation = rotation;

        // 溜め始めから ADS に入る（狙いは上で確定済みなので、カメラが動いても向きはずれない）。
        BeginCastCameraFraming(fromCharge: true);

        // クールダウンは「技が終わってから」数え始める（EndCast / CancelCharge で開始）。
        // ここで始めると、溜めと押し出しの 1.3 秒ぶんがクールダウンに食われて、
        // 表示上の待ち時間と実際に撃てるまでの間隔が食い違う。
        SetLocomotionLocked(true);
        PlayCastMotion();

        // 足元の輪と溜めの音。どちらも「今、技が始まった」を返すだけのもの。
        if (playGroundRing)
            SkillGroundRing.Play(this, transform.position, groundRing);

        if (playCastSfx)
            SkillCastSfx.PlayCharge(hand, ChargeVolumeScaled, chargeClipOverride);

        // 溜めのあいだ、手の中で渦を育てる。
        // 発動の瞬間に湧かせると「手から出た」ではなく「前方に湧いた」に見える。
        currentBoxCenter = hand;
        currentBoxSize = startSize * ChargeBirthScale;
        currentOpen = 0f;
        SpawnVisual();

        Log($"溜め開始。{chargeSecondsUnscaled:F2}s 後に発動。cooldown={cooldownSeconds:F2}s");
        return true;
    }

    void TickCharge()
    {
        // 溜めを続けられない状況になったら中断する。
        if (PlayerKnockbackController.IsKnockbackLockActive)
        {
            CancelCharge("ノックバック");
            return;
        }

        if (!PlayerInputModeState.AllowsCharacterMove)
        {
            CancelCharge("操作を受け付けない状態になった");
            return;
        }

        if (cancelChargeOnDodge && WasDodgePressedThisFrame())
        {
            // ロックを先に外す。PlayerDodgeController は実行順 65 でこの後に走るので、
            // 同じフレームのうちに回避が成立する（このコンポーネントは 60）。
            CancelCharge("回避でキャンセル");
            return;
        }

        TickChargeVisual();

        // 照準は<b>押した瞬間に確定済み</b>。ここでは更新しない。
        //
        // 溜め中も追従させると、溜めが「狙い続ける時間」になって、
        // カメラを振れば必ず当たる技になる。押した時点で方向を決めさせることで、
        // 溜めが「読みを外したら終わり」という賭けになる。
        // 溜め中に視点を動かすのは自由 ―― 次にどこへ動くかを見るために要る。
        TurnBodyTowardAim();

        // 溜めきる少し手前で出す。手が伸びきる寸前に出たほうが速く見える。
        float releaseAt = chargeSecondsUnscaled * Mathf.Clamp01(releaseAt01);
        if (Time.unscaledTime - chargeStartedUnscaled < releaseAt)
            return;
        // 大輪「鞭噛み」: 押している間は溜めを続け、長押しなら 2 倍遠くまで噛む
        if (HoldChargeForWhip())
            return;

        charging = false;
        FireFromCharge();
    }

    /// <summary>
    /// 押し出しの途中で、口が規定の大きさをどれだけ行き過ぎているか。
    ///
    /// <see cref="openOvershootAt01"/> で最大になり、押し出しの終わりで 0 に戻る山。
    /// 山を非対称（立ち上がりが速く、戻りが緩い）にしてあるのは、
    /// 左右対称だと「膨らんで縮んだ」に見えて、勢いではなく呼吸になるため。
    /// </summary>
    float OvershootAt(float travel01)
    {
        if (openOvershoot <= 0.0001f)
            return 0f;

        float peak = Mathf.Clamp(openOvershootAt01, 0.05f, 0.95f);

        float k = travel01 < peak
            ? Mathf.InverseLerp(0f, peak, travel01)          // 立ち上がり
            : 1f - Mathf.InverseLerp(peak, 1f, travel01);    // 戻り

        return openOvershoot * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k));
    }

    /// <summary>溜めを打ち切る。クールダウンは戻さない。</summary>
    void CancelCharge(string reason)
    {
        if (!charging)
            return;

        charging = false;
        SetLocomotionLocked(false);
        FadeOutCastLayer();

        // 手の中で育っていた渦も還す。放っておくと回避した先に浮いたままになる。
        BeginVisualReturn();

        // 中断でもクールダウンは払う。ただし数え始めるのは「今」から。
        BeginCooldown();

        OnCastRejected?.Invoke();
        Log($"溜めを中断: {reason}（クールダウンは戻らない）。");
    }

    void HandleDamageApplied(float amount, DamageHitContext context)
    {
        if (!cancelChargeOnDamage || amount <= 0f)
            return;

        if (charging)
        {
            CancelCharge($"攻撃を受けた（{amount:F0} ダメージ）");
            return;
        }

        // **構えている間は被弾でも渦を畳まない。**
        //
        // 体を止めなくなった（FireFromCharge で SetLocomotionLocked(false)）ので、
        // プレイヤーは自分から敵の攻撃範囲に入っていける。そこで一発でも当たると、
        // 以前の作りでは InterruptCast が判定ウィンドウごと閉じていた。
        //
        // これが致命的だったのは実行順のせい。
        //   MeleeDamageHitbox.Update           = 実行順 0   ← 被弾はここ
        //   PlayerAbsorbResolver.LateUpdate    = 実行順 100 ← 吸収の成立判定はここ
        // つまり同じフレームで「渦が食う前に渦が死ぬ」が必ず起きて、
        // 何を出しても一度も吸えなくなっていた。
        //
        // ダメージ自体は通したまま、畳む処理だけを止める。
        // 数秒構え続ける技になった以上、「一発当たったら終わり」は他の設計と噛み合わない。
        if (castActive && AllowHold && IsCastHeld())
            return;

        // 単押しで出したぶんは従来どおり。溜め中だけ中断して発動後は無敵、では
        // 「溜めきれば勝ち」になってしまう。
        if (castActive)
            InterruptCast($"攻撃を受けた（{amount:F0} ダメージ）");
    }

    /// <summary>
    /// 出ている渦を途中で打ち切る。
    ///
    /// 判定ウィンドウごと閉じる ―― 絵だけ消して判定を残すと、
    /// 見えていない渦に当たって成立する。
    /// 掴み演出は出さない。何も掴んでいないので、掴む動きをすると嘘になる。
    /// </summary>
    void InterruptCast(string reason)
    {
        if (!castActive)
            return;

        PlayerAbsorbState.CloseAbsorbWindow();
        EndCast();
        OnCastRejected?.Invoke();
        Log($"渦を中断: {reason}（クールダウンは戻らない）。");
    }

    /// <summary>
    /// 規定の寿命を過ぎた渦を、押しっぱなし＋スタミナで延命する。
    ///
    /// <b>維持は固定予算。</b>吸っても回復しない
    /// （PlayerLocomotionStamina.absorbStaminaReward = 0）。
    /// 最大スタミナ 100 から発動コスト 15 を引いた 85 ÷ 40/秒 ＝ 約 2.1 秒が
    /// 一度に構えていられる上限で、何を吸おうがここは伸びない。
    ///
    /// 吸うたびに回復させる案もあったが、それだと連射してくる敵の前で
    /// 構えが実質無限に続き、「押しっぱなしにしているだけ」が最適解になる。
    /// 回復を切ることで、押している時間そのものが有限の資源になり、
    /// <b>いつ構えて、いつ降ろすか</b>が選択として残る。
    /// 吸えた本数は、奪ったスキルという別の形で報酬として返る。
    /// </summary>
    /// <returns>維持できたら true。false なら呼び出し側が渦を畳む。</returns>
    /// <summary>
    /// 維持中の構えポーズ（hero_spellCastB のループ）を出し入れする。
    /// 同じ値なら書かない ―― Animator への毎フレーム書き込みは
    /// 遷移の再評価を呼んでポーズが震えることがある。
    /// </summary>
    void SetHoldPose(bool on)
    {
        if (!hasHoldBoolParam || animator == null || !animator.isActiveAndEnabled)
            return;
        if (holdBoolValue == on)
            return;

        holdBoolValue = on;
        animator.SetBool(holdBoolId, on);
    }

    bool TickSustain()
    {
        if (!AllowHold)
            return false;
        if (!IsCastHeld())
            return false;

        if (sustainStartedUnscaled <= 0f)
        {
            sustainStartedUnscaled = Time.unscaledTime;
            Log("維持に入った（押しっぱなし）。");
        }
        else if (maxSustainSeconds > 0f
                 && Time.unscaledTime - sustainStartedUnscaled >= maxSustainSeconds)
        {
            return false;
        }

        // スタミナが無い＝維持できない。発動コストは既に払っているので、
        // ここで払えなくなったら素直に畳む。
        if (locomotionStamina == null)
            return false;

        return locomotionStamina.TrySpendSustained(
            sustainStaminaPerSecond, Time.unscaledDeltaTime);
    }

    /// <summary>入力が今も押されているか。単押し／長押しの分岐はここだけで決まる。</summary>
    bool IsCastHeld()
    {
        // fallbackKey はアクションが見つからないときだけの保険。併用するとキー設定で変えても R で撃ててしまう。
        if (resolvedAction != null)
            return resolvedAction.IsPressed();

        Keyboard keyboard = Keyboard.current;
        return keyboard != null && keyboard[fallbackKey].isPressed;
    }

    /// <summary>
    /// 口が体に触れた敵をスタンさせる。
    ///
    /// 攻撃を吸えたかどうかとは<b>無関係</b>。読みを外して空振りしても、
    /// 敵に当たってさえいれば止まる ―― これが「使う理由」になる。
    /// 回避に対する優位が回収成功時にしか無いと、外したときの損が大きすぎて
    /// 誰も選ばない技になる（回避のほうが速くて安いので）。
    ///
    /// 重さのゲートは EnemyCombatVitality 側が持っているので、ここでは選り分けない。
    /// ボス・大型は maxStunnableWeight: 0 で自動的に弾かれる。
    /// </summary>
    void StunTouchedEnemies()
    {
        if (!stunEnemiesOnTouch)
            return;

        int count = Physics.OverlapBoxNonAlloc(
            currentBoxCenter,
            currentBoxSize * 0.5f,
            EnemyOverlapBuffer,
            castRotation,
            enemyTouchMask,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
        {
            Collider col = EnemyOverlapBuffer[i];
            if (col == null)
                continue;
            // 押し出し用の当たらないカプセル。これを拾うと、被弾判定の無い所で止まる。
            if (EnemySolidBody.IsBlockingCollider(col))
                continue;
            if (!TryResolveEnemyHealth(col, out Health health))
                continue;
            // 同じ敵に毎フレーム入れ直さない。
            if (!stunnedThisCast.Add(health))
                continue;

            EnemyPlayerSwordHitReaction.ApplyAfterPlayerMeleeHit(health, touchDownPoints);
            Log($"渦が触れてスタン: {health.name}");
        }
    }

    /// <summary>
    /// コライダーから敵の Health を引く。剣・氷柱と同じ判定規則に揃えてある
    /// （ここだけ独自規則にすると「剣は当たるのに渦は当たらない」が起きる）。
    /// </summary>
    static bool TryResolveEnemyHealth(Collider col, out Health health)
    {
        health = null;

        if (EnemyHurtVolume.IsWeaponDamageTarget(col))
        {
            health = col.GetComponentInParent<Health>();
            return health != null && !health.IsDead;
        }

        if (!CombatHitTagRules.PlayerAttackHitValidOnCollider(col))
            return false;

        health = col.GetComponentOrNull<Health>() ?? col.GetComponentInParent<Health>();
        return health != null && !health.IsDead;
    }

    /// <summary>
    /// 掴んで引き寄せる。判定はもう無いので、ここは見た目だけ。
    ///
    /// 動きの順番がそのまま意味になる。
    ///   1. 触手が巻き込む（開いたときと同じ向きに回る＝締めた）
    ///   2. 口が締まる（掴んだ）
    ///   3. 手元へ引き戻る（奪った ―― 自分の物になった）
    ///
    /// （旧: 壁で打ち切ったときは 1 と 2 だけで、引き戻しも色もつかなかった。壁キャンセルは廃止。）
    /// 何も得ていないことが、同じ機構の別の見え方で分かる（設計文書 §5-7）。
    /// </summary>
    void TickCollapse()
    {
        float duration = Mathf.Max(0.02f, absorbCollapseSecondsUnscaled);
        // スペルイーターが敵に噛みついて吸っている間は、掴んだ段（引き戻す前）で待つ。口の位置に留め、手元へは引き戻さない。
        // 前はここが 0.34 秒で手元へ畳まれ、付いている光・「手元に届いた」合図が噛みついている最中に手元で出ていた
        // （2026-11-10 本人「スペルイーターの先に吸われて欲しいのに、なんかプレイヤーの手に吸われてる感じがする」）
        if (collapsedByAbsorb && SpellEaterVisual.AnyLatched && SpellEaterVisual.TryGetEatingMouth(out Vector3 eatingMouth))
        {
            float holdAt = duration * 0.24f;   // haul（t 0.25〜）が始まる手前
            if (Time.unscaledTime - collapseStartedUnscaled > holdAt)
                collapseStartedUnscaled = Time.unscaledTime - holdAt;
            collapseCatchPoint = eatingMouth;
        }
        float t = Mathf.Clamp01((Time.unscaledTime - collapseStartedUnscaled) / duration);

        if (t >= 1f)
        {
            if (collapsedByAbsorb)
                PlayAbsorbArrivalBeat();
            EndCast();
            return;
        }

        // 0. 噛みつく前にふくらむ。ここはヒットストップの最中なので、止まった世界で口だけが動く。
        float flareSpan = Mathf.Clamp(absorbGrabFlareFraction, 0.05f, 0.6f);
        float flare01 = Mathf.Clamp01(t / flareSpan);
        float flare = absorbGrabFlare > 0.0001f
            ? Mathf.Sin(Mathf.PI * flare01) * absorbGrabFlare
            : 0f;

        // 掴みは速く、引き寄せは溜めて。等速だとどちらの動きも読めない。
        // 締めはふくらみの山を越えてから一気に ―― 同時に始めると打ち消し合って何も起きない。
        float grabStart = absorbGrabFlare > 0.0001f ? flareSpan * 0.5f : 0f;
        float grab01 = Mathf.Clamp01((t - grabStart) / 0.3f);
        float grab = 1f - (1f - grab01) * (1f - grab01) * (1f - grab01);   // 立ち上がりが速い＝パクッ
        float haul = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.25f) / 0.75f));

        // 1. 巻き込む
        collapseRollDegrees = absorbGrabSpinDegrees * grab;

        // 2. 口を締める
        currentBoxSize = Vector3.Lerp(
            collapseStartSize,
            collapseStartSize * (1f - Mathf.Clamp01(absorbMouthClose)),
            grab) * (1f + flare);

        // 3. 手元へ引き戻す。掴んだ物を持ってくる動きが「奪った」の実体。
        if (collapsedByAbsorb)
        {
            currentBoxCenter = Vector3.Lerp(
                collapseCatchPoint,
                ResolveHandWorldPosition(),
                haul * Mathf.Clamp01(absorbHaulToHand));
        }

        // 閉じる＝開いた順の逆。開いたときと同じ規則で戻るので読める。
        // currentOpen そのものを更新するのは、このあと続く「還り」が
        // ここでの閉じ具合を引き継ぐため（開き直すと掴みが無かったことになる）。
        //
        // <b>閉じきらない。</b>以前は 0 まで閉じていたので、飲んで 0.1 秒後には渦が画面から消え、
        // 残るのは衝撃波だけ ―― 絵としては「爆発した」になっていた（2026-09-21 連写で確認）。
        // 半開きの拳のまま手元へ戻せば、渦そのものが「掴んだ物を持って帰ってくる」絵になる。
        currentOpen = collapseStartOpen * Mathf.Lerp(1f, Mathf.Clamp01(absorbCollapseKeepOpen), grab);

        if (vortexMaterial != null)
        {
            // 色がつくのは受けたときだけ（§5-2 の 150〜300ms「何を得たか」）。
            vortexMaterial.SetFloat(ImpactId, collapsedByAbsorb ? grab : 0f);

            // <b>ここでは消さない。</b>掴んだものは手元へ還り、腕へ巻き直る ――
            // その一連の最後に散る。以前はここで 0 まで薄めていたので、
            // 掴んだ物が手に着く前に消えていた。
            vortexMaterial.SetFloat(AlphaId, 1f - haul * 0.25f);

            vortexMaterial.SetFloat(OpenId, currentOpen);
        }

        // 締めながらも回り続ける。掴みの巻き込みはこの上に足される。
        TickVisualSpin(1f);
        SyncVisual();
    }

    /// <summary>ML-Agent / NPC からも呼べる入口。溜めから始まる。</summary>
    public bool TryCast() => TryBeginCharge();

    /// <summary>
    /// 溜めきった。ここで初めて渦が出る。
    ///
    /// 向きは<b>押した瞬間のもの</b>を使う。ここで照準を取り直すと、
    /// 溜めのあいだカーソルで追い回せてしまい、賭けにならない。
    /// 起点（手の位置）だけは今のものを使う ―― 溜め中に体が旋回して手が動くため。
    /// </summary>
    void FireFromCharge()
    {
        Vector3 hand = ResolveHandWorldPosition();
        Quaternion rotation = AimForSummit(chargeAimRotation, hand);   // 満開「千の口」（2026-11-14）
        rotation = ApplyAutoAimAtFire(rotation, hand);   // オートエイム: 出す瞬間に狙う物を引き直す（OFF・無ければそのまま。2026-11-19）
        Vector3 origin = hand + rotation * Vector3.forward * handForwardOffset;

        ApplyTuningToState();

        castRotation = rotation;
        castOriginWorld = origin;
        castStartedUnscaled = Time.unscaledTime;
        AbsorbFeel.NoteDrainCastStarted();
        collapseStartedUnscaled = 0f;
        collapsedByAbsorb = false;
        currentBoxSize = startSize;
        currentOpen = 0f;
        currentBoxCenter = castOriginWorld;
        stunnedThisCast.Clear();
        sustainStartedUnscaled = 0f;
        // 口の遅れ追従（tugMouthSmoothed）と表示上の口を、出すたびに今の口から始め直す（2026-11-05）。
        // 以前は一度も初期化し直さなかったので、2 回目以降は「前に出した場所」から口が飛んできて、
        // 向きを変えたり動いたりした後だと背中側など、ありえない方向へスペルイーターが伸びた（本人「あり得ない方向に飛んだりする」）。
        tugMouthInit = false;
        tugMouthVel = Vector3.zero;
        bendInit = false;   // 首振り（vortexBodyBend）の遅れ追従も同じく前回の位置を引きずっていた
        visualMouthCenter = castOriginWorld;
        visualMouthValid = false;
        castActive = true;

        // **渦が出た瞬間に体は自由になる。**
        // 拘束は溜めのぶんだけ。渦は世界に置かれて自分とは別に生きているのに、
        // 消えるまで棒立ちにされるのはアクションとして成立しない。
        // 置いてから横へ動ける＝置き場所と自分の位置を別々に選べる、が遊びになる。
        SetLocomotionLocked(false);

        // 出すのと同時に下がる。渦は castOriginWorld 基準で置かれるので、
        // 単押しなら体だけが下がって口はその場に残り、間合いが開く。
        BeginBackstep();

        // 跳び終わるまでは構えに入らない。ここを過ぎてもまだ押していたら長押し。
        stanceReadyAtUnscaled = Time.unscaledTime
            + (backstepOnCast ? Mathf.Max(0.05f, backstepSecondsUnscaled) : 0f);

        // ここが本体。判定 Box を「動く箱」モードで開く。
        // PlayerAbsorbResolver は AbsorbBoxBounds を読むだけなので、
        // 中身が毎フレーム動いてもそのまま A / B / T が回る。
        //
        // 向きも一緒に渡す。AABB だけ渡すと、斜めを向いた薄い箱が最大 5 倍に膨らんで
        // 「渦に入っていないのに成立する」が起きる。
        PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
            AbsorbCastSource.DrainHole, currentBoxCenter, castRotation, currentBoxSize);

        // 溜め中から手に付いていた渦をそのまま引き継ぐ。作り直すと一瞬消えて
        // 「手のとは別物が前に湧いた」に見える。
        if (visualInstance == null)
            SpawnVisual();

        if (playCastSfx)
        {
            SkillCastSfx.PlayRelease(origin, ReleaseVolumeScaled, releaseClipOverride);
            StartSustainLoop();
        }

        // ── 世界の側を反応させる ──
        //
        // エフェクトをどれだけ大きくしても、画面が静かなままだと
        // 「そこに絵が出た」で終わる。カメラが動いた瞬間に、
        // <b>世界がその出来事を受けた</b>ことになって重さが出る。
        // 大きくするより安く、そして確実に効く。
        if (castShakeAmplitude > 0.0001f)
            GameplayCameraShake.Impulse(castShakeAmplitude, castShakeSeconds);

        // 揺れが「衝撃」なら、こちらは「押し出した」の手応え。
        if (castKickDistance > 0.0001f)
            GameplayCameraShake.Kick(rotation * Vector3.forward, castKickDistance, castShakeSeconds);

        // 一瞬だけ世界を止める。エフェクトの大きさでは出せない「重さ」がここで出る。
        if (castHitStopSeconds > 0.001f)
            GameplayHitStop.Play(castHitStopSeconds, castHitStopTimeScale);

        // カメラを回り込ませる。<b>これが無いと、作った形は画面に一度も出ない。</b>
        // 追従カメラの真後ろからでは、前方へ伸びる技は短縮法で潰れて体に隠れる。
        BeginCastCameraFraming(fromCharge: false);

        // クールダウンは技が終わってから数え始める。ここでは触らない。
        Log($"ドレインホール 展開。lifetime={NetLifetimeSeconds:F2}s "
            + $"reach={travelDistanceMeters:F2}m");

        if (logAim)
        {
            // 「判定と絵の向きが違う」を切り分けるための一発ログ。
            // どのベクトルが横を向いているかで、原因が一意に決まる ――
            // 一度これで「絵 vs 判定 = 0.0°」と出て、向きではなく<b>形</b>の問題だと確定した。
            Vector3 castF = castRotation * Vector3.forward;
            Vector3 bodyF = transform.forward;
            Camera cam = PlayerAimUtility.ResolveAimCamera(aimCamera);
            Vector3 camF = cam != null ? cam.transform.forward : Vector3.zero;

            float castVsBody = Vector3.SignedAngle(bodyF, castF, Vector3.up);
            float castVsCam = cam != null ? Vector3.SignedAngle(camF, castF, Vector3.up) : 0f;

            Debug.Log(
                "[DrainHoleDBG] "
                + $"体の前={bodyF.ToString("F2")} / "
                + $"渦の向き={castF.ToString("F2")} / "
                + $"カメラ前={camF.ToString("F2")}\n"
                + $"  渦 vs 体 = {castVsBody:F1}°（正=右）  渦 vs カメラ = {castVsCam:F1}°\n"
                + $"  手={ResolveHandWorldPosition().ToString("F2")} "
                + $"起点={castOriginWorld.ToString("F2")} "
                + $"口={currentBoxCenter.ToString("F2")}\n"
                + $"  手→起点の横ズレ = "
                + $"{Vector3.Dot(castOriginWorld - ResolveHandWorldPosition(), castRotation * Vector3.right):F2}m",
                this);
        }
    }

    void EndCast()
    {
        bool wasActive = castActive;

        castActive = false;
        collapseStartedUnscaled = 0f;
        collapsedByAbsorb = false;

        // ここでは戻さない。判定が閉じただけで、渦はまだ還っている最中。
        // カメラと腕は TickCastLayerWeight が「絵が消えたとき」に一緒に解く。

        // 消すのではなく<b>還す</b>。出したものがそのまま腕へ巻き直るところまでが1つの動き。
        BeginVisualReturn();

        // 溜めから発動の終わりまでが1つの拘束。ここで初めて動けるようになる。
        if (wasActive)
        {
            SetLocomotionLocked(false);
            FadeOutCastLayer();

            // 技が終わってからクールダウンを数え始める。
            BeginCooldown();
        }
    }

    /// <summary>
    /// クールダウンを今から数え始める。
    ///
    /// 溜めの開始ではなく<b>技が終わってから</b>。開始で数えると、
    /// 溜めと押し出しの 1.3 秒ぶんがクールダウンの中に含まれてしまい、
    /// HUD の残り時間が 0 になった時点ではもう待ち終わっている、という食い違いが出る。
    /// キャンセル・中断のときも、その時点から数え始める（払いは免除しない）。
    /// </summary>
    /// <summary>最小版: 吸い取りの途中で引きちぎられた → 今から外しのクールタイム（2026-11-12）。</summary>
    public void ApplyMissCooldownNow()
    {
        _ateThisCast = false;
        if (castActive || charging) _tornThisCast = true;   // 食いついたまま技が続いていても、終わったときに外しのまま数える
        float seconds = SpellEaterMinimalRules.MissCooldownSeconds;
        _lastCooldownSeconds = seconds;
        cooldownUntilScaled = Time.time + seconds;
        Log($"引きちぎられた → クールタイム {seconds:F1}s");
        MissedOrTorn?.Invoke();
    }

    void RaiseMissedOrTorn() => MissedOrTorn?.Invoke();

    /// <summary>この技で何かを食べたか（見た目が「空を噛む」かどうかの判定に使う）。</summary>
    public bool AteThisCast => _ateThisCast;

    /// <summary>外した・引きちぎられた（HUD のしおれる演出用）。</summary>
    public static event System.Action MissedOrTorn;
    /// <summary>食べてクールタイムが 0 になった（HUD のふくらむ演出用）。</summary>
    public static event System.Action AteAndReady;

    void BeginCooldown()
    {
        // 最小版（2026-11-12 本人「外した時のクールタイムをもっと長くして、吸った時はクールタイム消そう」）:
        // 食べたら 0（食べた魔法がすぐ体＝口になる）／外したら長い（ほどいた触手が千切れて生え直すまで）
        float seconds = cooldownSeconds;
        bool tornNotified = _tornThisCast;   // 引きちぎられた時に MissedOrTorn はもう出した（しおれる演出が 2 回出ていた・2026-11-13 見回り）
        if (_tornThisCast) _ateThisCast = false;   // 吸い取りの途中で引きちぎられた技は外し
        if (SpellEaterMinimalRules.HitMissCooldown)
            seconds = _ateThisCast ? SpellEaterMinimalRules.AteCooldownSeconds : SpellEaterMinimalRules.MissCooldownSeconds;
        _tornThisCast = false;
        // 大輪（2026-11-13 夜）: 鞭噛みで外したら待ち 2 倍／噛み直しなら、ここで待たずに少しだけもう一度噛める
        if (AdjustCooldownForCapstones(ref seconds, _ateThisCast, tornNotified))
            return;
        _lastCooldownSeconds = seconds;
        cooldownUntilScaled = Time.time + seconds;
        Log(_ateThisCast ? $"食べた → クールタイム {seconds:F1}s" : $"外した → クールタイム {seconds:F1}s");
        if (SpellEaterMinimalRules.HitMissCooldown)
        {
            if (_ateThisCast) AteAndReady?.Invoke();
            else if (!tornNotified) MissedOrTorn?.Invoke();
        }
    }

    // ─────────────────────────────────────────────
    // 移動ロックと上半身レイヤー
    // ─────────────────────────────────────────────

    /// <summary>
    /// 溜め〜発動終了まで、移動も回転入力も止める。
    ///
    /// 向きはこちらが <see cref="TurnBodyTowardAim"/> で書くので、
    /// 移動側に回されると取り合いになる。
    /// </summary>
    void SetLocomotionLocked(bool locked)
    {
        if (locomotionLocked == locked)
            return;

        locomotionLocked = locked;
        PlayerSkillLocomotionLock.SetLocked(this, locked);
    }

    void ResolveCastLayer()
    {
        castLayerIndex = -1;
        if (animator == null || string.IsNullOrEmpty(castLayerName))
            return;

        for (int i = 0; i < animator.layerCount; i++)
        {
            if (animator.GetLayerName(i) != castLayerName)
                continue;

            castLayerIndex = i;
            animator.SetLayerWeight(i, 0f);
            return;
        }

        Debug.LogWarning(
            $"[{nameof(PlayerDrainHoleSkill)}] {name}: Animator にレイヤー '{castLayerName}' がありません。"
            + " キャストモーションは出ません（Base Layer の Trigger だけ動きます）。", this);
    }

    /// <summary>
    /// キャストレイヤーのウェイトを出し入れする。
    ///
    /// レイヤーのウェイトを常時 1 にして Empty ステートを置くと、
    /// Override なので<b>ボーンがバインドポーズに落ちる</b>（T ポーズ）。
    /// 使う瞬間だけ混ぜて、終わったら抜く。
    /// </summary>
    void TickCastLayerWeight()
    {
        if (animator == null || castLayerIndex < 0)
            return;

        // <b>渦が消えきるまで下ろさない。</b>
        // 以前は castActive が落ちた瞬間に抜き始めていたので、
        // 渦がまだ還っている最中に腕だけ先に下りていた。
        // 技の終わりは「判定が閉じたとき」ではなく「絵が消えたとき」。
        bool wantOn = charging || castActive || returningToHand;
        // スペルイーターは腕を出す姿勢への切り替えを少しゆっくり（11-20: 走りの前傾から直立へ一瞬で切り替わって硬く見えた）
        float fadeIn = SpellEaterMode && SpellEaterMinimalRules.Enabled ? Mathf.Max(castLayerFadeInSeconds, EatCastPoseFadeInSeconds) : castLayerFadeInSeconds;
        float fade = wantOn
            ? Mathf.Max(0.001f, fadeIn)
            : Mathf.Max(0.001f, castLayerFadeOutSeconds);

        float target = wantOn ? 1f : 0f;
        castLayerWeight = Mathf.MoveTowards(
            castLayerWeight, target, Time.unscaledDeltaTime / fade);

        animator.SetLayerWeight(castLayerIndex, castLayerWeight);

        // 構えポーズの旗。キャストのクリップは尺が有限なので、
        // これを立てておかないと維持の途中で腕を下ろしてしまう。
        //
        // <b>指を離したかどうかでは切らない。</b>
        // 以前は IsCastHeld() を条件に入れていたので、離した瞬間に腕が下りていた ――
        // 渦はまだ出ているのに構えだけ解ける、という「すぐ戻る」の正体。
        // 渦が出ている（還っている途中も含む）あいだは構えたままにする。
        SetHoldPose(castActive || returningToHand);

        // カメラの構えも同じ時計で解く。技が終わったと言えるのは、
        // 判定が閉じたときではなく<b>絵が消えたとき</b>。
        if (!wantOn && castFramingActive)
        {
            DrainHoleCastFraming.End();
            castFramingActive = false;
        }
    }

    void FadeOutCastLayer()
    {
        // 実際の抜きは TickCastLayerWeight がやる。ここは意図を明示するだけ。
    }

    /// <summary>
    /// 溜めをキャンセルするための回避入力。
    /// <see cref="PlayerDodgeController"/> と同じ取り方（Player/Crouch）に揃える。
    /// ここがズレると「回避は出たのに溜めが残る」「溜めは切れたのに回避しない」が起きる。
    /// </summary>
    bool WasDodgePressedThisFrame()
    {
        dodgeAction ??= ProjectInputActions.Crouch;
        return ProjectInputActions.WasPressedThisFrame(dodgeAction);
    }

    /// <summary>どのゲートで弾かれたかを1つ返す（デバッグ用）。</summary>
    string DescribeBlockReason()
    {
        if (!isActiveAndEnabled)
            return "コンポーネントが無効";
        if (!IsGranted)
            return "まだ拾っていない（スタート部屋の黒渦に触れる）";
        if (IsWaitingForGuide)
            return "獲得直後。操作ガイドを閉じるまで待つ";
        if (charging)
            return "もう溜めている";
        if (castActive)
            return "まだ渦が出ている";
        if (!PlayerInputModeState.AllowsCharacterMove)
            return "PlayerInputModeState が操作を受け付けていない（UI / カットシーン中など）";
        if (Time.time < cooldownUntilScaled)
            return $"クールダウン中 残り {CooldownRemainingSeconds:F2}s";
        if (blockWhileDodging && PlayerDodgeController.IsDodging)
            return "回避中（Block While Dodging を OFF にすれば出せる）";
        if (PlayerKnockbackController.IsKnockbackLockActive)
            return "ノックバック中";
        if (PlayerGameplayGates.SkillLocomotionLockActive)
            return "他スキルのロック中";
        if (OptionalPlayerCombatBridge.IsAttackMotionActive)
            return "攻撃モーション中";
        if (!HasStaminaToActivate)
            return $"スタミナ不足（発動に {activationStaminaCost:F0} 必要）";
        if (requireGrounded && !IsGrounded())
            return "接地していない（Require Grounded を OFF にすれば出せる）";

        return "不明";
    }

    /// <summary>
    /// 判定猶予（T）を網の寿命として使う。
    /// 囮側も同じ static を書くので、キャストのたびに上書きして取り違えを防ぐ。
    /// </summary>
    void ApplyTuningToState()
    {
        PlayerAbsorbState.AbsorbWindowSeconds = NetLifetimeSeconds;
        PlayerAbsorbState.AbsorbIFrameAfterSuccessSeconds = Mathf.Max(0f, iFrameAfterSuccessSeconds);
    }
}
