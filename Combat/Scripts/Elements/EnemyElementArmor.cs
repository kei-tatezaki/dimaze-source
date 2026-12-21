using UnityEngine;

/// <summary>鎧の属性。2026-10-28 水を氷に（値 1 はそのまま）。炎⇔氷が互いの弱点、風は炎が弱点。</summary>
public enum ArmorElement
{
    Fire = 0,
    Ice = 1,
    Wind = 2,
}

/// <summary>当たった属性と鎧の関係。</summary>
public enum ArmorHitRelation
{
    None,       // 無属性（剣など）
    Weakness,   // 弱点
    Other,      // 弱点でも同じでもない属性
    Same,       // 同じ属性
}

/// <summary>
/// 属性の鎧（2026-10-21 本人「属性を本格的に。ゴロツキに属性をつける」）。
///
/// <para>
/// ・鎧がある間、剣では止まらない（<see cref="EnemySwordPoise"/>）。ダメージは普通に入る<br/>
/// ・弱点の属性 → ダメージ 2 倍、1 発で割れる<br/>
/// ・弱点ではない別の属性 → 普通のダメージ、2 発で割れる（正しい属性を持っていなくても詰まない）<br/>
/// ・同じ属性 → ほとんど効かず、怯みもしない<br/>
/// ・割れたらよろけて、しばらく鎧が無い（剣で怯む・斬り放題）。そのあと鎧が戻る
/// </para>
/// 相性: 炎と氷は互いを壊し合う（氷は炎を鎮め、炎は氷を溶かす）／風は炎に煽られて燃え広がる（2026-10-28）。
/// </summary>
[DisallowMultipleComponent]
public class EnemyElementArmor : MonoBehaviour, IDamageAmountModifier, IEnemySwordPoiseSource, IGuaranteedCriticalSource
{
    [SerializeField] ArmorElement element = ArmorElement.Fire;
    [Tooltip("鎧の固さ。弱点は 2、別の属性は 1 削る。")]
    [SerializeField, Min(1)] int armorPoints = 2;
    [Tooltip("（2026-11-18 から使わない）弱点の 2 倍は会心に一本化した。プレハブに値が残っているので項目だけ残す。")]
    [SerializeField, Min(1f)] float weaknessDamageMultiplier = 2f;
    [SerializeField, Range(0f, 1f)] float sameElementDamageMultiplier = 0.2f;
    [Tooltip("割れた瞬間のよろけ（秒）。")]
    [SerializeField, Min(0.1f)] float breakStunSeconds = 2.4f;
    [Tooltip("割れてから鎧が戻るまで（秒）。")]
    [SerializeField, Min(1f)] float brokenSeconds = 8f;
    [SerializeField] AudioClip breakClip;
    [SerializeField, Range(0f, 1f)] float breakVolume = 0.9f;
    [SerializeField] AudioClip chipClip;
    [SerializeField, Range(0f, 1f)] float chipVolume = 0.6f;
    [SerializeField] AudioClip resistClip;
    [SerializeField, Range(0f, 1f)] float resistVolume = 0.5f;
    [SerializeField] AudioClip reformClip;
    [SerializeField, Range(0f, 1f)] float reformVolume = 0.55f;
    [SerializeField] bool logArmor;

    int _points;
    bool _broken;
    bool _reformBlocked;
    float _brokenUntil;
    EnemyCombatVitality _vitality;
    Health _health;
    EnemyElementArmorVisual _visual;

    public ArmorElement Element => element;
    public bool IsArmored => isActiveAndEnabled && !_broken && (_health == null || !_health.IsDead);
    public bool IsBroken => _broken;
    public int Points => _points;
    /// <summary>もう戻らない（殻が全部剥がれた。<see cref="GorotsukiShellPlates"/>）。</summary>
    public bool ReformBlocked => _reformBlocked;

    /// <summary>鎧が割れた・戻った・削れた・弾いた（見た目とテスト用）。</summary>
    public event System.Action<ArmorHitRelation, bool> Hit;

    bool IEnemySwordPoiseSource.IsSwordPoiseWindow => IsArmored;

    void Awake()
    {
        _vitality = GetComponent<EnemyCombatVitality>();
        _health = GetComponent<Health>();
        _points = armorPoints;
        _visual = GetComponent<EnemyElementArmorVisual>();
        if (_visual == null)
            _visual = gameObject.AddComponent<EnemyElementArmorVisual>();
        if (GetComponent<EnemySwordPoise>() == null)
            gameObject.AddComponent<EnemySwordPoise>();
    }

    void OnEnable()
    {
        if (_health != null)
            _health.ReresolveDamageGuards();
    }

    /// <summary>実行時に属性を付ける（生成時の抽選など）。</summary>
    public void Configure(ArmorElement e)
    {
        element = e;
        _points = armorPoints;
        _broken = false;
        _reformBlocked = false;
        if (_visual != null)
            _visual.SetElement(e);
    }

    void Update()
    {
        if (_broken && !_reformBlocked && Time.time >= _brokenUntil && (_health == null || !_health.IsDead))
            Reform();
    }

    /// <summary>鎧を二度と戻さない。まだ割れていなければ、今の鎧はそのまま（次に割れたら戻らない）。</summary>
    public void BlockReform() => _reformBlocked = true;

    // ------------------------------------------------------------------ 相性

    public static ElementMask MaskOf(ArmorElement e)
    {
        switch (e)
        {
            case ArmorElement.Fire: return ElementMask.Fire;
            case ArmorElement.Ice: return ElementMask.Ice;
            default: return ElementMask.Wind;
        }
    }

    /// <summary>
    /// この鎧の弱点。2026-10-28 本人「炎と氷はお互いを壊し合う関係で」: 炎の鎧は氷、氷の鎧は炎で割れる。風の鎧は炎（燃え広がる）。
    /// </summary>
    public static ArmorElement WeaknessOf(ArmorElement e)
    {
        switch (e)
        {
            case ArmorElement.Fire: return ArmorElement.Ice;
            case ArmorElement.Ice: return ArmorElement.Fire;
            default: return ArmorElement.Fire;
        }
    }

    /// <summary>
    /// 2026-10-28 水の鎧を氷の鎧に。前の「水」（ElementMask.Water。古い技の設定）は氷として扱う。
    /// 水の鉱石（Poison）は体験版から外した（氷の鉱石に置き換え）ので、鎧には属性として効かない。
    /// </summary>
    public static ElementMask Normalize(ElementMask m)
    {
        if ((m & ElementMask.Water) != 0)
            m = (m & ~ElementMask.Water) | ElementMask.Ice;
        return m;
    }

    public static ArmorHitRelation Classify(ArmorElement armor, ElementMask incoming)
    {
        incoming = Normalize(incoming);
        if (incoming == ElementMask.None)
            return ArmorHitRelation.None;
        if ((incoming & MaskOf(WeaknessOf(armor))) != 0)
            return ArmorHitRelation.Weakness;
        // 同じ属性「だけ」なら弾く。ほかの属性も混ざっていれば別の属性として削る
        ElementMask others = incoming & ~MaskOf(armor);
        if (others == ElementMask.None)
            return ArmorHitRelation.Same;
        return ArmorHitRelation.Other;
    }

    // ------------------------------------------------------------------ ダメージ

    /// <summary>弱点の属性で当たった一撃は必ず会心（鎧が割れていてもいなくても）。</summary>
    public bool GuaranteesCritical(in DamageHitContext context) =>
        Classify(element, context.Elements) == ArmorHitRelation.Weakness;

    public float ModifyIncomingDamage(float amount, in DamageHitContext context)
    {
        if (amount <= 0f)
            return amount;

        ArmorHitRelation rel = Classify(element, context.Elements);
        // 2026-11-18 本人「弱点属性で攻撃されるとクリティカル」: 弱点の 2 倍は会心（Health）に一本化。ここでは掛けない（4 倍になるため）
        if (!IsArmored)
            return amount;

        Vector3 at = context.WorldHitPoint ?? transform.position + Vector3.up * 0.7f;
        switch (rel)
        {
            case ArmorHitRelation.Weakness:
                Chip(2, rel, at);
                return amount;
            case ArmorHitRelation.Other:
                Chip(1, rel, at);
                return amount;
            case ArmorHitRelation.Same:
                // 怯みも入れない（この後の反応処理より先に、今フレームだけ反応を止める）
                if (_vitality != null)
                    _vitality.SuppressHitReactionFor(0.1f);
                Play(resistClip, resistVolume, at, Random.Range(0.95f, 1.05f));
                if (_visual != null)
                    _visual.PlayResist(at);
                Hit?.Invoke(rel, false);
                if (logArmor)
                    Debug.Log($"[ElementArmor] {name} {element}: 同じ属性で弾いた ×{sameElementDamageMultiplier}");
                return amount * sameElementDamageMultiplier;
            default:
                return amount;
        }
    }

    float _lastChipAt = -9f;

    void Chip(int points, ArmorHitRelation rel, Vector3 at)
    {
        // 続けて当たる技（ビーム・燃える床）が 1 秒で何十回も削らないように、削るのは 0.2 秒に 1 回まで（2026-11-06）
        if (Time.time - _lastChipAt < 0.2f)
            return;
        _lastChipAt = Time.time;
        if (SpellEaterMinimalRules.ShellNeverBreaks)
        {
            // 最小版（2026-11-13 本人「そもそも割れることを一回なくそう」）: 削れない。当たった音だけ鳴らす（残りの見た目は出さない）
            Play(chipClip, chipVolume, at, Random.Range(0.95f, 1.05f));
            Hit?.Invoke(rel, false);
            return;
        }
        _points -= points;
        if (_points <= 0)
        {
            Break(rel, at);
            return;
        }
        Play(chipClip, chipVolume, at, Random.Range(0.95f, 1.05f));
        if (_visual != null)
            _visual.PlayChip(at, _points / (float)armorPoints);
        Hit?.Invoke(rel, false);
        if (logArmor)
            Debug.Log($"[ElementArmor] {name} {element}: 削れた（{rel}）残り {_points}/{armorPoints}");
    }

    void Break(ArmorHitRelation rel, Vector3 at)
    {
        _broken = true;
        _points = 0;
        _brokenUntil = Time.time + brokenSeconds;

        if (_vitality != null && !_vitality.IsDead)
        {
            // 突進中のスーパーアーマーより、割れたよろけを優先する
            _vitality.EndHitReactionSuppression();
            _vitality.TryBeginForcedTimedStun(breakStunSeconds);
        }

        Play(breakClip, breakVolume, at, Random.Range(0.97f, 1.03f));
        if (_visual != null)
            _visual.PlayBreak(at, rel == ArmorHitRelation.Weakness);
        Hit?.Invoke(rel, true);
        if (logArmor)
            Debug.Log($"[ElementArmor] {name} {element}: 割れた（{rel}）。{brokenSeconds} 秒後に戻る");
    }

    void Reform()
    {
        _broken = false;
        _points = armorPoints;
        Play(reformClip, reformVolume, transform.position + Vector3.up * 0.7f, 1f);
        if (_visual != null)
            _visual.PlayReform();
        if (logArmor)
            Debug.Log($"[ElementArmor] {name} {element}: 鎧が戻った");
    }

    void Play(AudioClip clip, float volume, Vector3 at, float pitch)
    {
        if (clip == null)
            return;
        CombatOneShotAudio.PlayAtPoint(clip, at, volume, pitch * 0.98f, pitch * 1.02f, emitWorldSound: false, spatialBlend: 0.8f);
    }
}
