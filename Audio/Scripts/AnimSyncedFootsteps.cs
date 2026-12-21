using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 移動アニメの「足が床に着く瞬間」に合わせて足音を鳴らす（2026-10-03）。
///
/// 歩いた距離で鳴らす方式（CharacterFootsteps の歩幅方式）は、アニメの足の動きと無関係なのでずれる。
/// ここでは、移動クリップごとに「何割の時点で着地するか」（stepTimes）を持っておき、
/// 再生がその時点を通り過ぎた瞬間に CharacterFootsteps.PlayFootstep を呼ぶ。
///
/// stepTimes はエディタでクリップを再生して、つま先（足の無い敵は体）が一番下がった時点から求めた値
/// （Tools > Audio > Footsteps > Analyze Step Timings で作り直せる想定。今は Claude が実測して書き込んだ）。
/// </summary>
[DisallowMultipleComponent]
public sealed class AnimSyncedFootsteps : MonoBehaviour
{
    [Serializable]
    public class ClipSteps
    {
        [Tooltip("移動クリップの名前（Animator 上のクリップ名と一致）。")]
        public string clipName;
        [Tooltip("1 周のうち着地する時点（0〜1）。")]
        public float[] stepTimes = Array.Empty<float>();
        [Tooltip("このクリップの足音の大きさ（歩き 0.6、走り 1 など）。")]
        [Range(0f, 2f)] public float volume = 1f;
    }

    [SerializeField] Animator animator;
    [SerializeField] CharacterFootsteps footsteps;
    [SerializeField] ClipSteps[] clips = Array.Empty<ClipSteps>();
    [Tooltip("ブレンド中、このクリップの重みがこれ未満なら鳴らさない。")]
    [SerializeField, Range(0f, 1f)] float minClipWeight = 0.3f;
    [Tooltip("体がこれより遅いときは鳴らさない（その場で足踏みするアニメの空鳴り防止）。")]
    [SerializeField, Min(0f)] float minMoveSpeed = 0.12f;

    readonly List<AnimatorClipInfo> _clipInfos = new();
    int _lastStateHash;
    string _lastClipName;
    float _lastNormalized = -1f;
    Vector3 _lastPos;
    float _speed;

    void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);
        if (footsteps == null)
            footsteps = GetComponent<CharacterFootsteps>();
        if (footsteps != null)
            footsteps.UseDistanceStride = false;
    }

    void OnEnable()
    {
        _lastPos = transform.position;
        _lastNormalized = -1f;
    }

    void Update()
    {
        Vector3 pos = transform.position;
        Vector3 d = pos - _lastPos; d.y = 0f;
        _lastPos = pos;
        _speed = d.magnitude / Mathf.Max(Time.deltaTime, 1e-4f);

        if (animator == null || footsteps == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
            return;

        AnimatorStateInfo state = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        if (animator.IsInTransition(0))
            animator.GetNextAnimatorClipInfo(0, _clipInfos);
        else
            animator.GetCurrentAnimatorClipInfo(0, _clipInfos);

        ClipSteps cfg = null;
        float weight = 0f;
        for (int i = 0; i < _clipInfos.Count; i++)
        {
            AnimatorClipInfo info = _clipInfos[i];
            if (info.clip == null || info.weight < weight)
                continue;
            ClipSteps found = Find(info.clip.name);
            if (found == null)
                continue;
            cfg = found;
            weight = info.weight;
        }

        if (cfg == null || weight < minClipWeight)
        {
            _lastNormalized = -1f;
            return;
        }

        float norm = state.normalizedTime;
        if (_lastNormalized < 0f || state.fullPathHash != _lastStateHash || cfg.clipName != _lastClipName || norm < _lastNormalized)
        {
            _lastStateHash = state.fullPathHash;
            _lastClipName = cfg.clipName;
            _lastNormalized = norm;
            return;
        }

        float prev = _lastNormalized;
        _lastNormalized = norm;
        if (_speed < minMoveSpeed || cfg.stepTimes == null)
            return;

        // prev〜norm の間に着地の時点を跨いだら鳴らす（1 フレームで何周も進むことはまず無いが、念のため周回ごとに見る）
        int startLoop = Mathf.FloorToInt(prev);
        int endLoop = Mathf.FloorToInt(norm);
        for (int loop = startLoop; loop <= endLoop; loop++)
        {
            for (int k = 0; k < cfg.stepTimes.Length; k++)
            {
                float at = loop + cfg.stepTimes[k];
                if (at > prev && at <= norm)
                    footsteps.PlayFootstep(cfg.volume * Mathf.Lerp(0.7f, 1f, weight));
            }
        }
    }

    ClipSteps Find(string clipName)
    {
        for (int i = 0; i < clips.Length; i++)
            if (clips[i] != null && clips[i].clipName == clipName)
                return clips[i];
        return null;
    }

    /// <summary>エディタの解析ツールから書き込む。</summary>
    public void SetClips(ClipSteps[] value) => clips = value ?? Array.Empty<ClipSteps>();
}
