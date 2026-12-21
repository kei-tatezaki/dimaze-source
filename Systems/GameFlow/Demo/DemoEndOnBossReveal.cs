using DungeonGen;
using UnityEngine;

/// <summary>
/// ボスの登場演出が終わった瞬間に体験版を終わらせる橋渡し。
///
/// <see cref="DungeonBossRoomDirector"/> は
/// 「入室 → バリア封鎖 → カメラ演出 → 戦闘開始」を一本で管理していて、
/// 演出が終わってプレイヤーが操作可能になる瞬間に <c>OnBattleStarted</c> を出す。
/// 体験版ではそこを戦闘の開始ではなく<b>終わり</b>として使う。
///
/// つまりプレイヤーは登場演出をまるごと見て、殴れるようになる直前で暗転する。
/// ボスは見せるが渡さない。製品版で売る物をその場で配らないための線引き。
///
/// 使い方: ボス部屋のディレクタと同じ GameObject か、その親に載せる。
/// 空ならシーンから自動で探す。
/// </summary>
[DisallowMultipleComponent]
public sealed class DemoEndOnBossReveal : MonoBehaviour
{
    [Tooltip("空なら自分・親・シーンの順に自動検索する。")]
    [SerializeField] DungeonBossRoomDirector director;

    [Tooltip("OFF にすると製品版と同じくそのまま戦闘へ入る。ビルドを分けずに切り替えられる。")]
    [SerializeField] bool endDemoHere = true;

    [Tooltip("ボス層（既定では 5 層）でだけ働かせる。他の層のボス部屋では何もしない。")]
    [SerializeField] bool onlyOnBossFloor = true;

    [Tooltip("ディレクタが見つかるまで探し直す間隔（秒）。")]
    [SerializeField, Min(0.1f)] float rescanIntervalSeconds = 0.5f;

    [Header("終わらせる時刻")]
    [Tooltip("引き→寄りへカメラが切り替わる、まさにその瞬間に終わらせる。\n" +
             "秒数で待つとカメラが切り替わり切ったあとに落ちるため、\n" +
             "「見せ場が終わって、何も起きずに暗転した」という間ができる。\n" +
             "切り替わりに重ねると、そこで話が続くように見える。\n" +
             "OFF にすると下の秒数指定に戻る。")]
    [SerializeField] bool endOnCameraSwitch = true;

    [Tooltip("切り替わりの何秒あとに落とすか。0 で切り替わりと同時。\n" +
             "少し送るとカメラが動き出してから暗転する。")]
    [SerializeField, Range(0f, 1.5f)] float cutToCloseDelaySeconds = 0f;

    [Tooltip("入室（封鎖）から何秒で体験版を終わらせるか。\n" +
             "カメラ演出は Wide 3.0秒 → ブレンド 0.7秒 → Close 3.0秒 の計 6.7 秒で、\n" +
             "終わると同時にカメラがプレイヤーへ戻ってしまう。\n" +
             "その手前で切ることで、最後に映るのがボスのままになる。\n" +
             "0 以下にすると従来どおり演出の完了（OnBattleStarted）を待つ。")]
    [SerializeField, Min(0f)] float endAfterEncounterSeconds = 3.6f;

    [Header("咆哮を完走させる")]
    [Tooltip("引き→寄りの切り替わりは、ボスが咆哮を始めるのとほぼ同時に来る\n" +
             "（落下 0.85秒 ＋ 着地 0.35秒 = 1.2秒 で咆哮開始、Wide の尺も 1.2秒）。\n" +
             "そこで即座に時間を止めると、ボスが両手を上げた途中の姿勢で固まる。\n" +
             "ON にすると咆哮アニメが終わり際まで進んでから止める。止め絵が決めポーズになる。")]
    [SerializeField] bool waitForRoarToFinish = true;

    [Tooltip("待つ対象の Animator ステート名。BossAnimator の咆哮ステートと合わせる。")]
    [SerializeField] string roarStateName = "Roar";

    [Tooltip("ステートのどこまで進んだら止めるか（1 = クリップ終端）。\n" +
             "終端ぴったりだと Idle へ抜け始めた絵で止まるので、少し手前で止める。")]
    [SerializeField, Range(0.5f, 1f)] float roarStopNormalizedTime = 0.92f;

    [Tooltip("咆哮に入らない・終わらない場合の打ち切り（秒）。\n" +
             "アニメが差し替わっても体験版が終わらなくなることは無い。")]
    [SerializeField, Min(0.5f)] float roarWaitTimeoutSeconds = 6f;

    [Header("HP バーが出きってから終わらせる（2026-10-17）")]
    [Tooltip("ON: 咆哮が終わったらボスをその場で止め、操作カメラへ戻ってボスの HP バーが満ちきってから終わらせる。\n" +
             "OFF: 上の設定（カメラの切り替わり／咆哮の完走で終わる）に戻る。")]
    [SerializeField] bool endAfterBossBarFilled = true;

    [Tooltip("HP バーが満ちきってから、暗転を始めるまでの間（秒）。")]
    [SerializeField, Range(0f, 2f)] float barHoldSeconds = 0.5f;

    [Tooltip("HP バーが満ちない場合の打ち切り（秒）。")]
    [SerializeField, Min(0.5f)] float barWaitTimeoutSeconds = 6f;

    [Tooltip("戦闘開始の合図のあとも、ボスの AI と足を止めたままにする（ボスの戦闘はまだ未完成のため）。")]
    [SerializeField] bool freezeBossAfterRoar = true;

    static readonly string[] BossAiBehaviours =
    {
        "EnemyController", "CombatAIController", "EnemyAlertOrbitMovement", "EnemyCombatRangeTrigger",
        "EnemyVisionSensor", "EnemyNavMeshVisionChase", "EnemyVisionHumanTargetAcquirer",
        "EnemyEngagementBrain", "EnemyNavMeshSimpleTwinDriver", "MajakAirSlashAttack", "MajakSwordEnchant",
    };

    bool _subscribed;
    bool _fired;
    bool _barDone;
    bool _waitingForBar;
    bool _waitingForRoar;
    float _nextScanAt;

    void OnEnable()
    {
        _nextScanAt = 0f;
        Subscribe();
    }

    /// <summary>
    /// ボス部屋のディレクタは<b>5 層に到達して層が生成された時点で初めて存在する</b>。
    /// シーン開始時の OnEnable / Start では絶対に見つからないので、
    /// 見つかるまで低頻度で探し続ける。見つかったら探索は止まる。
    /// </summary>
    void Update()
    {
        if (_subscribed || _fired)
            return;

        if (Time.unscaledTime < _nextScanAt)
            return;

        // ボス部屋が無い階では見つかるまで探し続けるので、間隔は 3 秒より短くしない（非アクティブ込みの検索は重い）2026-10-17 軽量化
        _nextScanAt = Time.unscaledTime + Mathf.Max(3f, rescanIntervalSeconds);
        Subscribe();
    }

    void OnDisable()
    {
        if (director != null && _subscribed)
        {
            director.OnBattleStarted -= HandleRevealFinished;
            director.OnEncounterBegan -= HandleEncounterBegan;
            director.OnIntroCameraCutToClose -= HandleCameraCutToClose;
            _subscribed = false;
        }

        // 咆哮待ちの最中にこのオブジェクトが落ちるとコルーチンごと止まる。
        // CoEndAfterRoar は毎フレーム SetCinematicBlock(true) を掛け直しているので、
        // ここで返さないとブロックが立ったまま残る。static なのでビルドでは
        // プロセスが生きている限り持ち越し、次のプレイの開始直後から操作不能になる。
        if (_waitingForRoar)
        {
            _waitingForRoar = false;
            PlayerInputModeState.SetCinematicBlock(false);
        }
    }

    /// <summary>体験版ビルドだけで働く。製品版でこの部品がシーンに残っていても、5 層でセーブを消して「体験版はここまで」にしない（2026-11-18）。</summary>
    static readonly bool s_demoBuild = LocalFileSaveBackend.IsDemoBuild;

    void Subscribe()
    {
        if (_subscribed)
            return;

        if (!s_demoBuild)
        {
            _fired = true;   // 探し続けない
            return;
        }

        if (director == null)
        {
            director = this.GetComponentOrNull<DungeonBossRoomDirector>()
                ?? GetComponentInParent<DungeonBossRoomDirector>()
                ?? FindFirstObjectByType<DungeonBossRoomDirector>(FindObjectsInactive.Include);
        }

        if (director == null)
            return;

        director.OnBattleStarted += HandleRevealFinished;

        // カメラ演出の完了を待つと、完了と同時にカメラがプレイヤーへ戻ってしまう。
        // 封鎖の瞬間から自前で計って、その手前で切る。
        // OnBattleStarted 側は「演出が短く終わった / 飛ばされた」ときの保険として残す。
        director.OnEncounterBegan += HandleEncounterBegan;

        // 引き→寄りの切り替わりちょうど。秒数と違って演出の尺を変えてもズレない。
        director.OnIntroCameraCutToClose += HandleCameraCutToClose;

        _subscribed = true;
        Debug.Log($"[DemoEnding] ボス部屋のディレクタを捕まえました: {director.name}", this);
    }

    void HandleCameraCutToClose()
    {
        if (_fired || !endDemoHere || !endOnCameraSwitch || endAfterBossBarFilled)
            return;

        // 段取り演出（BossIntroStagingProfile）では、この合図が鳴る時点で
        // 咆哮・松明の連鎖・2 ショットへの回り込みまで全部終わっている。
        // そこで咆哮の完走を待つと、二度と入らないステートを数秒待って空振りし、
        // 完成した 1 枚を見せたまま止まるはずが、間の抜けた待ちが挟まる。
        if (waitForRoarToFinish && (director == null || !director.IntroRoarAlreadyShown))
        {
            StartCoroutine(CoEndAfterRoar());
            return;
        }

        if (cutToCloseDelaySeconds > 0f)
        {
            StartCoroutine(CoEndAfterDelay(cutToCloseDelaySeconds));
            return;
        }

        Debug.Log("[DemoEnding] カメラが寄りへ切り替わる瞬間に体験版を終了します。", this);
        HandleRevealFinished();
    }

    /// <summary>
    /// 咆哮アニメが終わり際まで進むのを待ってから止める。
    ///
    /// 待っている間にカメラ演出が完了して <c>OnBattleStarted</c> が飛ぶと、
    /// そこでプレイヤーの入力が解禁されてしまう。実際に殴られる前に毎フレーム
    /// シネマティックブロックを掛け直して、待ち時間の間だけ操作を封じておく。
    /// </summary>
    System.Collections.IEnumerator CoEndAfterRoar()
    {
        _waitingForRoar = true;

        if (cutToCloseDelaySeconds > 0f)
        {
            float d = 0f;
            while (d < cutToCloseDelaySeconds)
            {
                d += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        Animator animator = FindBossAnimator();
        if (animator == null)
        {
            Debug.LogWarning("[DemoEnding] ボスの Animator が見つからないので、咆哮を待たずに終了します。", this);
            _waitingForRoar = false;
            HandleRevealFinished();
            yield break;
        }

        float elapsed = 0f;
        bool entered = false;

        while (elapsed < roarWaitTimeoutSeconds)
        {
            // 演出が完了しても、止めるまでは殴らせない。
            PlayerInputModeState.SetCinematicBlock(true);

            AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
            bool inRoar = current.IsName(roarStateName);

            if (!inRoar && animator.IsInTransition(0))
                inRoar = animator.GetNextAnimatorStateInfo(0).IsName(roarStateName);

            if (inRoar)
            {
                entered = true;

                if (current.IsName(roarStateName) && current.normalizedTime >= roarStopNormalizedTime)
                    break;
            }
            else if (entered)
            {
                // 既に咆哮を抜けた（Idle へのトランジションが始まった）。これ以上待たない。
                break;
            }

            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        if (!entered)
            Debug.LogWarning(
                $"[DemoEnding] 咆哮ステート '{roarStateName}' に入りませんでした。"
                + $" {roarWaitTimeoutSeconds:F1} 秒で打ち切って終了します。", this);

        _waitingForRoar = false;
        Debug.Log($"[DemoEnding] 咆哮が終わったので体験版を終了します。（待ち {elapsed:F2} 秒）", this);
        HandleRevealFinished();
    }

    /// <summary>
    /// 戦闘開始の合図のあと、ボスを止めたまま HP バーが満ちきるのを待ってから終わらせる。
    /// </summary>
    System.Collections.IEnumerator CoEndAfterBossBar()
    {
        _waitingForBar = true;
        GameObject boss = director != null ? director.BossInstance : null;
        BossScreenHealthBar bar = boss != null ? boss.GetComponentInChildren<BossScreenHealthBar>(true) : null;
        float elapsed = 0f;
        while (elapsed < barWaitTimeoutSeconds)
        {
            if (freezeBossAfterRoar)
                FreezeBoss(boss);
            if (bar == null || bar.FillInComplete)
                break;
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
        float hold = 0f;
        while (hold < barHoldSeconds)
        {
            if (freezeBossAfterRoar)
                FreezeBoss(boss);
            hold += Time.unscaledDeltaTime;
            yield return null;
        }
        _waitingForBar = false;
        _barDone = true;
        Debug.Log($"[DemoEnding] ボスの HP バーが満ちきったので体験版を終了します。（待ち {elapsed:F2} 秒）", this);
        HandleRevealFinished();
    }

    /// <summary>ボスの AI と足を止める。アニメは待機のまま（呼吸と視線は残る）。</summary>
    static void FreezeBoss(GameObject boss)
    {
        if (boss == null)
            return;
        foreach (MonoBehaviour mb in boss.GetComponents<MonoBehaviour>())
        {
            if (mb == null || !mb.enabled)
                continue;
            if (System.Array.IndexOf(BossAiBehaviours, mb.GetType().Name) >= 0)
                mb.enabled = false;
        }
        var agent = boss.GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.velocity = Vector3.zero;
        }
    }

    /// <summary>
    /// ディレクタが持っているボス実体から Animator を拾う。
    /// 名前に依存させないので、ボスを差し替えてもそのまま動く。
    /// </summary>
    Animator FindBossAnimator()
    {
        GameObject boss = director != null ? director.BossInstance : null;
        if (boss == null)
            return null;

        return boss.GetComponentInChildren<Animator>(true);
    }

    void HandleEncounterBegan()
    {
        // 切り替わりで終わらせる設定のときは、秒数タイマーは使わない。
        if (_fired || !endDemoHere || endOnCameraSwitch || endAfterEncounterSeconds <= 0f || endAfterBossBarFilled)
            return;

        StartCoroutine(CoEndAfterDelay(endAfterEncounterSeconds));
    }

    System.Collections.IEnumerator CoEndAfterDelay(float seconds)
    {
        float t = 0f;
        while (t < seconds)
        {
            if (_fired)
                yield break;
            t += Time.unscaledDeltaTime;
            yield return null;
        }

        HandleRevealFinished();
    }

    void HandleRevealFinished()
    {
        if (_fired || !endDemoHere)
            return;

        // 咆哮待ちの最中に OnBattleStarted が飛んできても、ここでは止めない。
        // 止めるのは待ちきったコルーチン側。入力はその間ブロックし続けている。
        if (_waitingForRoar)
            return;

        if (onlyOnBossFloor && !IsOnBossFloor())
            return;

        // 操作カメラへ戻ってボスの HP バーが満ちきるまでは終わらせない。ボスはその場で止めておく
        if (endAfterBossBarFilled && !_barDone)
        {
            if (!_waitingForBar)
                StartCoroutine(CoEndAfterBossBar());
            return;
        }

        _fired = true;

        // 何よりも先に世界を止める。
        // OnBattleStarted は「演出が終わってプレイヤーが動けるようになった瞬間」なので、
        // ここで 1 フレームでも進ませるとボスを殴れてしまう。
        // 診断ログもシーケンス生成もその後で構わない。
        Time.timeScale = 0f;

        LogRevealDiagnostics();

        Debug.Log("[DemoEnding] ボスの登場演出が終わったので体験版を終了します。", this);
        DemoEndingSequenceController.EnsureExists().Play();
    }

    /// <summary>
    /// 「ボスが見えない」を数値にする。
    /// 位置・向き・画面内かどうかを 1 行で出して、推測せずに原因を切り分けるためのもの。
    /// </summary>
    void LogRevealDiagnostics()
    {
        Camera cam = Camera.main;
        GameObject player = GameObject.FindGameObjectWithTag("Player");

        // 名前ではなく Health を持つ敵側から拾う（Majak のルート名に依存させない）。
        GameObject boss = null;
        foreach (Health h in FindObjectsByType<Health>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (h == null || h.CompareTag("Player"))
                continue;
            if (h.name.IndexOf("Majak", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                boss = h.gameObject;
                break;
            }
        }

        if (boss == null)
        {
            Debug.LogWarning("[DemoEnding][診断] Majak を名前で見つけられませんでした。", this);
            return;
        }

        Vector3 bp = boss.transform.position;
        string camInfo = "カメラ無し";
        if (cam != null)
        {
            Vector3 vp = cam.WorldToViewportPoint(bp);
            bool onScreen = vp.z > 0f && vp.x is > 0f and < 1f && vp.y is > 0f and < 1f;
            camInfo = $"cam={cam.name} camPos={cam.transform.position} viewport=({vp.x:F2},{vp.y:F2},z={vp.z:F1}) 画面内={onScreen}";
        }

        // 実際に描かれているか。bounds が壊れていると位置が正しくても消える。
        var renderers = boss.GetComponentsInChildren<Renderer>(true);
        int visible = 0;
        foreach (Renderer r in renderers)
            if (r != null && r.isVisible) visible++;

        Debug.Log(
            $"[DemoEnding][診断] Majak pos={bp} active={boss.activeInHierarchy} scale={boss.transform.lossyScale}\n"
            + $"  renderer {visible}/{renderers.Length} が isVisible\n"
            + $"  player={(player != null ? player.transform.position.ToString() : "不明")}\n"
            + $"  {camInfo}",
            boss);
    }

    bool IsOnBossFloor()
    {
        DungeonRunController run = FindFirstObjectByType<DungeonRunController>(FindObjectsInactive.Include);
        if (run == null)
            return true; // 判断材料が無いなら止めない（体験版を終わらせ損ねるほうが痛い）

        return run.IsBossFloor(run.CurrentDepth);
    }
}
