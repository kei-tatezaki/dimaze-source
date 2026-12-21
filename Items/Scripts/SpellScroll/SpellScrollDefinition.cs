using System;
using UnityEngine;

/// <summary>
/// 魔法のスクロール 1 種類の設定（2026-10-07）。<b>コードを触らずにスクロールを増やすための入口。</b>
/// アイテムの使用効果（<see cref="CastSpellScrollItemUseEffect"/>）がこれを 1 つ指す。
///
/// <para>
/// 1 回の流れ: 紙が出る（<see cref="placement"/>）→ 開く → 魔法陣が動く（<see cref="circle"/>）→
/// 狙って（<see cref="aim"/>）撃つ（<see cref="timing"/> の時刻に <see cref="shots"/> 発）→ 終わる（<see cref="ending"/>）。
/// 魔法の中身は <see cref="spell"/>（スキル定義）の効果のうち <see cref="IScrollSpell"/> を実装したもの。威力もそのスキル定義の値。
/// </para>
/// </summary>
[CreateAssetMenu(fileName = "SpellScroll_", menuName = "Items/Spell Scroll Definition")]
public sealed class SpellScrollDefinition : ScriptableObject
{
    [Tooltip("撃つ魔法。効果（effects）のどれかが IScrollSpell を実装している必要がある。威力はこの定義の値（＋流れ・層の倍率）。")]
    public PlayerSkillDefinition spell;

    [Header("見た目")]
    [Tooltip("紙のプレハブ（SpellScrollVisual 付き）。落ちているアイテムと同じものを使う。")]
    public SpellScrollVisual visualPrefab;
    [Tooltip("紙の大きさの倍率。")]
    [Min(0.1f)] public float visualScale = 1.15f;

    public SpellScrollPlacement placement = new();
    public SpellScrollAim aim = new();
    public SpellScrollTiming timing = new();
    public SpellScrollShots shots = new();
    public SpellScrollCircleMotion circle = new();
    public SpellScrollEnding ending = new();
    public SpellScrollSounds sounds = new();

    /// <summary>スキル定義の効果から、スクロールで撃てるものを探す。</summary>
    public IScrollSpell ResolveSpell()
    {
        if (spell == null || spell.effects == null)
            return null;

        for (int i = 0; i < spell.effects.Length; i++)
        {
            if (spell.effects[i] is IScrollSpell scrollSpell)
                return scrollSpell;
        }

        return null;
    }
}

/// <summary>紙を出す場所の基準（プレイヤーから見て）。</summary>
public enum SpellScrollAnchor
{
    [Tooltip("右前・胸の少し上。カメラは背中側なので、真正面より体に隠れにくい。")]
    PlayerRightFront = 0,
    [Tooltip("左前・胸の少し上。")]
    PlayerLeftFront = 1,
    [Tooltip("正面・胸の高さ。")]
    PlayerFront = 2,
    [Tooltip("背中の後ろ・肩の上。")]
    PlayerBehind = 3,
    [Tooltip("頭の上。地面へ魔法陣を降ろす範囲魔法向け。")]
    PlayerOverhead = 4,
}

/// <summary>紙の向き。</summary>
public enum SpellScrollPaperFacing
{
    [Tooltip("立てて、表（魔法陣）を撃つ向きへ。弾を撃つ魔法向け。")]
    AimDirection = 0,
    [Tooltip("寝かせて、表を真下（地面）へ。地面へ魔法陣を降ろす範囲魔法向け。")]
    FaceDown = 1,
    [Tooltip("寝かせて、表を真上へ。")]
    FaceUp = 2,
}

[Serializable]
public sealed class SpellScrollPlacement
{
    [Tooltip("どこに出すか（プレイヤーから見て）。")]
    public SpellScrollAnchor anchor = SpellScrollAnchor.PlayerRightFront;
    [Tooltip("基準からのずらし（右・上・前、m）。")]
    public Vector3 offset = Vector3.zero;
    [Tooltip("紙の向き。")]
    public SpellScrollPaperFacing facing = SpellScrollPaperFacing.AimDirection;
    [Tooltip("ON: 撃つまでプレイヤーに付いて動く。OFF: 使った場所に残る（罠のように置ける）。")]
    public bool followPlayerUntilCast;

    /// <summary>プレイヤーの足元・向きから、紙を出す位置を返す。</summary>
    public Vector3 Resolve(Transform user, Vector3 flatForward)
    {
        Vector3 right = Vector3.Cross(Vector3.up, flatForward);
        Vector3 local = anchor switch
        {
            SpellScrollAnchor.PlayerLeftFront => new Vector3(-0.75f, 1.5f, 0.5f),
            SpellScrollAnchor.PlayerFront => new Vector3(0f, 1.4f, 0.9f),
            SpellScrollAnchor.PlayerBehind => new Vector3(0f, 1.8f, -0.9f),
            SpellScrollAnchor.PlayerOverhead => new Vector3(0f, 2.7f, 0.2f),
            _ => new Vector3(0.75f, 1.5f, 0.5f),
        } + offset;
        return user.position + right * local.x + Vector3.up * local.y + flatForward * local.z;
    }
}

/// <summary>狙い方。</summary>
public enum SpellScrollAimMode
{
    [Tooltip("使ったときにプレイヤーが向いていた方向。")]
    FacingAtUse = 0,
    [Tooltip("近くの敵を自動で狙う（いなければ使ったときの向き）。")]
    NearestEnemy = 1,
    [Tooltip("カメラの照準（画面の真ん中）の方向。")]
    CameraAim = 2,
}

[Serializable]
public sealed class SpellScrollAim
{
    public SpellScrollAimMode mode = SpellScrollAimMode.NearestEnemy;
    [Tooltip("近くの敵を狙うときの距離（m）。")]
    [Min(1f)] public float range = 22f;
    [Tooltip("ON: 壁の向こうの敵は狙わない。")]
    public bool requireLineOfSight = true;
    [Tooltip("前にいる敵をどれだけ優先するか。0 = 距離だけ、1 = 後ろの敵はほぼ選ばない。")]
    [Range(0f, 1f)] public float frontBias;
    [Tooltip("ON: 撃つ瞬間まで敵を追って向きを直す。OFF: 使った瞬間の狙いのまま。")]
    public bool trackUntilCast = true;
    [Tooltip("紙が狙いへ向き直る速さ（度/秒）。")]
    [Min(1f)] public float turnDegreesPerSecond = 900f;
    [Tooltip("ON: 敵の体の中心へ上下も合わせて撃つ。OFF: 水平に撃つ。")]
    public bool aimPitch = true;
}

[Serializable]
public sealed class SpellScrollTiming
{
    [Tooltip("紙が開ききるまで（秒）。")]
    [Min(0.01f)] public float openSeconds = 0.22f;
    [Tooltip("使ってから 1 発目までの時間（秒）。この間に魔法陣が動いて溜まる。")]
    [Min(0f)] public float castDelaySeconds = 0.3f;
}

[Serializable]
public sealed class SpellScrollShots
{
    [Tooltip("撃つ回数。")]
    [Min(1)] public int count = 1;
    [Tooltip("2 発目以降の間隔（秒）。")]
    [Min(0.02f)] public float intervalSeconds = 0.3f;
    [Tooltip("ON: 2 発目以降も 1 発ごとに狙い直す。")]
    public bool reaimEachShot = true;
}

/// <summary>魔法陣の動き方。</summary>
public enum SpellScrollCircleMotionMode
{
    [Tooltip("紙に描いたまま光るだけ。")]
    StayOnPaper = 0,
    [Tooltip("紙から浮かび上がり、前（表の向き）と上へ出て大きくなる。後ろから見ても見える。弾を撃つ魔法向け。")]
    LiftOff = 1,
    [Tooltip("紙から離れて地面へ降り、地面で広がる。広がりきったら発動。範囲魔法向け。")]
    DropToGround = 2,
}

[Serializable]
public sealed class SpellScrollCircleMotion
{
    public SpellScrollCircleMotionMode mode = SpellScrollCircleMotionMode.LiftOff;
    [Tooltip("使ってから動き始めるまで（秒）。動きは 1 発目の時刻に終わる。")]
    [Min(0f)] public float startSeconds = 0.09f;
    [Tooltip("動きの曲線（横 0〜1 = 時間、縦 0〜1 = 進み具合）。")]
    public AnimationCurve curve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("回る速さ（度/秒）。")]
    public float spinDegreesPerSecond = 40f;
    [Tooltip("動ききったときの回る速さの倍率（だんだん速くなる）。")]
    [Min(0f)] public float spinBoost = 2.5f;

    [Header("LiftOff")]
    [Tooltip("浮かび上がりきったとき、紙から前（表の向き）へ出る距離（m）。")]
    public float liftForward = 0.35f;
    [Tooltip("同じく、上へ出る距離（m）。")]
    public float liftUp = 0.32f;
    [Tooltip("浮かび上がりきったときの直径（m）。")]
    [Min(0.05f)] public float liftDiameter = 1.25f;

    [Header("DropToGround")]
    [Tooltip("動きのうち、地面へ降りるのに使う割合。残りで地面の上で広がる。")]
    [Range(0.05f, 0.95f)] public float dropPortion = 0.3f;
    [Tooltip("ON: 広がりきった大きさを魔法の範囲（IScrollSpell.ScrollAreaRadius）に合わせる。")]
    public bool matchSpellArea = true;
    [Tooltip("範囲に合わせるときの倍率（1 で範囲と同じ）。")]
    [Min(0.1f)] public float areaScale = 1f;
    [Tooltip("範囲に合わせないとき（または範囲を持たない魔法）の直径（m）。")]
    [Min(0.1f)] public float groundDiameter = 4f;
    [Tooltip("撃ったあと、地面の魔法陣が消えるまで（秒）。")]
    [Min(0.05f)] public float groundFadeSeconds = 0.6f;
}

/// <summary>撃ち終わったあとの紙。</summary>
public enum SpellScrollEndMode
{
    [Tooltip("その場で燃えて炭になって消える。")]
    Burn = 0,
    [Tooltip("巻き戻って消える。")]
    RollUp = 1,
}

[Serializable]
public sealed class SpellScrollEnding
{
    public SpellScrollEndMode mode = SpellScrollEndMode.Burn;
    [Tooltip("最後の 1 発から終わり始めるまで（秒）。")]
    [Min(0f)] public float delaySeconds = 0.12f;
    [Tooltip("燃える長さ（秒）。0 なら見た目のプレハブの値。")]
    [Min(0f)] public float burnSeconds;
    [Tooltip("巻き戻る長さ（秒）。")]
    [Min(0.05f)] public float rollUpSeconds = 0.2f;
}

[Serializable]
public sealed class SpellScrollSounds
{
    public AudioClip open;
    [Range(0f, 1f)] public float openVolume = 0.7f;
    [Tooltip("魔法陣が動き始めたときに鳴らす。")]
    public AudioClip charge;
    [Range(0f, 1f)] public float chargeVolume = 0.7f;
}
