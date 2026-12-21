using UnityEngine;

/// <summary>
/// ドレインホールの溜め〜発動のあいだ、<b>上半身だけを狙う方向へ向ける</b>。
///
/// <b>なぜ IK ではないのか。</b>
/// このプロジェクトのリグは Generic（Humanoid ではない）ので、
/// <c>Animator.SetLookAtPosition</c> も Humanoid IK も使えない。
/// Generic で上半身を向けるには、Animator が書いた後のボーンを自分で回すしかない。
///
/// 回すのは <see cref="chestBone"/> ひとつだけ。背骨を何本も回すと腰から曲がって
/// 「振り向いた」ではなく「体をひねった」になる。1本なら胸から上だけが向く。
///
/// <b>役割分担。</b>
/// <list type="bullet">
/// <item>水平（yaw）＝ <see cref="PlayerDrainHoleSkill"/> が体ごとゆっくり回す</item>
/// <item>上下（pitch）＝ こちらが胸を回す。体は傾けない</item>
/// <item>振り向き途中の水平の残り ＝ こちらが胸で先に向く（上半身が先行する）</item>
/// </list>
///
/// 実行順は Animator より後（LateUpdate）で、判定（100）より前。
/// 判定 Box は手の位置から出るので、胸を回した結果が手に乗ってから箱を置く必要がある。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(90)]
public sealed class DrainHoleUpperBodyAim : MonoBehaviour
{
    [Tooltip("回すボーン。未設定なら 'chest' を名前で探す。"
        + " 胸より下（spine）にすると腰から曲がって不自然になる。")]
    [SerializeField] Transform chestBone;

    [Tooltip("上半身をひねれる限界（度）。ここを超える分は体の旋回が追いつくのを待つ。"
        + " 大きくすると首から下がねじ切れて見える。")]
    [SerializeField, Range(0f, 90f)] float maxTwistDegrees = 55f;

    [Tooltip("効き始め・切れ際にかける秒数（実時間）。0 だとパチッと切り替わる。")]
    [SerializeField, Min(0f)] float blendSeconds = 0.12f;

    [Tooltip("上下だけを胸に任せ、水平の残りは無視する。"
        + " ON だと体の旋回が追いつくまで上半身は正面のまま。")]
    [SerializeField] bool pitchOnly;

    [Tooltip("ON: 効いている間、胸の向きを Scene ビューに描く。")]
    [SerializeField] bool drawGizmos = true;

    PlayerDrainHoleSkill skill;
    float weight;

    void Awake()
    {
        if (skill == null)
            skill = GetComponent<PlayerDrainHoleSkill>();

        ResolveChestBone();
    }

    void ResolveChestBone()
    {
        if (chestBone != null)
            return;

        Transform[] all = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name != "chest")
                continue;

            chestBone = all[i];
            return;
        }

        Debug.LogWarning(
            $"[{nameof(DrainHoleUpperBodyAim)}] {name}: 'chest' ボーンが見つかりません。"
            + " 上半身は狙う方向を向きません。Chest Bone を割り当ててください。", this);
    }

    /// <summary>
    /// Animator が書いたポーズの<b>上から</b>回す。
    /// Update でやるとその後の Animator に上書きされて何も起きない。
    /// </summary>
    void LateUpdate()
    {
        if (skill == null || chestBone == null)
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

        Vector3 bodyDir = transform.forward;

        if (pitchOnly)
        {
            // 水平成分は体に任せ、上下の差だけを胸に乗せる。
            Vector3 flatAim = new(aimDir.x, 0f, aimDir.z);
            if (flatAim.sqrMagnitude < 1e-6f)
                return;

            flatAim.Normalize();
            aimDir = new Vector3(flatAim.x * Mathf.Cos(0f), aimDir.y, flatAim.z).normalized;
            bodyDir = flatAim;
        }

        // 体の向きから狙う向きへの差分。これを胸に足す。
        Quaternion delta = Quaternion.FromToRotation(bodyDir, aimDir);

        // ねじり過ぎを止める。体の旋回が追いつけば自然に差分が減って戻る。
        delta = Quaternion.RotateTowards(Quaternion.identity, delta, maxTwistDegrees);

        // 効き始めと切れ際を滑らかにする。
        delta = Quaternion.Slerp(Quaternion.identity, delta, Mathf.SmoothStep(0f, 1f, weight));

        chestBone.rotation = delta * chestBone.rotation;
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !Application.isPlaying || chestBone == null || weight <= 0.01f)
            return;

        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
        Gizmos.DrawRay(chestBone.position, chestBone.forward * 1.2f);
    }
}
