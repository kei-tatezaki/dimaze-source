using System;
using UnityEngine;

/// <summary>
/// 絶対零度（2026-10-07・_Prototypes/LightningDash の AbsoluteZero から本編へ）。
///
/// <para>
/// 中心から冷気の波を広げ、範囲（既定 9m）の敵に<b>波が届いた順に</b>ダメージを与えて凍らせる。
/// 床が凍って広がる・亀裂が走る・地を這う冷気・空気の渦・外周に氷柱。凍結は本編の FrostStatus（氷槍と同じ）。
/// </para>
///
/// <para>
/// プレイヤーが撃つとき（<see cref="Execute"/>）は足元が中心。スクロールから撃つとき（<see cref="CastFromScroll"/>）は
/// 地面に降りて広がった魔法陣の中心。演出と判定は <see cref="AbsoluteZeroBurst"/> が受け持つ。
/// </para>
///
/// <para>試作にあった「跳んで叩きつける」「カメラを引く」「ヒットストップ」はまだ移していない（プレイヤーが撃つときだけの演出なので）。</para>
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_AbsoluteZero", menuName = "Combat/Skill Effects/Absolute Zero")]
public sealed class AbsoluteZeroSkillEffect : PlayerSkillEffect, IScrollSpell
{
    public AbsoluteZeroSettings settings = new();

    public float ScrollAreaRadius => settings.radius;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        Transform caster = context.casterTransform;
        if (caster == null)
            return;

        AbsoluteZeroBurst.Begin(settings, AbsoluteZeroBurst.SnapToGround(caster.position), caster.root, context.resolvedDamage);
    }

    public bool CastFromScroll(in ScrollSpellCast cast)
    {
        AbsoluteZeroBurst.Begin(settings, cast.groundPoint, cast.owner, cast.damage);
        return true;
    }
}

/// <summary>絶対零度の数値と演出の設定（スキル効果のアセットに持たせる）。値は試作の調整済みの値。</summary>
[Serializable]
public sealed class AbsoluteZeroSettings
{
    [Header("範囲と凍結")]
    [Tooltip("凍らせる範囲（半径 m）。")]
    [Min(0.5f)] public float radius = 9f;
    [Tooltip("与える冷えの段数。敵の凍るのに要る段数以上なら一発で凍る。")]
    [Min(0)] public int chillStacks = 2;
    [Tooltip("凍結時間の倍率（敵の freezeSeconds に掛かる。1 で氷槍と同じ）。")]
    [Min(0f)] public float freezeSecondsScale = 1f;
    [Tooltip("冷気の波が広がる速さ（m/秒）。遠い敵ほど少し遅れて当たる。")]
    [Min(1f)] public float waveSpeed = 35f;

    [Header("床・冷気")]
    [Tooltip("凍った床のデカール材質（M_FrozenGround_Decal）。")]
    public Material groundDecalMaterial;
    [Tooltip("冷気の粒の材質（M_FrostPuff）。")]
    public Material mistMaterial;
    [Tooltip("床が溶けて消える時間（秒）。")]
    [Min(0.05f)] public float groundFadeSeconds = 0.5f;
    [Min(0)] public int streakCount = 30;
    [Min(0)] public int crackCount = 10;
    [Tooltip("周りを回る空気の渦の本数。")]
    [Min(0)] public int swirlCount = 6;
    [Min(0.1f)] public float swirlSeconds = 0.9f;
    [Min(0.05f)] public float swirlWidth = 1.1f;
    [Range(0f, 1f)] public float swirlAlpha = 0.55f;

    [Header("氷柱（氷槍の着弾と同じ IceSpikeBurst）")]
    [Tooltip("M_FrostShell。")]
    public Material iceMaterial;
    public AudioClip[] riseClips;
    public AudioClip[] shatterClips;
    [Range(0f, 1f)] public float riseVolume = 0.7f;
    [Range(0f, 1f)] public float shatterVolume = 0.4f;
    [Min(0)] public int ringBursts = 14;
    [Min(0.1f)] public float ringBurstRadius = 1.6f;
    [Min(1)] public int ringBurstSpikes = 9;
    [Min(0)] public int innerBursts = 6;
    [Min(0.1f)] public float innerBurstRadius = 0.9f;
    [Min(1)] public int innerBurstSpikes = 5;
    [Tooltip("外周の氷柱が生えるときに外へ弾け飛ぶ氷の塊の数。")]
    [Min(0)] public int shardsPerBurst = 4;
    [Tooltip("氷が立っている時間（秒）。雑魚の凍結（2 秒）に合わせてある。")]
    [Min(0.1f)] public float iceHoldSeconds = 2f;
}
