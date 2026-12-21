using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// DIM DECOY スキル（既定 Gamepad=R2 / Keyboard=R）。
///
/// 回避から切り離した「囮を置くだけ」のアクティブスキル。移動も無敵も一切持たない。
/// 押した瞬間の当たり判定をワールド座標へ凍結し、<see cref="PlayerDimDecoy"/> がその形で
/// ホログラムを立てる。あとは既存の <see cref="PlayerAbsorbResolver"/> が
///
///   A: 敵の攻撃が「置いてきた自分（＝囮）」に届いた
///   B: そのとき本体は重なっていない
///   T: 設置から <see cref="decoyLifetimeSeconds"/> 以内
///
/// を評価して成立させる。つまり「R で囮を置く → 回避で退く → 敵は囮を斬る」が成立条件そのもの。
/// 判定ロジック側は一切変更していない。
///
/// 吸収は回避ではなくこのスキル（と ドレインホール）が駆動する。回避そのものは
/// 吸収の判定窓を開かないので、囮を置かずに回避しただけでは吸収は成立しない。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(70)]
public sealed class PlayerDimDecoySkill : MonoBehaviour, ISkillCooldownSource
{
    [Header("入力")]
    [Tooltip("割り当てると最優先で使う。未設定なら InputSystem_Actions の Player/Decoy"
        + "（Gamepad=R2 / Keyboard=R）を自動で拾い、それも無ければ Fallback Key を直接読む。")]
    [SerializeField] InputActionReference decoyAction;

    [Tooltip("アクションが1つも見つからないときに読むキー。")]
    [SerializeField] Key fallbackKey = Key.R;

    [Header("囮")]
    [Tooltip("囮が有効な秒数（実時間）。この間に敵の攻撃が囮へ届き、かつ本体が抜けていれば成立する。"
        + "R →回避→敵の攻撃、と3手あるので回避のときより長く取る。1.5〜3.0 で調整する。")]
    [SerializeField, Min(0.2f)] float decoyLifetimeSeconds = 2.0f;

    [Tooltip("再使用までの待ち（実時間）。")]
    [SerializeField, Min(0f)] float cooldownSeconds = 3.0f;

    [Tooltip("成立後の追加無敵（実時間）。0 なら成立した1ヒットだけ無効。")]
    [SerializeField, Min(0f)] float iFrameAfterSuccessSeconds = 0.5f;

    [Header("設置モーション（任意）")]
    [Tooltip("空なら何も再生しない。Animator に同名の Trigger がある場合だけ発火する。"
        + "囮を撃ち出すキャストモーションを作ったらここに指定する。")]
    [SerializeField] string castTriggerParam = "";

    [SerializeField] Animator animator;

    [Header("ゲート")]
    [Tooltip("接地していないと出せない。")]
    [SerializeField] bool requireGrounded = true;

    [Tooltip("回避中は出せない。OFF にすると回避しながらでも置ける。")]
    [SerializeField] bool blockWhileDodging = true;

    [Header("デバッグ")]
    [Tooltip("入力検知・設置・弾かれた理由を Console に出す。安定したら OFF にしてよい。")]
    [SerializeField] bool enableDebugLog = true;

    CharacterController characterController;
    InputAction resolvedAction;
    float cooldownUntilUnscaled;
    int castTriggerId;
    bool hasCastTrigger;

    /// <summary>押したが出せなかったとき。UI の「スカッ」演出用。</summary>
    public event System.Action OnCastRejected;

    /// <summary>クールダウンの残り秒（実時間）。UI 表示用。</summary>
    public float CooldownRemainingSeconds =>
        Mathf.Max(0f, cooldownUntilUnscaled - Time.unscaledTime);

    /// <summary>クールダウンの全長（実時間）。UI が残量の割合を出すのに使う。</summary>
    public float CooldownTotalSeconds => Mathf.Max(0.01f, cooldownSeconds);

    /// <summary>囮が有効な秒数（＝判定猶予 T）。</summary>
    public float DecoyLifetimeSeconds => decoyLifetimeSeconds;

    public bool CanCastNow =>
        isActiveAndEnabled
        && PlayerInputModeState.AllowsCharacterMove
        && Time.unscaledTime >= cooldownUntilUnscaled
        && !(blockWhileDodging && PlayerDodgeController.IsDodging)
        && !PlayerKnockbackController.IsKnockbackLockActive
        && !PlayerGameplayGates.SkillLocomotionLockActive
        && !OptionalPlayerCombatBridge.IsAttackMotionActive
        && (!requireGrounded || IsGrounded());

    void Awake()
    {
        if (characterController == null)
            characterController = GetComponent<CharacterController>();
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        CacheAnimatorParams();
        ResolveAction();
    }

    void OnEnable()
    {
        resolvedAction?.Enable();
        ApplyTuningToState();
    }

    void OnDisable()
    {
        // プロジェクト共有アセット側のアクションは他システムが有効化しているので触らない。
        // 自前の InputActionReference を使っているときだけ落とす。
        if (decoyAction != null)
            resolvedAction?.Disable();
    }

    void Update()
    {
        if (!WasCastPressedThisFrame())
            return;

        // 押されたことは必ず記録する。ここが出ないならコンポーネントが動いていない
        // （未アタッチ / 無効 / キー番号違い）。
        Log(resolvedAction != null
            ? $"入力検知（{resolvedAction.name}）。"
            : $"入力検知（{fallbackKey} 直読み）。");
        TryCast();
    }

    /// <summary>ML-Agent / NPC からも呼べる設置入口。</summary>
    public bool TryCast()
    {
        if (!CanCastNow)
        {
            Log($"設置できない: {DescribeBlockReason()}");
            // UI 側が「押したが出なかった」を返せるように通知する。
            OnCastRejected?.Invoke();
            return false;
        }

        ApplyTuningToState();

        // ここが本体。判定 Box の凍結と OnAbsorbWindowOpened の発火をまとめて行う。
        // PlayerDimDecoy はこのイベントを購読しているだけなので、あちら側の変更は不要。
        // Decoy を名乗るのは、ドレインホール（動く判定体）と絵を出し分けるため。
        PlayerAbsorbState.OpenAbsorbWindow(AbsorbCastSource.Decoy);

        if (!PlayerAbsorbState.HasAbsorbBox)
        {
            Log("囮を置けなかった（PlayerAbsorbZone の危険 Box が取得できない）。");
            return false;
        }

        PlayCastMotion();
        cooldownUntilUnscaled = Time.unscaledTime + cooldownSeconds;
        Log($"DIM DECOY 設置。lifetime={decoyLifetimeSeconds:F2}s cooldown={cooldownSeconds:F2}s");
        return true;
    }

    /// <summary>どのゲートで弾かれたかを1つ返す（デバッグ用）。</summary>
    string DescribeBlockReason()
    {
        if (!isActiveAndEnabled)
            return "コンポーネントが無効";
        if (!PlayerInputModeState.AllowsCharacterMove)
            return "PlayerInputModeState が操作を受け付けていない（UI / カットシーン中など）";
        if (Time.unscaledTime < cooldownUntilUnscaled)
            return $"クールダウン中 残り {CooldownRemainingSeconds:F2}s";
        if (blockWhileDodging && PlayerDodgeController.IsDodging)
            return "回避中（Block While Dodging を OFF にすれば出せる）";
        if (PlayerKnockbackController.IsKnockbackLockActive)
            return "ノックバック中";
        if (PlayerGameplayGates.SkillLocomotionLockActive)
            return "他スキルのロック中";
        if (OptionalPlayerCombatBridge.IsAttackMotionActive)
            return "攻撃モーション中";
        if (requireGrounded && !IsGrounded())
            return "接地していない（Require Grounded を OFF にすれば出せる）";

        return "不明";
    }

    /// <summary>
    /// 判定猶予（T）を囮の寿命として使う。
    /// ドレインホール側も同じ static を書くので、設置のたびに上書きして取り違えを防ぐ。
    /// </summary>
    void ApplyTuningToState()
    {
        PlayerAbsorbState.AbsorbWindowSeconds = Mathf.Max(0.2f, decoyLifetimeSeconds);
        PlayerAbsorbState.AbsorbIFrameAfterSuccessSeconds = Mathf.Max(0f, iFrameAfterSuccessSeconds);
    }

    void PlayCastMotion()
    {
        if (animator == null || !animator.isActiveAndEnabled || !hasCastTrigger)
            return;

        animator.SetTrigger(castTriggerId);
    }

    bool WasCastPressedThisFrame()
    {
        // アクションが取れているときはそれだけを見る。R 直読みを併用すると
        // キー設定で変えても R で出せてしまう。
        if (resolvedAction != null)
            return resolvedAction.WasPressedThisFrame();

        Keyboard keyboard = Keyboard.current;
        return keyboard != null && keyboard[fallbackKey].wasPressedThisFrame;
    }

    void ResolveAction()
    {
        // 1) Inspector で明示指定されたものが最優先
        resolvedAction = decoyAction != null ? decoyAction.action : null;
        if (resolvedAction != null)
            return;

        // 2) プロジェクトの InputSystem_Actions に Player/Decoy があればそれを使う
        //    （Gamepad=R2 / Keyboard=R）。Inspector 未設定でもパッドで動かすための経路。
        resolvedAction = ProjectInputActions.Decoy;

        // 3) それも無ければ Update 側の fallbackKey 直読みで動く
    }

    void CacheAnimatorParams()
    {
        hasCastTrigger = false;
        if (string.IsNullOrEmpty(castTriggerParam))
            return;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        castTriggerId = Animator.StringToHash(castTriggerParam);
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.nameHash == castTriggerId)
            {
                hasCastTrigger = true;
                return;
            }
        }

        Debug.LogWarning(
            $"[{nameof(PlayerDimDecoySkill)}] {name}: Animator に Trigger '{castTriggerParam}' がありません。"
            + " 設置モーションは再生されません。", this);
    }

    bool IsGrounded()
    {
        if (characterController == null)
            return true;
        if (characterController.isGrounded)
            return true;

        Bounds b = characterController.bounds;
        Vector3 origin = new Vector3(b.center.x, b.min.y + 0.02f, b.center.z);
        float rayLen = characterController.skinWidth + 0.2f;
        return Physics.Raycast(origin, Vector3.down, rayLen, ~0, QueryTriggerInteraction.Ignore);
    }

    void Log(string message)
    {
        if (!enableDebugLog)
            return;

        Debug.Log($"[PlayerDimDecoySkill] {message}", this);
    }
}
