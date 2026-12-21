using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>ゴロツキの AI（GorotsukiCombatAI）の「ヘドロ発射」部分: 遠距離のヘドロ弾の溜め・予兆の道筋・発射・音・中断。フィールドと Unity のイベントは GorotsukiCombatAI.cs。</summary>
public partial class GorotsukiCombatAI
{
    // ── ヘドロ発射 ────────────────────────────────────────────────
    //
    // <b>この敵に渦の使い道を与えるための技。</b>
    // 噛みつきは ID が空、突進は魔力を持たないので、どちらも渦は素通りさせる。
    // 何か1つ飲める攻撃が無いと、ゴロツキ戦でドレインホールは置物になる。
    //
    // 山なりにするのは3つとも同じ理由に行き着く:
    //   遅い（練り 0.85 + 間 0.12 + 滞空 1.0 ≒ 2秒）ので見てから口を置ける
    //   上から降ってくるので、渦の上下照準が初めて意味を持つ
    //   落下点が動かない（先読みしない）ので、避けるのも飲むのも常に選択でいられる
    //
    // <b>アニメーションは足していない。</b>顔の前に現れる塊そのものが溜めなので、
    // 体は突っ立ったままでよい。増えるのは玉1つで、リグには触らない。

    /// <summary>
    /// ヘドロ発射を始める。クールダウンと硬直の押さえはここに集める
    /// （通常の選択経路とヘドロ専用の経路で値がずれないように）。
    /// </summary>
    void BeginSludgeShot(Transform player)
    {
        float busySeconds = sludgeChargeSeconds + sludgeReleaseDelaySeconds;
        _nextSludgeShotTime = Time.time + sludgeShotCooldownSeconds;
        _nextAttackTime = Time.time + Mathf.Max(attackCooldownSeconds, busySeconds + 0.3f);

        // 突進の +10f と違って、こちらは尺が分かっているので実際の長さで押さえる。
        // 長すぎる保険を置くと、コルーチンが途中で止められたとき棒立ちが残る。
        _attackLockUntil = Time.time + busySeconds + 0.15f;

        _attackRoutine = StartCoroutine(SludgeShotRoutine(player));
    }

    /// <summary>
    /// ヘドロ専用の追跡。<b>射程に留まって撃つ</b>だけを行う。
    ///
    /// 近すぎる → 下がる（通常の後退と同じ動き。下がる先は sludgeShotMinDistance + backOffExtraMargin）
    /// 射程内   → 止まってプレイヤーを向き、撃てるときに撃つ
    /// 遠すぎる → 射程の少し内側まで寄る
    ///
    /// 射程内でクールダウン中に寄ってこないのが要点。寄ってくると、撃つ前に密着して
    /// 結局下がる、を繰り返すだけの敵になる。
    /// </summary>
    void TickChaseSludgeOnly(Transform player, float dist)
    {
        if (_attackRoutine != null)
        {
            EndBackOff();
            agent.isStopped = true;
            return;
        }

        // 一度下がり始めたら余裕ぶんまで下がる（境界で揺れないため。通常の後退と同じ考え方）。
        float keepOut = _backingOff
            ? sludgeShotMinDistance + backOffExtraMargin
            : sludgeShotMinDistance;
        if (dist < keepOut)
        {
            TickBackOff(player);
            return;
        }
        EndBackOff();

        if (Time.time >= _nextAttackTime && CanUseSludgeShot(dist))
        {
            agent.isStopped = true;
            FaceTarget(player.position);
            BeginSludgeShot(player);
            return;
        }

        float approachUntil = Mathf.Max(sludgeShotMinDistance + 0.5f, sludgeShotMaxDistance - 1f);
        if (dist > approachUntil)
        {
            agent.isStopped = false;
            agent.speed = chaseSpeed;
            agent.stoppingDistance = Mathf.Max(ResolveBodyStandoffFloor(), Mathf.Max(0.35f, approachUntil - 0.5f));
            agent.SetDestination(player.position);
            return;
        }

        agent.isStopped = true;
        FaceTarget(player.position);
    }

    bool CanUseSludgeShot(float planarDistance)
    {
        if (!useSludgeShotAttack)
            return false;
        if (Time.time < _nextSludgeShotTime)
            return false;

        return planarDistance >= sludgeShotMinDistance
            && planarDistance <= sludgeShotMaxDistance;
    }

    /// <summary>
    /// 塊を出す位置。口オブジェクトがあればそれを使う ――
    /// 体の子に置いてあるので、体格が変わっても勝手に付いてくる。
    /// 無ければ従来どおり数値のオフセットだが、そちらにも体格倍率を掛ける。
    /// </summary>
    Vector3 ResolveSludgeMuzzlePosition()
    {
        if (sludgeMuzzleAnchor != null)
            return sludgeMuzzleAnchor.position;

        float k = SludgeBodyScale;
        return transform.position
            + Vector3.up * (sludgeMuzzleHeight * k)
            + transform.forward * (sludgeMuzzleForward * k);
    }

    System.Collections.IEnumerator SludgeShotRoutine(Transform player)
    {
        // StopCoroutine は finally を走らせないので、後片付けを try/finally だけに
        // 任せてはいけない。この AI の中断経路（OnDisable / スタン / 逃走 / 巡回復帰）
        // からも ClearSludgeGlob() を呼んでいる。ここの finally は
        // 「最後まで走った」「yield break した」場合のぶんだけを受け持つ。
        try
        {
            SpawnSludgeGlob();
            BeginSludgeChargeAudio();
            _sludgeCharging = true;

            // 「これは渦で飲める」の予告。溜めの最初から出す。
            //
            // 攻撃 ID は立てない（近接の脅威が ActiveAttackId にフォールバックして
            // 突進や噛みつきまで魔力技として奪えてしまうため）。
            // だが予告だけは要るので、ID と切り離した口を使う。
            ResolveSkillReward()?.BeginAbsorbableTellOnly();

            _sludgeAimPoint = ResolveSludgeAimPoint(player);
            BeginSludgeTelegraph(_sludgeAimPoint);

            bool locked = false;
            float elapsed = 0f;
            float charge = Mathf.Max(0.1f, sludgeChargeSeconds);
            while (elapsed < charge)
            {
                if (player == null || IsSludgeInterrupted())
                    yield break;

                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / charge);

                // <b>いつ来るかを床で見せる。</b>溜めの最初から塗りを進めておくと、
                // 『もう来る／まだ来ない』が敵のモーションを見ずに読める ――
                // 三人称で敵が画面の外にいても、足元の輪だけで避ける準備ができる。
                SetSludgeTelegraphFill(elapsed);

                // <b>狙いは途中で固定する。</b>
                // 最後まで追い続けると輪が足元から離れず、避ける手が存在しない攻撃になる。
                // ここで止めることで、残りの溜め＋滞空が「逃げるための時間」に変わる。
                if (!locked && u >= sludgeAimLockAt01)
                {
                    locked = true;
                    LockSludgeTelegraph();
                }

                if (!locked)
                {
                    _sludgeAimPoint = ResolveSludgeAimPoint(player);
                    UpdateSludgeTelegraph(_sludgeAimPoint);
                }

                // 滑らかに立ち上げて止める。線形で膨らむと機械的に見える。
                float eased = u * u * (3f - 2f * u);

                // 練っている最中の脈動。等速で膨らむだけの玉は「増えていく数値」に見えるが、
                // 脈が入ると生き物が絞り出しているものになる。
                float pulse = 1f + 0.07f * Mathf.Sin(Time.time * 11f);

                FaceTarget(_sludgeAimPoint, attackWindupTurnDegreesPerSecond);
                UpdateSludgeGlob(
                    Mathf.Lerp(sludgeStartScale, sludgeEndScale, eased) * pulse * SludgeBodyScale);
                yield return null;
            }

            if (!locked)
                LockSludgeTelegraph();

            UpdateSludgeGlob(sludgeEndScale * SludgeBodyScale);

            float wait = 0f;
            while (wait < sludgeReleaseDelaySeconds)
            {
                if (player == null || IsSludgeInterrupted())
                    yield break;

                wait += Time.deltaTime;
                SetSludgeTelegraphFill(charge + wait);
                FaceTarget(_sludgeAimPoint, attackWindupTurnDegreesPerSecond);
                yield return null;
            }

            if (player == null || IsSludgeInterrupted())
                yield break;

            _sludgeCharging = false;
            FireSludgeGlob();
        }
        finally
        {
            EndStealableAttack(sludgeShotAttackId);

            // 発生を止めるだけ。飛んでいる破片は最後まで吸い込ませる ――
            // 全部消すと、放った瞬間に画面から光が突然抜ける。
            ResolveSkillReward()?.EndAbsorbableTellOnly();

            StopSludgeChargeAudio();
            DisposeSludgeTelegraph();

            // 練った塊は必ず消す。飛ばせなかったときも同じ ――
            // 顔の前に残ると、次に構えたとき二重に現れる。
            ClearSludgeGlob();

            _attackRoutine = null;
            _attackLockUntil = 0f;
        }
    }

    bool IsSludgeInterrupted() =>
        EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform)
        || (health != null && health.IsDead);

    void SpawnSludgeGlob()
    {
        ClearSludgeGlob();

        _sludgeGlob = CreateSludgeVisual(sludgeStartScale * SludgeBodyScale, out _sludgeGlobVfx);
        if (_sludgeGlob == null)
            return;

        _sludgeGlob.name = "Gorotsuki_SludgeCharge";

        // 体の子にする。練っている間に向きを変えても、塊は顔の前に付いてくる。
        // 本体が消えたときに置き去りにならないのも、子にしている理由。
        _sludgeGlob.transform.SetParent(transform, false);

        // <b>体の Scale はここで打ち消す。</b>
        // 継承したままだと、練っている塊だけが体格ぶん<b>二重に</b>膨らみ、
        // 放った瞬間に飛ぶ弾（体の外に出るので等倍）と大きさが食い違う ――
        // 「練った物がそのまま飛んだ」という一続きの動きが切れてしまう。
        // 体格ぶんの拡大は SludgeBodyScale 一箇所だけが持つ。
        _sludgeGlobInverseBodyScale = ResolveInverseLossyScale(transform);
        _sludgeGlob.transform.localScale = Vector3.one * _sludgeGlobInverseBodyScale;
    }

    void UpdateSludgeGlob(float scale)
    {
        if (_sludgeGlob == null)
            return;

        _sludgeGlob.transform.position = ResolveSludgeMuzzlePosition();

        float diameter = Mathf.Max(0.01f, scale);

        // 手続き生成の塊は自分でうねるので、大きさだけ渡す（localScale を直接触ると
        // うねりの計算と喧嘩して、脈動が毎フレーム潰される）。
        // 渡す値は<b>ワールドのメートル</b>。体の Scale は生成時に打ち消してある。
        if (_sludgeGlobVfx != null)
            _sludgeGlobVfx.SetDiameter(diameter);
        else
            _sludgeGlob.transform.localScale = Vector3.one * (diameter * _sludgeGlobInverseBodyScale);
    }

    /// <summary>
    /// 親の合成 Scale を打ち消す係数。均等スケール前提で Y だけ見る ――
    /// 軸ごとに違うスケールの体は、そもそも塊がラグビーボールになるので想定しない。
    /// </summary>
    static float ResolveInverseLossyScale(Transform parent)
    {
        if (parent == null)
            return 1f;

        return 1f / Mathf.Max(0.0001f, Mathf.Abs(parent.lossyScale.y));
    }

    void ClearSludgeGlob()
    {
        _sludgeCharging = false;
        _sludgeGlobVfx = null;
        _sludgeGlobInverseBodyScale = 1f;

        if (_sludgeGlob == null)
            return;

        Destroy(_sludgeGlob);
        _sludgeGlob = null;
    }

    /// <summary>
    /// 塊の見た目を作る。プレハブが無ければ発光する球を1つ組む。
    /// 手続き生成の逃げ道を持たせるのは、アセットが揃う前でも
    /// 技として成立するかを触って確かめられるようにするため。
    /// </summary>
    GameObject CreateSludgeVisual(float diameter, out SludgeGlobVfx vfx)
    {
        vfx = null;

        if (sludgeGlobVisualPrefab != null)
        {
            GameObject instance = Instantiate(sludgeGlobVisualPrefab);
            instance.transform.localScale = Vector3.one * diameter;
            foreach (Collider col in instance.GetComponentsInChildren<Collider>(true))
                col.enabled = false;

            // プレハブ側が自前でうねるなら、そちらに大きさを渡す。
            vfx = instance.GetComponentInChildren<SludgeGlobVfx>(true);
            if (vfx != null)
            {
                instance.transform.localScale = Vector3.one;
                vfx.SetDiameter(diameter);
            }

            return instance;
        }

        // 手続き生成。球1つでは弾にしか見えないので、うねる膜と芯と雫を持つ
        // SludgeGlobVfx に任せる（作りと理由はそちらの説明に書いてある）。
        var go = new GameObject("SludgeGlob");
        vfx = go.AddComponent<SludgeGlobVfx>();
        vfx.SetColors(
            new Color(sludgeGlobColor.r, sludgeGlobColor.g, sludgeGlobColor.b, 0.78f),
            Color.Lerp(sludgeGlobColor, new Color(0.85f, 1f, 0.35f, 1f), 0.6f));
        vfx.SetDiameter(diameter);
        return go;
    }

    /// <summary>
    /// 狙点を解く。<b>床に落として返す。</b>
    ///
    /// プレイヤーの座標をそのまま使うと、相手が段差の上や斜面にいるとき
    /// 輪が空中に浮いたり床に埋まったりする。予兆は床の上に無いと読めない。
    /// </summary>
    Vector3 ResolveSludgeAimPoint(Transform player)
    {
        if (player == null)
            return _sludgeAimPoint;

        Vector3 point = player.position;
        if (player.TryGetComponent(out CharacterController cc))
        {
            point = player.TransformPoint(cc.center);
            point.y -= cc.height * 0.5f;
        }

        if (Physics.Raycast(point + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 6f,
                ~0, QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
        }

        return point + Vector3.up * sludgeAimVerticalOffset;
    }

    void BeginSludgeTelegraph(Vector3 aimPoint)
    {
        if (!sludgeShowLandingTelegraph || sludgeAreaRadius <= 0.01f)
            return;

        DisposeSludgeTelegraph();

        // 輪の半径は<b>実際に当たる半径そのもの</b>を渡す。
        // ここを見やすさのために膨らませると、予兆が嘘になる。
        _sludgeTelegraphFill01 = 0f;
        _sludgeTelegraph = EnemyExpandingRangeTelegraph.SpawnCircle(
            ResolveSludgeTelegraphGround(aimPoint),
            SludgeAreaRadius,
            sludgeTelegraphTrackingColor,
            SludgeTelegraphFillColor(sludgeTelegraphTrackingColor));

        // 当たる場所は<b>最初のフレームから全部見せる</b>。
        // 塗りが満ちるのを待たせると、範囲が分かるのが避け始める時刻より後になる。
        _sludgeTelegraph.EnableRangeBackdrop(sludgeTelegraphRangeTint);
        _sludgeTelegraph.SetFill01(0f);

        SpawnSludgeLane(aimPoint);
    }

    /// <summary>
    /// 自分から着弾点までの床に帯を敷く。<b>通り道の予告。</b>
    ///
    /// 塊は山なりに飛ぶので、落ちる前にも当たる ――
    /// 手前に立っていれば上がっていく途中の塊に、奥にいれば落ちてくる塊にぶつかる。
    /// 輪だけだと『輪の外にいたのに当たった』が起き、予兆そのものが信用されなくなる。
    /// </summary>
    void SpawnSludgeLane(Vector3 aimPoint)
    {
        if (!sludgeShowFlightLane)
            return;

        Vector3 near = ResolveSludgeLaneNearEdge(aimPoint);
        Vector3 forward = aimPoint - near;
        forward.y = 0f;
        float length = forward.magnitude;
        if (length < 0.3f)
            return;

        // FullTintPulse: 帯の内側を薄く塗ったまま、貯まるほど縁が濃くなる。
        // 手前から塗るモード（NearToFar）にすると『塗った所までが危ない』と読まれるが、
        // 実際は帯のどこにいても当たりうるので、最初から全長を見せる。
        _sludgeLaneTelegraph = EnemyExpandingRangeTelegraph.SpawnRectangle(
            near,
            forward,
            length,
            sludgeLaneWidth * SludgeBodyScale,
            sludgeTelegraphTrackingColor,
            SludgeTelegraphFillColor(sludgeTelegraphTrackingColor),
            EnemyExpandingRangeTelegraph.RectTelegraphFillMode.FullTintPulse);
        _sludgeLaneTelegraph.SetFill01(0f);
    }

    /// <summary>帯の手前端。<b>輪と同じ高さに置く</b>（床で輪と繋がって見えるように）。</summary>
    Vector3 ResolveSludgeLaneNearEdge(Vector3 aimPoint) =>
        new Vector3(
            transform.position.x,
            ResolveSludgeTelegraphGround(aimPoint).y,
            transform.position.z);

    /// <summary>
    /// 予兆を置く高さ。
    ///
    /// <b>狙点は床ではなくプレイヤーの腰の高さ（sludgeAimVerticalOffset）。</b>
    /// 弾を足元へ落とすと床に刺さるので上げてあるのだが、そのまま輪や帯を置くと
    /// 床から浮いた赤い板になり、どこに落ちるのか読めなくなる（影と重ならない）。
    /// 予兆は床に置き、当たり判定は今までどおり狙点で解く ――
    /// 範囲の判定は高さを無視して XZ で測るので、下げても当たり方は変わらない。
    /// </summary>
    Vector3 ResolveSludgeTelegraphGround(Vector3 aimPoint) =>
        new Vector3(aimPoint.x, aimPoint.y - sludgeAimVerticalOffset, aimPoint.z);

    void UpdateSludgeLane(Vector3 aimPoint)
    {
        if (_sludgeLaneTelegraph == null)
            return;

        Vector3 near = ResolveSludgeLaneNearEdge(aimPoint);
        Vector3 forward = aimPoint - near;
        forward.y = 0f;
        float length = forward.magnitude;
        if (length < 0.3f)
            return;

        _sludgeLaneTelegraph.SetWorldPose(near, forward);
        _sludgeLaneTelegraph.SetRectangleLength(length);
    }

    /// <summary>
    /// 輪の色から塗りの色を作る。<b>暗くするのではなく薄くする。</b>
    /// 掛け算で暗くすると赤が黒へ寄って、床の影と区別が付かなくなる。
    /// </summary>
    static Color SludgeTelegraphFillColor(Color outline)
    {
        Color c = outline;
        c.a = Mathf.Clamp01(outline.a * 0.75f);
        return c;
    }

    /// <summary>溜め開始からの経過で貯まり具合を進める。巻き戻さない。</summary>
    void SetSludgeTelegraphFill(float elapsedSinceChargeStart)
    {
        _sludgeTelegraphFill01 = Mathf.Clamp01(elapsedSinceChargeStart / SludgeTelegraphTotalSeconds);
        _sludgeTelegraph?.SetFill01(_sludgeTelegraphFill01);
        _sludgeLaneTelegraph?.SetFill01(_sludgeTelegraphFill01);
    }

    void UpdateSludgeTelegraph(Vector3 aimPoint)
    {
        _sludgeTelegraph?.SetWorldCenter(ResolveSludgeTelegraphGround(aimPoint));
        UpdateSludgeLane(aimPoint);
    }

    /// <summary>
    /// 狙いが固まったことを色で伝える。
    /// 輪が止まるだけでは「たまたま止まっている」と区別がつかないので、
    /// 見た目そのものを変えて『もう決まった＝動け』を明示する。
    /// </summary>
    void LockSludgeTelegraph()
    {
        if (_sludgeTelegraph == null)
            return;

        // <b>出し直さない。</b>作り直すと貯まり具合が 0 に戻って、
        // 「もう狙いは決まった」を伝えた瞬間に「まだ来ない」と読ませてしまう。
        _sludgeTelegraph.SetWorldCenter(ResolveSludgeTelegraphGround(_sludgeAimPoint));
        _sludgeTelegraph.SetColors(
            sludgeTelegraphLockedColor,
            SludgeTelegraphFillColor(sludgeTelegraphLockedColor));

        _sludgeLaneTelegraph?.SetColors(
            sludgeTelegraphLockedColor,
            SludgeTelegraphFillColor(sludgeTelegraphLockedColor));
    }

    void DisposeSludgeTelegraph()
    {
        _sludgeTelegraph?.Dispose();
        _sludgeTelegraph = null;
        _sludgeLaneTelegraph?.Dispose();
        _sludgeLaneTelegraph = null;
        _sludgeTelegraphFill01 = 0f;
    }

    void FireSludgeGlob()
    {
        Vector3 origin = ResolveSludgeMuzzlePosition();
        Vector3 aimPoint = _sludgeAimPoint;

        // 練った塊はここで消える。同じ大きさ・同じ色の弾が同じ場所から飛び出すので、
        // 見た目には「練った物がそのまま飛んだ」1つの動きに繋がる。
        ClearSludgeGlob();

        var globObject = new GameObject("Gorotsuki_SludgeGlob");
        globObject.transform.position = origin;

        // ランのルート直下に置く。本体が倒れても弾が道連れにならないようにするため。
        Transform lootParent = DungeonRunLootRoot.Resolve(transform);
        if (lootParent != null)
            globObject.transform.SetParent(lootParent, true);

        StopSludgeChargeAudio();
        if (sludgeFireClip != null)
        {
            CombatOneShotAudio.PlayAtPoint(
                sludgeFireClip, origin, sludgeFireVolume,
                sludgeFirePitch * 0.96f, sludgeFirePitch * 1.04f);
        }

        // 発射にも濡れた層を重ねる。重い押し出し音だけだと石を投げた音になる。
        if (sludgeWetLayerClip != null && sludgeWetFireVolume > 0.001f)
        {
            CombatOneShotAudio.PlayAtPoint(
                sludgeWetLayerClip, origin, sludgeWetFireVolume,
                sludgeWetLayerPitch * 0.95f, sludgeWetLayerPitch * 1.05f);
        }

        var projectile = globObject.AddComponent<EnemyRangedProjectile>();

        // 見た目は<b>弾の子として</b>付ける。ConfigureVisualPrefab に任せないのは、
        // 着弾の飛沫を出すのに ProjectileImpactVfx を弾から探させる必要があるため
        // （EnemyRangedProjectile.SpawnImpactBurst が GetComponentInChildren で拾う）。
        float bodyScale = SludgeBodyScale;

        GameObject visual = CreateSludgeVisual(sludgeEndScale * bodyScale, out SludgeGlobVfx firedVfx);
        if (visual != null)
        {
            visual.name = "SludgeGlob_Visual";
            visual.transform.SetParent(globObject.transform, false);
            visual.transform.localPosition = Vector3.zero;
        }

        // 着弾の飛沫・染み・輪・霧も体格ぶん広げる。
        // 玉と判定だけ大きくして着弾が元のままだと、
        // 大きい弾が『小さく潰れる』ことになって重さが消える。
        if (firedVfx != null)
            firedVfx.SetImpactScale(bodyScale);

        projectile.ConfigureColliderRadius(sludgeHitRadius * bodyScale);

        // 壁でも体でも同じ音を使う。ヘドロは何に当たっても同じ潰れ方をするので、
        // 当てた先で音を変えると、かえって「別の物が起きた」に聞こえる。
        projectile.ConfigureAudio(
            null, sludgeImpactClips, sludgeImpactClips, -1f, sludgeImpactVolume);
        projectile.ConfigureImpactLayer(sludgeImpactLayerClips, sludgeImpactLayerVolume);
        projectile.ConfigureImpactPitch(sludgeImpactPitchRange.x, sludgeImpactPitchRange.y);

        // 弾が落ちる頃には硬直が明けて ActiveAttackId が消えている。
        // ID を弾に持たせないと、渦で飲んでもスキルを奪えない。
        projectile.ConfigureStealAttackId(sludgeShotAttackId);

        projectile.ConfigureArc(sludgeArcGravity);
        projectile.ConfigureAreaOfEffect(SludgeAreaRadius, sludgeAreaDamageMultiplier);
        if (sludgeAppliesPoison)
            projectile.ConfigureAilment(PlayerStatusAilmentKind.Poison, sludgePoisonLevel);

        // 輪の持ち主を弾へ引き渡す。
        // AI 側で持ち続けると、溜めのコルーチンが終わる＝撃った瞬間に輪が消えて、
        // 一番見ていてほしい「落ちてくる1秒」に何も出ていない状態になる。
        if (_sludgeTelegraph != null)
        {
            globObject.AddComponent<ProjectileLandingMarker>()
                .Adopt(
                    _sludgeTelegraph,
                    sludgeFlightSeconds,
                    _sludgeTelegraphFill01,
                    _sludgeLaneTelegraph);
            _sludgeTelegraph = null;   // 手放す。以降 AbortSludgeShot では触らない
            _sludgeLaneTelegraph = null;
        }

        projectile.ConfigureDespawnLog(logSludgeShot);
        projectile.LaunchBallistic(
            transform, aimPoint, ResolveSludgeDamage(), sludgeFlightSeconds, sludgeArcGravity);

        if (logSludgeShot)
        {
            Debug.Log($"[{nameof(GorotsukiCombatAI)}] ヘドロ発射: 位置={origin} 狙点={aimPoint} "
                + $"距離={Vector3.Distance(origin, aimPoint):0.00}m 滞空={sludgeFlightSeconds:0.00}s "
                + $"重力={sludgeArcGravity}", this);
        }
    }

    float ResolveSludgeDamage()
    {
        IUnitCombatStats stats = GetComponentInChildren<IUnitCombatStats>(true)
            ?? GetComponentInParent<IUnitCombatStats>();

        if (stats == null || stats.Attack <= 0.01f)
            return sludgeFallbackDamage;

        return Mathf.Max(1f, stats.Attack * sludgeDamageMultiplier);
    }

    void BeginSludgeChargeAudio()
    {
        if (sludgeChargeClip == null)
            return;

        _sludgeChargeAudio = gameObject.AddComponent<AudioSource>();
        _sludgeChargeAudio.clip = sludgeChargeClip;
        _sludgeChargeAudio.volume = sludgeChargeVolume;
        _sludgeChargeAudio.loop = false;
        _sludgeChargeAudio.spatialBlend = 1f;
        _sludgeChargeAudio.pitch = sludgeChargePitch;

        // <b>頭から鳴らすと、溜めが終わる前に一番おいしい所へ届かない。</b>
        // 素材の山が溜めの尺より後ろにあると、盛り上がる手前で毎回打ち切られて
        // 「軽いまま、ぷつっと切れる」になる。
        // 山が溜めの終わり際に来るよう、頭を飛ばしてから再生する。
        float span = sludgeChargeSeconds + sludgeReleaseDelaySeconds;
        float clipSpan = sludgeChargeClip.length / Mathf.Max(0.05f, sludgeChargePitch);
        if (sludgeChargeStartAtPeak && clipSpan > span)
        {
            // 素材の終わり側から span ぶんを使う ―― 一番濃い所が発射の瞬間に重なる。
            float offset = Mathf.Clamp(clipSpan - span, 0f, sludgeChargeClip.length - 0.05f);
            _sludgeChargeAudio.time = offset * Mathf.Max(0.05f, sludgeChargePitch);
        }

        _sludgeChargeAudio.Play();

        BeginSludgeWetLayer();
    }

    /// <summary>
    /// 溜めの上に重ねる濡れた層。
    ///
    /// 低い唸りだけだと「機械が起動している」に聞こえる。
    /// 湿った音がその上に乗って初めて、体の中で何かが練られている音になる。
    /// ループさせるのは、素材（1秒弱）より溜めのほうが長い場合に
    /// 途中で無音になるのを防ぐため ―― 途切れると、そこで練るのをやめたように聞こえる。
    /// </summary>
    void BeginSludgeWetLayer()
    {
        if (sludgeWetLayerClip == null || sludgeWetChargeVolume <= 0.001f)
            return;

        _sludgeWetAudio = gameObject.AddComponent<AudioSource>();
        _sludgeWetAudio.clip = sludgeWetLayerClip;
        _sludgeWetAudio.volume = sludgeWetChargeVolume;
        _sludgeWetAudio.loop = true;
        _sludgeWetAudio.spatialBlend = 1f;
        _sludgeWetAudio.pitch = sludgeWetLayerPitch;
        _sludgeWetAudio.Play();
    }

    /// <summary>
    /// 溜め音を止める。<b>即座に殺さない。</b>
    ///
    /// AudioSource を Stop / Destroy すると波形が途中で断ち切られ、
    /// 鳴っている音量ぶんだけ「ぷつっ」というクリックが出る。
    /// 溜め音は終わり際が一番大きいので、ここが一番目立つ。
    ///
    /// 数十ミリ秒かけて音量を落としてから消せば、クリックは出ないまま
    /// 発射音へ差し替わる。<b>止めるのではなく譲る</b>のが正しい。
    /// </summary>
    void StopSludgeChargeAudio()
    {
        if (_sludgeChargeAudio == null)
            return;

        AudioSource src = _sludgeChargeAudio;
        AudioSource wet = _sludgeWetAudio;
        _sludgeChargeAudio = null;
        _sludgeWetAudio = null;

        if (!isActiveAndEnabled || sludgeChargeFadeOutSeconds <= 0.001f)
        {
            // 無効化されている最中はコルーチンを回せないので、そのまま消すしかない。
            if (src != null) { src.Stop(); Destroy(src); }
            if (wet != null) { wet.Stop(); Destroy(wet); }
            return;
        }

        StartCoroutine(FadeOutAndDestroy(src, sludgeChargeFadeOutSeconds));

        // 濡れた層は少し長く残す。唸りより先に消えると、
        // 発射の瞬間に湿り気だけが抜けて乾いた音になる。
        StartCoroutine(FadeOutAndDestroy(wet, sludgeChargeFadeOutSeconds * 2.2f));
    }

    static System.Collections.IEnumerator FadeOutAndDestroy(AudioSource src, float seconds)
    {
        if (src == null)
            yield break;

        float start = src.volume;
        float t = 0f;
        while (t < seconds && src != null)
        {
            t += GameplayWorldPause.DeltaTime;
            src.volume = Mathf.Lerp(start, 0f, t / seconds);
            yield return null;
        }

        if (src != null)
        {
            src.Stop();
            Destroy(src);
        }
    }

    /// <summary>
    /// 外から攻撃を打ち切られたときの後始末。
    ///
    /// <b>StopCoroutine は finally を走らせない。</b>
    /// コルーチンの try/finally が受け持てるのは「最後まで走った」「yield break した」
    /// 場合だけで、この AI が持っている4つの中断経路（OnDisable / スタン・ダウン /
    /// 逃走開始 / 巡回復帰）はどれも StopCoroutine で殺しに来る。
    /// そのまま殺すと、練りかけの塊が死体の顔の前に浮いたまま残り、
    /// attackId も立ちっぱなしになって次の攻撃までヘドロとして奪われる。
    ///
    /// meleeHitbox?.EndMeleeHitWindow() と同じ場所に並べて呼ぶこと。
    /// </summary>
    void AbortSludgeShot()
    {
        EndStealableAttack(sludgeShotAttackId);
        ResolveSkillReward()?.EndAbsorbableTellOnly();
        StopSludgeChargeAudio();
        ClearSludgeGlob();

        // 発射済みなら参照は弾へ渡してあるので、ここは null。
        // 溜めの途中で止められたときだけ、まだ持っている輪を消す。
        DisposeSludgeTelegraph();
    }
}
