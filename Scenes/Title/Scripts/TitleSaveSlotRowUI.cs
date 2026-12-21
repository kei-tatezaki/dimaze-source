using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// セーブスロット一覧の 1 行。シーン / Prefab で手置きする。
/// </summary>
[DisallowMultipleComponent]
public sealed class TitleSaveSlotRowUI : MonoBehaviour
{
    [SerializeField] int slotIndex;
    [SerializeField] TextMeshProUGUI summaryText;
    [SerializeField] Button actionButton;
    [SerializeField] Button deleteButton;

    [Header("ガイド（チュートリアル）")]
    [Tooltip("押すたびにガイドの ON / OFF を切り替える。設定はグローバル（GameSettings）。")]
    [SerializeField] Button guideToggleButton;

    [Tooltip("guideToggleButton の中のラベル。未設定なら子から自動で拾う。")]
    [SerializeField] TextMeshProUGUI guideToggleLabel;

    [Tooltip("このスロットのガイド視聴済み記録を消す。押すと 0/N に戻る。")]
    [SerializeField] Button guideResetButton;

    [Tooltip("「3/5」のような進捗表示。")]
    [SerializeField] TextMeshProUGUI guideProgressText;

    [Header("記録つきの表示（2026-10-14）。未設定なら summaryText の 1 行表示に戻る")]
    [Tooltip("大きい見出し。今いる層と状態。")]
    [SerializeField] TextMeshProUGUI headerText;
    [Tooltip("見出しの下の小さい行。プレイ時間と最終プレイ日時。")]
    [SerializeField] TextMeshProUGUI subText;
    [Tooltip("記録のマスをまとめた親。空き・読めないスロットでは隠す。")]
    [SerializeField] GameObject statsRoot;
    [Tooltip("記録のマスの見出し。並びは StatKeys と同じ。")]
    [SerializeField] TextMeshProUGUI[] statLabels;
    [Tooltip("記録のマスの数字。並びは StatKeys と同じ。")]
    [SerializeField] TextMeshProUGUI[] statValues;
    [Tooltip("スロット番号（SLOT 01）。")]
    [SerializeField] TextMeshProUGUI slotTagText;
    [Tooltip("左の大きい柱: 死亡回数の見出し・数字・その下の一行（何回目の命・今の命）。")]
    [SerializeField] TextMeshProUGUI heroLabel;
    [SerializeField] TextMeshProUGUI heroValue;
    [SerializeField] TextMeshProUGUI heroSub;
    [Tooltip("最後に死んだ場所と死因。")]
    [SerializeField] TextMeshProUGUI lastDeathText;
    [Tooltip("続きから / はじめから のボタンの文字。")]
    [SerializeField] TextMeshProUGUI actionLabel;
    [Tooltip("削除ボタンの文字。1 回目で「本当に消す？」に変わる。")]
    [SerializeField] TextMeshProUGUI deleteLabel;
    [Tooltip("「操作ガイド」の小見出し。")]
    [SerializeField] TextMeshProUGUI guideCaption;

    /// <summary>
    /// 記録のマスの並び（見出しの文言キー）。焼くとき（TitleSaveSlotRestyle）もこの順で作る。
    /// 死亡回数と今の命は左の大きい柱（hero*）に出すので、ここには入れない。
    /// </summary>
    public static readonly string[] StatKeys =
    {
        "title.stat_deepest", "title.stat_longest_life", "title.stat_enemies",
        "title.stat_bosses", "title.stat_drains", "title.stat_gold", "title.stat_last_death",
    };

    /// <summary>削除の 2 回目を受け付ける時間（実時間）。過ぎたら最初からやり直し。</summary>
    const float DeleteConfirmSeconds = 3f;
    float deleteArmedUntil = -1f;

    public int SlotIndex => slotIndex;
    public Button ActionButton => actionButton;
    public Button DeleteButton => deleteButton;
    // ガイドの ON/OFF・リセットは 2026-11-18 に廃止（常に ON）。ボタンは隠してあるので、
    // ナビゲーションの鎖に入らないよう null を返す。
    public Button GuideToggleButton => null;
    public Button GuideResetButton => null;

    public event System.Action<int> SlotClicked;
    public event System.Action<int> DeleteClicked;

    /// <summary>ガイド設定 / 進捗が変わったので行を再描画してほしい、という通知。</summary>
    public event System.Action<int> GuideStateChanged;

    void Awake()
    {
        EnsureGamepadSelectionFeedback(actionButton);
        EnsureGamepadSelectionFeedback(deleteButton);

        // ガイドの ON/OFF・リセット・進捗は隠す（2026-11-18 チュートリアルは必ず出す）。
        // プレハブの参照はそのままなので、コードで非表示にする。
        HideGuideControls();

        if (actionButton == null)
        {
            Debug.LogError("[TitleSaveSlotRowUI] actionButton が未設定です。SlotRow" + slotIndex, this);
            return;
        }

        actionButton.onClick.RemoveListener(HandleActionClicked);
        actionButton.onClick.AddListener(HandleActionClicked);

        if (deleteButton != null)
        {
            deleteButton.onClick.RemoveListener(HandleDeleteClicked);
            deleteButton.onClick.AddListener(HandleDeleteClicked);
        }
    }

    void OnEnable()
    {
        if (actionButton != null)
            actionButton.interactable = true;

        // 設定画面側でガイドを切り替えられても表示がずれないようにしておく。
        GameSettings.GameplayGuideEnabledChanged += HandleGuideSettingChanged;
        RefreshGuideUi();
    }

    void OnDisable()
    {
        GameSettings.GameplayGuideEnabledChanged -= HandleGuideSettingChanged;
        deleteArmedUntil = -1f;
    }

    void HandleActionClicked() => SlotClicked?.Invoke(slotIndex);

    /// <summary>
    /// 削除は 2 回押し（2026-10-14）。1 回目で文字が「本当に消す？」に変わり、
    /// <see cref="DeleteConfirmSeconds"/> 以内にもう一度押したときだけ消す。
    /// 以前は 1 回で確認なしに消えていた。
    /// </summary>
    void HandleDeleteClicked()
    {
        if (Time.unscaledTime > deleteArmedUntil)
        {
            deleteArmedUntil = Time.unscaledTime + DeleteConfirmSeconds;
            RefreshDeleteLabel();
            return;
        }

        deleteArmedUntil = -1f;
        RefreshDeleteLabel();
        DeleteClicked?.Invoke(slotIndex);
    }

    void Update()
    {
        // 2 回目の受付が切れたら文字を戻す。
        if (deleteArmedUntil > 0f && Time.unscaledTime > deleteArmedUntil)
        {
            deleteArmedUntil = -1f;
            RefreshDeleteLabel();
        }
    }

    void RefreshDeleteLabel()
    {
        if (deleteLabel == null)
            return;
        bool armed = deleteArmedUntil > 0f && Time.unscaledTime <= deleteArmedUntil;
        deleteLabel.text = GameStrings.Get(armed ? "title.slot_delete_confirm" : "title.slot_delete");
        deleteLabel.color = armed ? UiTheme.Danger : UiTheme.TextSub;
    }

    void HandleGuideSettingChanged(bool _) => RefreshGuideUi();

    // 2026-11-18 廃止: ガイドの ON/OFF・リセットのボタンは隠した。ハンドラは何もしない。
    void HandleGuideToggleClicked() { }

    void HandleGuideResetClicked() { }

    /// <summary>ガイド関連の部品（トグル・リセット・進捗・小見出し）を非表示にする。何度呼んでもよい。</summary>
    void HideGuideControls()
    {
        if (guideToggleButton != null)
        {
            guideToggleButton.onClick.RemoveAllListeners();
            guideToggleButton.interactable = false;
            guideToggleButton.gameObject.SetActive(false);
        }

        if (guideResetButton != null)
        {
            guideResetButton.onClick.RemoveAllListeners();
            guideResetButton.interactable = false;
            guideResetButton.gameObject.SetActive(false);
        }

        if (guideProgressText != null)
            guideProgressText.gameObject.SetActive(false);

        if (guideCaption != null)
            guideCaption.gameObject.SetActive(false);
    }

    /// <summary>旧: ガイドのトグル表示と進捗（n/N）の更新。今は部品を隠したままにするだけ。</summary>
    public void RefreshGuideUi()
    {
        HideGuideControls();
    }

    public void Bind(GameSlotSummary summary)
    {
        if (headerText != null)
            BindDetailed(summary);

        if (summaryText != null)
        {
            if (summary.HasLoadProblem)
                summaryText.text = BuildLoadProblemSummary(summary);
            else if (summary.IsEmpty)
                summaryText.text = FormatEmptySummary(slotIndex);
            else
                summaryText.text = BuildOccupiedSummary(summary);
        }

        if (actionButton != null)
        {
            // 新しいバージョンのセーブは押させない。
            // 「はじめから」で上書きすると、新バージョンの進行が完全に失われる。
            actionButton.interactable = !summary.IsFutureVersion;
        }

        if (deleteButton != null)
        {
            // 破損スロットも消せるようにしておく。消せないと詰む。
            bool canDelete = !summary.IsEmpty || summary.HasLoadProblem;
            deleteButton.gameObject.SetActive(canDelete);
            deleteButton.interactable = canDelete;
        }

        RefreshGuideUi();
    }

    static void EnsureGamepadSelectionFeedback(Button button)
    {
        if (button == null)
            return;

        if (button.GetComponent<UiGamepadSelectionFeedback>() == null)
            button.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    static string FormatEmptySummary(int slotIndex) => GameStrings.Get("title.slot_empty");

    static string BuildLoadProblemSummary(GameSlotSummary summary) =>
        summary.IsFutureVersion
            ? GameStrings.Get("title.slot_future_version")
            : GameStrings.Get("title.slot_corrupted");

    /// <summary>
    /// 記録つきの表示（2026-10-14）。見出し・小見出し・記録 8 マス・最後の死・ボタンの文字。
    /// summaryText（旧 1 行表示）は焼き直しで隠してあるが、未設定の行のために Bind 側の処理は残す。
    /// </summary>
    void BindDetailed(GameSlotSummary summary)
    {
        bool occupied = !summary.IsEmpty && !summary.HasLoadProblem;
        SlotLifetimeStatsSave stats = summary.Stats ?? new SlotLifetimeStatsSave();

        SetText(slotTagText, "SLOT " + (slotIndex + 1).ToString("00"));

        if (summary.HasLoadProblem)
        {
            headerText.text = BuildLoadProblemSummary(summary);
            SetText(subText, GameStrings.Get(summary.IsFutureVersion ? "title.slot_sub_future" : "title.slot_sub_corrupted"));
        }
        else if (!occupied)
        {
            headerText.text = FormatEmptySummary(slotIndex);
            SetText(subText, GameStrings.Get("title.slot_sub_empty"));
        }
        else
        {
            int currentFloor = Mathf.Max(0, summary.CurrentDepth) + 1;
            // 「第 5 層」を大きく、状態は小さく薄く添える。
            headerText.text = string.Format(GameStrings.Get("title.slot_header_floor"), currentFloor)
                + "<size=55%><color=#BAAD9C>　" + FormatPhase(summary.Phase) + "</color></size>";
            string playTime = SceneLoadStatsFormatter.FormatPlayTime(summary.TotalPlayTimeSeconds);
            string subLine = string.Format(GameStrings.Get("title.slot_sub"), playTime, FormatLastPlayed(summary.LastPlayedUtc));
            // バックアップから復旧したセーブは 1 行足して知らせる（進行が少し戻っているかもしれない）
            if (summary.LoadOutcome == SaveLoadOutcome.RecoveredFromBackup)
                subLine += "\n" + GameStrings.Get("title.slot_sub_recovered");
            SetText(subText, subLine);
        }

        if (statsRoot != null)
            statsRoot.SetActive(occupied);
        // 死亡回数のブロック（heroValue の親）も、空き・読めないスロットでは隠す。
        if (heroValue != null && heroValue.transform.parent != transform)
            heroValue.transform.parent.gameObject.SetActive(occupied);

        if (occupied)
        {
            int deepestFloor = Mathf.Max(stats.deepestDepth, Mathf.Max(summary.DungeonHighestDepth, summary.CurrentDepth)) + 1;
            SetText(heroLabel, GameStrings.Get("title.stat_deaths"));
            SetText(heroValue, summary.TotalGameOvers.ToString("N0"));
            SetText(heroSub, string.Format(GameStrings.Get("title.stat_life_line"),
                summary.TotalGameOvers + 1, SceneLoadStatsFormatter.FormatPlayTime(stats.currentLifeSeconds)));

            bool died = summary.TotalGameOvers > 0 && !string.IsNullOrEmpty(stats.lastDeathCause);
            var values = new string[]
            {
                string.Format(GameStrings.Get("title.slot_header_floor"), deepestFloor) + FormatTowerClears(stats),
                SceneLoadStatsFormatter.FormatPlayTime(Mathf.Max(stats.longestLifeSeconds, stats.currentLifeSeconds)),
                stats.enemiesDefeated.ToString("N0"),
                stats.bossesDefeated.ToString("N0"),
                stats.drainAbsorbs.ToString("N0"),
                Mathf.RoundToInt(stats.goldEarned).ToString("N0") + " G",
                died
                    ? string.Format(GameStrings.Get("title.slot_header_floor"), Mathf.Max(0, stats.lastDeathDepth) + 1) + "　" + stats.lastDeathCause
                    : "—",
            };

            for (int i = 0; i < StatKeys.Length; i++)
            {
                if (statLabels != null && i < statLabels.Length && statLabels[i] != null)
                    statLabels[i].text = GameStrings.Get(StatKeys[i]);
                if (statValues != null && i < statValues.Length && statValues[i] != null)
                    statValues[i].text = values[i];
            }

            if (lastDeathText != null)
            {
                bool hasDeath = summary.TotalGameOvers > 0 && !string.IsNullOrEmpty(stats.lastDeathCause);
                lastDeathText.gameObject.SetActive(hasDeath);
                if (hasDeath)
                    lastDeathText.text = string.Format(GameStrings.Get("title.slot_stats_last_death"),
                        Mathf.Max(0, stats.lastDeathDepth) + 1, stats.lastDeathCause);
            }
        }

        SetText(actionLabel, GameStrings.Get(occupied ? "title.slot_continue" : "title.slot_new_game"));
        deleteArmedUntil = -1f;
        RefreshDeleteLabel();
    }

    /// <summary>登頂回数の短い一言。0 回なら空。最深層の文字列の後ろに足す。</summary>
    public static string FormatTowerClears(SlotLifetimeStatsSave stats)
    {
        if (stats == null || stats.towerClears <= 0)
            return string.Empty;
        return "　" + string.Format(GameStrings.T("登頂 {0}", "Tower Cleared ×{0}", "Torre Concluída ×{0}"), stats.towerClears);
    }

    static void SetText(TMP_Text text, string value)
    {
        if (text != null)
            text.text = value;
    }

    /// <summary>最終プレイを手元の時刻で「10/14 03:47」。旧セーブ（0）は「—」。</summary>
    static string FormatLastPlayed(long utcSeconds)
    {
        if (utcSeconds <= 0)
            return "—";
        System.DateTime local = System.DateTimeOffset.FromUnixTimeSeconds(utcSeconds).LocalDateTime;
        return local.ToString("MM/dd HH:mm");
    }

    /// <summary>
    /// 1 行目（大きく）は今いる層と状態。2 行目からは通算の記録（2026-10-14）を小さく薄く並べる。
    /// 文字が欄に収まらないときは TMP の自動縮小に任せる。
    /// </summary>
    static string BuildOccupiedSummary(GameSlotSummary summary)
    {
        SlotLifetimeStatsSave stats = summary.Stats ?? new SlotLifetimeStatsSave();

        // 階層は 1 始まりで見せる（内部は 0 始まり）。最深は旧セーブでも出せるよう、ランの到達記録とも比べる。
        int currentFloor = Mathf.Max(0, summary.CurrentDepth) + 1;
        int deepestFloor = Mathf.Max(stats.deepestDepth, Mathf.Max(summary.DungeonHighestDepth, summary.CurrentDepth)) + 1;

        // 表示形式はロード画面の統計行と揃える（h:mm:ss / m:ss）。
        string playTime = SceneLoadStatsFormatter.FormatPlayTime(summary.TotalPlayTimeSeconds);
        string longestLife = SceneLoadStatsFormatter.FormatPlayTime(Mathf.Max(stats.longestLifeSeconds, stats.currentLifeSeconds));

        var text = new System.Text.StringBuilder();
        text.Append(string.Format(GameStrings.Get("title.slot_stats_head"), currentFloor, FormatPhase(summary.Phase)));
        text.Append("\n<size=70%><color=#B4B6BC>");
        text.Append(string.Format(GameStrings.Get("title.slot_stats_line1"), playTime, summary.TotalGameOvers, deepestFloor));
        text.Append(FormatTowerClears(stats));
        text.Append('\n');
        text.Append(string.Format(GameStrings.Get("title.slot_stats_line2"), stats.enemiesDefeated, stats.bossesDefeated, stats.drainAbsorbs));
        text.Append('\n');
        text.Append(string.Format(GameStrings.Get("title.slot_stats_line3"), Mathf.RoundToInt(stats.goldEarned).ToString("N0"), longestLife));
        if (summary.TotalGameOvers > 0 && !string.IsNullOrEmpty(stats.lastDeathCause))
        {
            text.Append('\n');
            text.Append(string.Format(GameStrings.Get("title.slot_stats_last_death"), Mathf.Max(0, stats.lastDeathDepth) + 1, stats.lastDeathCause));
        }
        text.Append("</color></size>");
        return text.ToString();
    }

    /// <summary>RunPhase を表示用の日本語（/ 英語）に落とす。enum 名をそのまま出さない。</summary>
    static string FormatPhase(RunPhase phase)
    {
        switch (phase)
        {
            case RunPhase.InDungeon:
                return GameStrings.Get("title.slot_phase_dungeon");
            case RunPhase.AwaitingSettlement:
                return GameStrings.Get("title.slot_phase_settlement");
            case RunPhase.AtGuildHub:
                return GameStrings.Get("title.slot_phase_guild_hub");
            default:
                return GameStrings.Get("title.slot_phase_home");
        }
    }
}
