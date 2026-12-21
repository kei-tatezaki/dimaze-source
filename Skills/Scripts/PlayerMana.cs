using System;
using UnityEngine;

/// <summary>
/// プレイヤーの魔力（2026-10-16 ストック制 → 魔力制）。設計: design/魔力とスキル_再設計.md
///
/// ・弾・ビームを吸うと増える。詠唱中の魔法陣を吸うと、技を覚える（魔力は弾と同じ。11/18 に 2 倍をやめた）。
/// ・スキルは「1 回ぶんの魔力」（<see cref="PlayerSkillDefinition.manaPerUse"/>）を払って撃つ。
///   枠の数字（あと何回）は floor(魔力 ÷ 1 回ぶん)。溜め撃ちは段階が上がるたびに 1 回ぶん払う。
/// ・上限を超えても <see cref="OverflowRatio"/> 倍まで溜まる（あふれ）。あふれている間は
///   毎秒 <see cref="LeakPerSecond"/> 漏れて、HP が毎秒（最大HP × <see cref="OverflowMaxHpFractionPerSecond"/> × 超えた割合）削れる。HP は 1 で止まる。
/// ・あふれている分も普通の魔力として撃てる。
/// ・死んだら 0。層を上がっても持ち越す（セーブ RunSkillStateSave.mana）。
/// </summary>
public static class PlayerMana
{
    public const float DefaultCap = 100f;
    public const float OverflowRatio = 1.5f;

    /// <summary>
    /// 溜め込ませない決まり（2026-11-16 本人「2 で、もらえる魔力を多くするのと、上限は最初少なめに」）。
    /// ・上限を最初は <see cref="SmallStartCap"/> にする（成長の魔法陣ボーナスなどで増える）
    /// ・上限を超えた分はあふれとして 1.5 倍まで溜まり、あふれている間は HP が削れる（11/16 10:56 に「消える」から戻した）
    /// ・食べた魔力は <see cref="AbsorbGainMultiplier"/> 倍（PlayerSkillAbsorbSteal.ResolveGain）
    /// false で前の決まり（上限 100・1.5 倍まであふれる・もらえる量そのまま）。
    /// </summary>
    public static bool NoHoardRules = true;
    public const float SmallStartCap = 50f;
    public const float AbsorbGainMultiplier = 2f;
    public const float LeakPerSecond = 4f;
    /// <summary>あふれの HP 減少: 毎秒 最大HP × これ × (超えた量 ÷ 上限)。150/100 なら毎秒 最大HP の 5%。</summary>
    public const float OverflowMaxHpFractionPerSecond = 0.10f;
    /// <summary>この割合から「あふれそう」（リングの先にヒビ・漏れ）。</summary>
    public const float NearOverflowRatio = 0.9f;
    /// <summary>長押しで注ぐ速さ（1 回ぶん ÷ chargeStepSeconds に掛ける）。PlayerSwordQiSkill・PlayerSpinChargeSkill の既定値と同じ。説明文の「毎秒 約 N」に使う。</summary>
    public const float ChargePourSpeedDefault = 1.6f;

    public enum Reason { Absorb, AbsorbCircle, Spend, Leak, Potion, Reset, Restore, Debug, Pour }

    static float s_current;
    static float s_capBonus;

    public static float Current => s_current;
    public static float Cap => (NoHoardRules ? SmallStartCap : DefaultCap) + s_capBonus + s_growthCapBonus + RunBoons.ManaCapBonus()   // ラン中の恵み「満ちる胃」
        + (NoHoardRules ? LevelCapBonus : 0f);   // スペルイーターのレベル（旧ルールでは足さない）

    // スペルイーターのレベルで上限が増える（2026-11-18 本人「容量は、レベルに応じて増えるようにしよう」）
    public const float LevelCapPerLevel = 10f;
    public const float LevelCapMax = 150f;
    /// <summary>テスト用の切り替え。false ならレベルで上限を増やさない。</summary>
    public static bool LevelCapEnabled = true;
    public static float LevelCapBonusFor(int eaterLevel) => Mathf.Min(Mathf.Max(eaterLevel, 0) * LevelCapPerLevel, LevelCapMax);
    // EaterLevel は静的な値を返すだけ（中身はスロットを有効にしたとき SpellEaterTree.Import で入る）ので毎フレーム読んでも軽い
    public static float LevelCapBonus => LevelCapEnabled ? LevelCapBonusFor(SpellEaterTree.EaterLevel) : 0f;

    /// <summary>上限が増えた（古い上限, 新しい上限）。スペルイーターのレベルが上がって上限が増えた時だけ。</summary>
    public static event Action<float, float> CapIncreased;
    static int s_seenLevel = -1;

    static void OnEaterPointGained()
    {
        int now = SpellEaterTree.EaterLevel;
        int prev = (s_seenLevel >= 0 && s_seenLevel < now) ? s_seenLevel : now - 1;   // 1 回で複数レベル上がっても対応
        s_seenLevel = now;
        float delta = LevelCapBonusFor(now) - LevelCapBonusFor(prev);
        if (!NoHoardRules || !LevelCapEnabled || delta <= 0f) return;
        float newCap = Cap;
        try { CapIncreased?.Invoke(newCap - delta, newCap); }
        catch (Exception e) { Debug.LogException(e); }
    }
    // デバッグ付与・復元・スロットの読み込み（Import / ResetToEmpty。PointGained は鳴らない）でレベルが変わっても、
    // ここで黙って追いつくので、次の発火で古いレベルを間違えない（CapIncreased は鳴らさない）
    static void OnEaterChanged() { s_seenLevel = SpellEaterTree.EaterLevel; }

    // スペルイーターの成長の魔法陣ボーナス（属性なしの魔法陣で上限 +5。ランだけ。2026-11-12）
    static float s_growthCapBonus;
    public static void SetGrowthCapBonus(float v) { s_growthCapBonus = Mathf.Max(0f, v); }
    // 2026-11-16 本人「満タンで消えるんじゃなくて、限界突破で貯まって、ダメージ食らいながらあふれる」→ あふれは前と同じに戻す
    public static float MaxStorable => Cap * OverflowRatio;
    public static float Overflow => Mathf.Max(0f, s_current - Cap);
    public static bool IsOverflowing => s_current > Cap + 0.001f;
    public static bool IsNearOverflow => s_current >= Cap * NearOverflowRatio;

    /// <summary>長押しで注いでいる先（手元で育っている魔法の位置）。HUD が「リングから流れ出る」粒の行き先に使う。</summary>
    public static Vector3? PourTarget { get; set; }
    public static float PourTargetTime { get; set; }

    /// <summary>直近に増えた場所（吸った位置）。HUD が光の粒を飛ばす起点に使う。</summary>
    public static Vector3? LastGainWorldPos { get; private set; }

    /// <summary>(変化量, 理由)。漏れでは毎フレーム来る。</summary>
    public static event Action<float, Reason> Changed;

    public static void Add(float amount, Reason reason, Vector3? from = null)
    {
        if (amount <= 0f)
            return;
        float before = s_current;
        s_current = Mathf.Min(MaxStorable, s_current + amount);
        LastGainWorldPos = from;
        Fire(s_current - before, reason);
    }

    /// <summary>1 回ぶん払えるか見て、払う。足りなければ払わずに false。</summary>
    public static bool TrySpend(float amount) => TrySpend(amount, Reason.Spend);

    /// <summary>払う理由つき。長押しで注ぐときは <see cref="Reason.Pour"/>（HUD が「リングから流れ出る」を出す）。</summary>
    public static bool TrySpend(float amount, Reason reason)
    {
        if (amount <= 0f)
            return true;
        if (s_current + 0.001f < amount)
            return false;
        s_current = Mathf.Max(0f, s_current - amount);
        Fire(-amount, reason);
        return true;
    }

    public static bool CanAfford(float amount) => s_current + 0.001f >= amount;

    public static void Set(float value, Reason reason)
    {
        float before = s_current;
        s_current = Mathf.Clamp(value, 0f, MaxStorable);
        Fire(s_current - before, reason);
    }

    public static void ResetToZero() => Set(0f, Reason.Reset);

    internal static void Leak(float amount)
    {
        if (amount <= 0f)
            return;
        float before = s_current;
        s_current = Mathf.Max(Cap, s_current - amount);
        if (s_current < before)
            Fire(s_current - before, Reason.Leak);
    }

    /// <summary>飢えの層: 魔力が自然に抜ける（0 で止まる）。</summary>
    internal static void Decay(float amount)
    {
        if (amount <= 0f || s_current <= 0f)
            return;
        float before = s_current;
        s_current = Mathf.Max(0f, s_current - amount);
        if (s_current < before)
            Fire(s_current - before, Reason.Leak);
    }

    static void Fire(float delta, Reason reason)
    {
        try { Changed?.Invoke(delta, reason); }
        catch (Exception e) { Debug.LogException(e); }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_current = 0f;
        s_capBonus = 0f;
        s_growthCapBonus = 0f;
        LastGainWorldPos = null;
        Changed = null;
        CapIncreased = null;
        s_seenLevel = -1;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        SpellEaterTree.PointGained -= OnEaterPointGained;
        SpellEaterTree.PointGained += OnEaterPointGained;
        SpellEaterTree.Changed -= OnEaterChanged;
        SpellEaterTree.Changed += OnEaterChanged;
        s_seenLevel = SpellEaterTree.EaterLevel;
        if (UnityEngine.Object.FindFirstObjectByType<PlayerManaDriver>() != null)
            return;
        var go = new GameObject("[PlayerMana]");
        UnityEngine.Object.DontDestroyOnLoad(go);
        // DontSave を付けると、エディタで再生を止めても消えずに残り続ける。付けない。
        go.AddComponent<PlayerManaDriver>();
    }
}

/// <summary>あふれの漏れと HP 減少を進める。<see cref="PlayerMana"/> が自分で作る。</summary>
public class PlayerManaDriver : MonoBehaviour
{
    Health _player;
    float _nextLookup;
    float _hpDebt;

    void Update()
    {
        // 飢えの層: 魔力が毎秒抜ける
        if (DungeonGen.FloorTraits.ManaDecayPerSecond > 0f && Time.deltaTime > 0f && !PlayerInputModeState.IsCinematicBlockActive)
            PlayerMana.Decay(DungeonGen.FloorTraits.ManaDecayPerSecond * Time.deltaTime);

        if (!PlayerMana.IsOverflowing)
        {
            _hpDebt = 0f;
            return;
        }
        float dt = Time.deltaTime;
        if (dt <= 0f || PlayerInputModeState.IsCinematicBlockActive)
            return;

        // HP は今の超過量で削る（漏れる前の値で）。
        Health hp = ResolvePlayer();
        if (hp != null && !hp.IsDead && hp.CurrentHealth > 1f)
        {
            _hpDebt += hp.maxHealth * PlayerMana.OverflowMaxHpFractionPerSecond * (PlayerMana.Overflow / PlayerMana.Cap) * dt;
            if (_hpDebt >= 0.25f)
            {
                float next = Mathf.Max(1f, hp.CurrentHealth - _hpDebt);
                _hpDebt = 0f;
                hp.SetVitality(next, hp.maxHealth);
            }
        }

        PlayerMana.Leak(PlayerMana.LeakPerSecond * dt);
    }

    Health ResolvePlayer()
    {
        if (_player != null && _player.isActiveAndEnabled)
            return _player;
        if (Time.unscaledTime < _nextLookup)
            return null;
        _nextLookup = Time.unscaledTime + 0.5f;
        GameObject go = GameObject.FindGameObjectWithTag("Player");
        _player = go != null ? go.GetComponent<Health>() : null;
        return _player;
    }
}
