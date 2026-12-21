using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 立てたゲートから敵が歩み出てくる演出（2026-10-16、祭壇の待ち伏せ用）。
///
/// - 体はゲートの面より「出てきた側」だけ描く（<see cref="GateRevealMask"/>）。面を抜けた所から順に姿が見える。
///   面の奥は壁にめり込んでいても見えないので、ゲートの裏が壁でも成立する。
/// - 出てくるあいだは AI に位置・向きを動かさせない（NavMeshAgent の updatePosition を切り、
///   毎フレーム LateUpdate で体を道筋の上に置き直す）。
/// - 出切ったら <see cref="NavMeshAgentSnapUtility.TryHandBackControlAfterScriptedMove"/> で Agent に制御を返し、自分を消す。
///
/// マスクの効かない Renderer（粒子・別シェーダ）と HP バーは、体が半分出るまで／出切るまで隠しておく。
/// 付けるのは <see cref="Begin"/> から。手で付けるものではない。
/// </summary>
[DefaultExecutionOrder(10000)]
[DisallowMultipleComponent]
public sealed class EnemyGateEmergence : MonoBehaviour
{
    const string LockReason = "GateEmergence";

    Vector3 _from;
    Vector3 _to;
    Quaternion _rotation;
    float _seconds;
    float _elapsed;

    GateRevealMask _mask;
    NavMeshAgent _agent;
    bool _agentPrepared;
    bool _savedUpdateRotation;
    EnemyController _controller;
    bool _lockPushed;

    readonly List<Renderer> _hiddenRenderers = new List<Renderer>();
    readonly List<Canvas> _hiddenCanvases = new List<Canvas>();
    bool _renderersRestored;

    Action _onFinished;
    bool _finished;

    /// <summary>出てくる途中か。</summary>
    public bool IsEmerging => !_finished;

    /// <summary>
    /// 敵を <paramref name="from"/>（ゲートの奥）へ置き、<paramref name="to"/>（ゲートの手前・NavMesh 上）まで歩み出させる。
    /// 敵は <paramref name="to"/> で生成しておくこと（NavMeshAgent が NavMesh 上で起きる必要がある）。
    /// </summary>
    public static EnemyGateEmergence Begin(
        GameObject enemy,
        Vector3 from,
        Vector3 to,
        Vector3 planePoint,
        Vector3 outward,
        float seconds,
        Action onFinished = null)
    {
        if (enemy == null)
            return null;

        var e = enemy.GetComponent<EnemyGateEmergence>();
        if (e == null)
            e = enemy.AddComponent<EnemyGateEmergence>();
        e.Setup(from, to, planePoint, outward, seconds, onFinished);
        return e;
    }

    void Setup(Vector3 from, Vector3 to, Vector3 planePoint, Vector3 outward, float seconds, Action onFinished)
    {
        outward.y = 0f;
        if (outward.sqrMagnitude < 1e-6f)
            outward = transform.forward;
        outward.y = 0f;
        outward.Normalize();

        _from = from;
        _to = to;
        _rotation = Quaternion.LookRotation(outward, Vector3.up);
        _seconds = Mathf.Max(0.05f, seconds);
        _elapsed = 0f;
        _onFinished = onFinished;
        _finished = false;

        _agent = GetComponentInChildren<NavMeshAgent>(true);
        if (_agent != null && _agent.isActiveAndEnabled)
        {
            _savedUpdateRotation = _agent.updateRotation;
            _agent.updatePosition = false;
            _agent.updateRotation = false;
            if (_agent.isOnNavMesh)
            {
                _agent.ResetPath();
                _agent.isStopped = true;
            }
            _agent.velocity = Vector3.zero;
            _agentPrepared = true;
        }

        _controller = GetComponentInChildren<EnemyController>(true);
        if (_controller != null)
        {
            _controller.BeginChaseTranslationExternalLock(LockReason);
            _lockPushed = true;
        }

        transform.SetPositionAndRotation(_from, _rotation);

        _mask = new GateRevealMask(transform);
        if (_mask.HasTargets)
            _mask.ShowInFrontOfPlane(planePoint, outward);

        HideUnmaskedVisuals();
    }

    void HideUnmaskedVisuals()
    {
        // 面で切れない物（粒子・別シェーダの頭の靄など）は、面の奥にあっても見えてしまう。
        // 体が半分出るまで止めておく。消すのは forceRenderingOff（enabled は他の演出も触るので取り合わない）。
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.forceRenderingOff)
                continue;
            if (_mask != null && _mask.Contains(r))
                continue;
            if (r.GetComponentInParent<Canvas>() != null)
                continue;
            r.forceRenderingOff = true;
            _hiddenRenderers.Add(r);
        }

        // HP バー等は出切ってから。体より先に宙に浮くと出所がばれる。
        foreach (Canvas c in GetComponentsInChildren<Canvas>(true))
        {
            if (c == null || !c.enabled)
                continue;
            c.enabled = false;
            _hiddenCanvases.Add(c);
        }
    }

    void RestoreRenderers()
    {
        if (_renderersRestored)
            return;
        _renderersRestored = true;
        for (int i = 0; i < _hiddenRenderers.Count; i++)
        {
            if (_hiddenRenderers[i] != null)
                _hiddenRenderers[i].forceRenderingOff = false;
        }
        _hiddenRenderers.Clear();
    }

    void RestoreCanvases()
    {
        for (int i = 0; i < _hiddenCanvases.Count; i++)
        {
            if (_hiddenCanvases[i] != null)
                _hiddenCanvases[i].enabled = true;
        }
        _hiddenCanvases.Clear();
    }

    void LateUpdate()
    {
        if (_finished)
            return;

        _elapsed += Time.deltaTime;
        float u = Mathf.Clamp01(_elapsed / _seconds);
        // 踏み出しは静かに、出切る手前で少し勢いを残す（smoothstep よりわずかに前のめり）
        float e = Mathf.Lerp(u * u * (3f - 2f * u), u, 0.35f);

        // AI がこのフレームに何をしても、描画の直前に道筋の上へ戻す
        transform.SetPositionAndRotation(Vector3.Lerp(_from, _to, e), _rotation);
        if (_agentPrepared && _agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh)
            _agent.isStopped = true;

        _mask?.Reapply();

        if (!_renderersRestored && e >= 0.55f)
            RestoreRenderers();

        if (u >= 1f)
            Finish(invokeCallback: true);
    }

    void Finish(bool invokeCallback)
    {
        if (_finished)
            return;
        _finished = true;

        if (this != null && gameObject != null)
            transform.SetPositionAndRotation(_to, _rotation);

        _mask?.Clear();
        RestoreRenderers();
        RestoreCanvases();

        if (_agentPrepared && _agent != null && _agent.isActiveAndEnabled)
        {
            NavMeshAgentSnapUtility.TryHandBackControlAfterScriptedMove(
                _agent, restoreUpdateRotation: false, context: this);
            _agent.updateRotation = _savedUpdateRotation;
            if (_agent.isOnNavMesh)
                _agent.isStopped = false;
        }
        _agentPrepared = false;

        if (_lockPushed && _controller != null)
            _controller.EndChaseTranslationExternalLock(LockReason);
        _lockPushed = false;

        Action cb = _onFinished;
        _onFinished = null;
        if (invokeCallback)
            cb?.Invoke();

        Destroy(this);
    }

    void OnDisable()
    {
        // 途中で消された（倒された・層ごと破棄された）ときも、見た目と Agent を元に戻す。
        // ゲートを閉じる合図はここでも出す（呼び出し側が待ちっぱなしにならないように）。
        if (!_finished)
            Finish(invokeCallback: true);
    }
}
