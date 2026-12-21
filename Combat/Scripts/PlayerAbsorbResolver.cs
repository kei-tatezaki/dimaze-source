using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 吸収の成立判定を一元化する唯一の評価器。
///
/// 「判定体を置かなければ当たっていた攻撃を、実際に飲んだ」ときだけ成立させる。
///   A（反実仮想ヒット）: ウィンドウを開いた時点の判定 Box に攻撃判定が届いた
///   B（実回避）        : その同じフレームで、現在の危険 Box とは重なっていない
///   T（先行入力）      : A が真になった時刻が、ウィンドウ開始から AbsorbWindow 以内
///
/// A が初めて真になった瞬間＝「当たるはずだった時刻」を基準にするので、
/// 単発の斬撃も、ヒット窓を開けっぱなしにする突進・回転攻撃も同じ式で扱える。
/// 敵 AI・アニメーションイベント側の変更は不要。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerAbsorbZone))]
[DefaultExecutionOrder(100)]
public sealed class PlayerAbsorbResolver : MonoBehaviour
{
    [FormerlySerializedAs("dodgeZone")]
    [SerializeField] PlayerAbsorbZone absorbZone;

    [Header("外部判定 Box（ドレインホール）")]
    [Tooltip("ON: 判定 Box を外部が動かしているとき（ドレインホール）は条件 B を評価しない。\n\n"
        + "B は『本体が攻撃から抜けたか』を測るもので、"
        + " 判定体が自分の体と同じ場所にあることを前提にしている。"
        + " ドレインホールは渦を体の前方へ切り離して置くので、この前提が成り立たない。"
        + " 近接敵はこちらを狙って振るため、振りが 3m 先の渦に入るフレームでは"
        + " 同じコライダーの AABB が自分の体にも掛かっていることが多く、"
        + " B が偽になって毎フレーム静かに落ち続ける（保留扱いなのでラッチもログも出ない）。\n\n"
        + "『渦は体から離れた場所にあるので B は置き方で自動的に成立する』という設計を、"
        + " 実装として明示するのがここ。OFF にすると従来どおり B も評価する。")]
    [SerializeField] bool skipEvasionCheckForExternalCastBox = true;

    [Tooltip("ON: ドレインホールは<b>魔力を帯びた攻撃だけ</b>を飲む。"
        + " 剣の素振りも、突進・体当たりのような質量と速度でしかない攻撃も、"
        + " 素通りして本体に当たる。\n\n"
        + "<b>渦は盾ではなく、魔力を啜る口。</b>"
        + " 何でも飲めると、構えて歩くだけで全ての攻撃が無効になり、"
        + "『何を狙って口を置くか』という判断が消える。"
        + " 飲める物を魔力に絞ると、突進への答えは回避、魔法への答えは渦、と"
        + " 脅威ごとに手が分かれる。\n\n"
        + "判定は二段。まず敵側の攻撃 ID（EnemySkillRewardOnDeath の ActiveAttackId / "
        + "EnemyRangedProjectile の StealAttackId）で技かどうかを見て、"
        + " 次にその技の PlayerSkillDefinition.carriesMagic を見る。"
        + " 素振りは AttackBase を通らないので ID が空のまま来て、一段目で落ちる。\n\n"
        + "<b>見た目との約束。</b>魔力を帯びた攻撃は光らせること。"
        + " 飲めるかどうかが飛んでくる前に読めないと、このルールはただの理不尽になる。")]
    [FormerlySerializedAs("requireStealableSkillForDrainHole")]
    [SerializeField] bool requireMagicForDrainHole = true;

    [Header("デバッグ")]
    [Tooltip("渦が『魔力が無いので飲まなかった』ときにログを出す。"
        + " 吸えるはずの攻撃が吸えないときは、まず敵側の attackId 登録を疑い、"
        + " 次にスキルアセットの Carries Magic を疑う。ログはその2つを区別して出す。")]
    [SerializeField] bool logDrainHoleRefusals;

    [Tooltip("A / B / T のどれで不成立になったかをログに出す。")]
    [SerializeField] bool logRejectReasons;
    [Tooltip("判定 Box（黄）と現在の危険 Box（緑）を Scene ビューに描く。")]
    [SerializeField] bool drawGizmos = true;

    readonly List<MeleeDamageHitbox> meleeBuffer = new();
    readonly List<EnemyRangedProjectile> projectileBuffer = new();

    /// <summary>今回のキャストで「A は満たしたが B で落ちた」脅威。同じキャスト中に再成立させない。</summary>
    readonly HashSet<int> resolvedFailedThreatIds = new();

    float trackedWindowOpenedAt = -1f;

    void Awake()
    {
        if (absorbZone == null)
            absorbZone = GetComponent<PlayerAbsorbZone>();
    }

    void LateUpdate()
    {
        SyncWindowGeneration();

        if (absorbZone == null || !absorbZone.IsConfigured)
            return;

        // T: ウィンドウ開始から AbsorbWindow を過ぎたら打ち切り（置くのが早すぎた／攻撃が来なかった）
        if (!PlayerAbsorbState.IsAbsorbWindowActive())
        {
            LogWindowClosedOnce();
            return;
        }

        _windowClosedLogged = false;

        if (!PlayerAbsorbState.HasAbsorbBox)
            return;

        if (TryResolveAbsorb())
            return;

        LogNoThreatReached();
    }

    bool _windowClosedLogged;
    float _lastNoThreatLogAt = -999f;

    /// <summary>T で落ちた（攻撃が来る前に猶予が切れた）。キャストごとに1回だけ出す。</summary>
    void LogWindowClosedOnce()
    {
        if (!logRejectReasons || _windowClosedLogged)
            return;

        if (!PlayerAbsorbState.HasAbsorbBox)
            return;

        _windowClosedLogged = true;
        Debug.Log(
            $"[Absorb] 不成立 (T): 猶予 {PlayerAbsorbState.AbsorbWindowSeconds:F2}s 以内に" +
            $" 攻撃が判定 Box へ届かなかった。置くのが早すぎたか、攻撃の軌道が元々当たらない。");
    }

    /// <summary>A で落ちた（脅威はあるが、判定 Box に届いていない）。連打を防ぐため間引く。</summary>
    void LogNoThreatReached()
    {
        if (!logRejectReasons)
            return;

        if (Time.unscaledTime - _lastNoThreatLogAt < 0.25f)
            return;

        MeleeDamageHitbox.CopyActiveEnemyPlayerThreats(meleeBuffer);
        if (meleeBuffer.Count == 0)
            return;

        _lastNoThreatLogAt = Time.unscaledTime;
        Debug.Log(
            $"[Absorb] 待機 (A): 攻撃判定は出ているが、まだ判定 Box に届いていない。" +
            $" threats={meleeBuffer.Count} t={PlayerAbsorbState.SecondsSinceWindowOpened:F3}s");
    }

    /// <summary>新しいキャストが始まったら、前回の判定ラッチを捨てる。</summary>
    void SyncWindowGeneration()
    {
        float startedAt = PlayerAbsorbState.WindowOpenedAtUnscaled;
        if (Mathf.Approximately(startedAt, trackedWindowOpenedAt))
            return;

        trackedWindowOpenedAt = startedAt;
        resolvedFailedThreatIds.Clear();
    }

    [Tooltip("ON: ゴロツキの風の突進は、体当たり（突進そのもの）をドレインホールで飲めない。魔法陣が出ている間に魔法陣を吸ったときだけ奪える。OFF で前のまま（突進中に吸っても奪える）")]
    [SerializeField] bool blockWindRushBodyAbsorb = true;

    static bool IsWindRushDealer(Transform dealer)
    {
        if (dealer == null)
            return false;
        EnemyTelegraphedSpinCharge spin = dealer.GetComponentInChildren<EnemyTelegraphedSpinCharge>();
        return spin != null && spin.IsWindRush;
    }

    bool TryResolveAbsorb()
    {
        Vector3 boxCenter = PlayerAbsorbState.AbsorbBoxBounds.center;

        float bestDistSqr = float.PositiveInfinity;
        Transform bestDealer = null;
        string bestStealAttackId = null;
        // 実際に飲んだ脅威の本体。「飲んだ1発だけ消す」中断で使う。
        Component bestThreatSource = null;

        // --- 近接 ---
        MeleeDamageHitbox.CopyActiveEnemyPlayerThreats(meleeBuffer);
        for (int i = 0; i < meleeBuffer.Count; i++)
        {
            MeleeDamageHitbox hitbox = meleeBuffer[i];
            if (!PlayerAbsorbGeometry.IsEligibleMeleeThreat(hitbox, out Collider threat))
                continue;

            // 風の突進（ゴロツキ）は、魔法陣が出ている間に魔法陣を吸うのが唯一の奪い方。
            // 突進そのもの（体当たり）は渦で飲めない ―― 魔法陣が消えて走り出したら手遅れ。
            // （2026-10-18 本人「魔方陣終わって突進してる途中に吸っても突進を吸える」）
            if (blockWindRushBodyAbsorb
                && PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole
                && IsWindRushDealer(hitbox.DealerRoot))
                continue;

            if (!EvaluateThreat(threat, hitbox.DealerRoot))
                continue;

            // 弾より近接をわずかに不利にして、同時に重なった弾を優先（既存挙動を踏襲）
            float distSqr = (threat.bounds.center - boxCenter).sqrMagnitude + 0.05f;
            if (distSqr >= bestDistSqr)
                continue;

            Transform candidate = hitbox.DealerRoot;
            if (candidate == null)
                continue;

            bestDistSqr = distSqr;
            bestDealer = candidate;
            bestStealAttackId = null;   // 近接は敵側の ActiveAttackId にフォールバック
            bestThreatSource = hitbox;
        }

        // --- 飛び道具 ---
        EnemyRangedProjectile.CopyActiveThreats(projectileBuffer);
        for (int i = 0; i < projectileBuffer.Count; i++)
        {
            EnemyRangedProjectile projectile = projectileBuffer[i];
            if (!PlayerAbsorbGeometry.IsEligibleProjectileThreat(projectile, out Collider threat))
                continue;

            if (!EvaluateThreat(threat, projectile.DealerRoot))
                continue;

            float distSqr = (threat.bounds.center - boxCenter).sqrMagnitude;
            if (distSqr >= bestDistSqr)
                continue;

            Transform candidate = projectile.DealerRoot;
            if (candidate == null)
                continue;

            bestDistSqr = distSqr;
            bestDealer = candidate;
            // 弾は飛翔中に敵の硬直が明けて ActiveAttackId が消えるので、弾自身が持つ ID を使う
            bestStealAttackId = projectile.StealAttackId;
            bestThreatSource = projectile;
        }

        if (bestDealer == null)
            return false;

        // 渦は<b>魔力しか飲めない</b>。剣の素振りも突進も素通りさせる。
        //
        // <b>素通りさせるのであって、弾かない。</b>
        // 飲めない攻撃はそのまま本体に届いてダメージになる。
        // ここで打ち消すと、渦は結局「全ての攻撃を止める盾」に戻る ――
        // 飲める物を絞った意味が消える。魔力でない攻撃は回避で捌く、が答え。
        //
        // ウィンドウは<b>閉じない</b>。閉じると、この突進のせいで
        // 直後に来る魔法まで受けられなくなる（構えている最中に雑魚が突っ込んできただけで
        // 渦が死ぬ）。成立させずに見送るだけにして、次の攻撃を待たせる。
        if (requireMagicForDrainHole
            && PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole
            && !EnemySkillRewardOnDeath.AttackCarriesAbsorbableMagic(
                bestDealer, bestStealAttackId, out _, out PlayerSkillDefinition refusedSkill))
        {
            if (logDrainHoleRefusals)
            {
                // 「技が登録されていない」と「技はあるが魔力でない」は原因が別。
                // 混ぜると、吸えないときに敵プレハブとスキルアセットのどちらを
                // 見に行けばいいのか分からなくなる。
                string reason = refusedSkill != null
                    ? $"『{refusedSkill.displayName}』は魔力を帯びていない"
                        + $"（{refusedSkill.name} の Carries Magic が OFF）"
                    : "攻撃に技が登録されていない（素振り、または attackId 未設定）";

                Debug.Log(
                    $"[{nameof(PlayerAbsorbResolver)}] 渦は飲まなかった: "
                    + $"{bestDealer.name} ―― {reason}"
                    + $"（attackId='{bestStealAttackId ?? "<なし>"}'）。", this);
            }

            return false;
        }

        PlayerAbsorbState.NotifyAbsorbSuccess(bestDealer, bestStealAttackId, bestThreatSource);
        return true;
    }

    /// <summary>
    /// 1 つの脅威について A と B を評価する。
    /// A が真で B が偽（＝攻撃に当たりに行った）場合はラッチして、このキャスト中は二度と成立させない。
    /// </summary>
    bool EvaluateThreat(Collider threat, Transform dealerRoot)
    {
        int id = threat.GetInstanceID();
        if (resolvedFailedThreatIds.Contains(id))
            return false;

        // A: 置いてきた判定体に届いたか
        if (!PlayerAbsorbGeometry.ThreatReachedAbsorbBox(threat))
            return false;

        // ここが接触時刻。T は IsAbsorbWindowActive() を抜けた時点で成立済み。

        // B は「判定体＝自分の体」を前提にした条件なので、
        // 判定 Box を体から切り離して前方へ置くスキル（ドレインホール）では評価しない。
        // 渦に入った時点で「渦が飲んだ」が成立していて、そのとき本体に当たっているかどうかは
        // 別の話 ―― 成立後の i-frame（PlayerDrainHoleSkill の iFrameAfterSuccessSeconds）が引き受ける。
        if (skipEvasionCheckForExternalCastBox && PlayerAbsorbState.BoxIsExternallyDriven)
        {
            if (logRejectReasons)
            {
                Debug.Log(
                    $"[Absorb] 成立: A○ T○ (B は外部判定 Box のためスキップ) " +
                    $"threat={threat.name} dealer={dealerRoot?.name} " +
                    $"source={PlayerAbsorbState.ActiveCastSource} " +
                    $"t={PlayerAbsorbState.SecondsSinceWindowOpened:F3}s");
            }

            return true;
        }

        // B: 本体は避けているか
        if (!PlayerAbsorbGeometry.PlayerHasEvadedThreat(absorbZone, threat))
        {
            // B が偽でも、原因が2つある。
            //
            //   1) 攻撃に向かって動いた        → 不成立。ラッチして二度と成立させない
            //   2) まだ移動が始まっていない    → 保留。数フレーム後に抜ければ成立させる
            //
            // 至近距離だと攻撃が t=0.08s で届き、その時点では体をほとんど
            // 動かしていない。ここでラッチすると「目の前だと絶対に成立しない、
            // 離れていると成立する」という逆転が起きる。
            // 移動の向きで 1) と 2) を区別する。
            if (IsMovingAwayFromThreat(threat))
            {
                if (logRejectReasons)
                {
                    Debug.Log(
                        $"[Absorb] 保留 (B): まだ抜けきっていない（離れる向きに移動中）。 " +
                        $"threat={threat.name} dealer={dealerRoot?.name} " +
                        $"t={PlayerAbsorbState.SecondsSinceWindowOpened:F3}s");
                }

                return false;
            }

            resolvedFailedThreatIds.Add(id);
            if (logRejectReasons)
            {
                Debug.Log(
                    $"[Absorb] 不成立 (B): 攻撃に向かって動いた。 " +
                    $"threat={threat.name} dealer={dealerRoot?.name} " +
                    $"t={PlayerAbsorbState.SecondsSinceWindowOpened:F3}s");
            }

            return false;
        }

        if (logRejectReasons)
        {
            Debug.Log(
                $"[Absorb] 成立: A○ B○ T○ threat={threat.name} dealer={dealerRoot?.name} " +
                $"t={PlayerAbsorbState.SecondsSinceWindowOpened:F3}s / " +
                $"lead={PlayerAbsorbState.AbsorbWindowSeconds:F2}s");
        }

        return true;
    }

    /// <summary>
    /// ウィンドウを開いた位置から見て、脅威から離れる向きへ動いているか。
    ///
    /// 「攻撃に向かって動いた」と「まだ抜けきっていない」を区別するために使う。
    /// 位置がまだほとんど動いていない段階でも、向きは最初のフレームから判定できる。
    /// </summary>
    bool IsMovingAwayFromThreat(Collider threat)
    {
        if (threat == null || absorbZone == null)
            return false;

        Vector3 origin = PlayerAbsorbState.AbsorbBoxBounds.center;

        Vector3 moved = absorbZone.transform.position - origin;
        moved.y = 0f;

        Vector3 towardThreat = threat.bounds.center - origin;
        towardThreat.y = 0f;

        if (towardThreat.sqrMagnitude < 1e-6f)
            return true;

        // まだ全く動いていないなら「向かってはいない」扱いで保留にする。
        if (moved.sqrMagnitude < 1e-6f)
            return true;

        // 脅威の方向へ進んでいなければ離脱中とみなす（真横も離脱に含める）。
        return Vector3.Dot(moved.normalized, towardThreat.normalized) <= 0.25f;
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !Application.isPlaying)
            return;

        if (PlayerAbsorbState.HasAbsorbBox)
        {
            Bounds box = PlayerAbsorbState.AbsorbBoxBounds;
            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.9f);
            Gizmos.DrawWireCube(box.center, box.size);
        }

        if (absorbZone != null && absorbZone.TryGetDangerBoxBounds(out Bounds current))
        {
            Gizmos.color = new Color(0.2f, 1f, 0.35f, 0.9f);
            Gizmos.DrawWireCube(current.center, current.size);
        }
    }
}
