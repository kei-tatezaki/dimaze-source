using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 吸収されたウィザードの離脱。ゲートを展開して射線の通る後方へワープする。
/// 2026-11-13: 見た目はゲートから黒いモヤ（<see cref="WizardShadowMist"/>）に替えた（useShadowMist）。モヤは魔法ではないので吸えない（同日 20:41）。
///
/// 設計上の役割:
/// - 吸収の報酬は「スキルを盗めた」だけでは足りない。盗んだ直後に同じ相手が
///   同じ場所から撃ち返してくると、避けた側の利得が体感できない。
///   ここで距離をリセットさせることで「詠唱を潰した → 相手が下がった → 前衛を片付ける猶予」
///   という一連の流れが成立する。
/// - ただし逃げっぱなしにはしない。転移先はプレイヤーへの射線が通る位置に限る。
///   「間合いを取り直しただけ」であって「消えて追えなくなる」ではない。
///
/// WizardCombatAI と同じ GameObject に足すと自動で拾われる。
/// 付けなければ地上後退にフォールバックするので、必須ではない。
/// </summary>
[DisallowMultipleComponent]
public sealed class WizardGateBlinkRetreat : MonoBehaviour
{
    [Header("発動")]
    [Tooltip("連続で使わせないための再使用待ち。短くすると「詠唱を潰す」こと自体が無意味になる。")]
    [SerializeField, Min(0f)] float cooldownSeconds = 9f;
    [Tooltip("これより近くにプレイヤーがいるときだけワープする。\n" +
             "遠くから撃っている最中に避けられた場合は、そもそも離れているので歩いて下がれば足りる。")]
    [SerializeField, Min(0f)] float maxPlayerDistanceToTrigger = 12f;

    [Header("転移先")]
    [Tooltip("プレイヤーからこの距離以上離れた地点を選ぶ。")]
    [SerializeField, Min(1f)] float minDistanceFromPlayer = 7.5f;
    [Tooltip("プレイヤーからこの距離以内。呪文の射程を超えると撃てなくなるので上げすぎないこと。")]
    [SerializeField, Min(1.5f)] float maxDistanceFromPlayer = 11f;
    [Tooltip("候補地点のサンプル数。多いほど良い位置を選ぶが、1フレームの負荷が増える。")]
    [SerializeField, Range(4, 48)] int sampleCount = 24;
    [Tooltip("NavMesh 上に落とすときの許容ずれ。")]
    [SerializeField, Min(0.5f)] float sampleSnapRadius = 2f;

    [Header("射線")]
    [Tooltip("転移先からプレイヤーへ射線が通ることを要求する。\n" +
             "切ると壁の裏へ消えるようになり、追う手立てがなくなるので基本は入れたまま。")]
    [SerializeField] bool requireLineOfSight = true;
    [Tooltip("射線判定に使う遮蔽レイヤー。Nothing のままなら NavMesh の直線通行性だけで判定する。")]
    [SerializeField] LayerMask lineOfSightBlockers;
    [Tooltip("射線をどの高さで引くか。胸元あたり。")]
    [SerializeField, Min(0.1f)] float lineOfSightHeight = 1.3f;

    [Header("演出")]
    [Tooltip("ON: ゲートの代わりに黒いモヤで転移する（2026-11-13 本人「ゲートだと魔法を使ってるみたい。黒いモヤでワープ」）。OFF で前のゲート。")]
    [SerializeField] bool useShadowMist = true;
    [Tooltip("黒いモヤの大きさ（ゲートの gateScale の代わり）。")]
    [SerializeField, Min(0.05f)] float mistScale = 1f;
    [Tooltip("展開するゲートの見た目。空なら音と消失だけになる。")]
    [SerializeField] GameObject gatePrefab;
    [SerializeField, Min(0.05f)] float gateScale = 1.6f;
    [Tooltip("ゲートの足元からの高さ。")]
    [SerializeField] float gateHeightOffset = 0.05f;
    [Tooltip("ゲートが開ききるまで。ここが「避けた側が状況を読む時間」になるので短くしすぎない。")]
    [SerializeField, Min(0.05f)] float gateOpenSeconds = 0.35f;
    [Tooltip("転移先で出現しきるまで。")]
    [SerializeField, Min(0.05f)] float gateArriveSeconds = 0.3f;
    [Tooltip("ゲートが閉じて消えるまで。演出だけなので AI はここを待たない。")]
    [SerializeField, Min(0.05f)] float gateFadeSeconds = 0.25f;
    [Tooltip("消えている間に見た目を隠す対象。空なら自分以下の Renderer を全部使う。")]
    [SerializeField] Transform visualRoot;

    [Header("音")]
    [SerializeField] AudioClip openClip;
    [SerializeField, Range(0f, 1f)] float openVolume = 0.8f;
    [SerializeField] AudioClip arriveClip;
    [SerializeField, Range(0f, 1f)] float arriveVolume = 0.8f;

    [Header("即転移・転移封じ（2026-10-22 本人）")]
    [Tooltip("何もされていなければ、近づかれた瞬間に転移する。転移の再使用待ち（cooldownSeconds の代わりに使う）。")]
    [SerializeField, Min(0f)] float readyCooldownSeconds = 0.5f;
    [Tooltip("魔法を当てられる・転移の詠唱（ゲートが開いている間）を吸われると、この秒数は転移できない。その間は剣で斬れる。")]
    [SerializeField, Min(0f)] float sealSeconds = 4f;
    [Tooltip("ゲートが開いている間（転移の詠唱）にドレインホールで吸える。")]
    [SerializeField] bool absorbableGate = true;
    [Tooltip("吸える距離の余裕（m）。体の中心からこの半径にドレインホールの口が重なれば吸える。")]
    [SerializeField, Min(0f)] float gateCatchRadius = 1.3f;
    [Tooltip("転移の詠唱を吸ったときにもらえる魔力。")]
    [SerializeField, Min(0f)] float manaOnGateAbsorb = 10f;

    float _sealedUntil;
    bool _gateAbsorbed;

    /// <summary>転移を封じられている（魔法を当てられた・転移の詠唱を吸われた）。</summary>
    public bool IsSealed => Time.time < _sealedUntil;
    public float SealSeconds => sealSeconds;
    /// <summary>直前の Execute で実際に転移したか（転移したらすぐ撃つため）。</summary>
    public bool LastTeleported { get; private set; }

    public void Seal(float seconds)
    {
        _sealedUntil = Mathf.Max(_sealedUntil, Time.time + Mathf.Max(0f, seconds));
    }

    float _nextAvailableTime;
    readonly List<Renderer> _renderers = new();
    readonly List<bool> _rendererWasForcedOff = new();
    readonly List<Canvas> _canvases = new();
    readonly List<bool> _canvasWasEnabled = new();

    // 開いている最中のゲート。Execute はスタン・死亡で StopCoroutine されると続きが走らないので、
    // ローカル変数だけで持つと閉じる人がいなくなり、ゲートがその場に残る。
    GameObject _pendingExitGate;
    GameObject _pendingEntryGate;

    public bool IsOnCooldown => Time.time < _nextAvailableTime || IsSealed;

    /// <summary>今ワープできるか。距離と再使用待ちだけを見る（転移先の有無は Execute で判る）。</summary>
    public bool CanEscape(WizardAttackContext ctx, Transform player)
    {
        if (!isActiveAndEnabled || player == null || ctx == null || ctx.Self == null)
            return false;
        if (IsOnCooldown)
            return false;

        return ctx.PlanarDistance(player.position) <= maxPlayerDistanceToTrigger;
    }

    /// <summary>
    /// ゲートを開いて転移する。転移先が見つからなければ何もせずに終わる
    /// （呼び出し側が地上後退へフォールバックする）。
    /// </summary>
    public IEnumerator Execute(WizardAttackContext ctx, Transform player)
    {
        LastTeleported = false;
        _gateAbsorbed = false;
        if (!CanEscape(ctx, player))
            yield break;

        if (!TryPickDestination(ctx, player, out Vector3 destination))
        {
            // 転移先がない＝逃げ場のない部屋。ここでクールダウンを進めてしまうと
            // 「地形のせいでワープしなかった」ことが罰になるので、待ちは付けない。
            yield break;
        }

        _nextAvailableTime = Time.time + readyCooldownSeconds;

        NavMeshAgent agent = ctx.Agent;
        Vector3 origin = ctx.Self.position;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
        }

        GameObject exitGate = SpawnGate(origin, player.position);
        _pendingExitGate = exitGate;
        PlayClip(openClip, origin, openVolume);

        // ゲートが開く。ここまではまだ元の位置にいる＝追撃が届く猶予。ここ（転移の詠唱）はドレインホールで吸える
        yield return AnimateGate(exitGate, 0f, 1f, gateOpenSeconds, ctx, player);

        if (ctx.Self == null)
            yield break;

        if (_gateAbsorbed)
        {
            // 転移の詠唱を吸われた: 転移しない。しばらく転移できない（剣で斬れる）
            _gateAbsorbed = false;
            ClosePendingGates();
            Seal(sealSeconds);
            TrapRefs.OpenAbsorbWindowForHole();
            if (manaOnGateAbsorb > 0f)
                PlayerMana.Add(manaOnGateAbsorb, PlayerMana.Reason.AbsorbCircle, origin + Vector3.up);
            EnemyConfusedMark.Show(ctx.Self);
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
                agent.isStopped = false;
            Debug.Log("[WizardBlink] 転移の詠唱を吸われた: " + name + "（" + sealSeconds + " 秒転移できない）", this);
            yield break;
        }

        HideVisual();

        // Warp は NavMesh 上の座標を要求する。TryPickDestination で確定済み。
        if (agent != null && agent.isActiveAndEnabled)
            agent.Warp(destination);
        else
            ctx.Self.position = destination;

        if (player != null)
            ctx.FaceTargetImmediate(player.position);

        GameObject entryGate = SpawnGate(destination, player != null ? player.position : origin);
        _pendingEntryGate = entryGate;
        PlayClip(arriveClip, destination, arriveVolume);

        // 到着側のゲートが開ききってから姿を戻す。
        yield return AnimateGate(entryGate, 0f, 1f, gateArriveSeconds, ctx, player);

        ShowVisual();
        LastTeleported = true;
        Debug.Log("[WizardBlink] 転移: " + name + " " + origin.ToString("F1") + " → " + destination.ToString("F1"), this);

        // 閉じる演出は AI を待たせない。ゲート自身に畳ませる。
        _pendingExitGate = null;
        _pendingEntryGate = null;
        StartGateClose(exitGate);
        StartGateClose(entryGate);
    }

    /// <summary>死亡・無効化で途中終了したときの後始末。姿が消えたままにしない。</summary>
    public void CancelAndRestore()
    {
        ShowVisual();
        ClosePendingGates();
    }

    void OnDisable()
    {
        ShowVisual();
        ClosePendingGates();
    }

    /// <summary>途中で止められたワープのゲートを畳む。開きかけの大きさから閉じる。</summary>
    void ClosePendingGates()
    {
        GameObject exitGate = _pendingExitGate;
        GameObject entryGate = _pendingEntryGate;
        _pendingExitGate = null;
        _pendingEntryGate = null;

        StartGateClose(exitGate);
        StartGateClose(entryGate);
    }

    // ------------------------------------------------------------------
    // 転移先の選定
    // ------------------------------------------------------------------

    bool TryPickDestination(WizardAttackContext ctx, Transform player, out Vector3 destination)
    {
        destination = Vector3.zero;

        Vector3 playerPos = player.position;
        Vector3 selfPos = ctx.Self.position;

        float minDist = Mathf.Min(minDistanceFromPlayer, maxDistanceFromPlayer);
        float maxDist = Mathf.Max(minDistanceFromPlayer, maxDistanceFromPlayer);

        // プレイヤーの正面に出てしまうと「離脱した」ことにならない。
        // 今いる方向を基準に、プレイヤーの向きから外れた側を優先する。
        Vector3 awayFromPlayer = selfPos - playerPos;
        awayFromPlayer.y = 0f;
        if (awayFromPlayer.sqrMagnitude < 1e-4f)
            awayFromPlayer = -player.forward;
        awayFromPlayer.Normalize();

        Vector3 playerForward = player.forward;
        playerForward.y = 0f;
        if (playerForward.sqrMagnitude < 1e-4f)
            playerForward = -awayFromPlayer;
        playerForward.Normalize();

        float bestScore = float.NegativeInfinity;
        bool found = false;

        for (int i = 0; i < sampleCount; i++)
        {
            // 「今いる側」を中心に扇状へ散らす。真後ろ一点狙いにすると毎回同じ絵になる。
            float spread = Mathf.Lerp(20f, 160f, i / Mathf.Max(1f, sampleCount - 1f));
            float angle = Random.Range(-spread, spread);
            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * awayFromPlayer;
            float radius = Random.Range(minDist, maxDist);

            Vector3 candidate = playerPos + dir * radius;
            candidate.y = selfPos.y;

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, sampleSnapRadius, NavMesh.AllAreas))
                continue;

            Vector3 point = hit.position;

            Vector3 toPlayer = playerPos - point;
            toPlayer.y = 0f;
            float planar = toPlayer.magnitude;
            if (planar < minDist || planar > maxDist)
                continue;

            if (DungeonGen.DungeonStartRoomSanctuary.ContainsXZ(point))
                continue;

            // 同じ部屋の中だけ（2026-10-22 本人「転移先は同じ部屋の見える場所」）。通路や隣の部屋へは消えない
            if (!DungeonGen.DungeonFloorGridService.IsSameModuleOrUnknown(selfPos, point))
                continue;
            if (DungeonGen.DungeonCombatRoomContainment.HasActiveRoom
                && !DungeonGen.DungeonCombatRoomContainment.IsInsideAnyRoomXZ(point, 0.5f))
                continue;

            if (requireLineOfSight && !HasLineOfSight(point, playerPos))
                continue;

            // 遠いほど良い。加えてプレイヤーの正面からずれているほど良い。
            float facingPenalty = Vector3.Dot(playerForward, -toPlayer.normalized); // 1 = 正面
            float score = planar - facingPenalty * 3f;

            if (score <= bestScore)
                continue;

            bestScore = score;
            destination = point;
            found = true;
        }

        return found;
    }

    bool HasLineOfSight(Vector3 from, Vector3 toPlayer)
    {
        // NavMesh 上を直線で辿れるか。壁越しの候補をここでほぼ落とせる。
        if (NavMesh.Raycast(from, toPlayer, out NavMeshHit _, NavMesh.AllAreas))
            return false;

        if (lineOfSightBlockers.value == 0)
            return true;

        Vector3 a = from + Vector3.up * lineOfSightHeight;
        Vector3 b = toPlayer + Vector3.up * lineOfSightHeight;
        return !Physics.Linecast(a, b, lineOfSightBlockers, QueryTriggerInteraction.Ignore);
    }

    // ------------------------------------------------------------------
    // 見た目
    // ------------------------------------------------------------------

    GameObject SpawnGate(Vector3 groundPosition, Vector3 faceWorldPosition)
    {
        if (useShadowMist)
        {
            GameObject mist = WizardShadowMist.Spawn(groundPosition);
            Transform mistParent = DungeonRunLootRoot.Resolve(transform);
            if (mistParent != null)
                mist.transform.SetParent(mistParent, true);
            mist.transform.localScale = Vector3.zero;
            return mist;
        }
        if (gatePrefab == null)
            return null;

        // 縦に立つポータル系エフェクトを想定して、プレイヤー側へ正面を向ける。
        // 平置きの魔法陣を入れた場合はこの回転が効かないだけなので、どちらでも壊れない。
        Vector3 facing = faceWorldPosition - groundPosition;
        facing.y = 0f;
        Quaternion rot = facing.sqrMagnitude > 1e-4f
            ? Quaternion.LookRotation(facing.normalized, Vector3.up)
            : Quaternion.identity;

        Vector3 pos = groundPosition + Vector3.up * gateHeightOffset;
        GameObject gate = Instantiate(gatePrefab, pos, rot);
        gate.name = "WizardGate";

        // 本体の子にはしない。ワープで一緒に飛んでいくと、開いたゲートが移動して見える。
        Transform lootParent = DungeonRunLootRoot.Resolve(transform);
        if (lootParent != null)
            gate.transform.SetParent(lootParent, true);

        gate.transform.localScale = Vector3.zero;

        foreach (Collider col in gate.GetComponentsInChildren<Collider>())
            col.enabled = false;

        return gate;
    }

    IEnumerator AnimateGate(
        GameObject gate, float from, float to, float seconds, WizardAttackContext ctx, Transform player)
    {
        float elapsed = 0f;
        float duration = Mathf.Max(0.02f, seconds);

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / duration);
            float eased = u * u * (3f - 2f * u);

            if (gate != null)
                gate.transform.localScale = Vector3.one * (Mathf.Lerp(from, to, eased) * ScaleOf(gate));

            // 開いている間もプレイヤーを見る。背を向けて消えると「逃げた」に見えてしまう。
            if (ctx != null && ctx.Self != null && player != null)
                ctx.FaceTarget(player.position);

            // 出発側のゲートが開いている間 = 転移の詠唱。ドレインホールの口が重なったら吸われる
            // 黒いモヤは魔法ではないので吸えない（2026-11-13 本人 20:41「5 は吸えない様にしよう」）
            if (absorbableGate && !useShadowMist && from < to && gate != null && gate == _pendingExitGate && ctx != null && ctx.Self != null
                && TrapRefs.DrainHoleOverlaps(ctx.Self.position + Vector3.up * 1.1f, gateCatchRadius))
            {
                _gateAbsorbed = true;
                // 開きかけのゲートは、形のまま粒になって口へ吸い込まれる（2026-10-28 本人「全ての魔法に対応」）
                PlayerDrainHoleSkill hole = TrapRefs.DrainHole;
                if (hole != null)
                    hole.ShatterObjectIntoMouth(gate, Color.clear);
                yield break;
            }

            yield return null;
        }

        if (gate != null)
            gate.transform.localScale = Vector3.one * (to * ScaleOf(gate));
    }

    float ScaleOf(GameObject gate) => gate != null && gate.GetComponent<WizardShadowMist>() != null ? mistScale : gateScale;

    void StartGateClose(GameObject gate)
    {
        if (gate == null)
            return;

        // シーン破棄などでゲート側が既に非アクティブならコルーチンを起こせないので、そのまま消す。
        if (!gate.activeInHierarchy)
        {
            Destroy(gate);
            return;
        }

        // 黒いモヤは縮めずに、湧くのをやめて煙が消えるのを待つ
        var mist = gate.GetComponent<WizardShadowMist>();
        if (mist != null)
        {
            mist.Release();
            return;
        }

        // 二重に閉じない（ClosePendingGates と通常終了が重なった場合の保険）。
        if (gate.GetComponent<GateCloser>() != null)
            return;

        // 本体が死んでもゲートは閉じきる必要があるので、ゲート自身に走らせる。
        // 開ききる前に中断された場合もあるので、今の大きさから閉じる。
        var closer = gate.AddComponent<GateCloser>();
        closer.Begin(gate.transform.localScale.x, gateFadeSeconds);
    }

    void HideVisual()
    {
        ShowVisual(); // 二重呼び出しで元の状態を失わないよう、必ず戻してから取り直す

        Transform root = visualRoot != null ? visualRoot : transform;

        // 消すのは Renderer.enabled ではなく forceRenderingOff。
        // enabled は他の演出も触る。EnemyDimGlitch（吸収成功のグリッチ）は 0.22 秒だけ enabled を切って
        // 戻すので、同じフラグを取り合うと「グリッチ中に消える（元=false と記録）→ グリッチが true に戻す
        // → 到着で記録どおり false に戻す」の順で、転移先で姿が消えたまま残る。
        // forceRenderingOff はここでしか触らないので取り合いにならない。影も一緒に消える。
        root.GetComponentsInChildren(true, _renderers);
        _rendererWasForcedOff.Clear();
        for (int i = 0; i < _renderers.Count; i++)
        {
            Renderer r = _renderers[i];
            _rendererWasForcedOff.Add(r != null && r.forceRenderingOff);
            if (r != null)
                r.forceRenderingOff = true;
        }

        // HPバーは Renderer ではなく Canvas。これを消さないと、体だけ消えて
        // ゲージだけが宙に浮いた状態でワープすることになる。
        root.GetComponentsInChildren(true, _canvases);
        _canvasWasEnabled.Clear();
        for (int i = 0; i < _canvases.Count; i++)
        {
            Canvas c = _canvases[i];
            _canvasWasEnabled.Add(c != null && c.enabled);
            if (c != null)
                c.enabled = false;
        }
    }

    void ShowVisual()
    {
        for (int i = 0; i < _renderers.Count; i++)
        {
            Renderer r = _renderers[i];
            if (r == null)
                continue;

            // 消す前から描画を止めていたものは、そのまま止めておく。enabled には触らない。
            r.forceRenderingOff = i < _rendererWasForcedOff.Count && _rendererWasForcedOff[i];
        }

        for (int i = 0; i < _canvases.Count; i++)
        {
            Canvas c = _canvases[i];
            if (c == null)
                continue;

            c.enabled = i >= _canvasWasEnabled.Count || _canvasWasEnabled[i];
        }

        _renderers.Clear();
        _rendererWasForcedOff.Clear();
        _canvases.Clear();
        _canvasWasEnabled.Clear();
    }

    void PlayClip(AudioClip clip, Vector3 position, float volume)
    {
        if (clip == null)
            return;
        CombatOneShotAudio.PlayAtPoint(clip, position, volume, 0.96f, 1.04f);
    }

    /// <summary>ゲートを閉じて自分を消すだけの使い捨て。本体の生死に巻き込まれないように分けてある。</summary>
    sealed class GateCloser : MonoBehaviour
    {
        public void Begin(float fromScale, float seconds)
        {
            StartCoroutine(Close(fromScale, seconds));
        }

        IEnumerator Close(float fromScale, float seconds)
        {
            float elapsed = 0f;
            float duration = Mathf.Max(0.02f, seconds);

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / duration);
                transform.localScale = Vector3.one * Mathf.Lerp(fromScale, 0f, u);
                yield return null;
            }

            Destroy(gameObject);
        }
    }
}
