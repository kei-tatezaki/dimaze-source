using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// ゲーム内ガイド（説明・演出・セリフ）の再生キュー。
/// 停止・入力ロック・既読管理・一時メッセージの土台。ビートの中身は 2026-08-31 に
/// 旧仕様ごと一度削除した。現在積めるのは <see cref="GameplayGuideBeatIds"/> にある分だけ。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayGuideDirector : MonoBehaviour
{
    public static GameplayGuideDirector Instance { get; private set; }

    [SerializeField] GameplayGuidePresenterUI presenter;


    readonly Queue<string> pendingBeatIds = new();
    Coroutine playRoutine;
    bool skipRequested;

    /// <summary>ヒントを出してから閉じる入力を受け付けるまでの実時間（秒）。移動キー押しっぱなしで即消えるのを防ぐ。</summary>
    const float DismissInputLockSeconds = 0.5f;

    /// <summary>ビートとビートの間。連続で出すときに1枚目を読み終える余白。</summary>
    const float BeatGapSeconds = 0.35f;

    public static bool IsPlaying =>
        Instance != null && Instance.playRoutine != null;

    public static bool ShouldSuppressObjectiveUi() =>
        GameplayGuidePresentation.IsLocked || IsPlaying;

    public static void EnsureExists()
    {
        if (Instance != null)
        {
            Instance.EnsureRunnable();
            return;
        }

        GameplayGuideDirector existing = FindFirstObjectByType<GameplayGuideDirector>(FindObjectsInactive.Include);
        if (existing != null)
        {
            Instance = existing;
            Instance.EnsureRunnable();
            return;
        }

        Transform host = GameSessionState.Instance != null
            ? GameSessionState.Instance.transform
            : FindFirstObjectByType<PersistentSceneLoadFlow>()?.transform;
        if (host == null)
            host = MainCanvasUtility.Find(includeInactive: true)?.transform;
        if (host == null)
            return;

        var go = new GameObject("GameplayGuideDirector");
        go.transform.SetParent(host, false);
        go.SetActive(true);
        Instance = go.AddComponent<GameplayGuideDirector>();
    }

    void EnsureRunnable()
    {
        if (GameSessionState.Instance != null
            && transform.parent != GameSessionState.Instance.transform)
        {
            transform.SetParent(GameSessionState.Instance.transform, false);
        }

        if (!gameObject.activeSelf)
            gameObject.SetActive(true);
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (presenter == null)
            presenter = GetComponentInChildren<GameplayGuidePresenterUI>(true);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    /// <summary>理由表示パネル（一時メッセージ）を出さない。2026-09-24 廃止。</summary>
    const bool DisableTransientMessages = true;

    public static void TryShowTransientMessage(string message, float seconds = 2.5f, bool force = false)
    {
        // 2026-09-24: 理由表示パネルは廃止。チュートリアル用パネルを流用した仮の見た目のままで、
        // プレイを遮るだけだったため。呼び出し元は残してあり、ここで止める（戻すならこの return を消す）。
        // 失敗の返事は各所の失敗音・点滅（ホットバー枠、バックパックリング等）が担う。
        if (DisableTransientMessages)
            return;

        if (string.IsNullOrEmpty(message))
            return;

        if (!force && (IsPlaying || GameplayGuidePresentation.IsLocked))
            return;

        EnsureExists();
        if (Instance == null)
            return;

        Instance.StartCoroutine(Instance.CoShowTransientMessage(message, seconds));
    }

    /// <summary>
    /// 自動テスト用。true の間はガイド・チュートリアルを一切出さない（エディタと開発ビルドのみ有効。
    /// リリースビルドでは常に無効）。毎回の起動で false に戻る。
    /// </summary>
    public static bool DebugSuppressAll;

    /// <summary>DebugSuppressAll が効いているか。リリースビルドでは常に false。</summary>
    public static bool IsDebugSuppressed
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return DebugSuppressAll;
#else
            return false;
#endif
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetDebugSuppress()
    {
        DebugSuppressAll = false;
    }

    public static bool TryEnqueue(string beatId)
    {
        if (string.IsNullOrEmpty(beatId) || !GameSettings.GameplayGuideEnabled || IsDebugSuppressed)
            return false;

        if (HasSeenBeat(beatId))
            return false;

        EnsureExists();
        if (Instance == null)
            return false;

        if (Instance.IsBeatQueued(beatId))
            return true;

        Instance.pendingBeatIds.Enqueue(beatId);
        Instance.TryStartPlayback();
        return true;
    }

    /// <summary>
    /// インタラクト対象が初めて射程に入ったときに呼ぶ。原神型（該当要素に遭遇したら出す）。
    /// 見逃しても、次にまた対象へ近づいたときに再度出る。
    /// </summary>
    public static void RequestInteractBeat()
    {
        // 2026-11-18 廃止（カードを 1 枚に）。呼ばれても何もしない。
    }

    /// <summary>
    /// 敵を初めてまともに視界へ捉えたときに呼ぶ。原神型。
    /// 距離・遮蔽・画面内の判定は <see cref="GameplayGuideAttackWatcher"/> 側で済ませてある。
    /// 見逃しても（＝出る前に敵を見失っても）、次に敵へ近づいたときに再度出る。
    /// </summary>
    /// <returns>積めた、または既に積んである場合 true。既読・ガイド OFF・ホスト未解決なら false。</returns>
    public static bool RequestAttackBeat()
    {
        // 2026-11-18 廃止（カードを 1 枚に）。
        return false;
    }

    /// <summary>
    /// ドレインホールがスロットに載ったときに呼ぶ。
    /// 通常は <see cref="GameplayGuideEncounterWatcher"/> が自動で呼ぶので、
    /// スタート部屋の演出側は何もしなくてよい。
    /// 演出の進行に合わせてタイミングを握りたいときだけ、ここを直接叩く。
    /// </summary>
    /// <returns>積めた、または既に積んである場合 true。</returns>
    public static bool RequestDrainHoleBeat()
    {
        return TryEnqueue(GameplayGuideBeatIds.DrainHole);
    }

    /// <summary>
    /// 鍵持ちを初めてまともに視界へ捉えたときに呼ぶ。原神型。
    /// 見逃しても（＝出る前に鍵持ちを見失っても）、次に近づいたときに再度出る。
    /// </summary>
    public static bool RequestKeyholderBeat()
    {
        // 2026-11-18 廃止（カードを 1 枚に）。
        return false;
    }

    /// <summary>
    /// 杖がバックパックに入ったのに装備されていないときに呼ぶ（1 枚目）。
    /// </summary>
    public static bool RequestOpenBackpackBeat()
    {
        // 2026-11-18 廃止（カードを 1 枚に）。
        return false;
    }

    /// <summary>初めてスキルを奪ったときに呼ぶ（2026-10-20）。</summary>
    public static bool RequestStolenSkillBeat()
    {
        // 2026-11-18 廃止（カードを 1 枚に）。右下の枠と V の点滅（ShouldNudgeStolenSkill）は残す。
        return false;
    }

    /// <summary>初めてアイテムがアイテム枠に入ったときに呼ぶ（2026-10-20）。</summary>
    public static bool RequestUseItemBeat()
    {
        // 2026-11-18 廃止（カードを 1 枚に）。
        return false;
    }

    /// <summary>
    /// 奪ったスキルをまだ 1 回も撃っていないか。右下の枠と V を光らせ続けるかどうかに使う（2026-10-20）。
    /// ガイドが OFF なら光らせない。
    /// </summary>
    public static bool ShouldNudgeStolenSkill()
    {
        if (!GameSettings.GameplayGuideEnabled || IsDebugSuppressed)
            return false;
        // stolen_skill カードの既読には依存しない（カードは廃止）。撃つまで光らせ続ける。
        return !HasSeenBeat(GameplayGuideBeatIds.StolenSkillFired);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void HookSkillCast()
    {
        PlayerSkillRegistry.SkillCastSucceeded -= OnSkillCastSucceeded;
        PlayerSkillRegistry.SkillCastSucceeded += OnSkillCastSucceeded;
    }

    static void OnSkillCastSucceeded(PlayerSkillDefinition definition)
    {
        MarkBeatSeen(GameplayGuideBeatIds.StolenSkillFired);
    }

    public static void RequestSkip()
    {
        if (Instance != null)
            Instance.skipRequested = true;
    }

    /// <summary>
    /// 視聴済みビート。スロット単位で、<see cref="PlayerSlotGuideProgressStore"/> の
    /// sidecar に永続化する。
    ///
    /// 本体セーブ (<see cref="RunSaveData.gameplayGuideSeenBeatIds"/>) ではなく sidecar なのは、
    /// 死亡ワイプで本体セーブごと消えてほしくないから。「どこまで説明を見たか」は
    /// ランの成果ではなくプレイヤーの知識なので、死んでも持ち越す。
    ///
    /// スロット未確定（タイトル直後など）のときは <see cref="NoSlot"/> を積んでおき、
    /// スロットが決まった時点で読み直す。
    /// </summary>
    static readonly HashSet<string> SeenBeats = new();

    const int NoSlot = GameFlowBootIntent.NoSlot;

    /// <summary>SeenBeats が今どのスロットの内容なのか。NoSlot なら未ロード。</summary>
    static int loadedSlotIndex = NoSlot;

    static int CurrentSlotIndex
    {
        get
        {
            GameSessionState session = GameSessionState.Instance;
            return session != null && session.HasActiveSlot ? session.ActiveSlotIndex : NoSlot;
        }
    }

    /// <summary>アクティブスロットが変わっていたら sidecar から読み直す。</summary>
    static void EnsureLoadedForActiveSlot()
    {
        int slot = CurrentSlotIndex;
        if (slot == loadedSlotIndex)
            return;

        SeenBeats.Clear();
        loadedSlotIndex = slot;
        if (slot == NoSlot)
            return;

        foreach (string id in PlayerSlotGuideProgressStore.Read(slot))
            SeenBeats.Add(id);

        // 旧バージョンのセーブ本体にしか記録が無い場合は拾い上げる（片道の移行）。
        GameSlotSaveData save = GameSessionState.Instance?.ActiveSave;
        List<string> legacy = save?.run?.gameplayGuideSeenBeatIds;
        if (legacy == null || legacy.Count == 0)
            return;

        bool changed = false;
        for (int i = 0; i < legacy.Count; i++)
        {
            if (!string.IsNullOrEmpty(legacy[i]) && SeenBeats.Add(legacy[i]))
                changed = true;
        }

        if (changed)
            PlayerSlotGuideProgressStore.Write(slot, SeenBeats);
    }

    public static bool HasSeenBeat(string beatId)
    {
        if (string.IsNullOrEmpty(beatId))
            return true;

        EnsureLoadedForActiveSlot();
        return SeenBeats.Contains(beatId);
    }

    /// <summary>そのスロットで既に見たビート数。タイトルの「n/5」表示用。</summary>
    public static int SeenBeatCountForSlot(int slotIndex)
    {
        if (slotIndex == NoSlot)
            return 0;

        // アクティブスロットならメモリ側が正（まだ flush 前の分も数える）。
        if (slotIndex == loadedSlotIndex && slotIndex == CurrentSlotIndex)
        {
            int count = 0;
            string[] all = GameplayGuideBeatIds.All;
            for (int i = 0; i < all.Length; i++)
            {
                if (SeenBeats.Contains(all[i]))
                    count++;
            }

            return count;
        }

        HashSet<string> stored = PlayerSlotGuideProgressStore.Read(slotIndex);
        int fromFile = 0;
        string[] ids = GameplayGuideBeatIds.All;
        for (int i = 0; i < ids.Length; i++)
        {
            if (stored.Contains(ids[i]))
                fromFile++;
        }

        return fromFile;
    }

    /// <summary>そのスロットのチュートリアルを一通り見終えたか。</summary>
    public static bool HasCompletedGuideForSlot(int slotIndex) =>
        slotIndex != NoSlot && SeenBeatCountForSlot(slotIndex) >= GameplayGuideBeatIds.TotalCount;

    /// <summary>
    /// 指定スロットの視聴済み記録を全消しする。タイトルのリセットボタン用。
    /// 展示で次の来場者に最初から見せ直すときに叩く。
    /// </summary>
    public static void ResetSeenBeatsForSlot(int slotIndex)
    {
        if (slotIndex == NoSlot)
            return;

        PlayerSlotGuideProgressStore.Delete(slotIndex);

        if (slotIndex == loadedSlotIndex)
            SeenBeats.Clear();

        GameSessionState session = GameSessionState.Instance;
        if (session != null && session.ActiveSlotIndex == slotIndex && session.ActiveSave?.run != null)
        {
            List<string> legacy = session.ActiveSave.run.gameplayGuideSeenBeatIds;
            if (legacy != null && legacy.Count > 0)
            {
                legacy.Clear();
                session.FlushActiveSlot();
            }
        }
    }

    /// <summary>
    /// 全スロットの視聴済み記録を消す。TGS ブース用: タイトルに戻るたびに次の来場者へ
    /// 最初からガイドを見せ直す（<see cref="TitleSceneController"/> の resetBoothStateOnTitle）。
    ///
    /// sidecar だけ消しても、セーブ本体の旧フィールド (<see cref="RunSaveData.gameplayGuideSeenBeatIds"/>) に
    /// 同じ ID が残っていると次のロードで <see cref="EnsureLoadedForActiveSlot"/> が拾い直してしまう。
    /// タイトルでは死亡後などで FlushActiveSlot が通らないこともあるので、ファイル側も直接空にする。
    /// </summary>
    public static void ResetSeenBeatsForAllSlots()
    {
        for (int slot = 0; slot < GameSlotSaveData.SlotCount; slot++)
        {
            ResetSeenBeatsForSlot(slot);

            LocalFileSaveBackend backend = LocalFileSaveBackend.Instance;
            if (!backend.SlotExists(slot) || !backend.TryLoadSlot(slot, out GameSlotSaveData data))
                continue;

            List<string> legacy = data?.run?.gameplayGuideSeenBeatIds;
            if (legacy == null || legacy.Count == 0)
                continue;

            legacy.Clear();
            backend.TrySaveSlot(data);
        }

        SeenBeats.Clear();
        loadedSlotIndex = NoSlot;
    }

    /// <summary>
    /// 再生中のビート・待機コルーチン・操作ロックを畳む。タイトルシーンに戻るたびに呼ぶ。
    /// <b>視聴済み記録は消さない</b>（スロットごとに永続化しているため）。
    /// 記録を消したいときは <see cref="ResetSeenBeatsForSlot"/>。
    /// </summary>
    public static void ResetPlaybackForTitle()
    {
        if (Instance != null)
        {
            Instance.StopAllCoroutines();
            Instance.pendingBeatIds.Clear();
            Instance.playRoutine = null;
            Instance.skipRequested = false;
            Instance.presenter?.Hide();
        }

        // 演出中にタイトルへ戻された場合、止めた時間と入力ロックが残るので必ず解く。
        // ここを抜かすとタイトル画面が timeScale = 0 のまま固まる。
        if (GameplayGuidePresentation.IsLocked)
            GameplayGuidePresentation.EndLock();
        GameplayGuidePause.ForceClear();
    }

    /// <summary>後方互換。旧名。中身は <see cref="ResetPlaybackForTitle"/> と同じ。</summary>
    [System.Obsolete("既視記録はスロットに永続化されるようになった。ResetPlaybackForTitle を使うこと。")]
    public static void ResetSeenBeatsForNewSession() => ResetPlaybackForTitle();

    public static void MarkBeatSeen(string beatId)
    {
        if (string.IsNullOrEmpty(beatId))
            return;

        EnsureLoadedForActiveSlot();
        if (!SeenBeats.Add(beatId))
            return;

        int slot = loadedSlotIndex;
        if (slot != NoSlot)
            PlayerSlotGuideProgressStore.Write(slot, SeenBeats);

        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot || session.ActiveSave.run == null)
            return;

        RunSaveData run = session.ActiveSave.run;
        if (run.gameplayGuideSeenBeatIds == null)
            run.gameplayGuideSeenBeatIds = new List<string>();

        if (!run.gameplayGuideSeenBeatIds.Contains(beatId))
            run.gameplayGuideSeenBeatIds.Add(beatId);

        session.FlushActiveSlot();
    }

    bool IsBeatQueued(string beatId)
    {
        if (string.IsNullOrEmpty(beatId))
            return false;

        foreach (string queued in pendingBeatIds)
        {
            if (queued == beatId)
                return true;
        }

        return false;
    }

    void TryStartPlayback()
    {
        if (playRoutine != null || pendingBeatIds.Count == 0)
            return;

        EnsureRunnable();
        playRoutine = StartCoroutine(CoPlayQueue());
    }

    static bool RequiresPresentationLock(string beatId) => !string.IsNullOrEmpty(beatId);

    IEnumerator CoPlayQueue()
    {
        try
        {
            while (pendingBeatIds.Count > 0)
            {
                string beatId = pendingBeatIds.Dequeue();
                if (HasSeenBeat(beatId))
                    continue;

                bool lockInput = RequiresPresentationLock(beatId);

                // 停止する前に、他所が握っている timeScale を必ず返させる。
                // 吸収のスロー（0.3倍）やヒットストップ中に Begin() すると、
                // savedTimeScale にその値が入り、閉じたあとスローのまま戻らない。
                // 順序は WorldSimulationPause.EnterTimeFreeze に合わせている。
                CombatHitStop.Cancel();
                PlayerAbsorbState.CancelSlowdownHoldAndRestore();

                GameplayGuidePause.Begin();
                if (lockInput)
                    GameplayGuidePresentation.BeginLock();

                try
                {
                    yield return CoPlayBeat(beatId);
                    MarkBeatSeen(beatId);
                }
                finally
                {
                    if (lockInput)
                        GameplayGuidePresentation.EndLock();
                    GameplayGuidePause.End();
                }

                // 連続で出すとき、1枚目を閉じた入力が2枚目に流れ込まないよう間を空ける。
                if (pendingBeatIds.Count > 0)
                {
                    if (presenter != null)
                        presenter.Hide();
                    yield return new WaitForSecondsRealtime(BeatGapSeconds);
                }
            }
        }
        finally
        {
            if (presenter != null)
                presenter.Hide();
            playRoutine = null;
            skipRequested = false;

            // 再生が終わってから開き直す。IsPlaying の間は UiPanelStack が開かせない。
            GameplayGuidePresentation.RequestInventoryRestore(this);
        }
    }

    IEnumerator CoPlayBeat(string beatId)
    {
        if (presenter == null)
            presenter = GameplayGuidePresenterUI.EnsureOn(transform);

        skipRequested = false;

        switch (beatId)
        {
            case GameplayGuideBeatIds.Interact:
                yield return CoPlayVisualHintUntilClose(BuildInteractSpec());
                yield break;

            case GameplayGuideBeatIds.Attack:
                yield return CoPlayVisualHintUntilClose(BuildAttackSpec());
                yield break;

            case GameplayGuideBeatIds.DrainHole:
                yield return CoPlayVisualHintUntilClose(BuildDrainHoleSpec());
                yield break;

            case GameplayGuideBeatIds.Keyholder:
                yield return CoPlayVisualHintUntilClose(BuildKeyholderSpec());
                yield break;

            case GameplayGuideBeatIds.OpenBackpack:
                yield return CoPlayVisualHintUntilClose(BuildOpenBackpackSpec());
                yield break;

            case GameplayGuideBeatIds.StolenSkill:
                yield return CoPlayVisualHintUntilClose(BuildStolenSkillSpec());
                yield break;

            case GameplayGuideBeatIds.UseItem:
                yield return CoPlayVisualHintUntilClose(BuildUseItemSpec());
                yield break;

            default:
                Debug.LogWarning("[GameplayGuide] 未実装のビート: " + beatId, this);
                yield break;
        }
    }

    /// <summary>
    /// 表示の瞬間にデバイスを判定する。ブースではパッドとキーボードが両方挿さっていて、
    /// 来場者がどちらを握るかは触るまで分からない。キューに積む時点ではなく、
    /// 実際に出す直前に見るのが一番マシな近似。
    /// </summary>
    static bool UsesGamepad() => InputDevicePreference.UsesGamepadInput();

    /// <summary>
    /// 「調べる」。KB=E / Pad=buttonEast（B）。InputSystem_Actions の Interact に合わせている。
    /// 画像は <see cref="GameplayGuideImageTable"/>（Resources/GameplayGuideImageTable_Default）から引く。
    /// </summary>
    static GameplayGuideHintSpec BuildInteractSpec()
    {
        bool pad = UsesGamepad();
        return new GameplayGuideHintSpec
        {
            titleKey = "guide.interact.title",
            bodyKey = "guide.interact.body",
            image = GameplayGuideImageTable.Resolve(GameplayGuideBeatIds.Interact, pad),
            video = GameplayGuideImageTable.ResolveVideo(GameplayGuideBeatIds.Interact, pad),
            prompts = new[]
            {
                new GameplayGuideKeyPrompt(
                    GameplayOperations.ResolveBoundGlyphKey("Interact", pad, pad ? "B" : "E"),
                    "guide.interact.prompt", faceButton: pad),
            },
        };
    }

    /// <summary>
    /// 「斬る」。グリフは <see cref="GameplayOperationCatalog"/> から引く（KB=MouseLeft / Pad=A）。
    /// ここで直書きしないのは、操作ガイド HUD とキー設定画面が同じカタログを見ているから。
    /// 片方だけ変えると表示がずれる。
    /// 画像は <see cref="GameplayGuideImageTable"/> から引く。
    /// </summary>
    static GameplayGuideHintSpec BuildAttackSpec()
    {
        bool pad = UsesGamepad();
        string glyph = GameplayOperations.GetGlyphKey(GameplayOperationId.Attack, pad);
        if (string.IsNullOrWhiteSpace(glyph))
            glyph = pad ? "A" : "MouseLeft";

        return new GameplayGuideHintSpec
        {
            titleKey = "guide.attack.title",
            bodyKey = "guide.attack.body",
            image = GameplayGuideImageTable.Resolve(GameplayGuideBeatIds.Attack, pad),
            video = GameplayGuideImageTable.ResolveVideo(GameplayGuideBeatIds.Attack, pad),
            prompts = new[]
            {
                new GameplayGuideKeyPrompt(glyph, "guide.attack.prompt", faceButton: pad),
                // 回避（2026-10-20）。KB=Space / Pad=A
                new GameplayGuideKeyPrompt(ActionGlyph.ResolveGlyphKey("Player/Crouch", pad, pad ? "A" : "Space"), "guide.attack.dodge_prompt", faceButton: pad),
            },
        };
    }

    /// <summary>
    /// 「ドレインホール」。KB=R / Pad=RT。InputSystem_Actions の Decoy に合わせている
    /// （<see cref="PlayerDrainHoleSkill"/> はこのアクションを読む）。
    /// カタログには乗っていないのでここは直書き。キー設定画面に出すときは
    /// <see cref="GameplayOperationCatalog"/> へ移して、ここも引き直すこと。
    /// 画像は <see cref="GameplayGuideImageTable"/> から引く。
    /// </summary>
    static GameplayGuideHintSpec BuildDrainHoleSpec()
    {
        bool pad = UsesGamepad();
        return new GameplayGuideHintSpec
        {
            titleKey = "guide.drain_hole.title",
            bodyKey = "guide.drain_hole.body",
            image = GameplayGuideImageTable.Resolve(GameplayGuideBeatIds.DrainHole, pad),
            video = GameplayGuideImageTable.ResolveVideo(GameplayGuideBeatIds.DrainHole, pad),
            prompts = new[]
            {
                new GameplayGuideKeyPrompt(ActionGlyph.ResolveGlyphKey("Player/Decoy", pad, pad ? "RT" : "R"), "guide.drain_hole.prompt"),
            },
        };
    }

    /// <summary>
    /// 「持ち物を開く」。グリフは <see cref="GameplayOperationCatalog"/> の OpenInventory から引く
    /// （KB=Tab / Pad=LT）。キー設定で変えた人にも正しい表記が出る。
    /// 画像は <see cref="GameplayGuideImageTable"/> から引く。
    /// </summary>
    static GameplayGuideHintSpec BuildOpenBackpackSpec()
    {
        bool pad = UsesGamepad();
        string glyph = GameplayOperations.GetGlyphKey(GameplayOperationId.OpenInventory, pad);
        if (string.IsNullOrWhiteSpace(glyph))
            glyph = pad ? "LT" : "Tab";

        return new GameplayGuideHintSpec
        {
            titleKey = "guide.open_backpack.title",
            bodyKey = "guide.open_backpack.body",
            image = GameplayGuideImageTable.Resolve(GameplayGuideBeatIds.OpenBackpack, pad),
            video = GameplayGuideImageTable.ResolveVideo(GameplayGuideBeatIds.OpenBackpack, pad),
            prompts = new[]
            {
                new GameplayGuideKeyPrompt(glyph, "guide.open_backpack.prompt"),
            },
        };
    }

    /// <summary>
    /// 「奪ったスキル」（2026-10-20）。KB=V / Pad=Y で撃つ、KB=E / Pad=十字下で切り替える。割り当てから引く。
    /// </summary>
    static GameplayGuideHintSpec BuildStolenSkillSpec()
    {
        bool pad = UsesGamepad();
        return new GameplayGuideHintSpec
        {
            titleKey = "guide.stolen_skill.title",
            bodyKey = "guide.stolen_skill.body",
            image = GameplayGuideImageTable.Resolve(GameplayGuideBeatIds.StolenSkill, pad),
            video = GameplayGuideImageTable.ResolveVideo(GameplayGuideBeatIds.StolenSkill, pad),
            prompts = new[]
            {
                new GameplayGuideKeyPrompt(ActionGlyph.ResolveGlyphKey("Player/Skill1", pad, pad ? "Y" : "V"), "guide.stolen_skill.prompt", faceButton: pad),
                new GameplayGuideKeyPrompt(ActionGlyph.ResolveGlyphKey("Player/SkillWheelNext", pad, pad ? "DpadDown" : "E"), "guide.stolen_skill.switch_prompt"),
            },
        };
    }

    /// <summary>
    /// 「アイテム」（2026-10-20）。KB=数字キーで選んで C / Pad=LB・RB で選んで十字右。持ち物は Tab / LT。
    /// </summary>
    static GameplayGuideHintSpec BuildUseItemSpec()
    {
        bool pad = UsesGamepad();
        string select = pad ? ActionGlyph.ResolveGlyphKey("Player/Next", true, "RB") : "1";
        string inv = GameplayOperations.GetGlyphKey(GameplayOperationId.OpenInventory, pad);
        if (string.IsNullOrWhiteSpace(inv))
            inv = pad ? "LT" : "Tab";
        return new GameplayGuideHintSpec
        {
            titleKey = "guide.use_item.title",
            bodyKey = "guide.use_item.body",
            image = GameplayGuideImageTable.Resolve(GameplayGuideBeatIds.UseItem, pad),
            video = GameplayGuideImageTable.ResolveVideo(GameplayGuideBeatIds.UseItem, pad),
            prompts = new[]
            {
                new GameplayGuideKeyPrompt(select, pad ? "guide.use_item.select_prompt_pad" : "guide.use_item.select_prompt"),
                new GameplayGuideKeyPrompt(ActionGlyph.ResolveGlyphKey("Player/UseItem", pad, pad ? "DpadRight" : "C"), "guide.use_item.prompt"),
                new GameplayGuideKeyPrompt(inv, "guide.open_backpack.prompt"),
            },
        };
    }

    /// <summary>
    /// 「鍵を持った敵」。押すボタンの無い説明なのでキー表記は出さない。
    /// 空の prompts を渡すのではなく null にしてある（行を作らずに本文を広く使わせる）。
    /// 画像（頭上の鍵アイコンのスクショ）は <see cref="GameplayGuideImageTable"/> から引く。
    /// </summary>
    static GameplayGuideHintSpec BuildKeyholderSpec()
    {
        return new GameplayGuideHintSpec
        {
            titleKey = "guide.keyholder.title",
            bodyKey = "guide.keyholder.body",
            image = GameplayGuideImageTable.Resolve(GameplayGuideBeatIds.Keyholder, UsesGamepad()),
                video = GameplayGuideImageTable.ResolveVideo(GameplayGuideBeatIds.Keyholder, UsesGamepad()),
            prompts = null,
        };
    }

    IEnumerator CoPlayVisualHintUntilClose(GameplayGuideHintSpec spec)
    {
        if (presenter == null)
            yield break;

        presenter.SetPortrait(null);
        presenter.ShowVisualHint(spec);
        skipRequested = false;
        yield return null;

        yield return CoWaitForDismiss();
    }

    /// <summary>
    /// 任意キーで閉じる。ただし出した直後の <see cref="DismissInputLockSeconds"/> 秒は受け付けない。
    ///
    /// これが無いと事故る: 画面を止めた瞬間、来場者はたいてい W を押しっぱなしにしている。
    /// 任意キー判定はその W を「閉じる入力」として即座に拾うので、読む間もなく消える。
    /// エルデンリングのメッセージは画面を止めないのでこの問題が起きないが、こちらは止めるので要る。
    /// </summary>
    IEnumerator CoWaitForDismiss()
    {
        float elapsed = 0f;
        while (elapsed < DismissInputLockSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            UiCursorPolicy.ApplyForCurrentMode();
            yield return null;
        }

        while (!skipRequested && !WasAnyDismissPressed())
        {
            UiCursorPolicy.ApplyForCurrentMode();
            yield return null;
        }
    }

    IEnumerator CoPlayContextualHintUntilClose(string speaker, string messageKey)
    {
        if (presenter == null || string.IsNullOrEmpty(messageKey))
            yield break;

        presenter.SetPortrait(null);
        presenter.Show();
        presenter.SetLine(speaker, GameStrings.Get(messageKey));
        skipRequested = false;
        yield return null;
        yield return CoWaitForDismiss();
    }

    static Transform ResolvePlayerTransform()
    {
        GameObject[] tagged = GameObject.FindGameObjectsWithTag("Player");
        for (int i = 0; i < tagged.Length; i++)
        {
            GameObject go = tagged[i];
            if (go == null || !go.activeInHierarchy)
                continue;
            if (go.CompareTag("Enemy") || go.GetComponentInParent<EnemyCombatVitality>() != null)
                continue;
            return go.transform;
        }

        return null;
    }

    IEnumerator CoShowTransientMessage(string message, float seconds)
    {
        if (presenter == null)
            presenter = GameplayGuidePresenterUI.EnsureOn(transform);

        if (presenter == null)
            yield break;

        presenter.Show();
        presenter.SetLine(string.Empty, message);
        yield return new WaitForSecondsRealtime(Mathf.Max(0.5f, seconds));
        if (!IsPlaying)
            presenter.Hide();
    }

    /// <summary>
    /// 何を押しても閉じる。スタッフ不在のブースで「特定のキーに気づかない人が固まる」事故を防ぐため。
    /// マウスのクリックとパッドの主要ボタンも拾う。スティックとトリガーは誤爆するので見ない。
    /// </summary>
    internal static bool WasAnyDismissPressed()
    {
        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
            return true;

        Mouse mouse = Mouse.current;
        if (mouse != null
            && (mouse.leftButton.wasPressedThisFrame
                || mouse.rightButton.wasPressedThisFrame
                || mouse.middleButton.wasPressedThisFrame))
        {
            return true;
        }

        Gamepad gamepad = Gamepad.current;
        if (gamepad == null)
            return false;

        return gamepad.buttonSouth.wasPressedThisFrame
            || gamepad.buttonEast.wasPressedThisFrame
            || gamepad.buttonWest.wasPressedThisFrame
            || gamepad.buttonNorth.wasPressedThisFrame
            || gamepad.leftShoulder.wasPressedThisFrame
            || gamepad.rightShoulder.wasPressedThisFrame
            || gamepad.startButton.wasPressedThisFrame
            || gamepad.selectButton.wasPressedThisFrame
            || gamepad.dpad.up.wasPressedThisFrame
            || gamepad.dpad.down.wasPressedThisFrame
            || gamepad.dpad.left.wasPressedThisFrame
            || gamepad.dpad.right.wasPressedThisFrame;
    }
}
