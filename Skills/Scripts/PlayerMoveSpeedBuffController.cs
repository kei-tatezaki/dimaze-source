using UnityEngine;

/// <summary>
/// 一時的な移動速度アップ。
///
/// <para>
/// <b>なぜ専用のコントローラが要るのか。</b>
/// 既存の <see cref="PlayerTemporaryStatBuffController"/> は
/// <c>UnitStats.AddMoveSpeedBonus()</c> を足すが、<b>その値はプレイヤーに届かない</b>。
/// </para>
///
/// <list type="number">
///   <item><c>UnitStats.MoveSpeed</c> を毎フレーム読む場所が無い。
///         実際の速度は <c>SimplePlayerController.moveSpeed</c> に焼き込まれている</item>
///   <item>焼き込むのは <c>PlayerAllocatableStats.RebuildUnitStatsBonuses()</c> の末尾だけ</item>
///   <item>しかもその先頭で <c>UnitStats.ResetRuntimeBonuses()</c> が
///         <c>moveSpeedBonus = 0</c> にする</item>
/// </list>
///
/// <para>
/// つまり<b>「再ビルドされるまで反映されず、再ビルドすると消える」</b>。
/// 攻撃力は <c>Attack</c> が都度参照されるので効くが、移動速度だけが死んでいた。
/// </para>
///
/// <para>
/// ここでは UnitStats を経由せず、<b>毎フレーム倍率を掛け直す</b>。
/// 素の速度は毎回 <c>UnitStats.MoveSpeed</c> から読むので、
/// 装備やレベルアップで素の値が変わっても追従するし、
/// <c>RebuildUnitStatsBonuses()</c> に上書きされても次のフレームで戻る。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerMoveSpeedBuffController : MonoBehaviour
{
    SimplePlayerController _controller;
    UnitStats _unitStats;

    float _multiplier = 1f;
    float _expiresAtUnscaled = -1f;
    bool _applying;

    /// <summary>今かかっている倍率。1 なら素の速さ。</summary>
    public float CurrentMultiplier => IsActive ? _multiplier : 1f;

    public bool IsActive => _expiresAtUnscaled > Time.unscaledTime && _multiplier > 1.0001f;

    /// <summary>残り秒。かかっていなければ 0。</summary>
    public float RemainingSeconds => IsActive ? Mathf.Max(0f, _expiresAtUnscaled - Time.unscaledTime) : 0f;

    void Awake() => Resolve();

    void Resolve()
    {
        if (_controller == null)
            _controller = GetComponent<SimplePlayerController>();
        if (_unitStats == null)
            _unitStats = GetComponent<UnitStats>();
    }

    /// <summary>プレイヤーに付いているものを探す。無ければ付ける。</summary>
    public static PlayerMoveSpeedBuffController ResolveForPlayer()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return null;

        var c = player.GetComponent<PlayerMoveSpeedBuffController>();
        if (c == null)
            c = player.AddComponent<PlayerMoveSpeedBuffController>();
        return c;
    }

    /// <summary>
    /// 倍率をかける。既にかかっているときは<b>強いほうと、遅いほうの期限を採る</b>
    /// （<see cref="PlayerTemporaryDamageReductionController"/> と同じ流儀）。
    /// 弱い薬を飲んで強い効果が消えるのは事故なので、上書きはしない。
    /// </summary>
    public void Apply(float multiplier, float durationSeconds)
    {
        Resolve();
        if (_controller == null || multiplier <= 1.0001f || durationSeconds <= 0f)
            return;

        float until = Time.unscaledTime + durationSeconds;
        _multiplier = Mathf.Max(IsActive ? _multiplier : 1f, multiplier);
        _expiresAtUnscaled = Mathf.Max(_expiresAtUnscaled, until);
    }

    public void ClearImmediate()
    {
        _multiplier = 1f;
        _expiresAtUnscaled = -1f;
        RestoreBaseSpeed();

        // 効果が消えたら演出も畳む。速度だけ戻って光と HUD が残ると、
        // 「まだ効いているのに遅い」という一番たちの悪い嘘になる。
        PlayerBuffStatusRegistry.Clear(PlayerBuffAuraController.MoveSpeedKey);
        GetComponent<PlayerBuffAuraController>()?.Hide(PlayerBuffAuraController.MoveSpeedKey);
    }

    void LateUpdate()
    {
        Resolve();
        if (_controller == null || _unitStats == null)
            return;

        if (IsActive)
        {
            // 素の速さは毎回読み直す。装備・レベルの変化に追従させるため。
            _controller.ApplyMoveSpeedFromUnitStats(_unitStats.MoveSpeed * _multiplier);
            _applying = true;
            return;
        }

        if (_applying)
        {
            _applying = false;
            _multiplier = 1f;
            RestoreBaseSpeed();
        }
    }

    void RestoreBaseSpeed()
    {
        Resolve();
        if (_controller != null && _unitStats != null)
            _controller.ApplyMoveSpeedFromUnitStats(_unitStats.MoveSpeed);
    }

    void OnDisable()
    {
        if (_applying)
            ClearImmediate();
    }
}
