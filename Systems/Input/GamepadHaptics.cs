using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Haptics;

/// <summary>
/// コントローラー振動。攻撃ヒット時のパルスと、動作確認用の常時振動を扱う。
/// </summary>
[DefaultExecutionOrder(-850)]
[DisallowMultipleComponent]
public sealed class GamepadHaptics : MonoBehaviour
{
    public static GamepadHaptics Instance { get; private set; }

    [Header("攻撃ヒット")]
    [SerializeField, Range(0f, 1f)] float meleeHitLowMotor = 0.45f;
    [SerializeField, Range(0f, 1f)] float meleeHitHighMotor = 0.3f;
    [SerializeField, Min(0.02f)] float meleeHitDurationSeconds = 0.1f;
    [SerializeField, Range(0f, 1f)] float finisherHitLowMotor = 0.7f;
    [SerializeField, Range(0f, 1f)] float finisherHitHighMotor = 0.5f;
    [SerializeField, Min(0.02f)] float finisherHitDurationSeconds = 0.14f;

    [Header("動作確認（通常はオフ）")]
    [SerializeField] bool constantRumbleEnabled;
    [SerializeField, Range(0f, 1f)] float constantLowMotor = 0.35f;
    [SerializeField, Range(0f, 1f)] float constantHighMotor = 0.25f;

    readonly List<IDualMotorRumble> _rumbleDevices = new();
    float _pulseUntilUnscaled;
    float _pulseLowMotor;
    float _pulseHighMotor;
    float _nextRefreshUnscaledTime;
    const float RefreshIntervalSeconds = 0.05f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void BootstrapIfMissing()
    {
        if (!Application.isPlaying || Instance != null)
            return;

        if (FindAnyObjectByType<GamepadHaptics>(FindObjectsInactive.Include) != null)
            return;

        var go = new GameObject(nameof(GamepadHaptics));
        DontDestroyOnLoad(go);
        go.AddComponent<GamepadHaptics>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void OnEnable()
    {
        RefreshRumbleDeviceList();
        InputSystem.onAfterUpdate += OnAfterInputUpdate;
        InputSystem.onDeviceChange += OnDeviceChange;
        _nextRefreshUnscaledTime = 0f;
    }

    void OnDisable()
    {
        InputSystem.onAfterUpdate -= OnAfterInputUpdate;
        InputSystem.onDeviceChange -= OnDeviceChange;
        StopAllRumble();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        if (change is InputDeviceChange.Added
            or InputDeviceChange.Removed
            or InputDeviceChange.Reconnected
            or InputDeviceChange.Disconnected)
        {
            RefreshRumbleDeviceList();
            _nextRefreshUnscaledTime = 0f;
        }
    }

    void OnAfterInputUpdate()
    {
        if (Time.unscaledTime < _nextRefreshUnscaledTime)
            return;

        _nextRefreshUnscaledTime = Time.unscaledTime + RefreshIntervalSeconds;

        if (constantRumbleEnabled)
        {
            ApplyRumble(constantLowMotor, constantHighMotor);
            return;
        }

        if (Time.unscaledTime <= _pulseUntilUnscaled)
        {
            ApplyRumble(_pulseLowMotor, _pulseHighMotor);
            return;
        }

        StopAllRumble();
    }

    public static void PulseMeleeHit(bool isFinisher = false)
    {
        GamepadHaptics haptics = Instance ?? FindAnyObjectByType<GamepadHaptics>(FindObjectsInactive.Include);
        if (haptics == null)
            return;

        haptics.TriggerMeleeHitPulse(isFinisher);
    }

    /// <summary>
    /// 任意の強さで一度だけ震わせる（技の手応え用）。
    /// 実時間で数えるので、スローやヒットストップの最中でも尺は変わらない。
    /// 重なったときは強いほう・長いほうを残す（弱い後発で打ち消さない）。
    /// </summary>
    public static void Pulse(float lowMotor, float highMotor, float durationSeconds)
    {
        if (durationSeconds <= 0.001f || (lowMotor <= 0f && highMotor <= 0f))
            return;

        GamepadHaptics haptics = Instance ?? FindAnyObjectByType<GamepadHaptics>(FindObjectsInactive.Include);
        if (haptics == null)
            return;

        bool stillRunning = Time.unscaledTime <= haptics._pulseUntilUnscaled;
        haptics._pulseLowMotor = stillRunning ? Mathf.Max(haptics._pulseLowMotor, Mathf.Clamp01(lowMotor)) : Mathf.Clamp01(lowMotor);
        haptics._pulseHighMotor = stillRunning ? Mathf.Max(haptics._pulseHighMotor, Mathf.Clamp01(highMotor)) : Mathf.Clamp01(highMotor);
        haptics._pulseUntilUnscaled = Mathf.Max(haptics._pulseUntilUnscaled, Time.unscaledTime + durationSeconds);
        haptics._nextRefreshUnscaledTime = 0f;
    }

    void TriggerMeleeHitPulse(bool isFinisher)
    {
        _pulseLowMotor = isFinisher ? finisherHitLowMotor : meleeHitLowMotor;
        _pulseHighMotor = isFinisher ? finisherHitHighMotor : meleeHitHighMotor;
        float duration = isFinisher ? finisherHitDurationSeconds : meleeHitDurationSeconds;
        _pulseUntilUnscaled = Mathf.Max(_pulseUntilUnscaled, Time.unscaledTime + duration);
        _nextRefreshUnscaledTime = 0f;
    }

    void RefreshRumbleDeviceList()
    {
        _rumbleDevices.Clear();

        foreach (InputDevice device in InputSystem.devices)
        {
            if (device == null || !device.added)
                continue;

            if (device is IDualMotorRumble rumble)
                _rumbleDevices.Add(rumble);
        }
    }

    void ApplyRumble(float lowFrequency, float highFrequency)
    {
        // 設定「コントローラーの振動」（2026-11-14）
        float k = ExtraSettings.VibrationScale;
        lowFrequency *= k; highFrequency *= k;
        if (_rumbleDevices.Count == 0)
            RefreshRumbleDeviceList();

        for (int i = _rumbleDevices.Count - 1; i >= 0; i--)
        {
            IDualMotorRumble rumble = _rumbleDevices[i];
            if (rumble is not InputDevice device || !device.added)
            {
                _rumbleDevices.RemoveAt(i);
                continue;
            }

            rumble.SetMotorSpeeds(lowFrequency, highFrequency);
        }
    }

    void StopAllRumble()
    {
        for (int i = _rumbleDevices.Count - 1; i >= 0; i--)
        {
            IDualMotorRumble rumble = _rumbleDevices[i];
            if (rumble is not InputDevice device || !device.added)
            {
                _rumbleDevices.RemoveAt(i);
                continue;
            }

            rumble.SetMotorSpeeds(0f, 0f);
        }
    }
}
