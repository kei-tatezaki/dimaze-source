using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>ゴロツキの AI（GorotsukiCombatAI）の「攻撃」部分: 攻撃の開始判断・攻撃の順番待ち（トークン）・噛みつきの判定・回転叩きつけと落下叩きつけ・攻撃のコルーチン・吸われたときの中断。フィールドと Unity のイベントは GorotsukiCombatAI.cs。</summary>
public partial class GorotsukiCombatAI
{
    /// <summary>噛みつき: 牙を開いて見せてから噛み合わせるまで止まる秒数（2026-11-15）。0 で前と同じ（牙と同時に噛む）。</summary>
    public static float BiteFangHoldSeconds = 0.35f;

    void BeginSpinSlam(Transform player)
    {
        float busy = _spinSlam.TotalBusySeconds;
        _nextAttackTime = Time.time + Mathf.Max(attackCooldownSeconds, busy + 0.3f);
        _attackLockUntil = Time.time + busy + 0.2f;
        StopAgent();
        _attackRoutine = StartCoroutine(SpinSlamRoutine(player));
    }

    // 上の床から飛び降りて叩きつける（2026-11-10 本人「上からPlayerに気づいたとき、上から落下攻撃をするようにしてほしい」）
    void BeginDropSlam(Transform player)
    {
        float busy = _spinSlam.DropBusySeconds(player);
        _nextAttackTime = Time.time + Mathf.Max(attackCooldownSeconds, busy + 0.3f);
        _attackLockUntil = Time.time + busy + 0.2f;
        StopAgent();
        _attackRoutine = StartCoroutine(DropSlamRoutine(player));
    }

    IEnumerator DropSlamRoutine(Transform player)
    {
        yield return _spinSlam.RunDrop(player);
        _attackRoutine = null;
    }

    IEnumerator SpinSlamRoutine(Transform player)
    {
        // 物理の攻撃なので奪える攻撃として名乗らない（BeginStealableAttack を呼ばない）
        yield return _spinSlam.Run(player);
        _attackRoutine = null;
    }

    /// <summary>
    /// 実際の当たり（meleeHitbox のコライダー）を自分のローカル前方に投影して、
    /// 「前方 near〜far m ・幅 width m」を出す。予兆をこれで作れば判定とズレない。
    /// コライダーが箱でない／付いていないときは false。
    /// </summary>
    bool TryGetHitboxFootprint(out float near, out float far, out float width)
    {
        near = far = width = 0f;
        if (meleeHitbox == null)
            return false;

        var box = meleeHitbox.GetComponent<BoxCollider>();
        if (box == null)
            return false;

        // 箱の8隅を自分のローカル空間へ移して、前後(z)と左右(x)の範囲を取る。
        // 子オブジェクトのオフセットや回転が入っていても正しく出る
        Vector3 c = box.center;
        Vector3 e = box.size * 0.5f;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        float maxAbsX = 0f;
        for (int i = 0; i < 8; i++)
        {
            var local = new Vector3(
                c.x + ((i & 1) == 0 ? -e.x : e.x),
                c.y + ((i & 2) == 0 ? -e.y : e.y),
                c.z + ((i & 4) == 0 ? -e.z : e.z));
            Vector3 world = box.transform.TransformPoint(local);
            Vector3 mine = transform.InverseTransformPoint(world);
            if (mine.z < minZ) minZ = mine.z;
            if (mine.z > maxZ) maxZ = mine.z;
            maxAbsX = Mathf.Max(maxAbsX, Mathf.Abs(mine.x));
        }

        near = Mathf.Max(0f, minZ);
        far = maxZ;
        width = maxAbsX * 2f;
        return far - near > 0.05f && width > 0.05f;
    }

    /// <summary>予兆を出したまま死ぬ・怯む・無効化されると、赤い形が床に残る。</summary>
    void DisposeTelegraph()
    {
        if (_activeTelegraph == null)
            return;
        _activeTelegraph.Dispose();
        _activeTelegraph = null;
    }

    void EnsureMeleeHitbox()
    {
        if (meleeHitbox == null)
            meleeHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);

        if (meleeHitbox != null)
        {
            // **プレハブで置かれているヒットボックスは動かさない。**
            // ここで固定値に上書きすると、体格の違う敵（蜘蛛は差し渡し 3.6 m）で
            // 判定が体の中にめり込み、予兆とも噛みつきアニメとも合わなくなる。
            // 下の固定値はあくまで「自前で作ったとき」の既定。
            meleeHitbox.ConfigureDealerRoot(transform);
            return;
        }

        var hitGo = new GameObject("MushroomMeleeHitbox");
        hitGo.transform.SetParent(transform, false);
        ConfigureMeleeHitboxTransform(hitGo.transform);

        var capsule = hitGo.AddComponent<CapsuleCollider>();
        ApplyMeleeHitboxShape(capsule);

        meleeHitbox = hitGo.AddComponent<MeleeDamageHitbox>();
        meleeHitbox.ConfigureDealerRoot(transform);
    }

    /// <summary>
    /// 扇形の予兆（telegraphRadius・telegraphHalfAngleDegrees）の中にプレイヤーが居れば噛む（2026-11-06）。
    /// 半径にはプレイヤーの体の太さぶん（0.35m）を足す。足元が扇に触れていれば当たる、という見え方に合わせる。
    /// </summary>
    void TryBitePlayerInSector()
    {
        Transform p = FindPlayer();
        if (p == null) return;
        Vector3 d = p.position - transform.position;
        if (Mathf.Abs(d.y) > 2f) return;
        d.y = 0f;
        float dist = d.magnitude;
        const float playerRadius = 0.35f;
        if (dist > telegraphRadius + playerRadius) return;
        if (dist > 0.6f)
        {
            Vector3 fwd = transform.forward; fwd.y = 0f;
            float ang = Vector3.Angle(fwd, d);
            // 扇の縁に体が触れていれば当たる（距離に応じて角度に余裕を足す）
            float slack = Mathf.Rad2Deg * Mathf.Atan2(playerRadius, Mathf.Max(0.1f, dist));
            if (ang > telegraphHalfAngleDegrees + slack) return;
        }
        Health h = p.GetComponentInChildren<Health>();
        if (h != null)
            meleeHitbox.TryApplyToPlayerExternally(h, p);
    }

    void ConfigureMeleeHitboxTransform(Transform hitTransform)
    {
        if (hitTransform == null)
            return;

        hitTransform.localPosition = meleeHitboxLocalPosition;
        hitTransform.localRotation = Quaternion.identity;
        hitTransform.localScale = Vector3.one;

        ApplyMeleeHitboxShape(hitTransform.GetComponent<CapsuleCollider>());
    }

    /// <summary>
    /// 噛みつきカプセルの形。**予兆（扇形）とここを必ずセットで動かすこと。**
    /// 片方だけ広げると「赤い扇の外なのに噛まれる」「扇の中なのに当たらない」になる。
    /// </summary>
    void ApplyMeleeHitboxShape(CapsuleCollider capsule)
    {
        if (capsule == null)
            return;

        capsule.isTrigger = true;
        capsule.direction = 2; // Z（前方向へ伸ばす）
        capsule.radius = meleeHitboxRadius;
        capsule.height = Mathf.Max(meleeHitboxLength, meleeHitboxRadius * 2f + 0.01f);
        capsule.center = Vector3.zero;
    }

    float ResolveAttackEngageRange()
    {
        float range = attackRange;
        if (UsingSpinChargeAttack)   // 魔力を吸い尽くされている間は突進しないので、突進の間合いを交戦距離に入れない（2026-11-13 見回り）
            range = Mathf.Max(range, spinCharge.CommitMaxDistance);

        // <b>ヘドロの射程も交戦距離に入れる。</b>
        // 入れないと、突進を持たない個体は噛みつきの間合い（既定 1.95m）まで
        // 詰めない限り攻撃の判断そのものが回らない ―― 遠距離技が死ぬ。
        if (useSludgeShotAttack)
            range = Mathf.Max(range, sludgeShotMaxDistance);

        return range;
    }

void TryBeginAttack(Transform player) => TryBeginAttack(player, ignoreSpinMinDistance: false);

    /// <summary>
    /// <paramref name="ignoreSpinMinDistance"/> は「もう下がれないので助走を諦める」ときだけ true。
    /// 常用すると予兆を見せ切る前に当たる突進になる。
    /// </summary>
    void TryBeginAttack(Transform player, bool ignoreSpinMinDistance)
    {
        if (Time.time < _nextAttackTime || _attackRoutine != null)
            return;
        if (spinCharge != null && spinCharge.IsBusy)
            return;
        // 同時に攻撃している敵が多いときは待つ（2026-11-11 案 D）。札を取ってから選び、結局何も始めなければすぐ返す（札を抱えたまま様子見しない）
        bool hadToken = EnemyAttackTokens.Holds(this);
        if (!TryTakeAttackToken())
            return;
        TryBeginAttackCore(player, ignoreSpinMinDistance);
        if (!IsAttackInProgress && !_walkingBack && !hadToken)
            EnemyAttackTokens.Release(this);
    }

    void TryBeginAttackCore(Transform player, bool ignoreSpinMinDistance)
    {

        // ヘドロ専用は突進にも噛みつきにも落とさない。どの経路から呼ばれてもここで止める。
        if (sludgeOnly)
        {
            if (CanUseSludgeShot(PlanarDistance(player.position)))
                BeginSludgeShot(player);
            return;
        }

        float dist = PlanarDistance(player.position);

        // <b>攻撃の選び方は距離で決める。突進を持っているかどうかとは別の話。</b>
        // 以前は噛みつきもヘドロも『突進 ON』の分岐の内側にあったので、
        // 突進を切った個体（通常ゴロツキ）はヘドロを持っているのに一度も撃たなかった。

        // **密着では突進を撃たず、近接振りで応じる。**
        // 突進は commitMinDistance より内側だと成立しないので、ここで下がるしかなくなる。
        // だが「プレイヤーが詰めたら敵が後ずさりするだけ」では戦闘が成立しない。
        // 近接を持たせることで、密着＝回避で捌く / 遠距離＝突進を受ける、と
        // プレイヤー側の道具も距離で役割が分かれる。
        //
        // ignoreSpinMinDistance は「下がりきれなかったので助走を諦める」経路なので、
        // そこから近接に落とすと後退した意味が消える。素直に突進させる。
        // 風の突進（突風突進）を持つ個体は、近くても噛みつかずに突進する（2026-10-16）。
        // 最初の敵で魔法陣を吸わせたいので、距離に関係なく魔法陣を出させる。
        bool windAnyRange = WindRushAtAnyRange;
        if (windAnyRange)
            ignoreSpinMinDistance = true;

        if (!windAnyRange && !ignoreSpinMinDistance && dist <= MeleeEngageDistance)
        {
            FaceTarget(player.position);
            _attackRoutine = StartCoroutine(AttackRoutine());
            return;
        }

        // 近くで噛みつきを引いていたら噛む／遠距離を引いていたら、離れ終わるまで撃たない（2026-10-21）
        if (windAnyRange && dist <= MeleeEngageDistance)
        {
            // 歩いて下がる版は、近くで噛むか下がって技かをここで引く（前は跳び退きの判定の中で引いていた）
            if (walkBackBeforeRanged && _closeDecision == CloseDecision.None)
                _closeDecision = Random.value < closeBiteChance ? CloseDecision.Bite : CloseDecision.Ranged;
            if (_closeDecision == CloseDecision.Bite)
            {
                _closeDecision = CloseDecision.None;
                FaceTarget(player.position);
                _attackRoutine = StartCoroutine(AttackRoutine());
                return;
            }
            // 遠距離を引いた: 離れ終わるまで撃たない（離れたら次のフレームで距離が開いて、ここを通らずに撃つ）
            if (_closeDecision == CloseDecision.Ranged && !walkBackBeforeRanged)
                return;
        }
        _closeDecision = CloseDecision.None;

        // 噛みつき以外の技の前に、見たまま歩いて約 10m 下がる（2026-11-13）。下がれなければそのまま技へ
        if (WantsWalkBack(dist) && BeginWalkBack(player))
            return;


        // ヘドロ発射は<b>近接と突進のあいだ</b>に挟む。
        //
        // 密着より手前に置くと、噛みつくべき距離で悠長に練り始める。
        // 突進より後ろに置くと、突進の射程（4.2〜9.5）がヘドロの射程を丸ごと含んでいるので
        // 一度も選ばれない ―― 突進が先に return してしまうため。
        //
        // ignoreSpinMinDistance は「下がりきれなかったので助走を諦める」経路なので、
        // そこからヘドロに逃がすと後退した意味が消える。素直に突進させる。
        if (!ignoreSpinMinDistance && CanUseSludgeShot(dist))
        {
            // <b>ここで BeginStealableAttack を呼んではいけない。</b>
            //
            // 呼ぶと溜めのあいだずっと ActiveAttackId が "SludgeShot" になる。
            // 近接の脅威は attackId を持たないので、判定側は敵の ActiveAttackId へ
            // フォールバックする（PlayerAbsorbResolver）―― つまり溜め中に
            // <b>噛みつきや突進の判定を吸っただけで、ヘドロを奪ったことにされる</b>。
            // 魔力を持たないはずの突進が、魔力のゲートを素通りしてしまう。
            //
            // 弾は自分で ID を持ち歩く（ConfigureStealAttackId）ので、
            // AI 側で立てる必要がそもそも無い。溜め中は何も名乗らないのが正しい。
            BeginSludgeShot(player);
            return;
        }

        // 回転叩きつけ。突進（魔法陣が出る）と取り合うので、確率で選ぶ（GorotsukiSpinSlam.chance）
        if (_spinSlam != null && _spinSlam.CanStart(dist))
        {
            BeginSpinSlam(player);
            return;
        }

        if (UsingSpinChargeAttack)
        {
            float commit = spinCharge.CommitMaxDistance;

            if (dist > commit)
                return;
            if (!spinCharge.TryBeginCharge(player, ignoreSpinMinDistance))
                return;

            // 突進が成立してから登録する。失敗した経路で ID を立てると、
            // 次に来る別の攻撃まで突進として奪われる。
            BeginStealableAttack(spinChargeAttackId);

            _nextAttackTime = Time.time + Mathf.Max(attackCooldownSeconds, spinCharge.AttackCooldownSeconds);
            _attackLockUntil = Time.time + 10f;
            _attackRoutine = StartCoroutine(WaitSpinChargeRoutine());
            return;
        }

        // 最後に残るのは噛みつき。噛みつきの間合いの外なら出さない（9m 先から空振りで噛んでいた・2026-11-13 見回り）
        if (dist > MeleeEngageDistance + 0.6f)
            return;
        FaceTarget(player.position);
        _attackRoutine = StartCoroutine(AttackRoutine());
    }

    /// <summary>
    /// 渦に飲まれた／吸収されたときに呼ばれる。
    ///
    /// <b>これが無いと同じ攻撃を無限に吸えた。</b>
    /// ドレインホールは押しっぱなしのあいだ、毎フレーム判定ウィンドウを開き直す
    /// （<see cref="PlayerDrainHoleSkill"/> の TickContinuousAbsorbWindow）。
    /// 成立しても<b>脅威そのものは消えない</b>ので、次のフレームも同じ弾が
    /// 候補として上がってきて、また成立して、またスキルを奪う ―― これが延々続く。
    ///
    /// 二度目を止めているのは「ウィンドウが閉じること」ではなく
    /// <b>飲まれた物が脅威でなくなること</b>のほう。
    /// つまり受け手が <see cref="EnemyRangedProjectile.DespawnForAbsorb"/> を
    /// 呼んで初めてループが切れる。ゴロツキはこのインターフェースを実装していなかったので、
    /// 誰も弾を消しに来なかった。
    ///
    /// ウィザードが同じ形（溜め→弾）で無事なのは、
    /// <see cref="WizardCombatAI"/> がこれを実装しているから。
    /// </summary>
    public void OnPlayerAbsorbedMyAttack(in EnemyAbsorbCancelInfo info)
    {
        // 飲まれた実体（弾／近接判定）を消す。ここがループを断つ本体。
        EnemyAbsorbCancelUtility.CancelDodgedInstance(in info);

        bool wasSludge = !string.IsNullOrEmpty(sludgeShotAttackId)
            && string.Equals(info.AttackId, sludgeShotAttackId, System.StringComparison.Ordinal);

        // 練っている最中に飲まれたら、攻撃ごと畳む。
        //
        // <b>弾を消すだけでは足りない。</b>まだ発射していない段階で飲まれた場合、
        // 消す弾が存在しないので上の1行は何もせず、コルーチンはそのまま走り続けて
        // 予定どおり弾を撃つ。プレイヤーから見ると「吸ったのに撃たれた」になる。
        //
        // 溜めの途中で口を差し出すのはリスクを取った読みなので、
        // そこは攻撃が潰れて当然の場面。
        if (wasSludge || _sludgeGlob != null)
        {
            AbortAttackRoutine();

            AbortSludgeShot();
            _attackLockUntil = 0f;

            // 立て直しの間を置く。即座に次を撃てると、飲んでも何も得しない。
            _nextAttackTime = Mathf.Max(_nextAttackTime, Time.time + absorbedGapSeconds);
            _nextSludgeShotTime = Mathf.Max(_nextSludgeShotTime, Time.time + absorbedGapSeconds);

            EnemyAbsorbCancelUtility.ShowConfusedMark(transform);
        }
    }

    /// <summary>
    /// 密着で突進の代わりに殴れる距離か。
    /// 距離だけを見る（クールダウンは見ない）。呼び出し側で意味が変わるため。
    /// </summary>
    bool CanUseCloseRangeMelee(float dist)
    {
        if (closeRangeMeleeMaxDistance <= 0f)
            return false;
        return dist <= closeRangeMeleeMaxDistance;
    }

    /// <summary>攻撃を始めてよいか（札を取る）。取れなければ少し待ってからもう一度聞く。</summary>
    bool TryTakeAttackToken()
    {
        if (EnemyAttackTokens.TryAcquire(this, attackTokenPool))
        {
            _attackTokenTakenAt = Time.time;
            return true;
        }
        _nextAttackTime = Time.time + Random.Range(0.35f, 0.6f);
        return false;
    }

    /// <summary>攻撃が終わって少したったら札を返す（毎フレーム）。</summary>
    void TickAttackTokenRelease()
    {
        if (!EnemyAttackTokens.Holds(this))
            return;
        if (IsAttackInProgress || _walkingBack)   // 歩いて下がっている間も札を持ち続ける（返すと、下がり終えた時に札なしで攻撃して 3 体以上が同時に来る・2026-11-13 見回り）
            return;
        if (Time.time - _attackTokenTakenAt < 0.5f)
            return;
        EnemyAttackTokens.Release(this);
    }

    /// <summary>
    /// 「今この攻撃を出している」を <see cref="EnemySkillRewardOnDeath"/> へ登録する。
    ///
    /// <b>これが無いとドレインホールが一切飲めない。</b>
    /// PlayerAbsorbResolver（requireMagicForDrainHole）の判定は二段で、
    /// 一段目が attackId の有無（剣の素振りを飲ませないための切り分け）。
    /// この敵はプレハブに skillReward を持っているのに BeginAttack を一度も呼んでおらず、
    /// ID が空のまま来るので、渦は仕様どおり全ての攻撃を素通りさせていた。
    ///
    /// <b>ID を通しても、飲めるとは限らない。</b>
    /// 二段目でその技の <see cref="PlayerSkillDefinition.carriesMagic"/> を見るので、
    /// 突進のような魔力を伴わない技はここを通っても渦には入らない
    /// （＝奪えない）。ID の登録は魔力の必要条件であって十分条件ではない。
    /// </summary>
    void BeginStealableAttack(string attackId)
    {
        if (string.IsNullOrEmpty(attackId))
            return;

        EnemySkillRewardOnDeath reward = ResolveSkillReward();
        if (reward != null)
            reward.BeginAttack(attackId);
    }

    void EndStealableAttack(string attackId)
    {
        if (string.IsNullOrEmpty(attackId))
            return;

        EnemySkillRewardOnDeath reward = ResolveSkillReward();
        if (reward != null)
            reward.EndAttack(attackId);
    }

    /// <summary>
    /// 攻撃のコルーチンを途中で止める（よろけ・逃走・徘徊へ戻る・無効化・ヘドロを飲まれた）。
    /// 止めると EndStealableAttack まで届かないので、「今この攻撃を出している」もここで消す
    /// （残ると、攻撃していないのに噛みつきを吸っただけで魔力技を奪えた・2026-11-13 見回り）。
    /// </summary>
    void AbortAttackRoutine()
    {
        if (_attackRoutine != null)
        {
            StopCoroutine(_attackRoutine);
            _spinSlam?.Abort();
            _attackRoutine = null;
        }
        ResolveSkillReward()?.ClearActiveAttack();
    }

    EnemySkillRewardOnDeath ResolveSkillReward()
    {
        if (_skillReward == null)
            _skillReward = EnemySkillRewardOnDeath.FindOn(transform);
        return _skillReward;
    }

    IEnumerator AttackRoutine()
    {
        float animSpeed = Mathf.Clamp(attackAnimationSpeed, 0.25f, 1.5f);
        float timeScale = 1f / animSpeed;
        float lockSeconds = attackLockSeconds * timeScale;
        float hitDelay = attackHitDelaySeconds * timeScale;
        float hitDuration = attackHitDurationSeconds * timeScale;
        // 振り終わりまで次の攻撃を出さない（空振り連打を防ぐ）
        float cooldown = Mathf.Max(attackCooldownSeconds, lockSeconds + 0.15f);

        _nextAttackTime = Time.time + cooldown;
        _attackLockUntil = Time.time + lockSeconds;

        // 既定では空＝奪えない。噛みつきはただの振りなので答えは回避、という切り分け。
        BeginStealableAttack(meleeAttackId);

        if (animator != null && animator.isActiveAndEnabled)
        {
            _attackAnimatorRestoreSpeed = animator.speed;
            animator.speed = animSpeed;
            _attackAnimatorSlowed = true;
            if (_hasAttackTrigger)
                animator.SetTrigger(_attackTriggerId);
        }

        // 予兆。溜めの間に 0→1 で満ち、満タンと同時に判定が出る（ボディプレスと同じ契約）
        EnemyExpandingRangeTelegraph telegraph = null;
        float rectNear = 0f;   // 矩形予兆のとき、根元が自分から何 m 前か
        bool sectorTelegraph = false;   // 扇形の予兆を出したか（出したら当たりも扇で見る）
        if (showMeleeTelegraph)
        {
            if (telegraphFromHitbox && TryGetHitboxFootprint(out float near, out float far, out float width))
            {
                rectNear = near;
                telegraph = EnemyExpandingRangeTelegraph.SpawnRectangle(
                    transform.position + transform.forward * near,
                    transform.forward,
                    far - near,
                    width,
                    telegraphOutlineColor,
                    telegraphFillColor);
            }
            else
            {
                sectorTelegraph = true;
                telegraph = EnemyExpandingRangeTelegraph.SpawnSector(
                    transform.position,
                    transform.forward,
                    telegraphRadius,
                    telegraphHalfAngleDegrees,
                    telegraphOutlineColor,
                    telegraphFillColor);
            }
            _activeTelegraph = telegraph;
        }

        float windupElapsed = 0f;
        while (windupElapsed < hitDelay)
        {
            Transform face = FindPlayer();
            if (face != null)
                FaceTarget(face.position, attackWindupTurnDegreesPerSecond);

            if (telegraph != null)
            {
                // 向き直りに追従させる。予兆と実際の当たりがズレないため。
                // 矩形は「根元の中心」を渡す約束なので、扇形とは基準点が違う
                telegraph.SetWorldPose(
                    transform.position + transform.forward * rectNear,
                    transform.forward);
                telegraph.SetFill01(hitDelay > 0.001f ? Mathf.Clamp01(windupElapsed / hitDelay) : 1f);
            }

            windupElapsed += Time.deltaTime;
            yield return null;
        }

        if (telegraph != null)
        {
            telegraph.Dispose();
            telegraph = null;
            _activeTelegraph = null;
        }

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform) || (health != null && health.IsDead))
        {
            RestoreAttackAnimatorSpeed();
            DisposeTelegraph();
            _attackRoutine = null;
            yield break;
        }

        Transform player = FindPlayer();
        if (player != null)
            FaceTarget(player.position);

        // 牙を開いて見せ、少し止まってから噛む（2026-11-15 本人「牙を出してすぐに噛むんじゃなくて少し止まる様にすればいいんじゃない？」）。
        // 牙が閉じる瞬間と当たりが出る瞬間はそろえる（ずらすと「当たってないのに噛む音がする」になる）。
        // 止まっている間は向きも体も動かさない（ここで追いかけると避けても当たる）
        float fangHold = BiteFangHoldSeconds;
        if (attackVfxPrefab != null)
        {
            Vector3 pos = transform.position
                          + transform.forward * attackVfxForward
                          + Vector3.up * attackVfxHeight;
            BiteFangsVfx.PlayWithHold(attackVfxPrefab, pos, transform.rotation, attackVfxScale, fangHold);
        }
        if (fangHold > 0f)
        {
            float animSpeedBefore = animator != null ? animator.speed : 1f;
            if (animator != null && animator.isActiveAndEnabled) animator.speed = 0.05f;   // 構えたまま止まる
            float held = 0f;
            while (held < fangHold)
            {
                if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform) || (health != null && health.IsDead))
                    break;
                _attackLockUntil = Mathf.Max(_attackLockUntil, Time.time + 0.1f);
                held += Time.deltaTime;
                yield return null;
            }
            if (animator != null && animator.isActiveAndEnabled) animator.speed = animSpeedBefore;
            if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform) || (health != null && health.IsDead))
            {
                RestoreAttackAnimatorSpeed();
                _attackRoutine = null;
                yield break;
            }
        }

        meleeHitbox?.BeginMeleeHitWindow();
        float hitElapsed = 0f;
        bool shookForThisBite = false;
        while (hitElapsed < hitDuration)
        {
            // 振り始めた後まで追従させると、避けても当たる「吸い付く攻撃」になる
            if (attackActiveTurnDegreesPerSecond > 0f)
            {
                player = FindPlayer();
                if (player != null)
                    FaceTarget(player.position, attackActiveTurnDegreesPerSecond);
            }

            // 2026-11-06 本人「赤い範囲に入ってるのに喰らわない」: 扇形の予兆を出した噛みつきは、当たりも同じ扇で見る。
            // 噛みつきのカプセルは扇より細く短いので、扇の端では見た目どおりに当たらなかった。
            if (sectorTelegraph && meleeHitbox != null && !meleeHitbox.DamagedAnyTargetThisWindow)
                TryBitePlayerInSector();

            // 噛みついた手応え。空振りでは鳴らさないので、画面が鳴りっぱなしにならない。
            if (!shookForThisBite && meleeHitbox != null && meleeHitbox.DamagedAnyTargetThisWindow)
            {
                shookForThisBite = true;
                PlayMeleeHitCameraFeedback();
            }

            hitElapsed += Time.deltaTime;
            yield return null;
        }
        meleeHitbox?.EndMeleeHitWindow();

        // **振り終わるまで動かない。**
        // ロックを秒数だけで持つと、クリップ長・再生速度・遷移の exitTime を触るたびにズレて
        // 「歩きモーションが出ていないのに滑って移動する」に戻る。ステートそのものを見て待つ。
        if (waitForAttackAnimationEnd && animator != null && animator.isActiveAndEnabled)
        {
            float guard = 0f;
            while (guard < maxAttackAnimationWaitSeconds)
            {
                if (health != null && health.IsDead)
                    break;

                AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
                bool stillAttacking = st.IsName(attackStateName) || animator.IsInTransition(0);
                if (!stillAttacking)
                    break;

                // 抜けるまで毎フレーム延長する
                _attackLockUntil = Time.time + 0.08f;
                guard += Time.deltaTime;
                yield return null;
            }

            // 振りが伸びたぶん次の攻撃も後ろへずらす（振り終わり直後に連打させない）
            _nextAttackTime = Mathf.Max(_nextAttackTime, Time.time + 0.15f);
        }

        EndStealableAttack(meleeAttackId);
        RestoreAttackAnimatorSpeed();
        _attackRoutine = null;
    }

    /// <summary>噛みつきが実際に入った瞬間のカメラ。</summary>
    void PlayMeleeHitCameraFeedback()
    {
        if (!shakeCameraOnMeleeHit)
            return;

        GameplayCameraShake.Impulse(
            meleeHitShakeAmplitude,
            meleeHitShakeSeconds,
            30f,
            meleeHitShakeRotationDegrees);

        if (meleeHitCameraKick > 0.001f)
            GameplayCameraShake.Kick(transform.forward, meleeHitCameraKick, meleeHitShakeSeconds);
    }

    void RestoreAttackAnimatorSpeed()
    {
        if (!_attackAnimatorSlowed)
            return;

        _attackAnimatorSlowed = false;
        if (animator != null)
            animator.speed = _attackAnimatorRestoreSpeed;
    }
}
