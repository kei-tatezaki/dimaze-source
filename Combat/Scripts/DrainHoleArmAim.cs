using UnityEngine;

/// <summary>
/// ドレインホールを出している間、<b>渦を出す腕を狙う方向へ向ける</b>。
///
/// <b>なぜ必要だったか。</b>
/// 渦の向きは狙い（カーソル）で決まるのに、<b>腕は狙いを知らなかった</b>。
/// キャストのアニメーションが作ったポーズのまま腕が横へ開いていて、
/// そこから渦だけが前方へ伸びる ―― 手は動いているのに腕が付いてこない、
/// 横を向いた腕から前へ物が出る、という違和感の正体がこれ。
///
/// <see cref="DrainHoleUpperBodyAim"/> は<b>胸</b>を回すが、腕は胸に対する
/// 相対ポーズのままなので、胸を回しただけでは腕の向きは狙いに揃わない。
///
/// <b>やり方。</b>
/// 肩から手へのベクトルが狙いの向きに重なるように、上腕を1本だけ回す。
/// 肘から先はアニメーションのまま付いてくるので、握りや指の芝居は壊れない。
/// リグが Generic なので Humanoid IK は使えず、
/// Animator が書いた後のボーンを直接回すしかない（上半身の向きと同じ事情）。
///
/// 実行順は <see cref="DrainHoleUpperBodyAim"/>（90）の<b>後</b>、判定（100）の前。
/// 胸を回した結果の上に腕を乗せ、その手の位置で判定 Box が置かれる必要がある。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(95)]
public sealed class DrainHoleArmAim : MonoBehaviour
{
    [Tooltip("回す上腕。未設定なら手のボーンから2つ親を辿って自動で探す"
        + "（hand.L ← forearm.L ← upper_arm.L）。")]
    [SerializeField] Transform upperArmBone;

    [Tooltip("狙いの基準にする手のボーン。未設定なら 'hand.L' を名前で探す。")]
    [SerializeField] Transform handBone;

    [Tooltip("腕をどれだけ狙いへ寄せるか。1 で完全に狙いへ向き、"
        + "0 でアニメーションのまま。\n\n"
        + "1 にするとアニメーションの芝居が消えて棒のように真っ直ぐ伸びるので、"
        + "0.7〜0.9 くらいで『狙っているが人の動きに見える』あたりに置く。")]
    [SerializeField, Range(0f, 1f)] float aimWeight = 0.85f;

    [Tooltip("上腕を回せる限界（度）。ここを超える分は諦める。"
        + " 大きくすると肩が外れたように見える。")]
    [SerializeField, Range(0f, 150f)] float maxSwingDegrees = 95f;

    [Tooltip("効き始め・切れ際にかける秒数（実時間）。0 だとパチッと切り替わる。")]
    [SerializeField, Min(0f)] float blendSeconds = 0.1f;

    [Header("引っ張り合い（腕がくねる・2026-10-19）")]
    [Tooltip("ON: 渦を出している間、肩→肘→手へ波が伝わるように腕がくねる。弾が口で粘っている間は大きく暴れて前へ引きずられ、"
        + "飲みきった瞬間に跳ね上がる（反動）。OFF で前のまま。")]
    [SerializeField] bool tugWriggle = false;
    [SerializeField, Range(0f, 20f)] float writheDegrees = 4f;
    [SerializeField, Range(0f, 40f)] float writheDegreesStruggle = 14f;
    [SerializeField, Range(0.2f, 8f)] float writheHz = 1.8f;
    [Tooltip("肩→肘→手の波の遅れ（ラジアン）。大きいほど『くねくね』、0 で腕ごと揺れる。")]
    [SerializeField, Range(0f, 2.5f)] float writhePhaseLag = 1.1f;
    [Tooltip("弾が粘っている間、腕が口の方へ引きずられる角度（度）。小刻みに引かれる。")]
    [SerializeField, Range(0f, 30f)] float pullDegrees = 10f;
    [Tooltip("飲みきった瞬間に腕が跳ね上がる角度（度）と戻る秒数。")]
    [SerializeField, Range(0f, 45f)] float recoilDegrees = 20f;
    [SerializeField, Range(0.05f, 1f)] float recoilSeconds = 0.32f;

    [Tooltip("ON: 効いている間、狙いと腕の向きを Scene ビューに描く。")]
    [SerializeField] bool drawGizmos = true;

    PlayerDrainHoleSkill skill;
    float weight;

    void Awake()
    {
        if (skill == null)
            skill = GetComponent<PlayerDrainHoleSkill>();

        ResolveBones();
    }

    void ResolveBones()
    {
        if (handBone == null)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "hand.L" && t.name != "hand.R")
                    continue;

                handBone = t;
                break;
            }
        }

        // 上腕は手から2つ親（hand ← forearm ← upper_arm）。
        // 名前で探すとリグ違いで壊れるので、階層で辿る。
        if (upperArmBone == null && handBone != null && handBone.parent != null)
            upperArmBone = handBone.parent.parent;

        if (upperArmBone == null || handBone == null)
        {
            Debug.LogWarning(
                $"[{nameof(DrainHoleArmAim)}] {name}: 腕のボーンが解決できません。"
                + " 腕は狙いへ向きません（渦だけが前を向きます）。", this);
        }
    }

    /// <summary>
    /// Animator と <see cref="DrainHoleUpperBodyAim"/> が書いたポーズの<b>上から</b>回す。
    /// </summary>
    void LateUpdate()
    {
        if (skill == null || upperArmBone == null || handBone == null)
            return;

        bool wantOn = skill.IsCharging || skill.IsNetActive;
        float fade = Mathf.Max(0.001f, blendSeconds);
        weight = Mathf.MoveTowards(weight, wantOn ? 1f : 0f, GameplayWorldPause.DeltaTime / fade);

        if (weight <= 0.001f)
            return;

        Quaternion aim = skill.IsCharging ? skill.ChargeAimRotation : skill.CastRotation;
        Vector3 aimDir = aim * Vector3.forward;
        if (aimDir.sqrMagnitude < 1e-6f)
            return;

        aimDir.Normalize();

        // 今の腕の向き（肩 → 手）。ここを狙いへ重ねる。
        Vector3 armDir = handBone.position - upperArmBone.position;
        if (armDir.sqrMagnitude < 1e-6f)
            return;

        armDir.Normalize();

        Quaternion delta = Quaternion.FromToRotation(armDir, aimDir);

        // 振りすぎを止める。肩の可動域を超えると腕が外れて見える。
        delta = Quaternion.RotateTowards(Quaternion.identity, delta, maxSwingDegrees);

        // 芝居を残す。完全に狙いへ向けると棒が伸びただけの絵になる。
        float k = Mathf.SmoothStep(0f, 1f, weight) * aimWeight;
        delta = Quaternion.Slerp(Quaternion.identity, delta, k);

        upperArmBone.rotation = delta * upperArmBone.rotation;

        if (tugWriggle && !PlayerDrainHoleSkill.CalmMaw)   // スペルイーターのときは腕を引っ張らない・くねらせない（2026-11-05）
            ApplyTug(aimDir, Mathf.SmoothStep(0f, 1f, weight));
    }

    void ApplyTug(Vector3 aimDir, float w)
    {
        Transform fore = handBone.parent;
        float s = EnemyRangedProjectile.VortexStruggle01;
        float t = Time.unscaledTime;
        Vector3 right = Vector3.Cross(Vector3.up, aimDir);
        if (right.sqrMagnitude < 1e-4f) right = transform.right;
        right.Normalize();
        Vector3 up = Vector3.Cross(aimDir, right);

        // 引きずられる: 粘っている間、小刻みに口の方へ（前下へ）持っていかれる
        float jerk = 0.55f + 0.45f * Mathf.Sin(t * Mathf.PI * 2f * 3.3f) * Mathf.Sin(t * Mathf.PI * 2f * 1.1f + 0.7f);
        Quaternion pull = Quaternion.AngleAxis(pullDegrees * s * jerk * w, right);

        // 反動: 飲みきった瞬間に上へ跳ね上がって戻る
        float since = t - EnemyRangedProjectile.LastVortexGulpUnscaled;
        float rec = since >= 0f && since < recoilSeconds ? Mathf.Pow(1f - since / recoilSeconds, 2f) * Mathf.Sin(Mathf.Min(1f, since / 0.04f) * Mathf.PI * 0.5f) : 0f;
        Quaternion recoil = Quaternion.AngleAxis(-recoilDegrees * rec * w, right);
        upperArmBone.rotation = recoil * pull * upperArmBone.rotation;

        // くねり: 肩→肘→手へ遅れて伝わる波（2 軸で 8 の字）
        float hz = writheHz * Mathf.Lerp(1f, 2.5f, s);
        float amp = Mathf.Lerp(writheDegrees, writheDegreesStruggle, s) * w;
        Transform[] chain = { upperArmBone, fore, handBone };
        for (int i = 0; i < chain.Length; i++)
        {
            if (chain[i] == null) continue;
            float ph = t * hz * Mathf.PI * 2f - i * writhePhaseLag;
            float a = amp * (0.6f + 0.4f * i);
            Quaternion q = Quaternion.AngleAxis(a * Mathf.Sin(ph), up)
                * Quaternion.AngleAxis(a * 0.6f * Mathf.Sin(ph * 1.37f + 1.1f), right);
            chain[i].rotation = q * chain[i].rotation;
        }
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !Application.isPlaying || weight <= 0.01f)
            return;
        if (upperArmBone == null || handBone == null || skill == null)
            return;

        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(upperArmBone.position, handBone.position);

        Quaternion aim = skill.IsCharging ? skill.ChargeAimRotation : skill.CastRotation;
        Gizmos.color = Color.magenta;
        Gizmos.DrawRay(upperArmBone.position, aim * Vector3.forward * 1.2f);
    }
}
