using Tageto;   // EnemyViewResetSystem はこの名前空間にある
using DungeonGen;
using UnityEngine;

/// <summary>
/// 「斬る」以外の遭遇ビートの発火判定。<see cref="GameplayGuideAttackWatcher"/> の兄弟。
///
/// 面倒を見るのは 3 つ。
///   1. <see cref="GameplayGuideBeatIds.Keyholder"/> … 鍵持ちを初めてまともに視界へ捉えたとき
///   2. <see cref="GameplayGuideBeatIds.DrainHole"/> … ドレインホールがスロットに載っているとき
///   3. <see cref="GameplayGuideBeatIds.OpenBackpack"/> … 杖を持っているのに装備していないとき
///
/// 1 は視界判定なので <see cref="GameplayGuideSightUtility"/> に投げる。
/// 2 は視界と関係なく、装備されたか（＝コンポーネントが有効か）だけを見る。
///
/// ロックオンのビートは廃止した（2026-09-09）。判定・仕様ともにここからは外してある。
///
/// 配置不要。<see cref="Install"/> が起動時に自分で常駐オブジェクトを作る。
/// 既読になっても自分を消さないのは AttackWatcher と同じ理由
/// （展示ではタイトルへ戻るたび既読が全消しされるので、消すと次の来場者に出せなくなる）。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayGuideEncounterWatcher : MonoBehaviour
{
    /// <summary>
    /// 鍵持ちを拾う距離。頭上の鍵アイコンは遠くからでも見えるので、剣の間合い基準の
    /// <see cref="GameplayGuideAttackWatcher"/>（8m）より広く取る。
    /// 「あの光っているのは何だ」と思った時点で読ませたい。
    /// </summary>
    const float KeyholderTriggerRadius = 14f;

    /// <summary>鍵持ち判定の高さ差の上限。階層違いを壁越しに拾う誤爆を防ぐ。</summary>
    const float KeyholderMaxHeightDelta = 5f;

    /// <summary>条件を満たし続ける必要のある秒数。ちらつき除け。</summary>
    const float KeyholderDwellSeconds = 0.35f;

    /// <summary>判定の間隔。毎フレーム敵を走査する必要はない。</summary>
    const float PollInterval = 0.15f;

    /// <summary>
    /// スタート部屋で黒渦を拾ってから、操作ガイドを出すまでの実時間秒。
    ///
    /// 0 にすると獲得演出の真上に説明が重なって、どちらも読めなくなる。
    /// 「受け取った」を体で感じ終えてから「では使い方は」に移る順番を守るための間。
    ///
    /// 内訳: 枠へ飛ぶアイコンが 0.62 秒、着弾して枠が跳ねるのが 0.45 秒。
    /// 合わせて約 1.07 秒なので、そこへ少し余白を足した長さにしてある。
    /// 演出側の秒数を変えたらここも合わせること。
    /// </summary>
    const float DrainHoleGuideDelaySeconds = 1.4f;

    /// <summary>
    /// 杖がバックパックに入ってから、持ち替えの案内を出すまでの秒数。
    ///
    /// 0 にすると取得演出（アイコンが枠へ飛んで跳ねる）の真上に説明が重なる。
    /// ドレインホールと同じ理由・同じくらいの間を取る。
    /// </summary>
    const float StaffGuideDelaySeconds = 1.5f;

    static GameplayGuideEncounterWatcher instance;

    float nextPollTime;
    float lastPollTime;
    float keyholderDwell;
    float staffDwell;
    float stolenSkillDwell;
    float itemDwell;

    /// <summary>
    /// スキルを奪ってから「奪ったスキル」を出すまでの秒数（2026-10-20）。
    /// 奪った瞬間は技の枠へアイコンが飛ぶ演出が走っているので、着いてから出す。
    /// </summary>
    const float StolenSkillGuideDelaySeconds = 1.2f;

    /// <summary>アイテムが枠に入ってから「アイテム」を出すまでの秒数（2026-10-20）。拾った行の表示と重ねない。</summary>
    const float ItemGuideDelaySeconds = 1.5f;

    /// <summary>
    /// 奪ったスキル・アイテムのカードは、戦闘の手がこれだけ止まってから出す（2026-10-21）。
    /// 本人「吸った後に出るのがうざい」。戦闘中は Ｖ キーと枠が光る誘導（PlayerSkillHotbarHud.nudgeUntilFirstCast）に任せる。
    /// </summary>
    const float CalmSecondsForCards = 2.5f;

    /// <summary>上と同じ理由で、近く（この距離）に見えている敵がいる間は出さない。</summary>
    const float CalmEnemyRadius = 8f;

    /// <summary>鍵持ちのカードは視界に入ったときに出すが、回避・攻撃の途中には割り込まない。</summary>
    const float KeyholderNotMidActionSeconds = 0.8f;

    /// <summary>
    /// 起動時に自前で常駐する。プレイヤー Prefab にもシーンにも手を入れずに済ませるため。
    /// タイトル画面ではプレイヤーが居ないので、毎回タグ検索1回で空振りして終わる。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (instance != null)
            return;

        var go = new GameObject(nameof(GameplayGuideEncounterWatcher));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GameplayGuideEncounterWatcher>();
    }

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    void Update()
    {
        // timeScale = 0 でも間引きが凍らないよう unscaled で回す。
        float now = Time.unscaledTime;
        if (now < nextPollTime)
            return;

        // 実経過で測る。PollInterval を足すと、フレーム落ちで間隔が伸びたぶん
        // 溜めが実時間より短く見積もられ、Dwell の意味がずれる。
        float delta = lastPollTime > 0f ? Mathf.Min(now - lastPollTime, 1f) : PollInterval;
        lastPollTime = now;
        nextPollTime = now + PollInterval;

        if (!GameplayGuideSightUtility.IsSafeMomentToInterrupt())
        {
            keyholderDwell = 0f;
            staffDwell = 0f;
            stolenSkillDwell = 0f;
            itemDwell = 0f;
            return;
        }

        Transform player = GameplayGuideSightUtility.ResolvePlayer();
        if (player == null || !GameplayGuideSightUtility.IsPlayerAlive(player))
        {
            keyholderDwell = 0f;
            staffDwell = 0f;
            stolenSkillDwell = 0f;
            itemDwell = 0f;
            return;
        }

        GameplayGuideCombatCalm.Poll(player);

        // 装備の確認は視界と無関係なので先に済ませる。1つ積んだらこの回はそこで打ち切る
        // （同じフレームに2枚積むと、閉じた直後にもう1枚出て何を読んだか分からなくなる）。
        if (TryRequestDrainHole(player))
            return;

        // 2026-11-18 廃止（カードを 1 枚に）: stolen_skill / keyholder / use_item の判定はもう回さない。
        // Tick 系のメソッドは残してあるが呼ばれない。復活させるなら ここ と BeatIds.All を戻す。
    }

    /// <summary>戦闘の手が止まっていて、近くに見えている敵もいないか。</summary>
    static bool IsCombatCalm(Transform player)
    {
        if (!GameplayGuideCombatCalm.IsCalmFor(CalmSecondsForCards))
            return false;
        if (GameplayGuideSightUtility.TryFindVisibleEnemy(player, CalmEnemyRadius, 4f, null, out _))
            return false;
        return !AnyLivingEnemyWithin(player.position, CalmAnyEnemyRadius);
    }

    /// <summary>
    /// 見えているかに関係なく、近くに生きた敵がいるか。視界の判定だけだと、部屋の入口で 6m 先の敵が
    /// 見えていない扱いになり、戦闘の直前に「奪った技」のカードが割り込んだ（2026-10-26 の通しプレイ）。
    /// </summary>
    const float CalmAnyEnemyRadius = 12f;

    static bool AnyLivingEnemyWithin(Vector3 center, float radius)
    {
        float r2 = radius * radius;
        GameObject[] enemies = GameObject.FindGameObjectsWithTag("Enemy");
        for (int i = 0; i < enemies.Length; i++)
        {
            GameObject e = enemies[i];
            if (e == null || !e.activeInHierarchy)
                continue;
            if ((e.transform.position - center).sqrMagnitude > r2)
                continue;
            Health h = e.GetComponent<Health>();
            if (h != null && h.CurrentHealth <= 0f)
                continue;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 初めてスキルを奪ったか（ホイールに技が載っているか）。カードより先に自分で撃てた人には出さない。
    /// </summary>
    bool TickStolenSkill(float delta, bool calm)
    {
        if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.StolenSkill))
        {
            stolenSkillDwell = 0f;
            return false;
        }

        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null || !registry.HasAnyWheelSkill())
        {
            stolenSkillDwell = 0f;
            return false;
        }

        if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.StolenSkillFired))
        {
            GameplayGuideDirector.MarkBeatSeen(GameplayGuideBeatIds.StolenSkill);
            stolenSkillDwell = 0f;
            return false;
        }

        stolenSkillDwell += delta;
        if (stolenSkillDwell < StolenSkillGuideDelaySeconds || !calm)
            return false;

        stolenSkillDwell = 0f;
        return GameplayGuideDirector.RequestStolenSkillBeat();
    }

    /// <summary>左下のアイテム枠に何か入っているか。</summary>
    bool TickUseItem(float delta, bool calm)
    {
        if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.UseItem))
        {
            itemDwell = 0f;
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null || !HasAnyHotbarItem(box))
        {
            itemDwell = 0f;
            return false;
        }

        itemDwell += delta;
        if (itemDwell < ItemGuideDelaySeconds || !calm)
            return false;

        itemDwell = 0f;
        return GameplayGuideDirector.RequestUseItemBeat();
    }

    static bool HasAnyHotbarItem(ItemBox box)
    {
        int unlocked = box.GetUnlockedHotbarSlotCount();
        for (int i = 0; i < unlocked && i < box.HotbarSlotCount; i++)
        {
            if (!string.IsNullOrEmpty(box.GetHotbarItemId(i)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// ドレインホールがスロットに載っているか。載った瞬間ではなく「載っている」で見る。
    /// 立ち上がりで見ると、スタート部屋の演出より前にコンポーネントが有効だった場合に
    /// 一度も出せなくなる。既読フラグがあるので、条件を満たし続けても出るのは 1 回きり。
    ///
    /// ただし<b>拾った直後は出さない</b>。取得の瞬間はヒットストップ・衝撃波・
    /// 手へ巻きつく残り火が重なっていて、その上に説明を載せると
    /// <b>どちらも読めない</b>。演出が主張し終わってから改めて出す
    /// （<see cref="DrainHoleGuideDelaySeconds"/>）。
    /// </summary>
    bool TryRequestDrainHole(Transform player)
    {
        if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.DrainHole))
            return false;

        var skill = player.GetComponentInChildren<PlayerDrainHoleSkill>(true);
        if (skill == null || !skill.isActiveAndEnabled || !skill.IsGranted)
            return false;

        // 拾って手に入れた場合だけ待つ。デバッグで最初から持っている
        // （requireGrant が OFF）ときは SecondsSinceGrant が 0 のままなので、
        // ここで止めないよう「拾った記録がある」ことを条件にする。
        if (DrainHoleGrantState.IsGranted
            && DrainHoleGrantState.GrantedAtUnscaledTime > 0f
            && DrainHoleGrantState.SecondsSinceGrant < DrainHoleGuideDelaySeconds)
            return false;

        return GameplayGuideDirector.RequestDrainHoleBeat();
    }

    bool TickKeyholder(Transform player, float delta)
    {
        if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.Keyholder))
        {
            keyholderDwell = 0f;
            return false;
        }

        // 層に鍵持ちが居ない（施錠しなかった層）なら総なめごと省く。
        if (DungeonKeyholder.Active == null)
        {
            keyholderDwell = 0f;
            return false;
        }

        bool visible = GameplayGuideSightUtility.TryFindVisibleEnemy(
            player,
            KeyholderTriggerRadius,
            KeyholderMaxHeightDelta,
            IsKeyholder,
            out _);

        if (!visible)
        {
            // 見失ったら溜めをリセット。次に近づいたときにまた最初から測り直す。
            keyholderDwell = 0f;
            return false;
        }

        keyholderDwell += delta;
        if (keyholderDwell < KeyholderDwellSeconds || !GameplayGuideCombatCalm.IsCalmFor(KeyholderNotMidActionSeconds))
            return false;

        keyholderDwell = 0f;
        return GameplayGuideDirector.RequestKeyholderBeat();
    }

    static bool IsKeyholder(EnemyCombatVitality vitality) =>
        vitality != null && vitality.GetComponentInParent<DungeonKeyholder>() != null;


    /// <summary>
    /// 杖を持っているのに装備していないか。「拾った＝使える」と思い込んで杖を眠らせたまま
    /// 進んでしまう人が出るので、バックパックに入ったところで一度だけ声をかける。
    ///
    /// 自分で装備できた人には何も出さない（その場で既読にする）。
    /// 持ち替え方はカードでは教えない。バックパックの下辺に常設の使い方がある。
    /// 判定はインベントリの中身なので視界とは無関係。プレイヤーの参照も要らない。
    /// </summary>
    bool TickStaffEquip(float delta)
    {
        if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.OpenBackpack))
        {
            staffDwell = 0f;
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
        {
            staffDwell = 0f;
            return false;
        }

        // すでに杖を握っているなら、この人はもう分かっている。以後この層では黙る。
        if (IsSpellStaff(box, box.GetEquippedWeaponItemId()))
        {
            GameplayGuideDirector.MarkBeatSeen(GameplayGuideBeatIds.OpenBackpack);
            staffDwell = 0f;
            return false;
        }

        if (!HasSpellStaffInBag(box))
        {
            staffDwell = 0f;
            return false;
        }

        staffDwell += delta;
        if (staffDwell < StaffGuideDelaySeconds)
            return false;

        staffDwell = 0f;
        return GameplayGuideDirector.RequestOpenBackpackBeat();
    }

    /// <summary>バックパック（ホットバーを含む UI スロット）に杖があるか。</summary>
    static bool HasSpellStaffInBag(ItemBox box)
    {
        int count = box.UiSlotCount;
        for (int i = 0; i < count; i++)
        {
            if (IsSpellStaff(box, box.GetUiSlotItemId(i)))
                return true;
        }

        return false;
    }

    static bool IsSpellStaff(ItemBox box, string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        ItemData data = box.GetItemData(itemId);
        return data != null && data.IsSpellStaff;
    }
}
