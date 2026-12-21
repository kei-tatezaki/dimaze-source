using UnityEngine;

/// <summary>弾がどこから出るか。</summary>
public enum PlayerSkillMuzzleMode
{
    [Tooltip("杖を装備していれば体の正面、それ以外は左肩")]
    Auto = 0,
    [Tooltip("左肩（Humanoid ボーンがあればそれ、無ければ体基準のオフセット）")]
    LeftShoulder = 1,
    [Tooltip("体の正面（杖の穂先の高さ）")]
    BodyFront = 2,
    [Tooltip("従来どおり launchAnchor + ローカルオフセット")]
    LaunchAnchor = 3,
    [Tooltip("頭の上。魔術を頭上で組み上げてそこから放つ向け")]
    Overhead = 4,
    [Tooltip("手元（左手のボーン。無ければ右手、それも無ければ体基準のオフセット）。光線など手から放つ技向け")]
    Hand = 5,
    [Tooltip("杖の先端（右手の武器の見た目の、手から遠い端）。杖を持っていなければ手元。杖で撃つ魔法向け")]
    StaffTip = 6,
    [Tooltip("魔法陣の位置（体から見た決まった場所。MagicCastAnchorSettings）。プレイヤーも敵も同じ位置から撃つ")]
    CastAnchor = 7,
}

/// <summary>
/// 撃つ技が持つ照準設定。<b>効果（ScriptableObject）ごとに持たせる。</b>
///
/// 撃ち手（PlayerSwordQiSkill）側にまとめて置かない理由は、
/// 予兆と実弾が<b>同じ設定で同じ解き方をする</b>ことを型で保証したいため。
/// 撃ち手が解いた向きを効果に渡す形にすると、効果が独自に基点をずらした瞬間に
/// 「予兆の線」と「実際に飛ぶ線」が静かにズレる ―― 今回直した不具合がまさにそれ。
/// </summary>
[System.Serializable]
public class PlayerProjectileAimSettings
{
    [Tooltip("弾がどこから出るか。Auto なら杖装備時だけ体の正面に切り替わる。")]
    public PlayerSkillMuzzleMode muzzleMode = PlayerSkillMuzzleMode.Auto;

    [Tooltip("銃口の微調整（体のローカル座標。x=右, y=上, z=前）。")]
    public Vector3 muzzleLocalOffset = Vector3.zero;

    [Tooltip("カーソルのレイを飛ばす最大距離（m）。ここより先は狙えない。")]
    [Min(2f)] public float aimMaxDistance = 80f;

    [Tooltip("狙点を拾うレイヤー。")]
    public LayerMask aimMask = ~0;

    [Tooltip("狙点を銃口からこれより手前には置かない（m）。\n\n"
        + "<b>ここを大きくしすぎてはいけない。</b>「カメラからこれだけ先」で押し出す実装だと、"
        + "手前の床にカーソルが乗っているときに狙点が<b>床の下</b>へ潜り、"
        + "撃った弾が数メートル先の地面に突き刺さる。"
        + " 銃口からの距離で下限を掛けるのが正しい。")]
    [Min(0.5f)] public float minAimDistance = 2.5f;

    [Tooltip("上下に向けられる限界（度）。89 で真上・真下まで。")]
    [Range(0f, 89f)] public float maxPitchDegrees = 82f;
}

/// <summary>1回分の照準解。銃口・狙点・向きは必ずこの3つ揃いで扱う。</summary>
public readonly struct PlayerProjectileAimSolution
{
    public readonly Vector3 muzzle;
    public readonly Vector3 targetPoint;
    public readonly Vector3 direction;

    public PlayerProjectileAimSolution(Vector3 muzzle, Vector3 targetPoint, Vector3 direction)
    {
        this.muzzle = muzzle;
        this.targetPoint = targetPoint;
        this.direction = direction;
    }
}

/// <summary>
/// 「銃口から見たカーソル方向」を解く。予兆・実弾の両方がここを通る。
///
/// <b>なぜ PlayerAimUtility と分けたのか。</b>
/// 既存の解き方は<b>体の原点</b>から狙点への向きを返していた。
/// ところが弾は胸や肩（＋1m以上）から出るので、同じ向きで撃つと
/// 出発点が上にずれたぶん<b>狙点の手前で地面に刺さる</b>。
/// 遠くを狙うほどズレは小さく、近くを狙うほど大きい ―― 「なぜか途中で落ちる」の正体。
///
/// さらに旧実装は視差対策として<b>カメラのレイ上</b>で狙点を最低 8m 先へ押し出していた。
/// カーソルが手前の床に乗っているとき、この押し出しは狙点を<b>床の下</b>へ潜らせる。
/// 結果、地面を撃つよう指示したのと同じことになり、これも早すぎる着弾を生んでいた。
///
/// 正しい順序は「先に銃口を決める → 銃口から狙点への向きを取る」。
/// 下限距離も<b>銃口から</b>掛ける。こうすると視差は原理的に発生しない
/// （出発点と計算の起点が同じ1点になるため）。
/// </summary>
public static class PlayerProjectileAim
{
    /// <summary>左肩の当たりを体基準で表した既定値（Humanoid ボーンが無いとき用）。</summary>
    static readonly Vector3 DefaultLeftShoulderLocal = new(-0.26f, 1.38f, 0.28f);
    static readonly Vector3 DefaultBodyFrontLocal = new(0f, 1.18f, 0.62f);

    /// <summary>
    /// 頭上。<b>前へはほとんど出さない</b>のが要点。
    ///
    /// 体の正面（<see cref="DefaultBodyFrontLocal"/>）は胸の前 0.6m なので、
    /// 大きな魔術を組むと<b>カーソルと目の間に居座る</b> ――
    /// 狙っている先が自分の魔術で見えなくなる。
    /// 頭の上に退けてやると、何を組んでいるかは見えたまま画面中央が空く。
    /// </summary>
    static readonly Vector3 DefaultOverheadLocal = new(0f, 2.3f, 0.1f);

    /// <summary>肩ボーンから前方へ少し出す。腕の中から弾が湧いて見えるのを防ぐ。</summary>
    const float ShoulderForwardPush = 0.32f;

    public static Vector3 ResolveMuzzle(
        Transform casterRoot,
        Transform launchAnchor,
        PlayerSkillMuzzleMode mode,
        Vector3 localOffset)
    {
        if (casterRoot == null)
            return launchAnchor != null ? launchAnchor.position : Vector3.zero;

        PlayerSkillMuzzleMode resolved = mode == PlayerSkillMuzzleMode.Auto
            ? (IsStaffEquipped() ? PlayerSkillMuzzleMode.BodyFront : PlayerSkillMuzzleMode.LeftShoulder)
            : mode;

        Vector3 basePos;
        switch (resolved)
        {
            case PlayerSkillMuzzleMode.LaunchAnchor:
                basePos = launchAnchor != null ? launchAnchor.position : casterRoot.position;
                break;

            case PlayerSkillMuzzleMode.BodyFront:
                basePos = ToWorld(casterRoot, DefaultBodyFrontLocal);
                break;

            case PlayerSkillMuzzleMode.Overhead:
                basePos = ToWorld(casterRoot, DefaultOverheadLocal);
                break;

            case PlayerSkillMuzzleMode.Hand:
                basePos = ResolveHand(casterRoot);
                break;

            case PlayerSkillMuzzleMode.StaffTip:
                basePos = ResolveStaffTip(casterRoot);
                break;

            // 魔法陣の位置。杖先や手のようにアニメで揺れず、照準にもかからない。敵と同じ位置。
            case PlayerSkillMuzzleMode.CastAnchor:
                basePos = MagicCastAnchor.Resolve(casterRoot);
                break;

            default:
                basePos = ResolveLeftShoulder(casterRoot);
                break;
        }

        return basePos + ToWorldDirection(casterRoot, localOffset);
    }

    /// <summary>手を出す体基準の既定値（Humanoid ボーンが無いとき用）。</summary>
    static readonly Vector3 DefaultHandLocal = new(-0.3f, 1.25f, 0.55f);

    /// <summary>手のボーンから前へ少し出す。手の甲の中から光が湧いて見えるのを防ぐ。</summary>
    const float HandForwardPush = 0.2f;

    /// <summary>
    /// 手元。ドレインホールと同じく左手を使う（左手が無ければ右手）。
    ///
    /// <b>このプロジェクトのリグは Generic（Humanoid ではない）</b>ので、ボーン名で探す。
    /// 剣は右手に持っているので、左手の LeftHandPosition を優先する（PlayerDrainHoleSkill と同じ規則）。
    /// 手のボーンは<b>アニメで動く</b>ので、溜めの間は毎フレーム解き直される ―― 溜め球と予兆が手に付いてくる。
    /// </summary>
    static Vector3 ResolveHand(Transform casterRoot)
    {
        Transform bone = FindHandBone(casterRoot);
        if (bone != null)
            return bone.position + casterRoot.forward * HandForwardPush;

        return ToWorld(casterRoot, DefaultHandLocal);
    }

    static Transform s_handBone;
    static Transform s_handBoneRoot;

    static Transform FindHandBone(Transform casterRoot)
    {
        if (s_handBone != null && s_handBoneRoot == casterRoot)
            return s_handBone;

        Transform found = null;
        Animator animator = casterRoot.GetComponentInChildren<Animator>(true);
        if (animator != null && animator.isHuman)
        {
            found = animator.GetBoneTransform(HumanBodyBones.LeftHand)
                ?? animator.GetBoneTransform(HumanBodyBones.RightHand);
        }

        if (found == null)
        {
            Transform[] all = casterRoot.GetComponentsInChildren<Transform>(true);
            string[] leftNames = { "LeftHandPosition", "hand.L" };
            for (int n = 0; n < leftNames.Length && found == null; n++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name == leftNames[n] && IsUnderNamed(all[i], "hand.L"))
                    {
                        found = all[i];
                        break;
                    }
                }
            }

            for (int i = 0; i < all.Length && found == null; i++)
            {
                if (all[i].name == "Socket_Hand_R" || all[i].name == "hand.R")
                    found = all[i];
            }
        }

        s_handBone = found;
        s_handBoneRoot = casterRoot;
        return found;
    }

    static bool IsUnderNamed(Transform t, string name)
    {
        for (Transform c = t; c != null; c = c.parent)
        {
            if (c.name == name)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 杖の先端。右手（WeaponPosition）に付いている武器の見た目のうち一番大きいメッシュを、その<b>長い軸の端で手から遠いほう</b>を先端とみなす。
    /// 杖のモデルごとに先端の印を置かなくても済む。杖を持っていなければ手元（<see cref="ResolveHand"/>）。
    /// 杖はアニメで振られるので、毎回いまの姿勢から解く（先端の位置だけを覚え、メッシュの探し直しは装備が変わったときだけ）。
    /// </summary>
    static Vector3 ResolveStaffTip(Transform casterRoot)
    {
        if (TryResolveStaffTip(casterRoot, out Vector3 tip))
            return tip;

        return ResolveHand(casterRoot);
    }

    /// <summary>先端の少し先へ出す。穂先の宝石の中から弾が湧いて見えるのを防ぐ。</summary>
    const float StaffTipPush = 0.12f;

    static Transform s_weaponPos;
    static Transform s_weaponPosRoot;
    static MeshFilter s_tipMesh;
    static Vector3 s_tipLocal;
    static Vector3 s_tipAxisLocal;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaffTipCache()
    {
        s_weaponPos = null;
        s_weaponPosRoot = null;
        s_tipMesh = null;
    }

    /// <summary>杖の先端の位置。杖（武器の見た目）が手に無ければ false。</summary>
    public static bool TryResolveStaffTip(Transform casterRoot, out Vector3 tip)
    {
        tip = default;
        if (casterRoot == null)
            return false;

        // 杖を持っているときだけ武器の先を使う。剣などを持っているときに剣先から魔法が出ないように。
        if (!IsHoldingStaff(casterRoot))
            return false;

        if (s_weaponPos == null || s_weaponPosRoot != casterRoot)
        {
            s_weaponPos = FindDeepChildByName(casterRoot, "WeaponPosition");
            s_weaponPosRoot = casterRoot;
            s_tipMesh = null;
        }

        if (s_weaponPos == null)
            return false;

        // 装備が変わった・隠れたら探し直す。
        if (s_tipMesh == null || !s_tipMesh.gameObject.activeInHierarchy || !s_tipMesh.transform.IsChildOf(s_weaponPos))
        {
            if (!FindStaffTipMesh(s_weaponPos, out s_tipMesh, out s_tipLocal, out s_tipAxisLocal))
                return false;
        }

        Transform t = s_tipMesh.transform;
        Vector3 axis = t.TransformDirection(s_tipAxisLocal);
        tip = t.TransformPoint(s_tipLocal) + (axis.sqrMagnitude > 1e-6f ? axis.normalized * StaffTipPush : Vector3.zero);
        return true;
    }

    static bool FindStaffTipMesh(Transform weaponPos, out MeshFilter best, out Vector3 tipLocal, out Vector3 axisLocal)
    {
        best = null;
        tipLocal = default;
        axisLocal = default;
        float bestSize = 0f;

        MeshFilter[] filters = weaponPos.GetComponentsInChildren<MeshFilter>(false);
        for (int i = 0; i < filters.Length; i++)
        {
            MeshFilter f = filters[i];
            if (f.sharedMesh == null)
                continue;
            Renderer r = f.GetComponent<Renderer>();
            if (r == null || !r.enabled)
                continue;

            Vector3 size = Vector3.Scale(f.sharedMesh.bounds.size, f.transform.lossyScale);
            float longest = Mathf.Max(Mathf.Abs(size.x), Mathf.Max(Mathf.Abs(size.y), Mathf.Abs(size.z)));
            if (longest <= bestSize)
                continue;

            bestSize = longest;
            best = f;
        }

        if (best == null)
            return false;

        Bounds b = best.sharedMesh.bounds;
        Vector3 s = Vector3.Scale(b.size, best.transform.lossyScale);
        Vector3 axis = Mathf.Abs(s.y) >= Mathf.Abs(s.x) && Mathf.Abs(s.y) >= Mathf.Abs(s.z) ? Vector3.up
            : Mathf.Abs(s.x) >= Mathf.Abs(s.z) ? Vector3.right : Vector3.forward;
        float half = Vector3.Dot(b.extents, axis);
        Vector3 endA = b.center + axis * half;
        Vector3 endB = b.center - axis * half;

        // 手（WeaponPosition）から遠いほうが先端。
        Vector3 hand = weaponPos.position;
        bool aFar = (best.transform.TransformPoint(endA) - hand).sqrMagnitude >= (best.transform.TransformPoint(endB) - hand).sqrMagnitude;
        tipLocal = aFar ? endA : endB;
        axisLocal = aFar ? axis : -axis;
        return true;
    }

    static Transform FindDeepChildByName(Transform root, string name)
    {
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name == name)
                return all[i];
        }

        return null;
    }

    static Vector3 ResolveLeftShoulder(Transform casterRoot)
    {
        Animator animator = casterRoot.GetComponentInChildren<Animator>(true);
        if (animator != null && animator.isHuman)
        {
            Transform bone = animator.GetBoneTransform(HumanBodyBones.LeftShoulder)
                ?? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);

            if (bone != null)
                return bone.position + casterRoot.forward * ShoulderForwardPush;
        }

        return ToWorld(casterRoot, DefaultLeftShoulderLocal);
    }

    static Vector3 ToWorld(Transform root, Vector3 local) =>
        root.position + ToWorldDirection(root, local);

    static Vector3 ToWorldDirection(Transform root, Vector3 local) =>
        root.right * local.x + Vector3.up * local.y + root.forward * local.z;

    /// <summary>
    /// この撃ち手が杖を持っているか。杖を装備すると撃ち手に杖の呪文が生えるので、それを第一の手がかりにする
    /// （持ち物が無いテストシーンでも正しく答える）。無ければ持ち物の装備を見る。
    /// </summary>
    static bool IsHoldingStaff(Transform casterRoot)
    {
        PlayerStaffSpellCaster caster = casterRoot.GetComponentInChildren<PlayerStaffSpellCaster>();
        if (caster != null && caster.ActiveSpell != null)
            return true;

        return IsStaffEquipped();
    }

    /// <summary>装備中の武器が杖か。ItemBox が無い場面（テストシーン等）では false。</summary>
    public static bool IsStaffEquipped()
    {
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        if (box == null)
            return false;

        ItemData data = box.GetItemData(box.GetEquippedWeaponItemId());
        return data != null && data.weaponKind == WeaponKind.Staff;
    }

    /// <summary>
    /// 銃口とカーソル狙点を解く。<b>発射する瞬間・予兆を描く毎フレームの両方でこれを呼ぶ。</b>
    /// </summary>
    /// <param name="fallbackDirection">カメラが取れないときに使う向き（体の前など）。</param>
    public static bool TrySolve(
        Camera camera,
        Transform casterRoot,
        Transform launchAnchor,
        PlayerProjectileAimSettings settings,
        Vector3 fallbackDirection,
        out PlayerProjectileAimSolution solution)
    {
        settings ??= new PlayerProjectileAimSettings();

        Vector3 muzzle = ResolveMuzzle(
            casterRoot, launchAnchor, settings.muzzleMode, settings.muzzleLocalOffset);

        Camera cam = PlayerAimUtility.ResolveAimCamera(camera);
        if (cam == null)
        {
            Vector3 fd = fallbackDirection.sqrMagnitude > 1e-6f
                ? fallbackDirection.normalized
                : (casterRoot != null ? casterRoot.forward : Vector3.forward);

            solution = new PlayerProjectileAimSolution(
                muzzle, muzzle + fd * settings.minAimDistance, fd);
            return true;
        }

        Transform selfRoot = casterRoot != null ? casterRoot.root : null;

        // 狙点は<b>カーソルが指している物そのもの</b>。レイ上で前へ押し出さない。
        // 押し出すと手前の床にカーソルが乗ったときに狙点が床下へ潜る。
        Vector3 target = PlayerAimUtility.ResolveCursorWorldPoint(
            cam, selfRoot, settings.aimMaxDistance, settings.aimMask);

        Vector3 dir = target - muzzle;

        // カメラは体の後ろにあるので、真横〜背後の壁にカーソルが乗ると
        // 「銃口から見て後ろ」の狙点が返ることがある。そのときは撃つ方向として成立しない。
        bool behind = Vector3.Dot(dir, cam.transform.forward) <= 0f;
        if (behind || dir.sqrMagnitude < 1e-6f)
        {
            dir = cam.transform.forward;
            target = muzzle + dir.normalized * Mathf.Max(settings.minAimDistance, 6f);
        }

        // 下限は<b>銃口からの距離</b>で掛ける。至近の狙点で仰角が暴れるのを防ぐだけの操作で、
        // 向き（ピッチ・ヨー）は変えないので、狙っている場所はそのまま。
        float distance = dir.magnitude;
        if (distance < settings.minAimDistance)
        {
            dir = dir.normalized * settings.minAimDistance;
            target = muzzle + dir;
            distance = settings.minAimDistance;
        }

        Vector3 direction = PlayerAimUtility.ClampPitch(dir / distance, settings.maxPitchDegrees);

        // ピッチを丸めたら狙点も同じ線の上へ引き直す。ここを忘れると
        // 「予兆の丸」と「弾の飛ぶ線」が上限角付近だけズレる。
        solution = new PlayerProjectileAimSolution(muzzle, muzzle + direction * distance, direction);
        return true;
    }
}
