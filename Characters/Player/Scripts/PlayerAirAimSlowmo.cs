using UnityEngine;

/// <summary>
/// 空中で杭を構えている間、時間を少し遅くする（2026-11-10 本人「空中で飛んでる時に投げる時はスローになるとか」）。
/// 狙う → 投げる → すぐ R で追いかけて飛ぶ、を空中で続けやすくする。
/// ・空中・杭を構えている・引っ張られていない間だけ。1 回の空中で <see cref="MagicStakeSettings.airAimSlowMaxSeconds"/> 秒まで（着地で戻る）
/// ・ヒットストップや吸収のスローなど、ほかが時間を変えている間は触らない（自分が下げた分だけ戻す）
/// 数値: MagicStakeSettings.airAimTimeScale / airAimSlowMaxSeconds
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerAirAimSlowmo : MonoBehaviour
{
    SimplePlayerController _move;
    bool _slowing;
    float _applied = 1f;     // 自分が今かけている倍率
    float _usedThisAir;      // この空中で使ったスローの実時間
    bool _wasAirborne;

    void Awake() => _move = GetComponent<SimplePlayerController>();

    void OnDisable() => Release();

    void Update()
    {
        if (_move == null) return;
        var set = MagicStakeSettings.Get();
        if (set == null || set.airAimTimeScale >= 0.999f) { Release(); return; }

        bool air = _move.IsAirborne;
        if (!air && _wasAirborne) _usedThisAir = 0f;
        _wasAirborne = air;

        bool want = air
            && PlayerHeldStakeVisual.IsHeld
            && !MagicStakeGrapple.IsPulling
            && !PlayerLedgeMantle.IsMantling
            && PlayerInputModeState.IsGameplay
            && _usedThisAir < set.airAimSlowMaxSeconds;

        if (want)
        {
            _usedThisAir += Time.unscaledDeltaTime;
            float ts = Time.timeScale;
            // ほかが時間を変えている（ポーズ・ヒットストップ・吸収スロー）なら譲る
            if (!_slowing)
            {
                if (ts < 0.95f) return;
                _slowing = true;
            }
            else if (Mathf.Abs(ts - _applied) > 0.02f)
            {
                // 誰かが上書きした → 手を引く
                _slowing = false;
                _applied = 1f;
                return;
            }
            float target = set.airAimTimeScale;
            _applied = Mathf.MoveTowards(_slowing && _applied < 0.999f ? _applied : ts, target, Time.unscaledDeltaTime * 6f);
            Time.timeScale = _applied;
        }
        else
            Release();
    }

    void Release()
    {
        if (!_slowing) return;
        _slowing = false;
        // 自分がかけた値のままなら等速へ戻す（ゲーム速度への引き上げは TimeScaleGuard がやる）
        if (Mathf.Abs(Time.timeScale - _applied) < 0.02f)
            Time.timeScale = 1f;
        _applied = 1f;
    }
}
