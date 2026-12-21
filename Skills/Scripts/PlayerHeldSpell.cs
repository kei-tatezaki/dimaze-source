using UnityEngine;

/// <summary>
/// 吸った魔法を手元に「含む」（2026-10-21）。カービィ式: 吸う → もう一度同じボタンで撃ち返す。
///
/// 本人と決めたこと:
/// ・吸い込みに成功すると、吸った魔法が手元に灯る（その魔法の小さな実物。無ければ色の光）
/// ・もう一度ドレインホールのボタン（R）を押すと、照準の先へそのまま撃ち返す。魔力は使わない
///   （魔力を払って撃つ覚えた技は、今まで通り V）
/// ・含んでいる間は R で渦が開かない（撃って口を空けてから吸い直す）
/// ・長押しで渦を開けている間は吸い続ける（含むのは最後に吸ったもの）。離した後の R 1 回で撃つ
/// ・<see cref="holdSeconds"/> たつと、魔力に変わって消える（持ちっぱなしで渦が使えなくなるのを防ぐ）
///
/// 撃ち返しの実体は、魔法なら PlayerSwordQiSkill.TryCastHeldReturn、突風突進なら PlayerSpinChargeSkill.TryBeginFreeDash。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerHeldSpell : MonoBehaviour
{
    [Tooltip("OFF で前のまま（吸っても含まない・R はいつも渦を開く）。")]
    // 2026-10-21 21:17 本人「含まなくていいかな。やっぱすぐに発動はいらないかな」→ 既定 OFF（仕組みは残す）
    public static bool Enabled = false;

    [Tooltip("含んでいられる秒数。過ぎると魔力に変わって消える。")]
    public float holdSeconds = 5f;
    [Tooltip("消えるときに入る魔力（その魔法 1 回ぶんに対する割合）。")]
    public float manaOnExpireRatio = 0.5f;
    [Tooltip("消える何秒前から点滅させるか。")]
    public float blinkBeforeSeconds = 1.5f;
    [Tooltip("手元の実物の大きさ（溜めの実物に対する倍率）。大きいと主人公が隠れる。")]
    public float visualSize = 0.22f;
    [Tooltip("手元の光の強さ。")]
    public float lightIntensity = 1.1f;

    PlayerSkillDefinition _held;
    float _heldUntil;
    PlayerSkillChargeVisual _visual;
    Light _light;
    Transform _hand;
    Color _color = new Color(1f, 0.7f, 0.35f);

    public static PlayerSkillDefinition HeldSkill(Transform player)
    {
        PlayerHeldSpell h = player != null ? player.GetComponentInParent<PlayerHeldSpell>() ?? player.GetComponentInChildren<PlayerHeldSpell>() : null;
        return h != null ? h._held : null;
    }

    public bool HasHeld => _held != null;
    public PlayerSkillDefinition Held => _held;

    /// <summary>吸い込みに成功したとき（PlayerSkillAbsorbSteal から）。撃ち返せる技だけ含む。</summary>
    public static void Hold(Transform player, PlayerSkillDefinition skill)
    {
        if (!Enabled || player == null || skill == null || !IsReturnable(skill))
            return;
        Transform root = player.root;
        PlayerHeldSpell h = root.GetComponentInChildren<PlayerHeldSpell>(true);
        if (h == null)
            h = root.gameObject.AddComponent<PlayerHeldSpell>();
        h.SetHeld(skill);
    }

    /// <summary>R が押された（PlayerDrainHoleSkill から）。含んでいれば撃ち返して true（渦は開かない）。</summary>
    public static bool TryFireFromDrainPress(Transform player)
    {
        if (!Enabled || player == null)
            return false;
        PlayerHeldSpell h = player.root.GetComponentInChildren<PlayerHeldSpell>(true);
        return h != null && h.TryFire();
    }

    static bool IsReturnable(PlayerSkillDefinition skill)
    {
        if (skill.behaviourKey == PlayerSpinChargeSkill.BehaviourKey)
            return true;
        return skill.effects != null && skill.effects.Length > 0;
    }

    void SetHeld(PlayerSkillDefinition skill)
    {
        bool changed = skill != _held;
        _held = skill;
        _heldUntil = Time.time + holdSeconds;
        if (changed)
        {
            DisposeVisual();
            _color = skill.skillId == EnemySkillRewardOnDeath.UnifiedRushSkillId ? new Color(1.6f, 1.6f, 1.7f) // 白い突進（2026-11-16）
                : skill.magicCircle != null ? skill.magicCircle.flashColor : new Color(1f, 0.7f, 0.35f);
            IPlayerSkillChargeVisualSource src = PlayerSwordQiSkill.FindChargeVisualSource(skill);
            if (src != null)
            {
                _visual = PlayerSkillChargeVisual.Create(src);
                _visual?.SetSize(visualSize, punch: true);
            }
            var lg = new GameObject("HeldSpellLight");
            lg.transform.SetParent(transform, false);
            _light = lg.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.range = 1.6f;
            _light.shadows = LightShadows.None;
            _light.color = _color;
        }
        Debug.Log($"[HeldSpell] 含んだ: {skill.displayName}（{holdSeconds:0} 秒）");
    }

    bool TryFire()
    {
        if (_held == null)
            return false;
        PlayerSkillDefinition skill = _held;
        bool ok;
        if (skill.behaviourKey == PlayerSpinChargeSkill.BehaviourKey)
        {
            PlayerSpinChargeSkill spin = transform.root.GetComponentInChildren<PlayerSpinChargeSkill>(true);
            if (spin == null)
            {
                PlayerSwordQiSkill qi = transform.root.GetComponentInChildren<PlayerSwordQiSkill>(true);
                spin = qi != null ? qi.GetOrCreateSpinChargeDriver() : null; // 突進の部品は初めて使うときに付く
            }
            ok = spin != null && spin.TryBeginFreeDash(skill);
            if (spin == null)
                Debug.Log("[HeldSpell] 突進の部品が見つからない");
        }
        else
        {
            PlayerSwordQiSkill caster = transform.root.GetComponentInChildren<PlayerSwordQiSkill>(true);
            ok = caster != null && caster.TryCastHeldReturn(skill);
        }
        if (ok)
            Clear();
        // 撃てなかった（回避中など）ときも渦は開かない。含んだまま
        return true;
    }

    void Clear()
    {
        _held = null;
        DisposeVisual();
    }

    void DisposeVisual()
    {
        _visual?.Dispose();
        _visual = null;
        if (_light != null)
            Destroy(_light.gameObject);
        _light = null;
    }

    void LateUpdate()
    {
        if (_held == null)
            return;

        float left = _heldUntil - Time.time;
        if (left <= 0f)
        {
            PlayerMana.Add(_held.ManaUnit * manaOnExpireRatio, PlayerMana.Reason.Absorb, transform.position + Vector3.up * 1.4f);
            Debug.Log($"[HeldSpell] 時間切れで魔力に: {_held.displayName}");
            Clear();
            return;
        }

        if (_hand == null)
            _hand = FindDeep(transform, "hand.L") ?? FindDeep(transform, "hand.R");
        Vector3 anchor = _hand != null ? _hand.position : transform.position + Vector3.up * 1.2f + transform.forward * 0.3f;
        Vector3 facing = transform.forward;
        Vector3 outward = (transform.forward + Vector3.up * 0.4f).normalized;

        // 消える前は点滅する
        bool visible = left > blinkBeforeSeconds || Mathf.Repeat(Time.time * 6f, 1f) < 0.6f;
        float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 9f);
        if (_visual != null)
        {
            _visual.SetSize(visible ? visualSize * pulse : 0.02f, punch: false);
            _visual.Tick(anchor, facing, outward, Time.unscaledDeltaTime);
        }
        if (_light != null)
        {
            _light.transform.position = anchor + outward * 0.2f;
            _light.intensity = visible ? lightIntensity * pulse : 0.15f;
        }
    }

    void OnDisable() => Clear();

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform r = FindDeep(t.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
