using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 2026-10-10 刀: 当たり判定が終わったあとに移動を入れたら、脚は移動（歩き・待機）へ移し、
/// 上半身だけ攻撃のアニメ（振り抜き・残心・納刀）を最後まで続ける。
/// 回避・ダッシュ（走り）・ジャンプ・スキル・被弾・次の攻撃では、上半身もすぐそちらへ切り替える。
///
/// <para>
/// コントローラーに "AttackFollow" レイヤー（上半身マスク・Attack/Attack2/Attack3 ステート）があるときだけ動く。
/// 当たるまでは今までどおり全身（Base Layer）で振る。移動を入れた瞬間に、Base Layer と同じステート・同じ再生位置で
/// AttackFollow を重みを 1 にして再生し、Base Layer は移動のステートへ溶かす。攻撃としてはそこで終わり（移動・次の入力は自由）。
/// </para>
/// <para>
/// 鞘（hips/SayaSocket）は脚側（hips）に付いている。上半身だけ攻撃にすると、腰の向きが歩きのものになって刀と鞘がずれる。
/// そこで鞘だけは、攻撃のクリップを小さな写し（torsoControl→hipsControl→hips→SayaSocket）に当てて、
/// 上半身の付け根（torsoControl）から見た位置を毎フレーム計算して置く（上半身と同じ基準になるので刀と合う）。
/// </para>
/// </summary>
public partial class SimpleSwordAttack
{
    const string AttackFollowLayerName = "AttackFollow";
    static readonly int AttackFollowEmptyHash = Animator.StringToHash("Empty");
    static readonly int FollowLocomotionStateHash = Animator.StringToHash("Idle Walk Run Blend");
    static readonly int FollowStrafeLocomotionStateHash = Animator.StringToHash("StrafeLocomotion");

    [Header("当たったあと、動いたら上半身だけ攻撃を続ける（刀）")]
    [Tooltip("当たり判定が終わったあとに移動を入れたら、脚は移動へ、上半身は攻撃のアニメを最後まで続ける。コントローラーに AttackFollow レイヤーがあるときだけ。")]
    [SerializeField] bool upperBodyFollowAfterHit = true;
    [Tooltip("移動の入力とみなす大きさ。")]
    [SerializeField, Range(0f, 1f)] float followMoveDeadzone = 0.25f;
    [Tooltip("脚を移動へ溶かす時間（秒）。")]
    [SerializeField, Range(0f, 0.5f)] float followLegsBlendSeconds = 0.2f;
    [Tooltip("上半身のアニメが最後まで行ったとき、移動の上半身へ戻す時間（秒）。")]
    [SerializeField, Range(0f, 0.5f)] float followEndFadeSeconds = 0.2f;
    [Tooltip("回避・走り・ジャンプ・次の攻撃などで切り替えるときの時間（秒）。")]
    [SerializeField, Range(0f, 0.3f)] float followCancelFadeSeconds = 0.08f;

    int _followLayer = -2;
    RuntimeAnimatorController _followLayerResolvedFor;
    bool _followActive;
    float _followFadeOutSeconds = -1f;   // < 0: 出している最中。>= 0: 消している最中（この秒数で 0 へ）
    // Play / CrossFade の結果は Animator が一度更新されるまで GetCurrent/GetNext に出ない。
    // 出る前に「移動ではない・上半身が空」と判定して、始めた次のフレームで畳んでいた（2026-10-11）。
    int _followBeginFrame = -1;
    readonly List<AnimatorClipInfo> _followClipInfos = new List<AnimatorClipInfo>(2);

    // 鞘の位置を求めるための写し
    Transform _followProxyRoot, _followProxyTorso, _followProxySaya;
    Transform _followTorso, _followSaya;

    /// <summary>上半身だけ攻撃を続けている（脚は移動）。</summary>
    public bool IsUpperBodyFollowingAttack => _followActive;

    static readonly int FollowAttack1Hash = Animator.StringToHash("Attack");
    static readonly int FollowAttack2Hash = Animator.StringToHash("Attack2");
    static readonly int FollowAttack3Hash = Animator.StringToHash("Attack3");

    /// <summary>
    /// 今振っている段と再生位置。全身で振っているときも、上半身だけ続けているとき（脚は移動）も返す。
    /// 武器に付く血の血振りなど、振りの見た目に合わせるものが使う（2026-10-11）。
    /// </summary>
    public bool TryGetSwingPhase(out int stage, out float normalizedTime)
    {
        stage = -1;
        normalizedTime = -1f;
        if (AttackMotionActiveNow && activeComboStageIndex >= 0)
        {
            stage = activeComboStageIndex;
            normalizedTime = ActiveAttackNormalizedTime;
            return true;
        }
        if (!_followActive || animator == null)
            return false;
        int followLayer = ResolveAttackFollowLayer();
        if (followLayer <= 0)
            return false;
        AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(followLayer);
        int h = st.shortNameHash;
        stage = h == FollowAttack1Hash ? 0 : h == FollowAttack2Hash ? 1 : h == FollowAttack3Hash ? 2 : -1;
        if (stage < 0)
            return false;
        normalizedTime = st.normalizedTime;
        return true;
    }

    int ResolveAttackFollowLayer()
    {
        if (animator == null || animator.runtimeAnimatorController == null)
            return -1;
        if (_followLayerResolvedFor != animator.runtimeAnimatorController || _followLayer == -2)
        {
            _followLayerResolvedFor = animator.runtimeAnimatorController;
            _followLayer = animator.GetLayerIndex(AttackFollowLayerName);
        }
        return _followLayer;
    }

    bool HasFollowMoveInput()
    {
        UnityEngine.InputSystem.InputAction move = ProjectInputActions.Move;
        if (move == null)
            return false;
        Vector2 v = move.ReadValue<Vector2>();
        return v.sqrMagnitude > followMoveDeadzone * followMoveDeadzone;
    }

    bool CanReleaseToUpperBodyFollow(out int followLayer)
    {
        followLayer = -1;
        if (!upperBodyFollowAfterHit || npcCompanionMode || _followActive)
            return false;
        if (_singleAttackWeapon || _upperBodyCastWeapon || UsesLayeredWeaponAttack)
            return false;
        if (!AttackMotionActiveNow || !attackStateEntered || activeComboStageIndex < 0)
            return false;
        if (animator == null || !animator.isActiveAndEnabled)
            return false;
        followLayer = ResolveAttackFollowLayer();
        if (followLayer <= 0)
            return false;
        // 当たり判定が終わってから（窓が開いて、閉じた）
        if (!hitboxWindowOpenedThisSwing || hitboxActive)
            return false;
        GetHitboxNormWindow(activeComboStageIndex, out _, out float hi);
        if (GetActiveStageNormalizedTimeForHitbox() <= hi)
            return false;
        // 構えで止めている間（刀の構え）は KatanaFx が移動で解く
        if (_attackAnimHoldScale <= 0f)
            return false;
        // 攻撃を押し続けている・次の入力が溜まっている ＝ 次を振るつもり。今までどおり全身で次へつなぐ
        if (IsAttackHeld() || hasBufferedMeleeAttack)
            return false;
        if (PlayerGameplayGates.DodgeLockActive)
            return false;
        if (!HasFollowMoveInput())
            return false;
        SimplePlayerController p = this.GetComponentOrNull<SimplePlayerController>() ?? GetComponentInParent<SimplePlayerController>();
        if (p != null && !p.IsGroundedNow)
            return false;
        // 踏み込みが終わるまでは切り替えない（切り替えると攻撃が終わって踏み込みも止まり、1 撃目が前へ出なかった）
        if (p != null && p.IsAttackLungeActive)
            return false;
        return true;
    }

    void TickUpperBodyFollow()
    {
        if (_followActive)
        {
            TickActiveUpperBodyFollow();
            return;
        }
        if (CanReleaseToUpperBodyFollow(out int followLayer))
            BeginUpperBodyFollow(followLayer);
    }

    void BeginUpperBodyFollow(int followLayer)
    {
        int baseLayer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);
        AnimatorStateInfo st = animator.IsInTransition(baseLayer)
            ? animator.GetNextAnimatorStateInfo(baseLayer)
            : animator.GetCurrentAnimatorStateInfo(baseLayer);
        if (!st.IsTag(attackStateTag) && !StateNameMatchesComboState(st))
            st = animator.GetCurrentAnimatorStateInfo(baseLayer);
        int hash = st.shortNameHash;
        if (!animator.HasState(followLayer, hash))
            return;

        animator.Play(hash, followLayer, st.normalizedTime);
        animator.SetLayerWeight(followLayer, 1f);
        _followActive = true;
        _followFadeOutSeconds = -1f;
        _followBeginFrame = Time.frameCount;
        BakeFollowSayaTable(hash);

        SimplePlayerController p = this.GetComponentOrNull<SimplePlayerController>() ?? GetComponentInParent<SimplePlayerController>();
        p?.CancelAttackLunge();

        // 攻撃としてはここで終わり（移動・次の入力は自由）。上半身のアニメだけ AttackFollow が続ける
        ForceEndAttackMotion(clearComboDeadline: false);

        int loco = animator.HasState(baseLayer, FollowLocomotionStateHash) ? FollowLocomotionStateHash : 0;
        if (loco != 0)
            animator.CrossFadeInFixedTime(loco, followLegsBlendSeconds, baseLayer);
    }

    void TickActiveUpperBodyFollow()
    {
        int followLayer = ResolveAttackFollowLayer();
        if (followLayer <= 0 || animator == null || !animator.isActiveAndEnabled)
        {
            EndUpperBodyFollowNow();
            return;
        }

        if (_followFadeOutSeconds < 0f)
        {
            float fade = -1f;
            AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(followLayer);
            // 始めた直後は Animator がまだ切り替えを反映していない。上半身が空のまま・脚がまだ攻撃のままでも待つ（最大 3 フレーム）
            bool animatorCaughtUp = Time.frameCount - _followBeginFrame > 3
                || (st.shortNameHash != AttackFollowEmptyHash && BaseLayerIsLocomotion());
            if (AttackMotionActiveNow || attackRequested)
                fade = followCancelFadeSeconds;               // 次の攻撃（全身）が始まった
            else if (!animatorCaughtUp)
                fade = -1f;
            else if (!BaseLayerIsLocomotion())
                fade = followCancelFadeSeconds;               // 回避・ジャンプ・スキル・被弾など
            else if (FollowBoostActive())
                fade = followCancelFadeSeconds * 2f;          // ダッシュ（Shift）した
            // ※ "Run" は見ない。このゲームは普通の移動が Run（走り）で、Run を見ると動いた瞬間に畳んでいた（2026-10-11）
            else if (st.shortNameHash == AttackFollowEmptyHash || st.normalizedTime >= 0.999f)
                fade = followEndFadeSeconds;                  // 最後まで見せた
            if (fade >= 0f)
                _followFadeOutSeconds = Mathf.Max(0.0001f, fade);
        }

        if (_followFadeOutSeconds >= 0f)
        {
            float w = animator.GetLayerWeight(followLayer) - Time.deltaTime / _followFadeOutSeconds;
            if (w <= 0f)
            {
                EndUpperBodyFollowNow();
                return;
            }
            animator.SetLayerWeight(followLayer, w);
        }
    }

    bool FollowBoostActive()
    {
        SimplePlayerController p = this.GetComponentOrNull<SimplePlayerController>() ?? GetComponentInParent<SimplePlayerController>();
        return p != null && p.IsLocomotionBoostActive;
    }

    bool BaseLayerIsLocomotion()
    {
        int baseLayer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);
        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(baseLayer);
        bool curLoco = cur.shortNameHash == FollowLocomotionStateHash || cur.shortNameHash == FollowStrafeLocomotionStateHash;
        if (!animator.IsInTransition(baseLayer))
            return curLoco;
        AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(baseLayer);
        bool nextLoco = next.shortNameHash == FollowLocomotionStateHash || next.shortNameHash == FollowStrafeLocomotionStateHash;
        // 攻撃 → 移動へ溶かしている最中は「移動」とみなす
        return nextLoco;
    }

    void EndUpperBodyFollowNow()
    {
        int followLayer = ResolveAttackFollowLayer();
        if (followLayer > 0 && animator != null && animator.isActiveAndEnabled)
        {
            animator.SetLayerWeight(followLayer, 0f);
            if (animator.HasState(followLayer, AttackFollowEmptyHash))
                animator.Play(AttackFollowEmptyHash, followLayer, 0f);
        }
        _followActive = false;
        _followFadeOutSeconds = -1f;
    }

    /// <summary>次の攻撃を出すとき。上半身の続きはすぐ畳む（全身の攻撃が上書きする）。</summary>
    void CancelUpperBodyFollowForNewAttack()
    {
        if (!_followActive)
            return;
        if (_followFadeOutSeconds < 0f)
            _followFadeOutSeconds = Mathf.Max(0.0001f, followCancelFadeSeconds);
    }

    // ---- 鞘: 上半身の付け根（torsoControl）から見た位置を、攻撃のクリップから求めて置く
    void EnsureFollowSayaProxy()
    {
        if (animator == null)
            return;
        Transform root = animator.transform;
        if (_followSaya == null)
        {
            _followSaya = FindDeepChild(root, KatanaSaya.SocketName);
            _followTorso = FindDeepChild(root, "torsoControl");
        }
        if (_followSaya == null || _followTorso == null || !_followSaya.IsChildOf(_followTorso))
        {
            _followSaya = null;
            return;
        }
        if (_followProxyRoot != null)
            return;
        // Animator からの道をそのまま写す（クリップのパスと一致させる）
        var chain = new List<Transform>();
        for (Transform t = _followSaya; t != null && t != root; t = t.parent)
            chain.Add(t);
        chain.Reverse();
        var go = new GameObject("AttackFollowSayaProxy");
        go.hideFlags = HideFlags.HideAndDontSave;
        _followProxyRoot = go.transform;
        Transform parent = _followProxyRoot;
        foreach (Transform src in chain)
        {
            var c = new GameObject(src.name).transform;
            c.hideFlags = HideFlags.HideAndDontSave;
            c.SetParent(parent, false);
            c.localPosition = src.localPosition;
            c.localRotation = src.localRotation;
            c.localScale = src.localScale;
            if (src == _followTorso) _followProxyTorso = c;
            if (src == _followSaya) _followProxySaya = c;
            parent = c;
        }
    }

    // 2026-10-11: 前は攻撃のクリップを小さな写し（torsoControl→…→SayaSocket）に当てていたが、写しには人型の設定が無いので
    // 体の骨が動かず、鞘の置き方がどのコマでも同じだった（＝歩きながらの納刀で鞘が歩きの位置のまま、刃が鞘の外に出ていた）。
    // → 上半身だけ攻撃を始めるときに、本物の体にクリップを 1 回通して当て、上半身の付け根から見た鞘の置き方をコマごとに覚えておく。
    AnimationClip _sayaTableClip;
    Vector3[] _sayaRelPos;
    Quaternion[] _sayaRelRot;

    void EnsureFollowSayaRefs()
    {
        if (animator == null)
            return;
        if (_followSaya == null || _followTorso == null)
        {
            Transform root = animator.transform;
            _followSaya = FindDeepChild(root, KatanaSaya.SocketName);
            _followTorso = FindDeepChild(root, "torsoControl");
        }
        if (_followSaya != null && (_followTorso == null || !_followSaya.IsChildOf(_followTorso)))
            _followSaya = null;
    }

    void BakeFollowSayaTable(int stateHash)
    {
        EnsureFollowSayaRefs();
        if (_followSaya == null || _followTorso == null)
            return;
        int baseLayer = Mathf.Clamp(attackAnimatorLayer, 0, animator.layerCount - 1);
        AnimationClip clip = null;
        animator.GetCurrentAnimatorClipInfo(baseLayer, _followClipInfos);
        if (_followClipInfos.Count > 0)
            clip = _followClipInfos[0].clip;
        if (clip == null)
        {
            animator.GetNextAnimatorClipInfo(baseLayer, _followClipInfos);
            if (_followClipInfos.Count > 0)
                clip = _followClipInfos[0].clip;
        }
        if (clip == null || clip == _sayaTableClip)
            return;
        int n = Mathf.Max(2, Mathf.RoundToInt(clip.length * 30f));
        _sayaRelPos = new Vector3[n + 1];
        _sayaRelRot = new Quaternion[n + 1];
        // ここで姿勢を書き換えても、このフレームの Animator の更新で元に戻る（画面には出ない）。根本の位置だけは念のため戻す
        Transform root = animator.transform;
        Vector3 rootPos = root.position;
        Quaternion rootRot = root.rotation;
        for (int i = 0; i <= n; i++)
        {
            clip.SampleAnimation(animator.gameObject, clip.length * i / n);
            Quaternion inv = Quaternion.Inverse(_followTorso.rotation);
            _sayaRelPos[i] = inv * (_followSaya.position - _followTorso.position);   // 大きさを含めない（m）
            _sayaRelRot[i] = inv * _followSaya.rotation;
        }
        root.SetPositionAndRotation(rootPos, rootRot);
        _sayaTableClip = clip;
    }

    void ApplyUpperBodyFollowSaya()
    {
        if (!_followActive || _followSaya == null || _followTorso == null || _sayaRelPos == null)
            return;
        int followLayer = ResolveAttackFollowLayer();
        if (followLayer <= 0)
            return;
        float w = animator.GetLayerWeight(followLayer);
        if (w <= 0f)
            return;
        animator.GetCurrentAnimatorClipInfo(followLayer, _followClipInfos);
        if (_followClipInfos.Count == 0 || _followClipInfos[0].clip != _sayaTableClip)
            return;
        AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(followLayer);
        int n = _sayaRelPos.Length - 1;
        float f = Mathf.Clamp01(st.normalizedTime) * n;
        int i0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, n);
        int i1 = Mathf.Min(i0 + 1, n);
        float k = f - i0;
        Vector3 rel = Vector3.Lerp(_sayaRelPos[i0], _sayaRelPos[i1], k);
        Quaternion relRot = Quaternion.Slerp(_sayaRelRot[i0], _sayaRelRot[i1], k);
        Vector3 pos = _followTorso.position + _followTorso.rotation * rel;
        Quaternion rot = _followTorso.rotation * relRot;
        if (w < 1f)
        {
            pos = Vector3.Lerp(_followSaya.position, pos, w);
            rot = Quaternion.Slerp(_followSaya.rotation, rot, w);
        }
        _followSaya.SetPositionAndRotation(pos, rot);
    }

    void DestroyFollowSayaProxy()
    {
        if (_followProxyRoot != null)
            Destroy(_followProxyRoot.gameObject);
        _followProxyRoot = _followProxyTorso = _followProxySaya = null;
    }

    static Transform FindDeepChild(Transform root, string n)
    {
        if (root.name == n) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform r = FindDeepChild(root.GetChild(i), n);
            if (r != null) return r;
        }
        return null;
    }
}
