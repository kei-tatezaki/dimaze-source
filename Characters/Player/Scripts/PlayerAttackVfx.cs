using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 攻撃モーション中だけ再生する VFX を、攻撃の種類とコンボ段ごとに切り替える。
///
/// VFX は実行時に生成せず、あらかじめ手ボーンの子として配置しておいたものを Play / Stop するだけ。
/// 位置・向き・大きさはその子オブジェクトの Transform そのものなので、
/// Scene ビューで掴んで動かせばそれが最終的な見た目になる。
///
/// 振り始め（<see cref="SimpleSwordAttack.GlobalAttackStarted"/>）で再生し、
/// モーションが終わる／次の攻撃へ切り替わったところで停止する。
/// アニメの正規化時間は見ないので、取得に失敗して出たり出なかったりすることがない。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerAttackVfx : MonoBehaviour
{
    public enum AttackKind
    {
        [InspectorName("素手のみ")] Unarmed,
        [InspectorName("武器のみ")] Armed,
        [InspectorName("両方")] Any,
    }

    [Serializable]
    public sealed class Entry
    {
        public string label = "素手 1段目";
        public bool enabled = true;

        [Header("どの攻撃で出すか")]
        public AttackKind attackKind = AttackKind.Unarmed;
        [Tooltip("コンボ段（0=1段目, 1=2段目, 2=3段目）。-1 ですべての段。")]
        public int comboStage;

        [Header("何を出すか")]
        [Tooltip("手ボーンの子に置いてある VFX 本体。位置・向き・大きさはこのオブジェクトの Transform で決める。")]
        public Transform vfxObject;

        [Header("持続")]
        [Tooltip("ON: 振り終わるまで出し続ける。OFF: プレハブ本来の再生（単発なら1回だけ）。")]
        public bool loopWhileAttacking = true;
        [Tooltip("保険。モーション終了を取り逃しても、この秒数で必ず止める。")]
        [Min(0.05f)] public float maxDurationSeconds = 1.2f;

        [NonSerialized] public ParticleSystem[] Systems;
        [NonSerialized] public float StartedAt;
    }

    [Header("参照")]
    [SerializeField] SimpleSwordAttack melee;

    [Header("攻撃ごとの設定")]
    [SerializeField] Entry[] entries;

    [Header("デバッグ")]
    [Tooltip("このエントリを攻撃と無関係に出しっぱなしにする（位置合わせ用）。-1 で無効。")]
    [SerializeField] int previewEntryIndex = -1;

    readonly List<Entry> _active = new();
    int _lastPreviewIndex = -1;

    void Reset()
    {
        melee = this.GetComponentOrNull<SimpleSwordAttack>() ?? GetComponentInChildren<SimpleSwordAttack>(true);
    }

    void Awake()
    {
        if (melee == null)
            melee = this.GetComponentOrNull<SimpleSwordAttack>() ?? GetComponentInChildren<SimpleSwordAttack>(true);

        PrepareAll();
    }

    /// <summary>配置済み VFX を「呼ばれるまで鳴らない」状態に揃える。</summary>
    void PrepareAll()
    {
        if (entries == null)
            return;

        for (int i = 0; i < entries.Length; i++)
        {
            Entry e = entries[i];
            if (e?.vfxObject == null)
                continue;

            if (!e.vfxObject.gameObject.activeSelf)
                e.vfxObject.gameObject.SetActive(true);

            e.Systems = e.vfxObject.GetComponentsInChildren<ParticleSystem>(true);
            for (int s = 0; s < e.Systems.Length; s++)
            {
                ParticleSystem ps = e.Systems[s];
                if (ps == null)
                    continue;

                ParticleSystem.MainModule main = ps.main;
                main.playOnAwake = false;
                // 手に追従させるのでローカル空間で回す。
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.loop = e.loopWhileAttacking;
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }
    }

    void OnEnable() => SimpleSwordAttack.GlobalAttackStarted += HandleAttackStarted;

    void OnDisable()
    {
        SimpleSwordAttack.GlobalAttackStarted -= HandleAttackStarted;
        StopAll();
    }

    // --------------------------------------------------------------- 発火・停止

    void HandleAttackStarted()
    {
        if (melee == null || entries == null)
            return;

        bool unarmed = melee.IsUsingUnarmedPunchAttacks;
        int stage = melee.ActiveComboStageIndex;

        // 段が切り替わったら前の段の VFX は畳む。
        StopAll();

        for (int i = 0; i < entries.Length; i++)
        {
            Entry e = entries[i];
            if (e == null || !e.enabled || e.vfxObject == null)
                continue;
            if (!MatchesKind(e.attackKind, unarmed))
                continue;
            if (e.comboStage >= 0 && e.comboStage != stage)
                continue;

            Play(e);
        }
    }

    static bool MatchesKind(AttackKind kind, bool unarmed) => kind switch
    {
        AttackKind.Unarmed => unarmed,
        AttackKind.Armed => !unarmed,
        _ => true,
    };

    void Play(Entry e)
    {
        if (e.Systems == null || e.Systems.Length == 0)
            e.Systems = e.vfxObject.GetComponentsInChildren<ParticleSystem>(true);

        e.StartedAt = Time.time;
        if (!_active.Contains(e))
            _active.Add(e);

        for (int i = 0; i < e.Systems.Length; i++)
        {
            ParticleSystem ps = e.Systems[i];
            if (ps == null)
                continue;
            ps.Clear(true);
            ps.Play(true);
        }
    }

    void Stop(Entry e)
    {
        if (e?.Systems == null)
            return;

        for (int i = 0; i < e.Systems.Length; i++)
        {
            ParticleSystem ps = e.Systems[i];
            if (ps == null)
                continue;
            // 出ている粒子は寿命まで残す。プツンと消さない。
            ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    void StopAll()
    {
        for (int i = _active.Count - 1; i >= 0; i--)
            Stop(_active[i]);
        _active.Clear();
    }

    void LateUpdate()
    {
        TickPreview();

        if (_active.Count == 0)
            return;

        bool motionActive = melee != null && melee.IsMeleeAttackMotionActive;

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            Entry e = _active[i];
            if (e == null)
            {
                _active.RemoveAt(i);
                continue;
            }

            bool expired = Time.time - e.StartedAt >= e.maxDurationSeconds;
            if (motionActive && !expired)
                continue;

            Stop(e);
            _active.RemoveAt(i);
        }
    }

    /// <summary>位置合わせ用。攻撃と無関係に1エントリだけ鳴らし続ける。</summary>
    void TickPreview()
    {
        if (previewEntryIndex == _lastPreviewIndex)
            return;

        if (IsValidIndex(_lastPreviewIndex))
            Stop(entries[_lastPreviewIndex]);

        _lastPreviewIndex = previewEntryIndex;

        if (!IsValidIndex(previewEntryIndex))
            return;

        Entry e = entries[previewEntryIndex];
        if (e?.vfxObject == null)
            return;

        Play(e);
        _active.Remove(e); // 通常の停止処理の対象から外す
    }

    bool IsValidIndex(int index) =>
        entries != null && index >= 0 && index < entries.Length && entries[index] != null;
}
