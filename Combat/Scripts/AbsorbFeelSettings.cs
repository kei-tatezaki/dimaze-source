using UnityEngine;

/// <summary>
/// 吸収の手応えの段の数値（2026-10-19、Player.prefab に付ける）。
/// このコンポーネントを切る（または外す）と、段分けは止まって前のまま（全部同じ強さ）になる。
/// </summary>
[DisallowMultipleComponent]
public sealed class AbsorbFeelSettings : MonoBehaviour
{
    [System.Serializable]
    public sealed class Tier
    {
        [Tooltip("渦の揺れ・衝撃波・周りの暗さ・振動に掛ける強さ。前の強さが 1。")]
        public float weight = 1f;
        [Tooltip("飲んだ瞬間の止め（実時間・秒）。0 で止めない。")]
        public float hitStopSeconds = 0.075f;
        [Tooltip("世界のスローの長さ（実時間・秒）。0 でスローしない。")]
        public float slowdownSeconds = 1.1f;
        [Tooltip("世界のスローの速さ。0 なら共通の値（0.18）。")]
        public float slowdownScale = 0f;
        [Tooltip("吸収音の大きさ（前が 1）。")]
        public float volume = 1f;
        [Tooltip("重低音の大きさ（前が 1）。")]
        public float subVolume = 1f;
        [Tooltip("世界の音を抜くか（吸った瞬間に周りが静かになる）。")]
        public bool worldAudioPunch = true;
        [Tooltip("周りを暗く沈める保持の長さ（秒）。0 なら渦の既定値。")]
        public float vignetteHoldSeconds = 0f;
        [Tooltip("空気が歪む輪（画面の歪み）を出すか。")]
        public bool distortionRing = false;
        [Tooltip("ゴクン（飲み込みきった瞬間）の止めの倍率（2026-10-20）。PlayerDrainHoleSkill.gulpHitStopSeconds に掛ける。0 で止めない。")]
        public float gulpHitStopScale = 1f;
    }

    public static AbsorbFeelSettings Active { get; private set; }

    [Tooltip("ギリギリ吸い: 渦を撃ち出してから、この秒数以内に最初の弾を飲んだら。")]
    public float justWindowSeconds = 0.25f;
    [Tooltip("吸ったときの魔力（manaOnAbsorb）がこれ以上の弾を「大きい魔法」とする。火球 15・眼光 10・ヘドロ 8・氷槍 5。")]
    public float bigManaThreshold = 15f;
    public bool logTier = true;

    [Header("早め（2026-10-20）。口を開けて待っていた所に弾が来た")]
    [Tooltip("ON: 渦を出してから earlyAfterSeconds 以上たって最初の弾を飲んだら「早め」（演出は最小・罰はない）。OFF で前のまま（普通）。")]
    public bool earlyEnabled = true;
    public float earlyAfterSeconds = 0.8f;
    public Tier early = new Tier { weight = 0.45f, hitStopSeconds = 0.03f, slowdownSeconds = 0f, volume = 0.75f, subVolume = 0.5f, worldAudioPunch = false, gulpHitStopScale = 0f };

    [Header("ギリギリ吸いだけの印（2026-10-20）")]
    [Tooltip("ギリギリ吸いのときだけ、ゴクンと同時に鳴らす高く澄んだ一音。空なら鳴らさない。")]
    public AudioClip justSignatureClip;
    [Min(0f)] public float justSignatureVolume = 0.9f;
    [Tooltip("ギリギリ吸いのときだけ上乗せするスタミナ（PlayerLocomotionStamina の吸収の戻りに足す）。")]
    [Min(0f)] public float justStaminaBonus = 15f;

    [Header("妖精（いちばん弱い）")]
    public Tier fairy = new Tier { weight = 0.3f, hitStopSeconds = 0f, slowdownSeconds = 0f, volume = 0.55f, subVolume = 0f, worldAudioPunch = false };
    [Header("魔法陣（吸ったと分かればいい）")]
    public Tier circle = new Tier { weight = 0.55f, hitStopSeconds = 0.04f, slowdownSeconds = 0.45f, volume = 0.75f, subVolume = 0.6f, worldAudioPunch = false };
    [Header("敵の魔法（普通）")]
    public Tier normal = new Tier { weight = 0.85f, hitStopSeconds = 0.06f, slowdownSeconds = 0.7f, volume = 0.9f, subVolume = 0.9f };
    [Header("敵の大きい魔法")]
    public Tier big = new Tier { weight = 1.15f, hitStopSeconds = 0.09f, slowdownSeconds = 1.0f, volume = 1f, subVolume = 1.1f, distortionRing = true };
    [Header("ギリギリ吸い（いちばん強い）")]
    public Tier just = new Tier { weight = 1.5f, hitStopSeconds = 0.13f, slowdownSeconds = 1.3f, slowdownScale = 0.12f, volume = 1f, subVolume = 1.35f, vignetteHoldSeconds = 0.2f, distortionRing = true };

    void OnEnable() { Active = this; }
    void OnDisable() { if (Active == this) Active = null; }
}
