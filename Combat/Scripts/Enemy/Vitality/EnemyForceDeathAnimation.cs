using UnityEngine;

/// <summary>
/// 死んだら、**どのステートからでも**死亡モーションを出して最後まで見せる。
///
/// なぜ Animator の遷移に任せないか:
/// 死亡時は複数の仕組みが同じ Animator を触る（AI のロコモーション、ダウン制御、
/// ヒットスタン、攻撃トリガーの残り）。トリガー遷移や 1 回だけの Play では、
/// そのうちの誰かが次のフレームに既定ステートへ引き戻してしまう。
///
/// ここでは <see cref="LateUpdate"/> で毎フレーム押さえる。
/// LateUpdate は通常の Update より後に走るので、誰が書き換えても最後にこちらが勝つ。
/// 力技だが、死亡は「必ず見せたい」1回きりの演出なので、確実さを優先する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(500)]
public sealed class EnemyForceDeathAnimation : MonoBehaviour
{
    [Header("参照（空なら自動取得）")]
    [SerializeField] Animator animator;
    [SerializeField] Health health;

    [Header("設定")]
    [SerializeField] string deathStateName = "Death";
    [SerializeField, Min(0)] int layer;
    [Tooltip("押さえ続ける時間。クリップ長より少し長くする。0 でクリップ長から自動。")]
    [SerializeField, Min(0f)] float holdSeconds;
    [Tooltip("最後のポーズで止める。OFF ならクリップの終わりまで再生して自然に止まる。")]
    [SerializeField] bool freezeOnLastFrame = true;

    int _stateHash;
    bool _armed;
    float _startTime;
    float _clipLength = 1f;

    void Awake()
    {
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        _stateHash = Animator.StringToHash(deathStateName);
    }

    void LateUpdate()
    {
        if (animator == null || health == null || animator.runtimeAnimatorController == null)
            return;

        if (!health.IsDead)
        {
            _armed = false;
            return;
        }

        if (!_armed)
        {
            if (!animator.HasState(layer, _stateHash))
            {
                Debug.LogWarning(
                    $"[{nameof(EnemyForceDeathAnimation)}] ステート '{deathStateName}' が Animator に無い: {name}", this);
                enabled = false;
                return;
            }

            _armed = true;
            _startTime = Time.unscaledTime;
            _clipLength = ResolveClipLength();
            animator.speed = 1f;
            animator.Play(_stateHash, layer, 0f);
            return;
        }

        float hold = holdSeconds > 0f ? holdSeconds : _clipLength;
        float elapsed = Time.unscaledTime - _startTime;

        if (elapsed >= hold)
        {
            if (freezeOnLastFrame)
            {
                // 最後のポーズで固定。死体が Idle に戻って立ち上がるのを防ぐ
                animator.Play(_stateHash, layer, 1f);
                animator.speed = 0f;
            }
            return;
        }

        // 他が別ステートへ移していたら引き戻す。同じステートなら進行を邪魔しない
        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(layer);
        bool onDeath = cur.shortNameHash == _stateHash || cur.IsName(deathStateName);
        if (!onDeath || animator.IsInTransition(layer))
        {
            float t = _clipLength > 0.01f ? Mathf.Clamp01(elapsed / _clipLength) : 0f;
            animator.Play(_stateHash, layer, t);
        }
    }

    float ResolveClipLength()
    {
        if (animator.runtimeAnimatorController == null)
            return 1f;

        foreach (AnimationClip c in animator.runtimeAnimatorController.animationClips)
        {
            if (c != null && c.name == deathStateName)
                return Mathf.Max(0.1f, c.length);
        }

        // ステート名とクリップ名が違うこともあるので、見つからなければ既定値
        return 1.3f;
    }
}
