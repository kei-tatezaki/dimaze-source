using UnityEngine;

/// <summary>
/// 発動中だけカメラを回り込ませる。
///
/// <b>なぜ要るのか。</b>
/// 三人称の追従カメラは、プレイヤーの真後ろから前を向いている。
/// そこへ<b>前方へ伸びる技</b>を出すと、構図として最悪の組み合わせになる ――
///   ・技は短縮法で潰れて、正面から見た同心円の弧にしか見えない
///   ・一番大事な「手から生えている」根元が、自分の胴体で完全に隠れる
///   ・技が体の向こう側にあるので、自分が出している物ではなく背景の飾りとして読まれる
/// メッシュやシェーダーをどれだけ作り込んでも、<b>そもそも見えていない</b>ので届かない。
///
/// 短いあいだだけ斜め横へ回り込むと、作った形が初めて画面に出る。
/// アクションゲームが必殺技で必ずカメラを振るのは、演出のためというより
/// この構図の問題を避けるため。
///
/// <b>実装の置き場所。</b>
/// このプロジェクトは通常時 Cinemachine を切って
/// <c>ThirdPersonFollowCamera</c>（実行順 75・LateUpdate）が直接カメラを動かしている。
/// なので <see cref="GameplayCameraShake"/> と同じく実行順 300 で
/// 「追従カメラが書き込んだ後」に姿勢を上書きする。
/// 次のフレームで追従カメラが再計算するので、ずれは蓄積しない。
///
/// 時間は全て unscaled。ヒットストップや吸収のスロー中も
/// カメラだけは動き続ける ―― 止まった世界をカメラが回り込む画になる。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(300)]
public sealed class DrainHoleCastFraming : MonoBehaviour
{
    [Tooltip("肩越しに横へずらす最大量（m）。安全弁。")]
    [SerializeField, Range(0f, 3f)] float maxShoulder = 1.6f;

    [Tooltip("前後に動かす最大量（m）。安全弁。正負どちらにも同じ幅で効く。")]
    [SerializeField, Range(0f, 4f)] float maxPushIn = 2.2f;

    [Tooltip("回り込みの最大角（度）。<b>既定では使わない。</b>"
        + "向きが変わるので操作方向と画面方向がずれる ―― 肩ずらしで足りるなら 0 のままにする。")]
    [SerializeField, Range(0f, 80f)] float maxYawDegrees = 60f;

    [Tooltip("画角の最大変化（度）。負で寄る（狭くなる）。")]
    [SerializeField, Range(-30f, 30f)] float maxFovDelta = -8f;

    static DrainHoleCastFraming _instance;
    static float _lastLookupTime;

    Transform _pivot;
    float _shoulder, _pushIn, _yaw, _fovDelta, _lift;
    float _inSeconds, _outSeconds;

    /// <summary>
    /// 構えが続いているか。<b>時間ではなく状態で持つ。</b>
    ///
    /// 尺を決め打ちにしていた頃は、技がまだ出ているのにカメラだけ先に戻っていた。
    /// 技の長さは押しっぱなしや吸い込みで伸びるので、
    /// 「何秒」ではなく「終わったと言われるまで」で持つのが正しい。
    /// </summary>
    bool _holding;

    float _k;          // 今の効き具合（0..1）
    float _releaseK;   // 戻りを始めた時点の効き具合
    float _outElapsed;
    bool _playing;

    Camera _camera;
    float _baseFov;
    bool _hasBaseFov;

    void Awake()
    {
        _instance = this;
        _camera = GetComponent<Camera>();
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    static DrainHoleCastFraming Resolve()
    {
        if (_instance != null)
            return _instance;

        // 毎フレーム探しに行くと重いので間隔を空ける（GameplayCameraShake と同じ作り）。
        if (Time.unscaledTime - _lastLookupTime < 0.5f)
            return null;
        _lastLookupTime = Time.unscaledTime;

        Camera cam = Camera.main;
        if (cam == null)
            return null;

        _instance = cam.GetComponent<DrainHoleCastFraming>();
        if (_instance == null)
            _instance = cam.gameObject.AddComponent<DrainHoleCastFraming>();

        return _instance;
    }

    /// <summary>
    /// 回り込みを始める。既に回り込み中なら上書きして最初からやり直す。
    /// </summary>
    /// <param name="pivot">回る中心。プレイヤーの Transform を渡す（動いても追う）。</param>
    /// <param name="yawDegrees">回り込む角。正で右へ、負で左へ。</param>
    /// <param name="fovDelta">画角の変化。負で寄る。</param>
    /// <param name="lift">カメラを持ち上げる量（m）。<b>向きは変えない</b>ので、
    /// 上げるほど被写体が画面の下へ流れる。0 を既定にしてある。</param>
    public static void Begin(
        Transform pivot,
        float shoulder,
        float pushIn,
        float yawDegrees,
        float fovDelta,
        float lift,
        float inSeconds,
        float outSeconds)
    {
        if (pivot == null)
            return;

        DrainHoleCastFraming f = Resolve();
        if (f == null)
            return;

        f._pivot = pivot;
        f._shoulder = Mathf.Clamp(shoulder, -f.maxShoulder, f.maxShoulder);
        // 負を許す ―― <b>引く</b>ためにも使う。寄るだけだと体が画面から外れて、
        // 「自分が何をしているか」が見えなくなる。
        f._pushIn = Mathf.Clamp(pushIn, -f.maxPushIn, f.maxPushIn);
        f._yaw = Mathf.Clamp(yawDegrees, -f.maxYawDegrees, f.maxYawDegrees);
        f._fovDelta = Mathf.Clamp(fovDelta, -Mathf.Abs(f.maxFovDelta), Mathf.Abs(f.maxFovDelta));
        f._lift = lift;
        f._inSeconds = Mathf.Max(0.01f, inSeconds);
        f._outSeconds = Mathf.Max(0.01f, outSeconds);

        // 既に構えている途中なら、今の効き具合から続ける（0 に戻さない）。
        // 戻さないと、連続で出したときにカメラが一瞬跳ねる。
        if (!f._playing)
            f._k = 0f;

        f._holding = true;
        f._outElapsed = 0f;
        f._playing = true;
    }

    /// <summary>
    /// 構えを解いて元へ戻す。<b>技が完全に終わったときだけ呼ぶ。</b>
    ///
    /// 判定が閉じた時点ではなく、渦が消えきるまで持たせること ――
    /// カメラだけ先に戻ると、技がまだ出ているのに「もう終わった」と伝えてしまう。
    /// </summary>
    public static void End()
    {
        if (_instance == null || !_instance._playing || !_instance._holding)
            return;

        _instance._holding = false;
        _instance._releaseK = _instance._k;
        _instance._outElapsed = 0f;
    }

    // ── 積み上がり防止 ───────────────────────────────
    //
    // <b>ここは一度カメラをどこかへ飛ばしている。</b>
    // 下の適用は <c>position +=</c> という<b>相対加算</b>で、
    // 「追従カメラが毎フレーム位置を絶対値で書き直す」ことに全面的に寄りかかっている。
    //
    // ところが <c>ThirdPersonFollowCamera.LateUpdate</c> は、
    // <c>Time.timeScale</c> が 0（ポーズ・操作ガイド）や、
    // 演出中（<c>SetControlEnabled(false)</c> / <c>enabled = false</c>）、
    // 追従先が一瞬 null のフレームでは<b>位置を書かずに抜ける</b>。
    // その間はこちらの加算だけが毎フレーム効いて、60fps なら 1 秒で数十メートル進む。
    // 画面には「まったく関係ない場所」が映る。
    //
    // <see cref="GameplayCameraShake"/> は同じ罠を踏んで既に直してある。
    // ここはあちらを手本にしたと言いながら、<b>この安全弁だけ写し損ねていた</b>。
    // しかも揺れと違って構えは <see cref="End"/> が来るまで永続で、
    // ずらす量も一桁大きいので、こちらのほうが症状は派手に出る。
    //
    // 「自分が置いていった姿勢のままか」を見て、誰も書き直していないときだけ戻す。
    // 書き直されているなら追従カメラが生きているので、何もしなくてよい。

    Vector3 _basePos;
    Quaternion _baseRot = Quaternion.identity;
    Vector3 _leftPos;
    Quaternion _leftRot = Quaternion.identity;
    bool _hasApplied;

    /// <summary>
    /// 前フレームに足したぶんを取り消す。
    ///
    /// 差分を引くのではなく<b>足す前の姿勢へ戻す</b>。
    /// 回り込み（yaw）はピボット周りの公転なので、ベクトルの引き算では戻らない。
    /// </summary>
    void RevertPreviousOffset()
    {
        if (!_hasApplied)
            return;

        _hasApplied = false;

        bool untouched =
            (transform.position - _leftPos).sqrMagnitude < 1e-8f
            && Quaternion.Angle(transform.rotation, _leftRot) < 0.01f;

        if (untouched)
            transform.SetPositionAndRotation(_basePos, _baseRot);
    }

    void LateUpdate()
    {
        // 構えを解いた後でも一度は通す ―― 追従カメラが止まっている間に
        // 解かれたら、最後に足したぶんが戻らずに残る。
        RevertPreviousOffset();

        if (!_playing)
            return;

        if (_pivot == null)
        {
            Stop();
            return;
        }

        // 最後の砦。戻しが効かない経路が将来また現れても、
        // 人物から離れすぎた時点で構えを捨てる ――
        // カメラが飛んだまま操作不能になるより、構図が戻るほうが遥かにまし。
        const float MaxPivotDistance = 30f;
        if ((transform.position - _pivot.position).sqrMagnitude
            > MaxPivotDistance * MaxPivotDistance)
        {
            Debug.LogWarning(
                $"[{nameof(DrainHoleCastFraming)}] カメラが対象から "
                + $"{Vector3.Distance(transform.position, _pivot.position):F0}m 離れました。"
                + " 追従カメラが位置を書かないフレームが続いた可能性があります。構えを解きます。",
                this);
            Stop();
            return;
        }

        float dt = Time.unscaledDeltaTime;

        if (_holding)
        {
            // 入り。1 まで上がったら、End() が来るまでそのまま留まる。
            _k = Mathf.MoveTowards(_k, 1f, dt / _inSeconds);
        }
        else
        {
            _outElapsed += dt;
            float t = Mathf.Clamp01(_outElapsed / _outSeconds);
            _k = Mathf.SmoothStep(_releaseK, 0f, t);

            if (t >= 1f)
            {
                Stop();
                return;
            }
        }

        float k = Mathf.SmoothStep(0f, 1f, _k);

        // 足す前の姿勢を覚える。次のフレーム頭で、誰も書き直していなければここへ戻す。
        transform.GetPositionAndRotation(out _basePos, out _baseRot);

        // ── 肩越しにずらして寄る（フォートナイトの構え） ──
        //
        // <b>向きを一切変えない。</b>これが肝。
        // 回り込みは確かに技をよく見せるが、画面の向きが変わるので
        // 操作している方向と画面の方向がずれて、動かしづらくなる。
        // 撃つ・狙う系のゲームが「回り込み」ではなく「肩ずらし＋寄り」を使うのは、
        // <b>構図だけ直して操作を壊さない</b>唯一の方法だから。
        //
        // 横へずらすと、体が画面の端へ寄って中央が空く ――
        // 技が体に隠れていた問題は、これだけで解ける。
        Vector3 right = transform.right;
        Vector3 forward = transform.forward;

        // ── 足すぶんも壁と照合する ──
        //
        // 追従カメラの衝突解決は<b>この行より前</b>に終わっている。
        // 素の `position +=` だと、肩ずらしぶんは誰も壁を見ていないので、
        // 壁際で技を出した瞬間にカメラが壁の内側へ入る。
        // 追従カメラ側の球判定を借りて、抜けない範囲まで縮めてから置く。
        Vector3 desired = _basePos
            + right * (_shoulder * k)
            + forward * (_pushIn * k)
            + Vector3.up * (_lift * k);

        transform.position = ThirdPersonFollowCamera.ResolveOffsetSafePosition(_basePos, desired);

        // 回り込みは既定では 0。使うときだけ、位置と向きに<b>同じ</b>回転を掛ける
        // （向きを作り直すと、元のカメラがどこを向いていたかを捨てることになり、
        //  見下ろし気味の構えでは真下を向く）。
        if (Mathf.Abs(_yaw) > 0.01f)
        {
            Vector3 pivot = _pivot.position + Vector3.up * 1.1f;
            Quaternion orbit = Quaternion.AngleAxis(_yaw * k, Vector3.up);

            Vector3 orbited = pivot + orbit * (transform.position - pivot);

            // 公転も同じく壁を見る。回り込みは移動量が一番大きいので、
            // ここを素通しにすると角の向こうへ回り込んだ瞬間に壁の中へ入る。
            transform.position =
                ThirdPersonFollowCamera.ResolveOffsetSafePosition(transform.position, orbited);
            transform.rotation = orbit * transform.rotation;
        }

        if (_camera == null)
            _camera = GetComponent<Camera>();

        if (_camera != null)
        {
            // 基準の画角は<b>回り込みが始まる前</b>の値を覚えておく。
            // 毎フレーム現在値から足すと、戻らずに片側へ流れていく。
            if (!_hasBaseFov)
            {
                _baseFov = _camera.fieldOfView;
                _hasBaseFov = true;
            }

            _camera.fieldOfView = _baseFov + _fovDelta * k;
        }

        // 置いていった姿勢を記録。次のフレーム頭でここと一致していたら
        // 「誰も書き直していない」＝戻す、の判定に使う。
        transform.GetPositionAndRotation(out _leftPos, out _leftRot);
        _hasApplied = true;
    }

    void Stop()
    {
        _playing = false;
        _holding = false;
        _k = 0f;
        _pivot = null;

        if (_camera != null && _hasBaseFov)
            _camera.fieldOfView = _baseFov;

        _hasBaseFov = false;
    }
}
