using System;

using System.Collections.Generic;

using UnityEngine;

using UnityEngine.Serialization;



public readonly struct PlayerSkillUseCheckResult

{

    public readonly bool CanUse;

    public readonly string Reason;



    public PlayerSkillUseCheckResult(bool canUse, string reason = "")

    {

        CanUse = canUse;

        Reason = reason ?? "";

    }



    public static PlayerSkillUseCheckResult Success => new PlayerSkillUseCheckResult(true, "");

}



/// <summary>吸収奪取スキルの提供結果。</summary>
public enum StolenSkillOfferResult
{
    Rejected,
    Stacked,
    Placed,
    NeedsSwap,
    /// <summary>ホイール4枠が埋まっていたので控えに入れた（同じスキルが控えにあれば積み増し）。</summary>
    Reserved,
}

/// <summary>フリー4枠＋ストック管理。正の入口は <see cref="TryOfferStolenSkill"/>（旧永久習得はオフ）。</summary>

[DisallowMultipleComponent]

public partial class PlayerSkillRegistry : MonoBehaviour

{

    public static event Action SkillsChanged;

    /// <summary>4枠満杯＋別スキル奪取時。UI が購読して入れ替え画面を開く。</summary>
    public static event Action<PlayerSkillDefinition> StolenSkillSwapRequired;

    /// <summary>奪ったスキルを撃ち終えたとき（魔力を払う直前）。ガイドが「1 回撃った」を知るのに使う（2026-10-20）。</summary>
    public static event Action<PlayerSkillDefinition> SkillCastSucceeded;



    [Tooltip("スロット1〜4 の初期割当（実行開始時にクリアされる）")]

    [SerializeField] PlayerSkillDefinition[] slotSkills = new PlayerSkillDefinition[4];



    [Tooltip("Play 開始時に習得・割当を空にする")]

    [SerializeField] bool resetOnPlayStart = true;



    [Tooltip("死亡時に習得・割当・クールダウンをすべて空にする（SP 解放は未実装）")]
    [FormerlySerializedAs("resetOnDeath")]
    [FormerlySerializedAs("resetSlotAssignmentsOnDeath")]
    [SerializeField] bool resetSkillsOnDeath = true;

    [Tooltip("使用可能なスキルスロット数（V のみ = 1）。")]
    [SerializeField, Range(1, 1)] int activeSlotCount = 1;

    [Tooltip("回転ホットバーで V に装備中のスキル index（習得リスト内の wheel 対象）。")]
    [SerializeField] int wheelSelectedIndex;

    [Tooltip("ホットバー見た目の回転段（0〜3）。スキル未習得でも右矢印で進む。")]
    [SerializeField] int wheelVisualStep;

    // フリー4枠（部位とは無関係）
    readonly List<PlayerSkillDefinition> learned = new() { null, null, null, null };
    readonly int[] stockCounts = new int[4];
    readonly bool[] infiniteFlags = new bool[4];
    readonly Dictionary<PlayerSkillDefinition, float> _cooldownUntilBySkill = new();
    readonly Dictionary<PlayerSkillDefinition, float> _cooldownDurationBySkill = new();

    PlayerSkillDefinition _pendingSwapSkill;
    // 入れ替えを聞いている最中に食べた別の魔法陣（2026-11-13 本人「後ろに貯まるようにしよう。スタックって感じ」）。
    // 今の質問が終わったら、食べた順に 1 つずつ聞く
    readonly List<PlayerSkillDefinition> _swapQueue = new List<PlayerSkillDefinition>();

    Health _health;



    public IReadOnlyList<PlayerSkillDefinition> LearnedSkills => learned;

    public int ActiveSlotCount => activeSlotCount;

    /// <summary>コードからスロット数を変更（常に V 枠 1 のみ）。</summary>
    public void SetActiveSlotCount(int count)
    {
        const int clamped = 1;
        if (activeSlotCount == clamped)
            return;

        activeSlotCount = clamped;
        ClearInactiveSlotAssignments();
        SyncWheelToSlot1();
        SkillsChanged?.Invoke();
    }

    public bool IsSlotActive(int slotIndex) =>
        slotIndex >= 0 && slotIndex < activeSlotCount;

    public bool IsSlotActive(PlayerSkillSlotId slot) => IsSlotActive((int)slot);



    void Awake()

    {

        if (resetOnPlayStart
            && (!RunSaveRuntimeBridge.WantsSkillRestoreFromSave()
                || EditorSceneDebugMode.IsActive))

            ResetAllSkills();

    }



    void OnEnable()

    {

        PlayerSkillAbsorbSteal.Bind();
        PlayerMana.Changed -= OnManaChanged;
        PlayerMana.Changed += OnManaChanged;

    }



    void OnDisable()

    {

        PlayerSkillAbsorbSteal.Unbind();
        PlayerMana.Changed -= OnManaChanged;

    }

    // ------------------------------------------------- 魔力（2026-10-16 ストック制 → 魔力制）

    int _lastManaUnitsSignature = int.MinValue;

    /// <summary>この技を今の魔力で何回撃てるか（floor(魔力 ÷ 1 回ぶん)）。</summary>
    public static int ManaUnitsFor(PlayerSkillDefinition definition)
    {
        if (definition == null)
            return 0;
        return Mathf.Min(MaxStockPerSlot, Mathf.FloorToInt((PlayerMana.Current + 0.001f) / definition.ManaUnit));
    }

    /// <summary>
    /// 魔力が変わった。枠の「あと何回」が変わったときだけ SkillsChanged を出す
    /// （あふれの漏れは毎フレーム来るので、毎回出すと HUD が作り直し続ける）。
    /// </summary>
    void OnManaChanged(float delta, PlayerMana.Reason reason)
    {
        int sig = 17;
        for (int i = 0; i < learned.Count; i++)
            sig = sig * 31 + (learned[i] != null ? ManaUnitsFor(learned[i]) : -1);
        for (int i = 0; i < _reserve.Count; i++)
            sig = sig * 31 + (_reserve[i].skill != null ? ManaUnitsFor(_reserve[i].skill) : -1);
        if (sig == _lastManaUnitsSignature)
            return;
        _lastManaUnitsSignature = sig;
        SkillsChanged?.Invoke();
    }



    void Start()

    {

        BindDeathReset();

        ItemBox.EquipmentChanged += OnEquipmentOrStatsChanged;

        var alloc = PlayerAllocatableStats.FindPlayerInstance();
        if (alloc != null) alloc.StatsChanged += OnEquipmentOrStatsChanged;

        activeSlotCount = 1;
        PruneInvalidSlotAssignments();
        ClearInactiveSlotAssignments();
        ClampWheelIndex();
        SyncWheelToSlot1();

        // 中断セーブからの再開: 作り直されたプレイヤーへスキル枠とドレインホール所持を戻す。
        // Start にあるのは PlayerDrainHoleSkill.Awake の取り消し（RevokeForNewRun）より後に走らせるため。
        if (!EditorSceneDebugMode.IsActive && CompareTag("Player"))
            RunSaveRuntimeBridge.TryRestoreRunSkillStateToPlayer();

    }



    void OnDestroy()

    {

        UnbindDeathReset();

        ItemBox.EquipmentChanged -= OnEquipmentOrStatsChanged;

        var alloc = PlayerAllocatableStats.FindPlayerInstance();
        if (alloc != null) alloc.StatsChanged -= OnEquipmentOrStatsChanged;

    }



    /// <summary>
    /// <b>Health.OnDeath は購読しない。</b>
    ///
    /// 以前はここで購読して、死んだ瞬間にスキルを全消ししていた。
    /// ところが <see cref="PlayerDeathDungeonReturn.OnPlayerDeath"/> は
    /// <b>その死がランの終わりかどうかをまだ決めていない</b>。
    ///
    ///   ・復活アイテムを持っていれば、その場で復活してランは続く
    ///   ・ダンジョン内リスポーンの経路でもランは続く
    ///
    /// OnDeath のリスナーは全部同時に走るので、この分岐に入る前に
    /// スキルが消えていた ―― <b>復活したのに手ぶら</b>になる。
    ///
    /// 消してよいのはランが実際に畳まれるときだけなので、
    /// <see cref="GameSessionState.WipeActiveSlot"/>（セーブを消す場所）から
    /// <see cref="ResetRuntimeForRunTeardown"/> を呼ぶ形にした。
    /// セーブの破棄とランタイムの破棄が同じ1箇所で揃う。
    /// </summary>
    void BindDeathReset()
    {
        // 何も購読しない。残してあるのは、呼び出し元（Awake / OnEnable）を
        // 触らずに意図だけ差し替えるため。
    }

    void UnbindDeathReset()
    {
        // 旧実装の購読が残っているセーブ・シーンのための保険。
        if (_health != null)
            _health.OnDeath.RemoveListener(ResetSkillsOnDeath);

        _health = null;
    }

    /// <summary>
    /// ランが畳まれた。習得・割当・永続 sidecar とドレインホールの所持をまとめて捨てる。
    ///
    /// 呼ぶのは <see cref="GameSessionState.WipeActiveSlot"/> ただ1箇所。
    /// 「セーブを消す」と「ランタイムを消す」がズレると、
    /// 復活したのに手ぶら／消したはずが残っている、のどちらかが必ず起きる。
    /// </summary>
    public static void ResetRuntimeForRunTeardown()
    {
        PlayerSkillRegistry registry = FindPlayerInstance();
        if (registry != null)
            registry.ResetSkillsOnDeath();
        else
            DrainHoleGrantState.RevokeForNewRun();   // プレイヤーが居なくても所持は落とす
    }



    void OnEquipmentOrStatsChanged()

    {

        PruneInvalidSlotAssignments();
        ClampWheelIndex();
        SyncWheelToSlot1();

        SkillsChanged?.Invoke();

    }



    /// <summary>恵み「食べて癒える」: 魔法を食べるたび最大 HP の割合だけ回復。</summary>
    void HealByRunBoon()
    {
        float f = RunBoons.HealFraction();
        if (f <= 0f) return;
        if (!RunBoons.CanHealNow(Time.time, RunBoons.LastHealAt)) return;   // 1 秒に 1 回まで
        Health hp = _health != null ? _health : GetComponentInParent<Health>();
        if (hp == null) return;
        RunBoons.LastHealAt = Time.time;
        hp.Heal(hp.maxHealth * f);
    }

    /// <summary>習得済みと Z/X/C/V 割当をすべて空にする。</summary>

    public void ResetAllSkills()

    {

        for (int i = 0; i < 4; i++)
        {
            learned[i] = null;
            stockCounts[i] = 0;
            infiniteFlags[i] = false;
        }
        wheelSelectedIndex = 0;
        wheelVisualStep = 0;
        _pendingSwapSkill = null;
        _swapQueue.Clear();
        ClearReserve();

        ClearSlotAssignments();
        ClearAllCooldowns();
        SpellEaterGrowth.ResetForRun();   // スペルイーターの成長もランだけ（2026-11-12）
        GorotsukiGauntletDrop.ResetForRun();
        PlayerMana.ResetToZero();
        SkillsChanged?.Invoke();

    }

    /// <summary>死亡時: 習得・割当・永続 sidecar をすべて空にする。</summary>
    public void ResetSkillsOnDeath()
    {
        ResetAllSkills();
        StolenSkillPersistence.ClearForActiveSlot();

        // ドレインホールもランごとの所持物。次のランのスタート部屋で拾い直す。
        DrainHoleGrantState.RevokeForNewRun();
    }

    public void CaptureLearnedSkillIds(List<string> dest)
    {
        // 旧永久習得のセーブ用。ワンタイム制では常に空。
        dest?.Clear();
    }

    /// <summary>
    /// 旧永続習得セーブの復元口。ワンタイムストック制では復元するものが無いので何もしない。
    ///
    /// ここで ResetAllSkills() を呼ばないこと。シーンロード時の
    /// RunSaveRuntimeBridge.ApplyRunToRuntime から通る経路があり、
    /// 呼ぶとランタイム保持のワンタイムストックが層移動のたびに消える。
    /// </summary>
    public void RestoreLearnedSkills(IReadOnlyList<string> skillIds)
    {
    }

    // ------------------------------------------------- 階層入場スナップショット

    /// <summary>
    /// 現在のスキル状態を丸ごと控える（EASY の巻き戻し用）。
    /// ワンタイムストック制なので、習得スキルだけでなく残り使用回数まで含めないと
    /// 「巻き戻したのに弾が減ったまま」になる。
    /// </summary>
    public void CaptureRuntimeSkillState(
        List<string> skillIds,
        List<int> stocks,
        List<bool> infinites,
        out int wheelSelected,
        out int wheelStep)
    {
        skillIds?.Clear();
        stocks?.Clear();
        infinites?.Clear();

        for (int i = 0; i < learned.Count; i++)
        {
            PlayerSkillDefinition definition = learned[i];
            skillIds?.Add(definition != null && definition.HasValidId ? definition.skillId : "");
            stocks?.Add(i < stockCounts.Length ? stockCounts[i] : 0);
            infinites?.Add(i < infiniteFlags.Length && infiniteFlags[i]);
        }

        // 5 個目以降は控え（2026-10-08）。旧セーブは 4 個だけなので控えは空になる
        AppendReserveTo(skillIds, stocks, infinites);

        wheelSelected = wheelSelectedIndex;
        wheelStep = wheelVisualStep;
    }

    /// <summary>
    /// <see cref="CaptureRuntimeSkillState"/> で控えた状態へ戻す。
    /// 解決できない skillId（定義が消えた等）は空枠として扱う。
    /// </summary>
    public void RestoreRuntimeSkillState(
        IReadOnlyList<string> skillIds,
        IReadOnlyList<int> stocks,
        IReadOnlyList<bool> infinites,
        int wheelSelected,
        int wheelStep)
    {
        if (skillIds == null)
            return;

        ClearSlotAssignments();

        for (int i = 0; i < learned.Count; i++)
        {
            string id = i < skillIds.Count ? skillIds[i] : "";
            PlayerSkillDefinition definition = PlayerSkillDefinitionLookup.FindBySkillId(id);

            learned[i] = definition;

            if (i < stockCounts.Length)
                stockCounts[i] = definition != null && stocks != null && i < stocks.Count ? stocks[i] : 0;

            if (i < infiniteFlags.Length)
                infiniteFlags[i] = definition != null && infinites != null && i < infinites.Count && infinites[i];
        }

        RestoreReserveFrom(skillIds, stocks, infinites, learned.Count);

        wheelSelectedIndex = Mathf.Clamp(wheelSelected, 0, Mathf.Max(0, learned.Count - 1));
        wheelVisualStep = wheelStep;

        // 最小版: 成長はセーブしていないので、戻した魔法の数までつぼみを合わせる（2026-11-12 夜）
        if (SpellEaterMinimalRules.Enabled)
        {
            int filled = 0;
            for (int i = 0; i < learned.Count && i < 4; i++) if (learned[i] != null) filled = i + 1;
            SpellEaterGrowth.EnsureBudsAtLeast(filled);
        }

        // 巻き戻した先のスキルはまだ一度も撃っていない扱いにする。
        // クールダウンを持ち越すと、死ぬ直前に撃ったスキルが復活直後に使えない。
        ClearAllCooldowns();

        SyncWheelToSlot1();
        PruneInvalidSlotAssignments();
        SkillsChanged?.Invoke();
    }

    void ClearSlotAssignments()
    {
        if (slotSkills == null || slotSkills.Length < 4)
            slotSkills = new PlayerSkillDefinition[4];
        else
        {
            for (int i = 0; i < slotSkills.Length; i++)
                slotSkills[i] = null;
        }
    }



    public bool IsLearned(PlayerSkillDefinition definition)

    {

        if (definition == null || !definition.HasValidId)

            return false;

        return learned.Exists(s => s != null && s.skillId == definition.skillId);

    }



    public PlayerSkillDefinition GetAssignedSkill(PlayerSkillSlotId slot) =>

        GetAssignedSkill((int)slot);



    public PlayerSkillDefinition GetAssignedSkill(int slotIndex)

    {

        if (slotSkills == null || slotIndex < 0 || slotIndex >= slotSkills.Length)

            return null;

        return slotSkills[slotIndex];

    }



    public bool IsAssignedToAnySlot(PlayerSkillDefinition definition)

    {

        if (definition == null || slotSkills == null)

            return false;



        for (int i = 0; i < slotSkills.Length; i++)

        {

            if (slotSkills[i] == definition)

                return true;

        }



        return false;

    }



    public bool CanUseSkillInSlot(PlayerSkillSlotId slot, PlayerSkillDefinition definition)

    {

        if (!IsSlotActive(slot))

            return false;

        PlayerSkillDefinition assigned = GetAssignedSkill(slot);

        return assigned == definition && CheckCanUseSkill(definition).CanUse;

    }



    public PlayerSkillUseCheckResult CheckCanUseSkill(PlayerSkillSlotId slot)

    {

        if (!IsSlotActive(slot))

            return new PlayerSkillUseCheckResult(false, $"{slot} は未解放です");

        PlayerSkillDefinition assigned = GetAssignedSkill(slot);

        if (assigned == null)

            return new PlayerSkillUseCheckResult(false, $"{slot} にスキルがありません");

        return CheckCanUseSkill(assigned);

    }



    /// <summary>UI のアクティブ表示・ZXCV 割当・ドラッグ可否。素ステのみ（武器は見ない）。</summary>
    public PlayerSkillUseCheckResult CheckSkillActive(PlayerSkillDefinition definition)
    {
        if (definition == null)
            return new PlayerSkillUseCheckResult(false, "スキルがありません");
        if (!IsLearned(definition))
            return new PlayerSkillUseCheckResult(false, "まだ習得していません");

        int slotIndex = FindSlotIndexBySkillId(definition.skillId);
        if (slotIndex >= 0 && GetStockAt(slotIndex) <= 0)
            return new PlayerSkillUseCheckResult(false, "魔力が足りません");

        return CheckStatsRequirement(definition.requirement);
    }

    /// <summary>戦闘中の発動可否。素ステ＋必要武器。</summary>
    public PlayerSkillUseCheckResult CheckCanCastSkill(PlayerSkillDefinition definition)
    {
        PlayerSkillUseCheckResult active = CheckSkillActive(definition);
        if (!active.CanUse)
            return active;

        PlayerSkillRequirement req = definition.requirement;
        if (req != null && req.requiredWeaponKind != WeaponKind.None && ResolveEquippedWeaponKind() != req.requiredWeaponKind)
            return new PlayerSkillUseCheckResult(false, $"{FormatWeaponKind(req.requiredWeaponKind)} を装備していません");

        PlayerSkillUseCheckResult cooldown = CheckCooldownRequirement(definition);
        if (!cooldown.CanUse)
            return cooldown;

        return PlayerSkillUseCheckResult.Success;
    }

    /// <summary>戦闘中の発動可否（<see cref="CheckCanCastSkill"/> と同じ）。</summary>
    public PlayerSkillUseCheckResult CheckCanUseSkill(PlayerSkillDefinition definition) =>
        CheckCanCastSkill(definition);

    PlayerSkillUseCheckResult CheckStatsRequirement(PlayerSkillRequirement req)
    {
        if (req == null)
            return PlayerSkillUseCheckResult.Success;

        bool needsStats = req.minPower > 0f || req.minSpeed > 0f;
        UnitStats stats = needsStats ? ResolvePlayerUnitStats() : null;
        if (needsStats && stats == null)
            return new PlayerSkillUseCheckResult(false, "プレイヤーステータスが見つかりません");

        if (needsStats && stats.AttackWithoutEquipment + 0.001f < req.minPower)
            return new PlayerSkillUseCheckResult(false, $"Power が {FormatValue(req.minPower)} 必要です（現在 {FormatValue(stats.AttackWithoutEquipment)}）");
        if (needsStats && stats.MoveSpeedWithoutEquipment + 0.001f < req.minSpeed)
            return new PlayerSkillUseCheckResult(false, $"Speed が {FormatValue(req.minSpeed)} 必要です（現在 {FormatValue(stats.MoveSpeedWithoutEquipment)}）");

        return PlayerSkillUseCheckResult.Success;
    }



    /// <summary>旧 API。内部は <see cref="TryOfferStolenSkill"/>（ストック制）。満杯の別スキルは失敗。</summary>
    public bool LearnSkill(PlayerSkillDefinition definition, bool autoAssignFirstEmptySlot = true)
    {
        StolenSkillOfferResult result = TryOfferStolenSkill(definition);
        if (result != StolenSkillOfferResult.Stacked && result != StolenSkillOfferResult.Placed)
            return false;

        if (autoAssignFirstEmptySlot && result == StolenSkillOfferResult.Placed)
            SelectWheelSkill(definition);

        return true;
    }

    public bool AssignSkillToSlot(PlayerSkillSlotId slot, PlayerSkillDefinition definition)

    {

        if (definition != null && !IsLearned(definition))

            return false;

        if (definition != null && !CheckSkillActive(definition).CanUse)

            return false;



        int index = (int)slot;

        if (!IsSlotActive(index))
            return false;

        if (slotSkills == null || slotSkills.Length < 4)

            slotSkills = new PlayerSkillDefinition[4];



        if (index < 0 || index >= slotSkills.Length)

            return false;



        slotSkills[index] = definition;

        if (index == 0 && definition != null)
            SelectWheelSkill(definition);
        else if (index == 0)
            SyncWheelToSlot1();

        SkillsChanged?.Invoke();

        return true;

    }

    public void ForceEquipWheelSkill(PlayerSkillDefinition definition)
    {
        if (definition == null || !definition.HasValidId)
            return;

        if (!IsLearned(definition))
            ForceLearnSkill(definition);

        SelectWheelSkill(definition);
        if (GetSelectedWheelSkill() != definition)
            ForceAssignSkillToSlot(PlayerSkillSlotId.Slot1, definition);

        SkillsChanged?.Invoke();
    }

    /// <summary>テスト・チュートリアル。内部は <see cref="TryOfferStolenSkill"/>。</summary>
    public void ForceLearnSkill(PlayerSkillDefinition definition)
    {
        TryOfferStolenSkill(definition);
    }

    /// <summary>チュートリアル等。ステータス要件を見ずに習得＋枠へ割り当てる。</summary>
    public bool ForceAssignSkillToSlot(PlayerSkillSlotId slot, PlayerSkillDefinition definition)
    {
        int index = (int)slot;
        if (slotSkills == null || slotSkills.Length < 4)
            slotSkills = new PlayerSkillDefinition[4];

        if (index < 0 || index >= slotSkills.Length)
            return false;

        if (definition != null && !IsLearned(definition))
            TryOfferStolenSkill(definition);

        slotSkills[index] = definition;
        SkillsChanged?.Invoke();
        return true;
    }

    public static PlayerSkillRegistry FindPlayerInstance()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        return player != null ? player.GetComponent<PlayerSkillRegistry>() : null;
    }

    /// <summary>スロット間のスキル移動・入れ替え（中間 Refresh を1回に抑える）。</summary>
    public bool MoveSkillBetweenSlots(int fromIndex, int toIndex)
    {
        if (fromIndex == toIndex)
            return false;

        if (!IsSlotActive(fromIndex) || !IsSlotActive(toIndex))
            return false;

        if (slotSkills == null || slotSkills.Length < 4)
            slotSkills = new PlayerSkillDefinition[4];

        if (fromIndex < 0 || fromIndex >= slotSkills.Length || toIndex < 0 || toIndex >= slotSkills.Length)
            return false;

        PlayerSkillDefinition moving = slotSkills[fromIndex];
        if (moving == null || !CheckSkillActive(moving).CanUse)
            return false;

        PlayerSkillDefinition target = slotSkills[toIndex];
        if (target != null && !CheckSkillActive(target).CanUse)
            return false;

        slotSkills[fromIndex] = target;
        slotSkills[toIndex] = moving;
        SkillsChanged?.Invoke();
        return true;
    }



    public bool TryLearnFromInventorySlot(int inventorySlot)
    {
        if (ItemBox.instance == null)
            return false;

        string itemId = ItemBox.instance.GetInventoryItemId(inventorySlot);
        ItemData data = ItemBox.instance.GetItemData(itemId);
        if (data == null || !data.IsSkillBook)
            return false;

        PlayerSkillDefinition skill = data.skillDefinition;
        if (skill == null)
            return false;

        // 新ストック制: 同一なら加算、空きなら配置。満杯の別スキルは失敗（本は消費しない）。
        StolenSkillOfferResult result = TryOfferStolenSkill(skill);
        if (result != StolenSkillOfferResult.Stacked && result != StolenSkillOfferResult.Placed)
            return false;

        ItemBox.instance.ClearInventorySlot(inventorySlot);
        Debug.Log($"[PlayerSkillRegistry] スキルストック: {skill.displayName} ({result})");
        return true;
    }



    /// <summary>条件を満たさなくなった割当を外す。</summary>

    public void PruneInvalidSlotAssignments()

    {

        if (slotSkills == null || slotSkills.Length == 0)

            return;



        bool changed = false;

        for (int i = 0; i < slotSkills.Length; i++)

        {

            PlayerSkillDefinition assigned = slotSkills[i];

            if (assigned == null)

                continue;

            if (CheckSkillActive(assigned).CanUse)

                continue;



            slotSkills[i] = null;

            changed = true;

        }



        if (changed)
        {
            ClampWheelIndex();
            SyncWheelToSlot1();
            SkillsChanged?.Invoke();
        }

    }



    public int SelectedWheelIndex => wheelSelectedIndex;

    public int WheelVisualStep => wheelVisualStep;

    public int GetWheelSkillCount()
    {
        return 4; // Always 4 for the 4 body parts
    }

    /// <summary>ホイール 4 枠のどこかに技が載っているか。</summary>
    public bool HasAnyWheelSkill()
    {
        for (int i = 0; i < 4; i++)
            if (learned[i] != null)
                return true;
        return false;
    }

    public PlayerSkillDefinition GetSelectedWheelSkill()
    {
        return GetWheelSkillAt(wheelSelectedIndex);
    }

    public PlayerSkillDefinition GetWheelSkillAt(int wheelIndex)
    {
        if (wheelIndex < 0 || wheelIndex >= 4)
            return null;

        return learned[wheelIndex];
    }

    /// <summary>枠の残ストック数。</summary>
    public int GetStockAt(int wheelIndex)
    {
        if (wheelIndex < 0 || wheelIndex >= 4 || learned[wheelIndex] == null)
            return 0;
        // 魔力制（2026-10-16）: 枠の数字は「今の魔力であと何回撃てるか」。
        if (infiniteFlags[wheelIndex])
            return stockCounts[wheelIndex];
        return ManaUnitsFor(learned[wheelIndex]);
    }

    /// <summary>枠が無限ストック扱いか。テスト用の <see cref="SetSlotInfinite"/> でだけ true になる。</summary>
    public bool IsSlotInfinite(int wheelIndex)
    {
        if (wheelIndex < 0 || wheelIndex >= 4)
            return false;

        return infiniteFlags[wheelIndex];
    }

    /// <summary>指定 skillId を持つ枠の index（無ければ -1）。</summary>
    public int FindSlotIndexBySkillId(string skillId)
    {
        if (string.IsNullOrEmpty(skillId))
            return -1;

        for (int i = 0; i < 4; i++)
        {
            if (learned[i] != null && learned[i].skillId == skillId)
                return i;
        }

        return -1;
    }

    /// <summary>入れ替え待ちの新スキル（満杯時のみ非 null）。</summary>
    public PlayerSkillDefinition PendingSwapSkill => _pendingSwapSkill;

    /// <summary>今の質問の後ろに貯まっている魔法陣の数。</summary>
    public int QueuedSwapCount => _swapQueue.Count;

    /// <summary>
    /// 今の質問が終わっていれば、後ろに貯まった魔法陣を 1 つずつ出す。
    /// その間に空き・同じ魔法になっていれば聞かずに入る。また聞く必要があれば true（入れ替え UI がもう一度開く）。
    /// </summary>
    public bool PumpSwapQueue()
    {
        while (_pendingSwapSkill == null && _swapQueue.Count > 0)
        {
            PlayerSkillDefinition next = _swapQueue[0];
            _swapQueue.RemoveAt(0);
            if (next == null || !next.HasValidId) continue;
            if (OfferStolenSkillCore(next, countEaten: false) == StolenSkillOfferResult.NeedsSwap)
                return true;
        }
        return false;
    }

    /// <summary>吸収奪取スキルを枠に提供する。同一スキルはストック加算。空きは選択枠→次枠の順。満杯＋別スキルは入れ替え待ち。</summary>
    public StolenSkillOfferResult TryOfferStolenSkill(PlayerSkillDefinition skill) => OfferStolenSkillCore(skill, countEaten: true);

    /// <param name="countEaten">食べた瞬間（図鑑・魔法陣ボーナスを数える）。貯まっていた分を後から出す時は false（二重に数えない）。</param>
    StolenSkillOfferResult OfferStolenSkillCore(PlayerSkillDefinition skill, bool countEaten)
    {
        if (skill == null || !skill.HasValidId)
            return StolenSkillOfferResult.Rejected;

        // 既に持っている技なら積み増す。
        // ホイール4枠はどこに入っていても CycleWheel で選択でき、
        // SyncWheelToSlot1 経由で撃てるので IsSlotActive で弾かないこと。
        int existingIndex = FindSlotIndexBySkillId(skill.skillId);
        // 最小版（2026-11-12）: 魔法陣を食べた＝図鑑に記録・魔法陣ボーナス
        if (SpellEaterMinimalRules.Enabled && countEaten)
        {
            SpellCodex.RecordEaten(skill.skillId);
            SpellEaterGrowth.OnCircleEaten(skill);
            HealByRunBoon();   // 恵み「食べて癒える」
        }
        // 魔力制（2026-10-16）: 既に覚えている技なら何も増えない（魔力は吸った側が足す）。
        if (existingIndex >= 0)
        {
            if (SpellEaterMinimalRules.Enabled)
            {
                SpellEaterGrowth.AddNutrient(SpellEaterGrowth.NutrientSame, "同じ魔法陣");
                if (countEaten) SpellEaterGrowth.OnSameCircleEaten(skill);   // 大輪「二輪咲き」
            }
            return StolenSkillOfferResult.Stacked;
        }
        if (FindReserveIndexBySkillId(skill.skillId) >= 0)
            return StolenSkillOfferResult.Reserved;

        int placeIndex = FindPreferredEmptySlotIndex();
        if (placeIndex >= 0)
        {
            learned[placeIndex] = skill;
            stockCounts[placeIndex] = 0;
            infiniteFlags[placeIndex] = false;
            wheelSelectedIndex = placeIndex;
            wheelVisualStep = placeIndex & 3;
            SyncWheelToSlot1();
            SkillsChanged?.Invoke();
            if (SpellEaterMinimalRules.Enabled) SpellEaterGrowth.AddNutrient(SpellEaterGrowth.NutrientNew, "新しい魔法陣");
            return StolenSkillOfferResult.Placed;
        }

        // 最小版: 図鑑で「すぐ養分にする」にしてある魔法は、聞かずに養分（2026-11-12 本人）
        if (SpellEaterMinimalRules.Enabled && SpellCodex.IsAutoFeed(skill.skillId))
        {
            SpellEaterGrowth.AddNutrient(SpellEaterGrowth.NutrientFeed, "すぐ強化（図鑑の設定）");
            return StolenSkillOfferResult.Stacked;
        }

        // ホイールが埋まっていれば控えへ（控えも満杯のときだけ入れ替え画面）
        if (TryAddToReserve(skill, 1))
            return StolenSkillOfferResult.Reserved;

        // 入れ替えを聞いている最中に、また別の魔法陣を食べた: 後ろに貯めて、今の質問の次に聞く（本人 11:49「スタックって感じ」）。
        // 聞いている（貯まっている）のと同じ魔法陣なら、同じ魔法陣を食べた時と同じ養分
        if (SpellEaterMinimalRules.Enabled && _pendingSwapSkill != null)
        {
            if (_pendingSwapSkill == skill || _swapQueue.Contains(skill))
            {
                SpellEaterGrowth.AddNutrient(SpellEaterGrowth.NutrientSame, "聞いている魔法と同じ魔法陣");
                return StolenSkillOfferResult.Stacked;
            }
            _swapQueue.Add(skill);
            Debug.Log($"[SpellSwap] 入れ替えを聞いている最中 → 後ろに貯めた: {skill.ResolveDisplayName()}（{_swapQueue.Count} 個目）");
            return StolenSkillOfferResult.NeedsSwap;
        }

        _pendingSwapSkill = skill;
        StolenSkillSwapRequired?.Invoke(skill);
        return StolenSkillOfferResult.NeedsSwap;
    }

    /// <summary>
    /// 選択中が空ならそこ。埋まっていれば次の空き。全部埋まっていれば -1。
    ///
    /// 探索範囲はホイール4枠すべて。activeSlotCount（= ZXCV 割当の解放数, 現状 1）とは無関係。
    /// 枠1〜3 のスキルも CycleWheel で選択すれば SyncWheelToSlot1 が slotSkills[0] へ流し込むので撃てる。
    /// ここを activeSlotCount で絞ると、HUD に空き枠が見えているのに
    /// 2個目の別スキルが必ず入れ替え待ちになる。
    /// </summary>
    int FindPreferredEmptySlotIndex()
    {
        // 最小版（2026-11-12）: 持てる魔法はつぼみの数（最初は 1）
        int count = Mathf.Clamp(SpellEaterMinimalRules.SkillCapacity, 1, 4);
        int start = ((wheelSelectedIndex % count) + count) % count;

        if (learned[start] == null)
            return start;

        for (int step = 1; step < count; step++)
        {
            int index = (start + step) % count;
            if (learned[index] == null)
                return index;
        }

        return -1;
    }

    /// <summary>1 枠あたりのストック上限。HUD の桁と int の溢れを避ける安全弁。</summary>
    public const int MaxStockPerSlot = 999;

    /// <summary>
    /// 好きなスキルを好きな数だけストックへ足す（テスト・調整用の入口。盗んだときの入口は <see cref="TryOfferStolenSkill"/>）。
    ///
    /// 同じスキルが枠にあれば積み増す（選択は動かさない）。無ければ空き枠へ置く（選択枠 → 次枠の順。置いた枠を選択する）。
    /// 4 枠とも埋まっていて別のスキルのときは、<paramref name="replaceSlotIndex"/> の枠を<b>ストックごと</b>置き換える。
    /// -1 や範囲外なら何もせず false を返す ―― 持っているスキルを誤って消さないため、置き換え先は呼ぶ側が明示する。
    /// </summary>
    public bool TryAddSkillStock(PlayerSkillDefinition skill, int amount, int replaceSlotIndex, out string message)
    {
        message = "";
        if (skill == null || !skill.HasValidId)
        {
            message = "スキルが選ばれていません";
            return false;
        }

        if (amount <= 0)
        {
            message = "追加する数は 1 以上にしてください";
            return false;
        }

        string label = string.IsNullOrEmpty(skill.displayName) ? skill.skillId : skill.displayName;
        // 魔力制（2026-10-16）: 「n 回ぶん」の魔力を足して、覚えていなければ覚える。
        PlayerMana.Add(skill.ManaUnit * (float)amount, PlayerMana.Reason.Debug);
        int existingIndex = FindSlotIndexBySkillId(skill.skillId);
        if (existingIndex >= 0)
        {
            long total = (long)stockCounts[existingIndex] + amount;
            stockCounts[existingIndex] = (int)System.Math.Min(total, MaxStockPerSlot);
            SkillsChanged?.Invoke();
            message = label + " のストックを " + stockCounts[existingIndex] + " にしました";
            return true;
        }

        int reserveExisting = FindReserveIndexBySkillId(skill.skillId);
        if (reserveExisting >= 0)
        {
            TryAddToReserve(skill, amount);
            message = label + " を控えに積み増しました（" + GetReserveStockAt(reserveExisting) + "）";
            return true;
        }

        int placeIndex = FindPreferredEmptySlotIndex();
        if (placeIndex < 0 && replaceSlotIndex < 0 && TryAddToReserve(skill, amount))
        {
            message = label + " を " + amount + " 個、控えに入れました";
            return true;
        }

        if (placeIndex < 0)
        {
            if (replaceSlotIndex < 0 || replaceSlotIndex >= 4)
            {
                message = "4 枠とも埋まっています。置き換える枠を選んでください";
                return false;
            }

            placeIndex = replaceSlotIndex;
        }

        learned[placeIndex] = skill;
        stockCounts[placeIndex] = System.Math.Min(amount, MaxStockPerSlot);
        infiniteFlags[placeIndex] = false;
        wheelSelectedIndex = placeIndex;
        wheelVisualStep = placeIndex & 3;
        SyncWheelToSlot1();
        SkillsChanged?.Invoke();
        message = label + " を " + stockCounts[placeIndex] + " 個、枠 " + (placeIndex + 1) + " に入れました";
        return true;
    }

    /// <summary>枠を無限ストックにする／戻す（テスト用）。空の枠は変えない。HUD は数字の代わりに ∞ を出す。</summary>
    public bool SetSlotInfinite(int slotIndex, bool infinite)
    {
        if (slotIndex < 0 || slotIndex >= 4 || learned[slotIndex] == null)
            return false;

        infiniteFlags[slotIndex] = infinite;
        SkillsChanged?.Invoke();
        return true;
    }

    /// <summary>入れ替えUIで枠を選んだとき。選んだ枠をストックごと消し、新スキルを stock=1 で置く。</summary>
    public bool TryAcceptPendingSwap(int slotIndex)
    {
        if (_pendingSwapSkill == null || slotIndex < 0 || slotIndex >= 4)
            return false;

        if (SpellEaterMinimalRules.Enabled)
            SpellEaterGrowth.AddNutrient(SpellEaterGrowth.NutrientNew + (learned[slotIndex] != null ? SpellEaterGrowth.NutrientEvicted : 0), "入れ替え");
        learned[slotIndex] = _pendingSwapSkill;
        stockCounts[slotIndex] = 1;
        infiniteFlags[slotIndex] = false;
        _pendingSwapSkill = null;

        wheelSelectedIndex = slotIndex;
        wheelVisualStep = slotIndex & 3;
        SyncWheelToSlot1();
        SkillsChanged?.Invoke();
        return true;
    }

    /// <summary>入れ替えUIのキャンセル。新スキルを破棄し既存4枠はそのまま。</summary>
    public void CancelPendingSwap()
    {
        _pendingSwapSkill = null;
    }

    /// <summary>発動成功時にストックを1消費。0になった枠は空にし、選択が空なら他の所持枠へ移す。</summary>
    public void ConsumeStockAfterSuccessfulUse(PlayerSkillDefinition definition)
    {
        if (definition == null || !definition.HasValidId)
            return;

        SkillCastSucceeded?.Invoke(definition);

        int index = FindSlotIndexBySkillId(definition.skillId);
        if (index < 0 || infiniteFlags[index])
            return;
        // 魔力制（2026-10-16）: 1 回ぶんの魔力を払う。技は残る（0 回になっても枠は空かない）。
        PlayerMana.TrySpend(definition.ManaUnit);
        EnsureSelectedSlotOccupied();
        SyncWheelToSlot1();
        SkillsChanged?.Invoke();
    }

    /// <summary>下方向で次の所持スキルへ（空き枠はスキップ）。</summary>
    public bool CycleWheelNext()
    {
        return CycleWheel(+1);
    }

    /// <summary>上方向で前の所持スキルへ（空き枠はスキップ）。</summary>
    public bool CycleWheelPrev()
    {
        return CycleWheel(-1);
    }

    bool CycleWheel(int direction)
    {
        int beforeStep = wheelVisualStep;
        int beforeSelected = wheelSelectedIndex;
        int next = FindOccupiedSlotIndex(wheelSelectedIndex, direction);
        if (next < 0 || next == wheelSelectedIndex)
            return false;

        int delta = direction > 0
            ? (next - wheelSelectedIndex + 4) & 3
            : (wheelSelectedIndex - next + 4) & 3;
        if (delta == 0)
            delta = 4;

        wheelSelectedIndex = next;
        wheelVisualStep = direction > 0
            ? (wheelVisualStep + delta) & 3
            : (wheelVisualStep - delta + 4) & 3;

        SyncWheelToSlot1();
        Debug.LogWarning(
            $"[PlayerSkillRegistry] CycleWheel dir={direction} visualStep {beforeStep} → {wheelVisualStep}"
            + $" selected {beforeSelected} → {wheelSelectedIndex}",
            this);
        SkillsChanged?.Invoke();
        return true;
    }

    /// <summary>direction=+1/-1 で次の所持スキル枠。所持が無ければ -1。</summary>
    int FindOccupiedSlotIndex(int fromIndex, int direction)
    {
        int dir = direction >= 0 ? 1 : -1;
        int start = ((fromIndex % 4) + 4) % 4;
        for (int step = 1; step <= 4; step++)
        {
            int index = (start + dir * step + 16) & 3;
            if (learned[index] != null)
                return index;
        }

        return -1;
    }

    /// <summary>
    /// 枠番号で「使うスキル」を選ぶ（スキル画面から）。空き枠は選べない。
    /// ホイールの見た目の回転（wheelVisualStep）も枠番号にそろえるので、HUD はその枠が選択位置に来る。
    /// </summary>
    public bool SelectWheelSlot(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= 4 || learned[slotIndex] == null)
            return false;

        if (wheelSelectedIndex == slotIndex)
            return true;

        wheelSelectedIndex = slotIndex;
        wheelVisualStep = slotIndex & 3;
        SyncWheelToSlot1();
        SkillsChanged?.Invoke();
        return true;
    }

    public void SelectWheelSkill(PlayerSkillDefinition definition)
    {
        if (definition == null)
            return;

        // フリー4枠なので絶対 index（= 枠番号）をそのまま wheelSelectedIndex に使う（詰め直さない）。
        for (int i = 0; i < learned.Count; i++)
        {
            PlayerSkillDefinition skill = learned[i];
            if (skill == null || !CheckSkillActive(skill).CanUse)
                continue;

            if (skill.skillId != definition.skillId)
                continue;

            if (wheelSelectedIndex != i)
            {
                wheelSelectedIndex = i;
                SyncWheelToSlot1();
                SkillsChanged?.Invoke();
            }
            else
            {
                SyncWheelToSlot1();
            }

            return;
        }
    }

    void ClampWheelIndex()
    {
        EnsureSelectedSlotOccupied();
    }

    /// <summary>選択枠が空で、他枠にスキルがあるならそこへ移す。</summary>
    void EnsureSelectedSlotOccupied()
    {
        wheelSelectedIndex = ((wheelSelectedIndex % 4) + 4) % 4;
        if (learned[wheelSelectedIndex] != null)
            return;

        int occupied = FindOccupiedSlotIndex(wheelSelectedIndex, +1);
        if (occupied >= 0)
        {
            wheelSelectedIndex = occupied;
            wheelVisualStep = occupied & 3;
            return;
        }

        wheelSelectedIndex = 0;
    }

    void SyncWheelToSlot1()
    {
        if (slotSkills == null || slotSkills.Length < 4)
            slotSkills = new PlayerSkillDefinition[4];

        slotSkills[0] = GetSelectedWheelSkill();
    }

    void ClearInactiveSlotAssignments()
    {
        if (slotSkills == null)
            return;

        for (int i = activeSlotCount; i < slotSkills.Length; i++)
            slotSkills[i] = null;
    }

    void TryAssignFirstEmptySlot(PlayerSkillDefinition definition)

    {

        if (!CheckSkillActive(definition).CanUse)

            return;



        if (slotSkills == null || slotSkills.Length < 4)

            slotSkills = new PlayerSkillDefinition[4];



        for (int i = 0; i < activeSlotCount && i < slotSkills.Length; i++)

        {

            if (slotSkills[i] != null)

                continue;



            slotSkills[i] = definition;

            return;

        }

    }





    public bool IsOnCooldown(PlayerSkillDefinition definition)
    {
        if (definition == null)
            return false;

        if (!_cooldownUntilBySkill.TryGetValue(definition, out float until))
            return false;

        if (Time.time >= until)
        {
            _cooldownUntilBySkill.Remove(definition);
            _cooldownDurationBySkill.Remove(definition);
            return false;
        }

        return true;
    }

    public float GetCooldownRemaining(PlayerSkillDefinition definition)
    {
        if (definition == null || !IsOnCooldown(definition))
            return 0f;

        return Mathf.Max(0f, _cooldownUntilBySkill[definition] - Time.time);
    }

    public void StartCooldown(PlayerSkillDefinition definition, float behaviourFallback = 0.55f)
    {
        if (definition == null)
            return;

        // 発動成功パス。CD の有無に関わらずストックは必ず消費する。
        ConsumeStockAfterSuccessfulUse(definition);

        float seconds = definition.ResolveCooldownSeconds(behaviourFallback);
        if (seconds <= 0f)
            return;

        _cooldownUntilBySkill[definition] = Time.time + seconds;
        _cooldownDurationBySkill[definition] = seconds;
    }

    /// <summary>HUD 用。1=開始直後（全面）、0=終了直前。</summary>
    public bool TryGetCooldownFill(PlayerSkillDefinition definition, out float fillAmount)
    {
        fillAmount = 0f;
        if (definition == null || !IsOnCooldown(definition))
            return false;

        float remaining = GetCooldownRemaining(definition);
        if (!_cooldownDurationBySkill.TryGetValue(definition, out float total) || total <= 0f)
            total = definition.ResolveCooldownSeconds(0.55f);

        fillAmount = Mathf.Clamp01(remaining / total);
        return true;
    }

    /// <summary>HUD 用。クールダウン中のスキルのうち残りが最も長いものを返す。</summary>
    public bool TryGetDisplayedCooldown(out PlayerSkillDefinition definition, out float remainingSeconds)
    {
        definition = null;
        remainingSeconds = 0f;

        if (_cooldownUntilBySkill.Count == 0)
            return false;

        float bestRemaining = 0f;
        PlayerSkillDefinition bestDefinition = null;
        List<PlayerSkillDefinition> expired = null;

        foreach (KeyValuePair<PlayerSkillDefinition, float> entry in _cooldownUntilBySkill)
        {
            float remaining = entry.Value - Time.time;
            if (remaining <= 0f)
            {
                expired ??= new List<PlayerSkillDefinition>();
                expired.Add(entry.Key);
                continue;
            }

            if (remaining > bestRemaining)
            {
                bestRemaining = remaining;
                bestDefinition = entry.Key;
            }
        }

        if (expired != null)
        {
            for (int i = 0; i < expired.Count; i++)
            {
                _cooldownUntilBySkill.Remove(expired[i]);
                _cooldownDurationBySkill.Remove(expired[i]);
            }
        }

        if (bestDefinition == null)
            return false;

        definition = bestDefinition;
        remainingSeconds = bestRemaining;
        return true;
    }

    public void ClearAllCooldowns()
    {
        _cooldownUntilBySkill.Clear();
        _cooldownDurationBySkill.Clear();
    }

    PlayerSkillUseCheckResult CheckCooldownRequirement(PlayerSkillDefinition definition)
    {
        if (definition == null)
            return PlayerSkillUseCheckResult.Success;

        if (!IsOnCooldown(definition))
            return PlayerSkillUseCheckResult.Success;

        return new PlayerSkillUseCheckResult(
            false,
            $"クールダウン中（残り {FormatValue(GetCooldownRemaining(definition))} 秒）");
    }

    public UnitStats ResolvePlayerUnitStats()

    {

        UnitStats stats = GetComponent<UnitStats>();

        if (stats != null)

            return stats;



        PlayerAllocatableStats alloc = PlayerAllocatableStats.FindPlayerInstance();

        return alloc != null ? alloc.UnitStats : null;

    }



    WeaponKind ResolveEquippedWeaponKind()

    {

        if (ItemBox.instance == null)

            return WeaponKind.None;



        string weaponId = ItemBox.instance.GetEquippedWeaponItemId();

        ItemData data = ItemBox.instance.GetItemData(weaponId);

        return data != null && data.IsWeapon ? data.weaponKind : WeaponKind.None;

    }



    static string FormatWeaponKind(WeaponKind kind) =>

        kind switch

        {

            WeaponKind.Sword => "Sword",

            WeaponKind.Axe => "Axe",

            WeaponKind.Staff => "Staff",

            WeaponKind.Bow => "Bow",

            _ => "Weapon",

        };



    static string FormatValue(float value)

    {

        if (Mathf.Abs(value - Mathf.Round(value)) < 0.05f)

            return Mathf.RoundToInt(value).ToString();

        return value.ToString("0.#");

    }



    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]

    static void AttachToTaggedPlayerIfMissing()

    {

        GameObject player = GameObject.FindGameObjectWithTag("Player");

        if (player == null)

            return;



        if (player.GetComponent<PlayerSkillRegistry>() == null)

            player.AddComponent<PlayerSkillRegistry>();

    }

}


