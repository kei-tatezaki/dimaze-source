using System.Collections;
using UnityEngine;

/// <summary>
/// レバーのハンドルを倒す簡易演出。
///
/// <see cref="LeverInteractable"/> は Animator + AnimationClip 経路も持っているが、
/// ハンドルを1軸まわりに倒すだけなら Animator を用意するほうが手間が大きい。
/// こちらは回転軸と角度を指定するだけで済む。
///
/// ハンドルのモデルは「回転軸を原点に置く」こと。原点がずれていると軸が浮く。
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("RogueAI/Interaction/Lever Handle Swing (レバー演出)")]
public sealed class LeverHandleSwing : MonoBehaviour
{
    [Tooltip("回す対象。未設定なら自分の Transform。")]
    [SerializeField] Transform handle;

    [Tooltip("ローカル回転軸。ハンドルが X 軸まわりに倒れるなら (1,0,0)。")]
    [SerializeField] Vector3 localAxis = Vector3.right;

    [Tooltip("倒す角度（度）。符号で倒れる向きが変わる。")]
    [SerializeField] float angle = 74f;

    [Tooltip("倒し切るまでの秒数。")]
    [SerializeField, Min(0.01f)] float seconds = 0.26f;

    [Tooltip("倒れ切ったあと少しだけ戻る量（度）。0 で戻さない。")]
    [SerializeField, Min(0f)] float settleBack = 6f;

    [Tooltip("戻りにかける秒数。")]
    [SerializeField, Min(0.01f)] float settleSeconds = 0.12f;

    Quaternion restRotation;
    bool played;
    Coroutine running;

    /// <summary>すでに倒したか。</summary>
    public bool HasPlayed => played;

    void Awake()
    {
        if (handle == null)
            handle = transform;

        restRotation = handle.localRotation;
    }

    /// <summary>ハンドルを倒す。多重呼び出しは無視（1 回きり）。</summary>
    public void Play()
    {
        if (played || handle == null)
            return;

        played = true;

        if (!isActiveAndEnabled)
        {
            handle.localRotation = restRotation * Quaternion.AngleAxis(angle - settleBack, Axis());
            return;
        }

        if (running != null)
            StopCoroutine(running);

        running = StartCoroutine(CoSwing());
    }

    /// <summary>倒す前の姿勢へ戻す（デバッグ・再利用向け）。</summary>
    public void ResetToRest()
    {
        if (running != null)
        {
            StopCoroutine(running);
            running = null;
        }

        played = false;

        if (handle != null)
            handle.localRotation = restRotation;
    }

    Vector3 Axis()
    {
        Vector3 a = localAxis;
        return a.sqrMagnitude < 1e-6f ? Vector3.right : a.normalized;
    }

    IEnumerator CoSwing()
    {
        Vector3 axis = Axis();
        Quaternion from = restRotation;
        Quaternion to = restRotation * Quaternion.AngleAxis(angle, axis);

        float t = 0f;
        while (t < seconds)
        {
            t += Time.deltaTime;
            // 一気に倒れて最後に減速する
            float k = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / seconds), 3f);
            handle.localRotation = Quaternion.Slerp(from, to, k);
            yield return null;
        }

        handle.localRotation = to;

        if (settleBack > 0f)
        {
            Quaternion settled = restRotation * Quaternion.AngleAxis(angle - settleBack, axis);
            t = 0f;
            while (t < settleSeconds)
            {
                t += Time.deltaTime;
                handle.localRotation = Quaternion.Slerp(to, settled, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / settleSeconds)));
                yield return null;
            }

            handle.localRotation = settled;
        }

        running = null;
    }
}
