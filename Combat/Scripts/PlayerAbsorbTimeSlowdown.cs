using UnityEngine;

/// <summary>
/// 吸収のスロー設定を <see cref="PlayerAbsorbState"/> へ渡し、
/// 世界スロー中はプレイヤー Animator だけ実時間で動かす。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(500)]
public class PlayerAbsorbTimeSlowdown : MonoBehaviour
{
    [SerializeField] bool enableSlowdown = true;
    [Tooltip("スロー中の時間倍率。小さいほど深い。0.18 = 約1/5速。")]
    [SerializeField, Range(0.05f, 1f)] float slowdownTimeScale = 0.18f;
    [Tooltip("スロー全体の長さ（実時間）。復帰にかける時間もこの中に含む。")]
    [SerializeField, Min(0.05f)] float slowdownDurationUnscaled = 1.1f;
    [Tooltip("末尾のこの秒数を使って通常速度へ滑らかに戻す。0 だとスナップで戻り、実際より短く感じる。")]
    [SerializeField, Min(0f)] float slowdownRecoverSecondsUnscaled = 0.35f;

    Animator[] playerAnimators;
    AnimatorUpdateMode[] savedAnimatorUpdateModes;
    bool slowdownAnimatorModesApplied;

    void Awake()
    {
        CachePlayerAnimators();
        SyncSettingsToState();
    }

    void OnValidate()
    {
        SyncSettingsToState();
    }

    void OnEnable()
    {
        CachePlayerAnimators();
        SyncSettingsToState();
    }

    void LateUpdate()
    {
        SyncPlayerAnimatorUpdateModes(PlayerAbsorbState.IsWorldSlowdownActive);
        PlayerAbsorbState.TickSlowdownRestore();

        // スロー中は世界の音を絞る。残った音（奪取音）が相対的に立つ。
        CombatSlowdownAudioDuck.Tick();
    }

    void OnDisable()
    {
        RestorePlayerAnimatorUpdateModes();
        PlayerAbsorbState.TickSlowdownRestore();

        // 絞ったまま残さない。
        CombatSlowdownAudioDuck.ForceRestore();
    }

    void CachePlayerAnimators()
    {
        playerAnimators = GetComponentsInChildren<Animator>(true);
        savedAnimatorUpdateModes = new AnimatorUpdateMode[playerAnimators.Length];
        for (int i = 0; i < playerAnimators.Length; i++)
            savedAnimatorUpdateModes[i] = AnimatorUpdateMode.Normal;
        slowdownAnimatorModesApplied = false;
    }

    void SyncPlayerAnimatorUpdateModes(bool worldSlowdownActive)
    {
        if (playerAnimators == null || playerAnimators.Length == 0)
            return;

        if (worldSlowdownActive)
        {
            if (slowdownAnimatorModesApplied)
                return;

            for (int i = 0; i < playerAnimators.Length; i++)
            {
                Animator animator = playerAnimators[i];
                if (animator == null)
                    continue;

                savedAnimatorUpdateModes[i] = animator.updateMode;
                animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            }

            slowdownAnimatorModesApplied = true;
            return;
        }

        RestorePlayerAnimatorUpdateModes();
    }

    void RestorePlayerAnimatorUpdateModes()
    {
        if (!slowdownAnimatorModesApplied || playerAnimators == null)
            return;

        for (int i = 0; i < playerAnimators.Length; i++)
        {
            Animator animator = playerAnimators[i];
            if (animator == null)
                continue;

            animator.updateMode = savedAnimatorUpdateModes[i];
        }

        slowdownAnimatorModesApplied = false;
    }

    void SyncSettingsToState()
    {
        PlayerAbsorbState.EnableAbsorbSlowdown = enableSlowdown;
        PlayerAbsorbState.AbsorbSlowdownScale = slowdownTimeScale;
        PlayerAbsorbState.AbsorbSlowdownDurationUnscaled = slowdownDurationUnscaled;
        PlayerAbsorbState.AbsorbSlowdownRecoverSecondsUnscaled =
            Mathf.Min(slowdownRecoverSecondsUnscaled, slowdownDurationUnscaled * 0.8f);
    }
}
