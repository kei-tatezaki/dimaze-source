using System;
using UnityEngine;

/// <summary>
/// バーサーク状態。プレイヤーと敵の<b>両方</b>に付く共通コンポーネント。
///
/// <para>
/// <b>持つもの:</b> 攻撃力の上乗せと、被ダメージの<b>増幅</b>。
/// <b>持たないもの:</b> 怯み無効そのもの。
/// プレイヤーの怯みは <see cref="PlayerKnockbackController"/>、敵の怯みは
/// <c>EnemyCombatVitality.SuppressStunFor</c> と担当が分かれていて、
/// ここへ寄せると両方の事情を知る羽目になる。呼ぶ側が自分の担当へ渡す。
/// </para>
///
/// <para>
/// <b>なぜ被ダメージを増やすのか。</b>
/// 前身の Banjaシールドは「被ダメ 50% カット＋怯まない」だった。
/// 純粋な上振れなので、敵が使えば 8 秒間ただの壁になり、プレイヤーが使えば
/// 押さない理由が無いボタンになる。どちらも判断が消える。
/// 攻めに振り切る代わりに脆くなる、と反転させると、
/// ボス戦は「待つ」から「殴り合う」に変わり、プレイヤー側にも撃つか否かの判断が生まれる。
/// </para>
///
/// <para>
/// 重ねがけは<b>強いほうと、遅いほうの期限</b>を採る。
/// 弱い効果を後から入れて強い効果が消えるのは事故なので、上書きはしない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class BerserkState : MonoBehaviour
{
    /// <summary>被ダメージ倍率の上限。これ以上は事故で即死する。</summary>
    public const float MaxIncomingDamageMultiplier = 3f;

    /// <summary>誰かがバーサークに入った / 抜けた。演出・HUD の同期用。</summary>
    public static event Action<BerserkState> OnBegan;
    public static event Action<BerserkState> OnEnded;

    float _endsAtUnscaled;
    float _incomingDamageMultiplier = 1f;

    /// <summary>今このコンポーネントが足している攻撃力。終了時にこの分だけ引く。</summary>
    float _appliedAttackBonus;

    UnitStats _unitStats;
    EnemyCombatVitality _enemyVitality;
    bool _statsResolved;

    public bool IsActive => Time.unscaledTime < _endsAtUnscaled;

    public float RemainingSeconds =>
        IsActive ? Mathf.Max(0f, _endsAtUnscaled - Time.unscaledTime) : 0f;

    /// <summary>被ダメージ倍率。1 なら等倍、1.3 なら 30% 多く食らう。</summary>
    public float IncomingDamageMultiplier => IsActive ? _incomingDamageMultiplier : 1f;

    /// <summary>今足している攻撃力。UI 表示用。</summary>
    public float AppliedAttackBonus => _appliedAttackBonus;

    /// <summary>付いていれば返す。無ければ付ける。</summary>
    public static BerserkState ResolveOn(GameObject target)
    {
        if (target == null)
            return null;

        return target.GetComponentOrNull<BerserkState>() ?? target.AddComponent<BerserkState>();
    }

    /// <summary>付いていれば返す。無ければ null（生やさずに読むだけのとき用）。</summary>
    public static BerserkState Find(Component component) =>
        component != null ? component.GetComponent<BerserkState>() : null;

    /// <summary>
    /// バーサークに入る（既に入っていれば延長・強化）。
    /// </summary>
    /// <param name="durationSeconds">継続秒（実時間）。</param>
    /// <param name="incomingDamageMultiplier">被ダメージ倍率。1 で等倍、1.3 で 30% 増。</param>
    /// <param name="attackBonus">攻撃力への加算。</param>
    public void Begin(float durationSeconds, float incomingDamageMultiplier, float attackBonus)
    {
        if (durationSeconds <= 0f)
            return;

        bool wasActive = IsActive;

        _endsAtUnscaled = Mathf.Max(_endsAtUnscaled, Time.unscaledTime + durationSeconds);
        _incomingDamageMultiplier = Mathf.Clamp(
            Mathf.Max(wasActive ? _incomingDamageMultiplier : 1f, incomingDamageMultiplier),
            1f,
            MaxIncomingDamageMultiplier);

        // 攻撃力は「今足している分」との差分だけ動かす。
        // 掛け直しのたびに素で足すと、連続発動で青天井になる。
        float desired = Mathf.Max(wasActive ? _appliedAttackBonus : 0f, Mathf.Max(0f, attackBonus));
        SetAttackBonus(desired);

        if (!wasActive)
            OnBegan?.Invoke(this);
    }

    /// <summary>
    /// 即座に打ち切る。詠唱を潰されたときや、効果を剥がすときに使う。
    /// </summary>
    public void ClearImmediate()
    {
        bool wasActive = IsActive;

        _endsAtUnscaled = 0f;
        _incomingDamageMultiplier = 1f;
        SetAttackBonus(0f);

        if (wasActive)
            OnEnded?.Invoke(this);
    }

    void Update()
    {
        // 期限切れの後始末。攻撃力を足したまま放置すると永続強化になる。
        if (!IsActive && _appliedAttackBonus != 0f)
        {
            SetAttackBonus(0f);
            _incomingDamageMultiplier = 1f;
            OnEnded?.Invoke(this);
        }
    }

    void OnDisable()
    {
        // コルーチンではなくここで畳む。
        // 途中で無効化・破棄されても攻撃力が足されたまま残らないようにするため。
        if (_appliedAttackBonus != 0f)
            SetAttackBonus(0f);

        _endsAtUnscaled = 0f;
        _incomingDamageMultiplier = 1f;
    }

    void SetAttackBonus(float desired)
    {
        ResolveStats();

        float delta = desired - _appliedAttackBonus;
        if (Mathf.Approximately(delta, 0f))
            return;

        if (_unitStats != null)
            _unitStats.AddAttackBonus(delta);
        else if (_enemyVitality != null)
            _enemyVitality.AddAttackBonus(delta);
        else
            return;   // 足せる先が無いなら適用済み量も動かさない

        _appliedAttackBonus = desired;
    }

    void ResolveStats()
    {
        if (_statsResolved)
            return;

        _statsResolved = true;
        _unitStats = GetComponent<UnitStats>();
        _enemyVitality = GetComponent<EnemyCombatVitality>();
    }

    /// <summary>
    /// 被ダメージ倍率を読む共通の入口。
    /// <c>UnitStats</c> と <c>EnemyCombatVitality</c> のダメージ計算から呼ばれる。
    /// </summary>
    public static float ResolveIncomingDamageMultiplier(Component owner)
    {
        BerserkState state = Find(owner);
        return state != null ? state.IncomingDamageMultiplier : 1f;
    }
}
