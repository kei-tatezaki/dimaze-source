using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 流れ（コンボ）を動かす本体。時計を進め、当てた・吸収した・被弾したを受け取る。
/// シーンやプレハブに置く必要はない。最初のシーンが読み込まれたときに自分で生成される。
/// </summary>
[DisallowMultipleComponent]
public class ComboFlowRuntime : MonoBehaviour
{
    public static ComboFlowRuntime Instance { get; private set; }

    /// <summary>仮のデバッグ表示（HUD ができるまでの繋ぎ）。F9 で切り替え。</summary>
    public static bool ShowDebugOverlay = false;

    SimpleSwordAttack cachedPlayerAttack;
    GUIStyle debugStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null)
            return;

        GameObject go = new GameObject("ComboFlowRuntime");
        DontDestroyOnLoad(go);
        go.AddComponent<ComboFlowRuntime>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    void OnEnable()
    {
        Health.AnyDamageApplied += HandleAnyDamageApplied;
        PlayerAbsorbState.OnAbsorbSuccess += HandleAbsorbSuccess;
        SceneManager.activeSceneChanged += HandleSceneChanged;
    }

    void OnDisable()
    {
        Health.AnyDamageApplied -= HandleAnyDamageApplied;
        PlayerAbsorbState.OnAbsorbSuccess -= HandleAbsorbSuccess;
        SceneManager.activeSceneChanged -= HandleSceneChanged;
    }

    void Update()
    {
        ComboFlowClock.Tick();

        if (ComboFlowState.IsActive && ComboFlowState.HasExpired)
            ComboFlowState.EndByTimeout();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // F9 のデバッグ表示はエディタ／開発ビルドだけ（配信ビルドでは押しても何も起きない）
        if (Input.GetKeyDown(KeyCode.F9))
            ShowDebugOverlay = !ShowDebugOverlay;
#endif
    }

    void HandleSceneChanged(Scene from, Scene to)
    {
        cachedPlayerAttack = null;
        ComboFlowState.ClearSilently();
    }

    void HandleAbsorbSuccess()
    {
        ComboFlowState.AddAbsorb();
    }

    void HandleAnyDamageApplied(Health target, float damage, DamageHitContext context)
    {
        if (target == null || damage <= 0f)
            return;

        // プレイヤーが受けた → 途切れる。毒・火傷のティックでは切らない。
        if (IsPlayerSide(target.transform))
        {
            if (!context.IsDamageOverTime)
                ComboFlowState.Break();
            return;
        }

        // プレイヤーが与えた → 点と合計。仲間や敵同士の事故は数えない。
        if (!IsPlayerSide(context.DamageSource))
            return;

        // 通常攻撃なら段の％を一緒に渡す（画面に一瞬だけ出すタグ用）。
        float stagePercent = 0f;
        bool isFinisher = false;
        if (!context.IsSkillDamage && context.ComboStageIndex >= 0)
        {
            PlayerCombatDamageVariance variance = PlayerCombatDamageVariance.FindFor(context.DamageSource);
            if (variance != null && variance.UseVariance)
                stagePercent = variance.ResolvePercent(context.ComboStageIndex);
            isFinisher = context.ComboStageIndex >= 2;
        }

        ComboFlowState.AddHit(damage, stagePercent, isFinisher);
    }

    static bool IsPlayerSide(Transform t)
    {
        if (t == null)
            return false;

        Transform root = t.root;
        return root != null && root.CompareTag("Player");
    }

    void OnGUI()
    {
        if (!ShowDebugOverlay)
            return;

        if (debugStyle == null)
        {
            debugStyle = new GUIStyle(GUI.skin.label);
            debugStyle.fontSize = 16;
            debugStyle.normal.textColor = Color.white;
        }

        if (cachedPlayerAttack == null)
            cachedPlayerAttack = Object.FindFirstObjectByType<SimpleSwordAttack>();

        string stack = cachedPlayerAttack != null
            ? (cachedPlayerAttack.PendingComboStageIndex + 1).ToString()
            : "-";
        string hold = ComboFlowClock.IsHeld ? ComboFlowClock.HoldReason : "動いている";

        string text =
            $"[ComboFlow] 流れ段 {ComboFlowState.Stage}  点 {ComboFlowState.Points}\n"
            + $"合計 {ComboFlowState.TotalDamage:F1}  会心率 {ComboFlowState.CritChance * 100f:F0}%\n"
            + $"次の攻撃の段 {stack}  残り {ComboFlowState.RemainingSeconds:F1}s  時計: {hold}";

        GUI.Label(new Rect(16f, Screen.height - 96f, 560f, 88f), text, debugStyle);
    }
}
