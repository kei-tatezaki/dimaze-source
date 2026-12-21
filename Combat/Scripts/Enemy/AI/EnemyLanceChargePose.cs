using UnityEngine;

/// <summary>
/// 突進中だけ「両手で武器を正面に構える」姿勢を、アニメーションの上から作る。
///
/// <para>
/// <b>なぜクリップではなく手続きなのか。</b>
/// Banja のリグは Generic で、他キャラのモーションが retarget できない。
/// つまり槍構えが欲しければ専用クリップを起こすしかないが、
/// この姿勢は「武器の刃を進行方向へ向け、両手をグリップに乗せる」という
/// <b>幾何の要求でしかない</b>。IK で解けば、武器を差し替えても、
/// 腕の長さが違う敵に付けても、そのまま成立する。
/// クリップに焼くと武器ごと・敵ごとに焼き直しになる。
/// </para>
///
/// <para>
/// <b>掛かり方。</b><see cref="Blend01"/> を外から動かす。0 でアニメそのまま、
/// 1 で完全に構える。溜めのあいだに 0→1 へ持っていくと、
/// 「構えができあがった瞬間＝発射」が姿勢だけで読めるようになる。
/// </para>
///
/// <para>
/// <b>LateUpdate で掛ける。</b>Animator は Update の後にボーンを書くので、
/// それより後でないと上書きされて何も起きない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(120)]
public sealed class EnemyLanceChargePose : MonoBehaviour
{
    [Header("ボーン（空なら名前で自動解決）")]
    [SerializeField] Transform spine;
    [SerializeField] Transform chest;
    [SerializeField] Transform shoulderR;
    [SerializeField] Transform upperArmR;
    [SerializeField] Transform forearmR;
    [SerializeField] Transform handR;
    [SerializeField] Transform upperArmL;
    [SerializeField] Transform forearmL;
    [SerializeField] Transform handL;

    [Header("自動解決に使う名前")]
    [SerializeField] string spineBoneName = "spine";
    [SerializeField] string chestBoneName = "chest";
    [SerializeField] string shoulderRName = "shoulder.R";
    [SerializeField] string upperArmRName = "upper_arm.R";
    [SerializeField] string forearmRName = "forearm.R";
    [SerializeField] string handRName = "hand.R";
    [SerializeField] string upperArmLName = "upper_arm.L";
    [SerializeField] string forearmLName = "forearm.L";
    [SerializeField] string handLName = "hand.L";

    [Header("武器")]
    [Tooltip("刃が生えている Transform。空なら hand.R 配下の WeaponPosition の子を探す。\n\n"
        + "この Transform の下向き軸（Weapon Blade Local Axis）を進行方向へ向ける。")]
    [SerializeField] Transform weaponBlade;
    [Tooltip("刃の長手方向を、weaponBlade のローカル軸で指定する。既定は +Y（このプロジェクトの剣の規格）。")]
    [SerializeField] Vector3 weaponBladeLocalAxis = Vector3.up;

    [Tooltip("刃の<b>幅</b>方向（峰と刃先を結ぶ向き）を、weaponBlade のローカル軸で指定する。既定は +X。\n\n"
        + "<b>ここが無いと逆手持ちになる。</b>"
        + " 長手を正面へ向けただけでは向きは決まらない ―― その軸まわりの回転が丸ごと自由に残るので、"
        + " 刃が縦でも横でも手の甲が上でも下でも条件を満たしてしまう。"
        + " 幅方向をもう1本拘束して、初めて握りが決まる。")]
    [SerializeField] Vector3 weaponBladeWidthLocalAxis = Vector3.right;

    [Tooltip("刃の幅方向を、キャラクターのどちら向きに合わせるか。\n\n"
        + "上向き（0,1,0）で刃が縦に立つ。反転すると刃の裏表が入れ替わる。")]
    [SerializeField] Vector3 bladeWidthTargetLocal = Vector3.up;

    [Header("構え")]
    // 槍は「両手を胸の前で揃える」構えではない。
    // 後ろ手（右）が腰まで下りて引き、前手（左）が前方で支える。
    // 両手を近づけて胸の高さに置くと、肩が上がって腕を持て余した絵になる。
    [Tooltip("後ろ手（右）を胸から前後どちらへ置くか（m）。負で手前＝引く。")]
    [SerializeField] float rearHandForward = -0.04f;
    [Tooltip("後ろ手の高さ（胸から、m）。<b>負の値で腰まで下ろす。</b>ここが 0 に近いと肩が上がる。")]
    [SerializeField] float rearHandUp = -0.20f;
    [Tooltip("後ろ手の左右（m）。右手なので正で右。脇を締めるなら小さめ。")]
    [SerializeField] float rearHandRight = 0.15f;

    [Tooltip("前手（左）を、刃に沿って後ろ手からどれだけ前に置くか（m）。\n\n"
        + "<b>刃の線上に取る</b>ので、値を変えても左手は必ず柄／刃に触れる。"
        + " 胸からのオフセットで置くと、剣から浮いた位置を掴む事故が起きる。")]
    [SerializeField] float frontHandAlongBlade = 0.40f;
    [Tooltip("前手の横ずらし（m）。負で左。刃を挟んで反対側に添える。")]
    [SerializeField] float frontHandSideOffset = -0.03f;
    [Tooltip("前手の高さ調整（m）。0 で刃の線上ちょうど。")]
    [SerializeField] float frontHandUpOffset = 0.02f;

    [Tooltip("右肩を下げる角度。引き手側の肩が上がったままだと構えて見えない。")]
    [SerializeField, Range(0f, 40f)] float rightShoulderDropDegrees = 14f;
    [Tooltip("上体の前傾（度）。突っ込む意思を姿勢で見せる。24 を超えると転びかけに見える。")]
    [SerializeField, Range(0f, 45f)] float torsoLeanDegrees = 14f;
    [Tooltip("肘を逃がす方向。前上が正解。\n\n"
        + "<b>下に向けると IK の解が反転して、構えが首の高さまで跳ね上がる。</b>"
        + " 見た目には脇を締めたいので下が正しそうに思えるが、"
        + " ここは肘を置きたい向きではなく『どちら側に曲げるか』を決める極なので逆になる。")]
    [SerializeField] Vector3 elbowPoleLocal = new Vector3(0f, 0.35f, 1f);

    [Tooltip("刃を正面へ向けるための捻りを、前腕がどれだけ引き受けるか。\n\n"
        + "<b>0 にすると手首だけが捻れて腕が潰れる。</b>"
        + " 実際の回外・回内は前腕が担うので、既定どおり大半を前腕へ渡すこと。")]
    [SerializeField, Range(0f, 1f)] float forearmTwistShare = 0.75f;

    [Header("デバッグ")]
    [SerializeField] bool logResolveFailure = true;

    float _blend;
    bool _resolved;
    bool _usable;

    /// <summary>0 でアニメそのまま、1 で完全に構える。突進側から動かす。</summary>
    public float Blend01
    {
        get => _blend;
        set => _blend = Mathf.Clamp01(value);
    }

    /// <summary>
    /// 刃先を上へ起こす角度（度）。0＝突進の槍構え（水平）。
    /// 構えモードは 25〜35 度で「正眼」に見える。斬りの瞬間はここを振って刃を振り下ろす。
    /// </summary>
    public float ExtraBladePitchDegrees { get; set; }

    /// <summary>刃先を左右へ振る角度（度、＋で右）。斬りを斜めにするのに使う。</summary>
    public float ExtraBladeYawDegrees { get; set; }

    /// <summary>引き手（右手）の高さの足し分（m）。構えでは腰から胸の高さへ上げる。</summary>
    public float ExtraRearHandUp { get; set; }

    /// <summary>上体の前傾の上書き（度）。負なら設定値のまま。</summary>
    public float TorsoLeanOverrideDegrees { get; set; } = -1f;

    /// <summary>必要なボーンが揃っていて、実際に姿勢を作れるか。</summary>
    public bool IsUsable
    {
        get { Resolve(); return _usable; }
    }

    void Awake() => Resolve();

    void Resolve()
    {
        if (_resolved)
            return;
        _resolved = true;

        if (spine == null) spine = FindBone(spineBoneName);
        if (chest == null) chest = FindBone(chestBoneName);
        if (shoulderR == null) shoulderR = FindBone(shoulderRName);
        if (upperArmR == null) upperArmR = FindBone(upperArmRName);
        if (forearmR == null) forearmR = FindBone(forearmRName);
        if (handR == null) handR = FindBone(handRName);
        if (upperArmL == null) upperArmL = FindBone(upperArmLName);
        if (forearmL == null) forearmL = FindBone(forearmLName);
        if (handL == null) handL = FindBone(handLName);

        if (weaponBlade == null && handR != null)
        {
            // hand.R/WeaponPosition/<武器> を想定。武器が無ければ WeaponPosition 自身を使う。
            Transform anchor = null;
            foreach (Transform t in handR)
                if (t.name.Contains("WeaponPosition")) { anchor = t; break; }
            if (anchor != null)
                weaponBlade = anchor.childCount > 0 ? anchor.GetChild(0) : anchor;
        }

        _usable = chest != null
            && upperArmR != null && forearmR != null && handR != null
            && upperArmL != null && forearmL != null && handL != null;

        if (!_usable && logResolveFailure)
        {
            Debug.LogWarning(
                "[EnemyLanceChargePose] " + name + ": 腕のボーンを解決できないので槍構えは掛からない。"
                + " ボーン名を確認すること。", this);
        }
    }

    Transform FindBone(string boneName)
    {
        if (string.IsNullOrEmpty(boneName))
            return null;
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t.name == boneName)
                return t;
        return null;
    }

    void LateUpdate() => ApplyNow();

    /// <summary>
    /// 姿勢を今すぐ掛ける。通常は <see cref="LateUpdate"/> から呼ばれる。
    /// エディタからプレビューするための入口も兼ねている。
    /// </summary>
    public void ApplyNow()
    {
        Resolve();
        if (!_usable || _blend <= 0.0001f)
            return;

        // Animator が書いた姿勢を控えておく。ここから解いた姿勢へ blend で寄せる。
        Quaternion spineWas = spine != null ? spine.rotation : Quaternion.identity;
        Quaternion shRWas = shoulderR != null ? shoulderR.rotation : Quaternion.identity;
        Quaternion uaRWas = upperArmR.rotation, faRWas = forearmR.rotation, handRWas = handR.rotation;
        Quaternion uaLWas = upperArmL.rotation, faLWas = forearmL.rotation, handLWas = handL.rotation;

        Vector3 bodyFwd = transform.forward, up = transform.up, right = transform.right;

        // 上体を前傾させてから腕を解く。順番が逆だと、腕が胸に置いていかれる。
        float lean = TorsoLeanOverrideDegrees >= 0f ? TorsoLeanOverrideDegrees : torsoLeanDegrees;
        if (spine != null && lean > 0.01f)
            spine.rotation = Quaternion.AngleAxis(lean, right) * spine.rotation;

        // 刃を向ける方向。既定は体の正面（突進の槍構え）。構えモードは上へ起こし、斬りで振る。
        Vector3 fwd = bodyFwd;
        if (Mathf.Abs(ExtraBladeYawDegrees) > 0.01f)
            fwd = Quaternion.AngleAxis(ExtraBladeYawDegrees, up) * fwd;
        if (Mathf.Abs(ExtraBladePitchDegrees) > 0.01f)
            fwd = Quaternion.AngleAxis(-ExtraBladePitchDegrees, Vector3.Cross(up, fwd).normalized) * fwd;

        // 引き手側の肩を落とす。ここが上がったままだと、腕をどこへ置いても構えて見えない。
        if (shoulderR != null && rightShoulderDropDegrees > 0.01f)
            shoulderR.rotation = Quaternion.AngleAxis(rightShoulderDropDegrees, bodyFwd) * shoulderR.rotation;

        Vector3 pole = (bodyFwd * elbowPoleLocal.z + up * elbowPoleLocal.y + right * elbowPoleLocal.x);
        if (pole.sqrMagnitude < 1e-6f) pole = bodyFwd + up * 0.35f;

        // 後ろ手（右）＝引き手。腰の高さまで下ろして手前に引く。
        Vector3 rearHand = chest.position + bodyFwd * rearHandForward + up * (rearHandUp + ExtraRearHandUp) + right * rearHandRight;
        SolveTwoBone(upperArmR, forearmR, handR, rearHand, pole);

        // 刃を進行方向へ寝かせる。ここが「槍」の芯。
        //
        // ただし必要な回転を手首だけに乗せると、前腕が付いてこないので腕が潰れる。
        // 実際の回外・回内は前腕が担うので、回転を
        //   捻り（前腕の軸まわり）＝前腕へ
        //   曲げ（残り）        ＝手首へ
        // と分けて配る。前腕を自分の軸で回しても手の<b>位置</b>は動かないので、
        // せっかく解いた IK は壊れない。
        if (weaponBlade != null)
        {
            Quaternion bladeInHand = Quaternion.Inverse(handR.rotation) * weaponBlade.rotation;
            Vector3 axisInHand = bladeInHand * weaponBladeLocalAxis.normalized;
            Vector3 widthInHand = bladeInHand * weaponBladeWidthLocalAxis.normalized;
            Vector3 axisWorld = handR.rotation * axisInHand;
            if (axisWorld.sqrMagnitude > 1e-8f)
            {
                // 1本目: 先端を進行方向へ。
                Quaternion delta = Quaternion.FromToRotation(axisWorld, fwd);

                // 2本目: 残ったロールを潰す。
                // 長手を合わせただけでは軸まわりが自由なままで、刃が縦でも横でも
                // 手の甲が上でも下でも条件を満たしてしまう ―― それが逆手持ちの正体。
                // 幅方向を狙いの向きへ寄せる回転を、進行方向軸まわりに足して固定する。
                Vector3 widthTarget = (right * bladeWidthTargetLocal.x
                                     + up * bladeWidthTargetLocal.y
                                     + fwd * bladeWidthTargetLocal.z);
                if (widthTarget.sqrMagnitude > 1e-8f)
                {
                    widthTarget = Vector3.ProjectOnPlane(widthTarget, fwd);
                    Vector3 widthNow = Vector3.ProjectOnPlane(delta * (handR.rotation * widthInHand), fwd);
                    if (widthTarget.sqrMagnitude > 1e-8f && widthNow.sqrMagnitude > 1e-8f)
                    {
                        float roll = Vector3.SignedAngle(widthNow.normalized, widthTarget.normalized, fwd);
                        delta = Quaternion.AngleAxis(roll, fwd) * delta;
                    }
                }

                // ここで手の最終姿勢が確定する。長手・幅の2軸が決まっているので一意。
                Quaternion targetHandRot = delta * handR.rotation;

                Vector3 foreAxis = (handR.position - forearmR.position).normalized;
                if (foreAxis.sqrMagnitude > 1e-8f && forearmTwistShare > 0.001f)
                {
                    // 捻りぶんを前腕へ逃がす。前腕を「自分の軸」で回すので手の位置は動かず、
                    // 解いた IK は壊れない。手首に残る負担だけが減る。
                    SwingTwist(delta, foreAxis, out Quaternion twist, out _);
                    forearmR.rotation = Quaternion.Slerp(Quaternion.identity, twist, forearmTwistShare) * forearmR.rotation;
                }

                // 手は確定した姿勢へ直接置く。
                // ここで FromToRotation をやり直すと、せっかく決めたロールが
                // また自由になって逆手に戻る。
                handR.rotation = targetHandRot;
            }
        }

        // 前手（左）＝添え手。刃の線上に取るので、値をどう振っても必ず武器に触れる。
        // 胸からのオフセットで置くと、剣から浮いた位置を掴む事故が起きる。
        Vector3 bladeLine = fwd;
        if (weaponBlade != null)
        {
            Vector3 a = weaponBlade.rotation * weaponBladeLocalAxis.normalized;
            if (a.sqrMagnitude > 1e-8f) bladeLine = a.normalized;
        }
        Vector3 frontHand = handR.position
            + bladeLine * frontHandAlongBlade
            + right * frontHandSideOffset
            + up * frontHandUpOffset;
        SolveTwoBone(upperArmL, forearmL, handL, frontHand, pole);

        // 部分掛け。溜めの途中では「構えかけ」に見せたい。
        if (_blend < 0.9999f)
        {
            if (spine != null) spine.rotation = Quaternion.Slerp(spineWas, spine.rotation, _blend);
            if (shoulderR != null) shoulderR.rotation = Quaternion.Slerp(shRWas, shoulderR.rotation, _blend);
            upperArmR.rotation = Quaternion.Slerp(uaRWas, upperArmR.rotation, _blend);
            forearmR.rotation = Quaternion.Slerp(faRWas, forearmR.rotation, _blend);
            handR.rotation = Quaternion.Slerp(handRWas, handR.rotation, _blend);
            upperArmL.rotation = Quaternion.Slerp(uaLWas, upperArmL.rotation, _blend);
            forearmL.rotation = Quaternion.Slerp(faLWas, forearmL.rotation, _blend);
            handL.rotation = Quaternion.Slerp(handLWas, handL.rotation, _blend);
        }
    }

    /// <summary>
    /// 2 ボーン IK。肩から手先までを target に届かせる。
    /// 回転だけを書き、位置は触らない（位置を書くとスキンが伸びて壊れる）。
    /// </summary>
    static void SolveTwoBone(Transform upper, Transform fore, Transform hand, Vector3 target, Vector3 pole)
    {
        float l1 = Vector3.Distance(upper.position, fore.position);
        float l2 = Vector3.Distance(fore.position, hand.position);
        if (l1 <= 1e-5f || l2 <= 1e-5f)
            return;

        Vector3 toTarget = target - upper.position;
        // 届かない距離を渡されたら伸ばしきり／畳みきりで止める。NaN を作らないための締め。
        float d = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(l1 - l2) + 0.001f, l1 + l2 - 0.001f);
        if (toTarget.sqrMagnitude < 1e-8f)
            return;
        Vector3 dir = toTarget.normalized;

        float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
        Vector3 axis = Vector3.Cross(dir, pole).normalized;
        if (axis.sqrMagnitude < 1e-6f)
            axis = Vector3.Cross(dir, Vector3.up).normalized;
        if (axis.sqrMagnitude < 1e-6f)
            return;

        Vector3 elbow = upper.position + (Quaternion.AngleAxis(Mathf.Acos(cosA) * Mathf.Rad2Deg, axis) * dir) * l1;

        AimAt(upper, fore, elbow);
        AimAt(fore, hand, target);
    }

    /// <summary>
    /// 回転を、指定軸まわりの<b>捻り</b>と、それ以外の<b>曲げ</b>に分ける（swing-twist 分解）。
    /// 腕の捻りを前腕へ、曲げを手首へ配るために使う。
    /// </summary>
    static void SwingTwist(Quaternion q, Vector3 axis, out Quaternion twist, out Quaternion swing)
    {
        axis = axis.normalized;
        Vector3 r = new Vector3(q.x, q.y, q.z);
        Vector3 proj = Vector3.Project(r, axis);
        twist = new Quaternion(proj.x, proj.y, proj.z, q.w);

        float mag = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
        if (mag < 1e-6f)
            twist = Quaternion.identity;                 // 軸に対して真横の回転。捻り成分は無い
        else
            twist = new Quaternion(twist.x / mag, twist.y / mag, twist.z / mag, twist.w / mag);

        swing = q * Quaternion.Inverse(twist);
    }

    /// <summary>bone を、その child が worldTarget を向くように回す。</summary>
    static void AimAt(Transform bone, Transform child, Vector3 worldTarget)
    {
        Vector3 cur = child.position - bone.position;
        Vector3 want = worldTarget - bone.position;
        if (cur.sqrMagnitude < 1e-8f || want.sqrMagnitude < 1e-8f)
            return;
        bone.rotation = Quaternion.FromToRotation(cur.normalized, want.normalized) * bone.rotation;
    }
}
