using System;
using UnityEngine;

/// <summary>
/// プレイヤーに付いている属性バフ（雷纏い・焔纏い・蝕纏い・氷纏い）。属性ごとに独立した時間を持つ。設計: 属性鉱石_設計.md §3
///
/// <para>
/// ・違う属性は同時に付く（重複可）<br/>
/// ・同じ属性をもう一度取ったら、その属性の時間を満タンに戻す（強さは重ねない）<br/>
/// ・時間は止まっている間（メニュー・暗転）は減らない
/// </para>
///
/// <para>
/// <b>ここは「プレイヤーに何が付いているか」だけ。</b>武器の攻撃にどう効くかは
/// <see cref="ElementWeaponEnchant"/> が、持っている武器（<see cref="ItemData.elementAffinity"/>）と突き合わせて決める。
/// 見た目は <see cref="PlayerElementVisuals"/>。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerElementBuffController : MonoBehaviour
{
    readonly float[] _remaining = new float[ElementKinds.Count];
    readonly float[] _total = new float[ElementKinds.Count];
    Health _health;

    public event Action<ElementKind> Gained;
    public event Action<ElementKind> Expired;

    public ElementMask ActiveMask
    {
        get
        {
            ElementMask m = ElementMask.None;
            for (int i = 0; i < ElementKinds.Count; i++)
                if (_remaining[i] > 0f) m |= ((ElementKind)i).ToMask();
            return m;
        }
    }

    // ── 魂（2026-11-15 本人「倒したごろつきの属性に合わせて魂を落とし、取ったら属性が体につく。カービィのコピー能力も死ななければずっとつく」）──
    // 魂の属性は死ぬまで付きっぱなし。新しい魂を取ると入れ替わる（持てるのは 1 つ）。鉱石の時間制の属性とは別に重ねて付く。
    /// <summary>魂の属性の「残り時間」として持たせる値（実質無限。HUD の輪は満タンのまま）。</summary>
    public const float SoulSeconds = 99999f;
    bool _hasSoul;
    ElementKind _soul;
    public bool HasSoul => _hasSoul;
    public ElementKind SoulElement => _soul;
    public event Action<ElementKind> SoulChanged;

    /// <summary>魂を取った。前の魂の属性は外れる（同じ属性の鉱石の残り時間も一緒に消える）。</summary>
    public void ApplySoul(ElementKind kind)
    {
        if (_hasSoul && _soul != kind)
        {
            ElementKind old = _soul;
            _hasSoul = false;
            Clear(old);
        }
        _hasSoul = true;
        _soul = kind;
        Apply(kind, SoulSeconds);
        SoulChanged?.Invoke(kind);
    }

    /// <summary>
    /// 体の「主な」属性。魂があれば魂、無ければ残り時間が一番長い属性。何も付いていなければ false。
    /// 奪った突進の属性はこれで決まる（2026-11-15）。
    /// </summary>
    public bool TryGetPrimaryElement(out ElementKind kind)
    {
        if (_hasSoul && _remaining[(int)_soul] > 0f) { kind = _soul; return true; }
        kind = default;
        float best = 0f;
        for (int i = 0; i < ElementKinds.Count; i++)
            if (_remaining[i] > best) { best = _remaining[i]; kind = (ElementKind)i; }
        return best > 0f;
    }

    public bool IsActive(ElementKind kind) => _remaining[(int)kind] > 0f;
    public float Remaining(ElementKind kind) => Mathf.Max(0f, _remaining[(int)kind]);
    public float Total(ElementKind kind) => _total[(int)kind];

    /// <summary>
    /// プレイヤーのを探す（無ければ付ける）。<paramref name="hint"/> は当てた人など。
    /// プレイヤーでなければ（仲間など）タグで探し直す。
    /// </summary>
    public static PlayerElementBuffController ResolveForPlayer(Transform hint = null)
    {
        GameObject host = null;
        if (hint != null)
        {
            Transform root = hint.root;
            if (root.CompareTag("Player") || root.GetComponent<SimplePlayerController>() != null)
                host = root.gameObject;
        }

        if (host == null)
            host = GameObject.FindGameObjectWithTag("Player");
        if (host == null)
            return null;

        var c = host.GetComponent<PlayerElementBuffController>();
        if (c == null)
            c = host.AddComponent<PlayerElementBuffController>();
        return c;
    }

    /// <summary>付いていれば返す（付けない）。攻撃のたびに呼ぶのでこちらは探すだけ。</summary>
    public static PlayerElementBuffController FindOn(Transform anyChild)
    {
        if (anyChild == null)
            return null;
        return anyChild.root.GetComponent<PlayerElementBuffController>();
    }

    void Awake()
    {
        _health = GetComponent<Health>();
        if (GetComponent<PlayerElementVisuals>() == null)
            gameObject.AddComponent<PlayerElementVisuals>();
    }

    public void Apply(ElementKind kind)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        Apply(kind, e.buffSeconds);
    }

    public void Apply(ElementKind kind, float seconds)
    {
        if (seconds <= 0f)
            return;

        int i = (int)kind;
        bool wasActive = _remaining[i] > 0f;
        // 満タンに戻す。短いほうで上書きはしない。
        _remaining[i] = Mathf.Max(_remaining[i], seconds);
        _total[i] = Mathf.Max(seconds, _remaining[i]);
        PushHud(kind);
        if (kind == ElementKind.Fire)
            EnsureFireTypeGuard();

        if (!wasActive)
            Gained?.Invoke(kind);
    }

    /// <summary>
    /// 炎タイプ（2026-11-06）: 炎のバフ中は炎の攻撃が効かない。ガードはプレイヤーの Health と同じ物に付ける必要がある。
    /// </summary>
    void EnsureFireTypeGuard()
    {
        Health h = transform.root.GetComponentInChildren<Health>();
        if (h == null || h.GetComponent<PlayerFireTypeGuard>() != null)
            return;
        h.gameObject.AddComponent<PlayerFireTypeGuard>();
        h.ReresolveDamageGuards();
    }

    public void Clear(ElementKind kind)
    {
        int i = (int)kind;
        if (_hasSoul && _soul == kind)
            _hasSoul = false;
        if (_remaining[i] <= 0f)
            return;
        _remaining[i] = 0f;
        PlayerBuffStatusRegistry.Clear(kind.BuffKey());
        Expired?.Invoke(kind);
    }

    public void ClearAll()
    {
        for (int i = 0; i < ElementKinds.Count; i++)
            Clear((ElementKind)i);
    }

    void Update()
    {
        if (_health != null && _health.IsDead)
        {
            ClearAll();
            return;
        }

        bool paused = Time.timeScale <= 0f
            || WorldSimulationPause.IsPaused
            || SceneTravelCombatSuspend.IsActive;
        float dt = paused ? 0f : Time.unscaledDeltaTime;

        for (int i = 0; i < ElementKinds.Count; i++)
        {
            if (_remaining[i] <= 0f)
                continue;

            _remaining[i] -= dt;
            if (_remaining[i] <= 0f)
            {
                _remaining[i] = 0f;
                PlayerBuffStatusRegistry.Clear(((ElementKind)i).BuffKey());
                Expired?.Invoke((ElementKind)i);
                continue;
            }

            // HUD の表は「期限」を実時間で持っていて、伸ばすことしかできない。
            // 止まっている間も毎フレーム押し直して、止めた分だけ期限を後ろへずらす。
            PushHud((ElementKind)i);
        }
    }

    void PushHud(ElementKind kind)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        PlayerBuffStatusRegistry.Set(kind.BuffKey(), e.hudIcon, e.color, _remaining[(int)kind]);
    }

    void OnDisable()
    {
        _hasSoul = false;
        for (int i = 0; i < ElementKinds.Count; i++)
        {
            _remaining[i] = 0f;
            PlayerBuffStatusRegistry.Clear(((ElementKind)i).BuffKey());
        }
    }
}
