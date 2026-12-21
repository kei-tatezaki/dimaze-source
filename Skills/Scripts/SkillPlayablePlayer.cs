using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// Playables API によるスキルアニメーション再生。
/// スキル中だけ Animator 出力を一時的に乗せ、終了後は通常の Animator 制御へ戻す。
/// </summary>
// 背骨のひねり補正を、魔法陣など手の位置を読む処理より先に掛けるため、早めに動く。
[DefaultExecutionOrder(-50)]
[DisallowMultipleComponent]
public class SkillPlayablePlayer : MonoBehaviour
{
    [SerializeField] Animator animator;
    [Tooltip("デフォルトのブレンド秒数。PlayerSkillCastAnimation.blendDuration で上書き可。")]
    [SerializeField, Min(0f)] float defaultBlendDuration = 0.12f;

    PlayableGraph _graph;
    // 層の合成（下: 元の Animator、上: スキルのクリップ）。上の層に上半身のマスクを掛ければ、足は元の移動のまま歩ける。
    AnimationLayerMixerPlayable _mixer;

    [Tooltip("上半身だけでスキルのクリップを流すときのマスク（UpperBody_CastMask）。\n\n"
        + "<see cref=\"UpperBodyOnly\"/> が ON の技は、腕と胴だけスキルの動きになり、足は普段の移動のアニメのまま ―― 撃ちながら歩ける。")]
    [SerializeField] AvatarMask upperBodyMask;

    /// <summary>
    /// 次に流すクリップを上半身だけにするか（撃ち手が Play の直前に決める）。
    /// ON のあいだは移動を止めない ―― 足は普段の移動のアニメで歩き、腕だけ詠唱・構えになる。
    /// </summary>
    public bool UpperBodyOnly { get; set; }

    /// <summary>
    /// 上半身だけで流すときに背骨を戻す向き（全身で流したときの、体の根から見た背骨の向き・クリップの時間 0〜1）。
    /// 撃ち手が Play の直前に渡す。null なら戻さない。
    /// </summary>
    public UpperBodyPoseCurve UpperBodyPose { get; set; }

    /// <summary>撃つ腕を外へ開く角度（度）。撃ち手が Play の直前に渡す。上半身だけのときだけ効く。</summary>
    public float ArmOutwardDegrees { get; set; }

    /// <summary>
    /// 撃つ腕を上へ上げる角度（度・2026-10-14）。長押しでストックを注ぎ込む溜めで、段階が上がるほど高く掲げる。
    /// 目標値として渡す（実際の角度はなめらかに追う）。上半身だけのときだけ効く。
    /// </summary>
    public float ArmRaiseDegrees { get; set; }
    float _armRaiseCurrent;

    /// <summary>
    /// 腕の最終姿勢（上げる・開くを掛けた後）が決まった直後に呼ばれる（LateUpdate の中）。
    /// 手のひらに付けて出す物（溜めの実物・魔法陣）は、ここで置き直すと腕に遅れずに付いてくる。
    /// </summary>
    public event System.Action ArmPoseApplied;

    Transform _castHandBone;
    bool _castHandSearched;

    /// <summary>
    /// 撃つ手の手のひらの位置と、腕の向き（肘 → 手）。上半身だけで流しているときだけ取れる。
    /// 腕を頭上へ掲げていれば、腕の向きは上を向く。
    /// </summary>
    public bool TryGetCastPalm(out Vector3 palm, out Vector3 armDirection)
    {
        palm = default;
        armDirection = default;
        // 全身で流す技（castOnRelease の構え・2026-11-04）でも、手のひらに溜めの実物と魔法陣を付ける。
        if (castArmBone == null || !_skillPlayable.IsValid())
            return false;
        Transform hand = ResolveCastHandBone();
        if (hand == null || hand.parent == null)
            return false;
        Vector3 dir = hand.position - hand.parent.position;
        if (dir.sqrMagnitude < 1e-6f)
            return false;
        armDirection = dir.normalized;
        palm = hand.position + armDirection * 0.08f;
        return true;
    }

    Transform ResolveCastHandBone()
    {
        if (_castHandSearched)
            return _castHandBone;
        _castHandSearched = true;
        if (castArmBone == null)
            return null;
        // 腕の付け根 → 前腕 → 手。名前に hand を含む最初の子孫を手とする（例: hand.L）。
        foreach (Transform child in castArmBone.GetComponentsInChildren<Transform>(true))
        {
            string n = child.name.ToLowerInvariant();
            if (n.StartsWith("hand") || n.Contains("_hand") || n.Contains(".hand"))
            {
                _castHandBone = child;
                break;
            }
        }
        // 見つからなければ、付け根から 2 段下（前腕の子）を手とみなす。
        if (_castHandBone == null && castArmBone.childCount > 0 && castArmBone.GetChild(0).childCount > 0)
            _castHandBone = castArmBone.GetChild(0).GetChild(0);
        return _castHandBone;
    }

    /// <summary>上げた腕を即座に下ろす（次の詠唱へ持ち越さない）。</summary>
    public void ResetArmRaise()
    {
        ArmRaiseDegrees = 0f;
        _armRaiseCurrent = 0f;
    }

    [Tooltip("外へ開く腕の付け根（upper_arm.L）。")]
    [SerializeField] Transform castArmBone;

    [Tooltip("上半身だけで流すとき、下半身の姿勢（走りの前傾など）を背骨にどれだけ残すか。0 で詠唱の姿勢そのまま、1 で補正しない。\n\n"
        + "少しだけ残すと、走る足と上半身がつながって見える。")]
    [SerializeField, Range(0f, 1f)] float lowerBodyPoseFollow = 0.1f;

    [Tooltip("向きを戻す骨（spine）。上半身のマスクに含まれていて、腕と胸の親になっている骨。")]
    [SerializeField] Transform upperBodyTwistBone;

    /// <summary>いまの絵が上半身だけか（null = まだ決めていない）。全身から上半身へは途中で切り替えられるが、戻すときは絵を組み直す。</summary>
    bool? _appliedUpperBody;

    /// <summary>元の Animator の値（歩く速さ・向きなど）。下の層へ毎フレーム写す（スキル中も足が移動に合わせて動くように）。</summary>
    AnimatorControllerParameter[] _parameters;
    AnimatorControllerPlayable _basePlayable;
    AnimationClipPlayable _skillPlayable;

    bool _blendingIn;
    bool _blendingOut;
    float _blendDuration;
    float _blendTimer;
    float _blendOutStartAtUnscaled;
    float _forceEndAtUnscaled;

    float[] _spawnNormalizedTimes;
    bool[] _spawnFired;

    // 構えの溜め。_holdClipTime < 0 なら溜め無し。
    float _clipLength;
    float _playSpeed = 1f;
    float _holdClipTime = -1f;
    float _holdSeconds;
    float _holdSpeed;
    bool _holdActive;
    float _holdEndsAtUnscaled;

    /// <summary>スポーンタイミングに達したときに発火する。引数は spawnNormalizedTimes の index。</summary>
    public event Action<int> OnSpawnPoint;
    public event Action SkillGraphEnded;

    public bool IsPlaying => _graph.IsValid();

    /// <summary>連射の構え（<see cref="PlayStance"/>）を流しているか。</summary>
    public bool IsPlayingStance => _stanceActive && _graph.IsValid();

    bool _stanceActive;
    bool _blendStanceFromCurrent;
    float _blendInFrom;

    /// <summary>詠唱のクリップを元の Animator へ戻している最中か。</summary>
    public bool IsBlendingOut => _blendingOut && _graph.IsValid();

    /// <summary>
    /// 連射の構え。ループのクリップを Stop / 次の Play まで流し続ける。発射点のイベントは出さない。
    /// 構えから次の詠唱へ移るときは、腕が一度下がらないようにブレンドを挟まず差し替える。
    /// </summary>
    public bool PlayStance(AnimationClip clip, float blendDuration)
    {
        SetSpawnTimings(null);
        // 前の詠唱が戻りかけていても、その腕の高さから構えへ入る（一度下ろさない）。
        _blendStanceFromCurrent = true;
        bool ok = Play(clip, blendDuration, true, 1f);
        _blendStanceFromCurrent = false;
        if (!ok)
            return false;
        _stanceActive = true;
        return true;
    }

    /// <summary>いま構えポーズで止めているか。</summary>
    public bool IsHoldingWindup => _holdActive;

    /// <summary>
    /// 構えの溜めを今すぐ終えて、元の速さで放つ（スキルボタンの長押しで即発射）。
    /// 溜めの分を差し引いてブレンドアウトと強制終了を引き直す。
    /// </summary>
    public void ReleaseWindupNow()
    {
        if (!_holdActive || !_skillPlayable.IsValid())
            return;

        float now = ClockNow;
        _skillPlayable.SetSpeed(_playSpeed);
        _holdClipTime = -1f;
        _holdActive = false;
        _holdSeconds = 0f;
        _holdEndsAtUnscaled = now;
        if (!_holdUntilStop && !_blendingOut)
            RescheduleEnd(now, (float)_skillPlayable.GetTime());
    }

    void Awake()
    {
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
    }

    void OnDisable() => DestroyGraph();
    void OnDestroy() => DestroyGraph();

    void BuildGraph()
    {
        if (_graph.IsValid())
            return;

        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        _graph = PlayableGraph.Create($"{name}_SkillGraph");
        _graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);

        var output = AnimationPlayableOutput.Create(_graph, "SkillOutput", animator);
        _mixer = AnimationLayerMixerPlayable.Create(_graph, 2);
        _appliedUpperBody = null;
        _parameters = animator.parameters;
        output.SetSourcePlayable(_mixer);

        _basePlayable = AnimatorControllerPlayable.Create(_graph, animator.runtimeAnimatorController);
        _mixer.ConnectInput(0, _basePlayable, 0, 1f);
        _mixer.SetInputWeight(1, 0f);

        _graph.Play();
    }

    void DestroyGraph()
    {
        SetPlayerLocomotionLock(false);

        if (_skillPlayable.IsValid())
            _skillPlayable.Destroy();

        if (_graph.IsValid())
            _graph.Destroy();

        _blendingIn = false;
        _blendingOut = false;
        _holdUntilStop = false;
        _stanceActive = false;
        _blendOutStartAtUnscaled = 0f;
        _forceEndAtUnscaled = 0f;
        _spawnNormalizedTimes = null;
        _spawnFired = null;
        ClearWindupHold();

        ReleaseAnimatorControl();
        SkillGraphEnded?.Invoke();
    }

    void ReleaseAnimatorControl()
    {
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        // Playable 解除後、Animator 本体の現在ステートをポーズへ再適用する
        for (int layer = 0; layer < animator.layerCount; layer++)
        {
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(layer);
            if (state.shortNameHash == 0)
                continue;

            animator.Play(state.fullPathHash, layer, state.normalizedTime);
        }

        animator.Update(0f);
    }

    public bool Play(PlayerSkillCastAnimation animation, bool holdUntilStop = false)
    {
        if (animation?.clip == null)
            return false;

        SetSpawnTimings(animation.spawnNormalizedTimes);
        float speed = animation.playbackSpeed > 0f ? animation.playbackSpeed : 1f;
        if (!Play(animation.clip, animation.blendDuration, holdUntilStop, speed))
            return false;

        if (animation.HasWindupHold)
        {
            _holdClipTime = animation.clip.length * animation.windupHoldNormalizedTime;
            _holdSeconds = animation.windupHoldSeconds;
            _holdSpeed = Mathf.Max(0f, animation.windupHoldPlaybackSpeed);

            // 止めるぶん、ブレンドアウトと強制終了を後ろへずらす。
            if (!holdUntilStop)
                RescheduleEnd(ClockNow, 0f);
        }

        return true;
    }

    void ClearWindupHold()
    {
        _holdClipTime = -1f;
        _holdActive = false;
        _holdSeconds = 0f;
        _holdEndsAtUnscaled = 0f;
    }

    /// <summary>
    /// clip 上の <paramref name="clipTimeNow"/> から最後までの実時間で、ブレンドアウトと強制終了を引き直す。
    /// 溜めがまだ残っていればその分も含める。
    /// </summary>
    void RescheduleEnd(float now, float clipTimeNow)
    {
        float remainingReal;
        if (_holdClipTime >= 0f && clipTimeNow <= _holdClipTime)
        {
            float drift = _holdSpeed * _holdSeconds;
            remainingReal = (_holdClipTime - clipTimeNow) / _playSpeed
                            + _holdSeconds
                            + Mathf.Max(0f, _clipLength - _holdClipTime - drift) / _playSpeed;
        }
        else
        {
            remainingReal = Mathf.Max(0f, _clipLength - clipTimeNow) / _playSpeed;
        }

        remainingReal = Mathf.Max(0.01f, remainingReal);
        _blendOutStartAtUnscaled = now + Mathf.Max(0f, remainingReal - _blendDuration);
        _forceEndAtUnscaled = now + remainingReal + _blendDuration + 0.25f;
    }

    void SetSpawnTimings(float[] times)
    {
        _spawnNormalizedTimes = times;
        _spawnFired = times != null && times.Length > 0 ? new bool[times.Length] : null;
    }

    bool _holdUntilStop;

    /// <summary>
    /// 連番撮影（Time.captureFramerate）のときだけ差し替える時計（2026-11-19）。
    /// captureFramerate ではゲームの時間は 1 コマずつ進むが、unscaledTime は実時間のままなので、
    /// 撮影が遅いと技の絵だけ先に終わってしまう。null（ふだん）なら unscaledTime。
    /// </summary>
    public static System.Func<float> DebugClock;
    public static System.Func<float> DebugClockDelta;
    static float ClockNow => DebugClock != null ? DebugClock() : Time.unscaledTime;
    static float ClockDelta => DebugClockDelta != null ? DebugClockDelta() : Time.unscaledDeltaTime;

    /// <param name="continueFromCurrent">true: 今流している技の絵の重みのまま差し替える（同じ姿勢から始まるクリップへつなぐとき。元の Animator へ一度戻らない）。</param>
    public bool Play(AnimationClip clip, float blendDuration = -1f, bool holdUntilStop = false, float playbackSpeed = 1f, bool continueFromCurrent = false)
    {
        if (clip == null)
            return false;

        // 上半身だけ → 全身へ戻すときは絵を組み直す（マスクを外す手段が無いため）。逆向きは途中で掛けられる。
        if (_graph.IsValid() && _appliedUpperBody == true && !(UpperBodyOnly && upperBodyMask != null))
            DestroyGraph();

        if (!_graph.IsValid())
            BuildGraph();

        if (!_graph.IsValid())
            return false;

        // 構えを流している最中に次の詠唱を始めたら、元の Animator へ一度戻さずそのまま差し替える。
        bool wasStance = _stanceActive && _skillPlayable.IsValid();
        float previousSkillWeight = _skillPlayable.IsValid() ? _mixer.GetInputWeight(1) : 0f;
        bool fromStance = (wasStance || continueFromCurrent) && !_blendingOut && previousSkillWeight > 0.99f;
        _stanceActive = false;

        _holdUntilStop = holdUntilStop;
        _blendDuration = blendDuration < 0f ? defaultBlendDuration : blendDuration;
        float speed = playbackSpeed > 0f ? playbackSpeed : 1f;
        ClearWindupHold();
        _clipLength = clip.length;
        _playSpeed = speed;
        float clipLength = Mathf.Max(0.01f, clip.length / speed);
        float now = ClockNow;

        if (holdUntilStop)
        {
            _blendOutStartAtUnscaled = float.PositiveInfinity;
            _forceEndAtUnscaled = float.PositiveInfinity;
        }
        else
        {
            _blendOutStartAtUnscaled = now + Mathf.Max(0f, clipLength - _blendDuration);
            _forceEndAtUnscaled = now + clipLength + _blendDuration + 0.25f;
        }

        if (_skillPlayable.IsValid())
        {
            _mixer.DisconnectInput(1);
            _skillPlayable.Destroy();
        }

        ApplyBodyMask();

        _skillPlayable = AnimationClipPlayable.Create(_graph, clip);
        _skillPlayable.SetSpeed(speed);
        _skillPlayable.SetTime(0);
        _skillPlayable.Play();
        _mixer.ConnectInput(1, _skillPlayable, 0, 0f);

        _blendingIn = true;
        _blendingOut = false;
        _blendTimer = 0f;

        // 構えへ入るとき／構えから詠唱へ移るときは、今の腕の重みから続ける（一度 0 に戻さない）。
        _blendInFrom = (_blendStanceFromCurrent || wasStance || continueFromCurrent) ? Mathf.Clamp01(previousSkillWeight) : 0f;
        if (_blendInFrom > 0f)
        {
            _mixer.SetInputWeight(0, 1f);
            _mixer.SetInputWeight(1, _blendInFrom);
        }

        if (fromStance)
        {
            _mixer.SetInputWeight(0, 1f);
            _mixer.SetInputWeight(1, 1f);
            _blendingIn = false;
        }

        if (_spawnFired != null)
            Array.Clear(_spawnFired, 0, _spawnFired.Length);

        // 上半身だけの技は足を止めない（撃ちながら歩ける）。全身の技（回転斬りなど）は、これまでどおり止める。
        SetPlayerLocomotionLock(_appliedUpperBody != true);
        return true;
    }

    void SetPlayerLocomotionLock(bool locked)
    {
        if (!ShouldLockPlayerLocomotion())
            return;

        PlayerSkillLocomotionLock.SetLocked(this, locked);
    }

    static bool ShouldLockPlayerLocomotion(MonoBehaviour behaviour)
    {
        if (behaviour == null)
            return false;

        if (behaviour.CompareTag("Player"))
            return true;

        SimplePlayerController mover = behaviour.GetComponentOrNull<SimplePlayerController>()
            ?? behaviour.GetComponentInParent<SimplePlayerController>();
        return mover != null && mover.enabled;
    }

    bool ShouldLockPlayerLocomotion() => ShouldLockPlayerLocomotion(this);

    public void Stop()
    {
        if (!_graph.IsValid())
            return;

        _holdUntilStop = false;
        _blendingIn = false;
        _blendingOut = true;
        _blendTimer = 0f;
        _blendOutStartAtUnscaled = ClockNow;
        _forceEndAtUnscaled = ClockNow + _blendDuration + 0.1f;
    }

    /// <summary>被弾ノックバック等で即座に Animator 制御へ戻す。</summary>
    public void CancelImmediate()
    {
        if (_graph.IsValid())
            DestroyGraph();
    }

    /// <summary>
    /// 上半身だけのとき、背骨を全身で流したときの向き（体の根から見た向き）へ戻す。
    /// 上半身だけでは、背骨が下半身の姿勢を受け継いで、胴のひねりが抜けて体が開き、走りの前傾で前へ倒れる。
    /// 量は上の層の重みに合わせる（混ぜ始め・終わりで跳ねないように）。
    /// </summary>
    /// <summary>
    /// 撃つ腕を、体の上方向まわりに外（左）へ開く。背骨を戻した後に掛ける（腕は背骨の子なので、順番が逆だと背骨の補正で上書きされる）。
    /// </summary>
    void ApplyArmOutward()
    {
        _armRaiseCurrent = Mathf.Lerp(_armRaiseCurrent, ArmRaiseDegrees, 1f - Mathf.Exp(-10f * ClockDelta));
        ApplyArmRaise();

        if (_appliedUpperBody != true || castArmBone == null || animator == null || Mathf.Abs(ArmOutwardDegrees) < 0.01f)
            return;
        if (!_skillPlayable.IsValid())
            return;

        float weight = Mathf.Clamp01(_mixer.GetInputWeight(1));
        if (weight < 0.001f)
            return;

        castArmBone.rotation = Quaternion.AngleAxis(-ArmOutwardDegrees * weight, animator.transform.up) * castArmBone.rotation;
    }

    /// <summary>
    /// 撃つ腕を、腕の向きと体の上方向を含む面の中で上へ回す（前へ伸ばした腕なら、そのまま頭上へ掲げる）。
    /// 外へ開く前に掛ける（開いた後だと、回す軸が斜めになって腕がねじれる）。
    /// </summary>
    void ApplyArmRaise()
    {
        // 全身の構えでも掲げる（掲げる角度を渡すのは撃ち手。全身の技は既定 0・2026-11-04）。
        if (castArmBone == null || animator == null || _armRaiseCurrent < 0.05f)
            return;
        if (!_skillPlayable.IsValid() || castArmBone.childCount == 0)
            return;

        float weight = Mathf.Clamp01(_mixer.GetInputWeight(1));
        if (weight < 0.001f)
            return;

        Vector3 up = animator.transform.up;
        Vector3 arm = castArmBone.GetChild(0).position - castArmBone.position;
        Vector3 axis = Vector3.Cross(arm, up);
        if (axis.sqrMagnitude < 1e-6f)
            return;

        // 真上を越えて後ろへ回さない。
        float toUp = Vector3.Angle(arm, up);
        float angle = Mathf.Min(_armRaiseCurrent * weight, Mathf.Max(0f, toUp - 8f));
        castArmBone.rotation = Quaternion.AngleAxis(angle, axis.normalized) * castArmBone.rotation;
    }

    void ApplyUpperBodyTwist()
    {
        if (_appliedUpperBody != true || UpperBodyPose == null || !UpperBodyPose.IsValid)
            return;
        if (upperBodyTwistBone == null || animator == null || !_skillPlayable.IsValid())
            return;

        float weight = Mathf.Clamp01(_mixer.GetInputWeight(1));
        if (weight < 0.001f)
            return;

        float length = Mathf.Max(0.0001f, _clipLength);
        float t01 = Mathf.Repeat((float)_skillPlayable.GetTime(), length) / length;

        Quaternion current = upperBodyTwistBone.rotation;
        Quaternion target = animator.transform.rotation * UpperBodyPose.Evaluate(t01);
        // 下半身の姿勢を少しだけ残す（完全に戻すと、走る足と上半身が別々に見える）。
        Quaternion restored = Quaternion.Slerp(target, current, lowerBodyPoseFollow);
        upperBodyTwistBone.rotation = Quaternion.Slerp(current, restored, weight);
    }

    /// <summary>
    /// 上の層（スキルのクリップ）に、上半身のマスクを掛けるか決める。
    /// 層の合成では、下の層（元の Animator）は常に重み 1 で、上の層の重みだけで混ぜる。
    /// マスクが無ければ上の層は全身を上書きする（これまでの全身の詠唱と同じ見た目）。
    /// </summary>
    void ApplyBodyMask()
    {
        bool upper = UpperBodyOnly && upperBodyMask != null;
        if (_appliedUpperBody == upper)
            return;

        if (upper)
            _mixer.SetLayerMaskFromAvatarMask(1, upperBodyMask);
        _appliedUpperBody = upper;
    }

    /// <summary>
    /// 元の Animator の値（Speed・MoveX・MoveZ・Grounded など）を、下の層の写しへ毎フレーム写す。
    /// スキル中は Animator の代わりにこの絵が流れていて、移動の処理が Animator へ入れる値は写しへ届かない ――
    /// 写さないと、歩いているのに足が止まったまま滑る。トリガーは写さない（消費の時機がずれて二重に発火するため）。
    /// </summary>
    void Update()
    {
        // 連番撮影のときだけ: 技の絵を 1 コマ = 1/60 秒で進める（ふだんは実時間。撮影は 1 コマに実時間が長くかかるので、そのままだと絵だけ速く終わる）。
        // ゲーム時間で流し、時間の倍率（止め・スロー）を速さで打ち消す。
        if (_graph.IsValid())
        {
            bool capture = DebugClock != null;
            DirectorUpdateMode want = capture ? DirectorUpdateMode.GameTime : DirectorUpdateMode.UnscaledGameTime;
            if (_graph.GetTimeUpdateMode() != want)
            {
                _graph.SetTimeUpdateMode(want);
                if (!capture && _skillPlayable.IsValid()) _skillPlayable.SetSpeed(_playSpeed);
            }
            if (capture && _skillPlayable.IsValid() && !_holdActive)
                _skillPlayable.SetSpeed(_playSpeed / Mathf.Max(0.001f, Time.timeScale));
        }

        if (!_graph.IsValid() || !_basePlayable.IsValid() || _parameters == null || animator == null)
            return;

        for (int i = 0; i < _parameters.Length; i++)
        {
            AnimatorControllerParameter p = _parameters[i];
            switch (p.type)
            {
                case AnimatorControllerParameterType.Float:
                    _basePlayable.SetFloat(p.nameHash, animator.GetFloat(p.nameHash));
                    break;
                case AnimatorControllerParameterType.Bool:
                    _basePlayable.SetBool(p.nameHash, animator.GetBool(p.nameHash));
                    break;
                case AnimatorControllerParameterType.Int:
                    _basePlayable.SetInteger(p.nameHash, animator.GetInteger(p.nameHash));
                    break;
            }
        }
    }

    void LateUpdate()
    {
        if (!_graph.IsValid())
            return;

        // 今フレームの絵（上半身だけ）に、抜けた胴のひねりを足し戻す。重みを掛けて、混ぜ始め・終わりで跳ねないように。
        ApplyUpperBodyTwist();
        // 撃つ腕を外へ開く（右肩越しのカメラから手が見えるように）。
        ApplyArmOutward();
        // 腕の最終姿勢が決まった。手のひらに付ける物はここで置き直す。
        ArmPoseApplied?.Invoke();

        float dt = ClockDelta;
        float now = ClockNow;

        TickWindupHold(now, dt);

        if (_blendingIn)
        {
            _blendTimer += dt;
            float t = _blendDuration > 1e-5f ? Mathf.Clamp01(_blendTimer / _blendDuration) : 1f;
            float w = Mathf.Lerp(_blendInFrom, 1f, t);
            _mixer.SetInputWeight(0, 1f);
            _mixer.SetInputWeight(1, w);
            if (t >= 1f)
            {
                _blendingIn = false;
                _blendTimer = 0f;
            }
        }

        if (!_blendingIn && !_blendingOut && !_holdUntilStop && now >= _blendOutStartAtUnscaled)
        {
            _blendingOut = true;
            _blendTimer = 0f;
        }

        if (_blendingOut)
        {
            _blendTimer += dt;
            float t = _blendDuration > 1e-5f ? Mathf.Clamp01(_blendTimer / _blendDuration) : 1f;
            _mixer.SetInputWeight(0, 1f);
            _mixer.SetInputWeight(1, 1f - t);
            if (t >= 1f)
                DestroyGraph();
        }

        if (!_holdUntilStop && now >= _forceEndAtUnscaled)
            DestroyGraph();

        TickSpawnEvents();
    }

    /// <summary>
    /// 構えポーズに届いたら再生をほぼ止め、windupHoldSeconds 経ったら元の速さで放つ。
    ///
    /// 次のフレームで構えを通り過ぎるなら、このフレームで構えの時刻に合わせて止める ――
    /// 通り過ぎてから巻き戻すと、一瞬だけ振り出したポーズが見える。
    /// </summary>
    void TickWindupHold(float now, float dt)
    {
        if (_holdClipTime < 0f || !_skillPlayable.IsValid())
            return;

        if (!_holdActive)
        {
            double t = _skillPlayable.GetTime();
            if (t + dt * _playSpeed < _holdClipTime)
                return;

            _holdActive = true;
            _holdEndsAtUnscaled = now + _holdSeconds;
            _skillPlayable.SetTime(_holdClipTime);
            _skillPlayable.SetSpeed(_holdSpeed);
            if (!_holdUntilStop && !_blendingOut)
                RescheduleEnd(now, _holdClipTime);
            return;
        }

        if (now < _holdEndsAtUnscaled)
            return;

        _skillPlayable.SetSpeed(_playSpeed);
        _holdClipTime = -1f;
        _holdActive = false;
    }

    void TickSpawnEvents()
    {
        if (_spawnNormalizedTimes == null || _spawnFired == null || !_skillPlayable.IsValid())
            return;

        double duration = _skillPlayable.GetDuration();
        if (duration < 1e-5f)
            return;

        float normalized = (float)(_skillPlayable.GetTime() / duration);

        for (int i = 0; i < _spawnNormalizedTimes.Length; i++)
        {
            if (_spawnFired[i] || normalized < _spawnNormalizedTimes[i])
                continue;

            _spawnFired[i] = true;
            OnSpawnPoint?.Invoke(i);
        }
    }
}
