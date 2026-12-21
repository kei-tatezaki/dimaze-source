using System.Collections;
using Cinemachine;
using DungeonGen;   // BossIntroStagingProfile はこの名前空間にある
using UnityEngine;

/// <summary>
/// ボス登場演出の手続きカメラ。
///
/// <para>
/// <see cref="CinematicShotRig"/> は Wide → Close の 2 台を Brain でブレンドする器で、
/// 「据えた絵から据えた絵へ切り替える」ことしかできない。着地したボスの
/// <b>足元から顔まで舐め上げる</b>、<b>咆哮しながら引いていく</b>ような
/// 連続した動きは、カメラそのものが動いていないと成立しない。
/// ここでは 1 台の Virtual Camera を毎フレーム置き直してそれを作る。
/// </para>
///
/// <para>
/// 構造は 2 段になっている。
/// <list type="bullet">
/// <item>親（このコンポーネント）＝ 演出としての移動を書く</item>
/// <item>子（Virtual Camera）＝ <see cref="CinematicShotShaker"/> の揺れが乗る</item>
/// </list>
/// 揺れは <c>localPosition</c> を直接書くので、同じ Transform に移動と揺れを
/// 同居させると片方がもう片方を毎フレーム潰す。分けておけば足し算になる。
/// </para>
///
/// <para>
/// 構図はすべてボスの着地点を原点にした相対値で持つ。ボスの体格（身長）は
/// 実行時に Renderer の境界から測るので、体の大きいボスでも顔が画面から切れない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-150)]
public sealed class BossIntroCameraMove : MonoBehaviour
{
    /// <summary>1 つのショットの「立ち位置」と「見ている点」。</summary>
    public struct ShotPose
    {
        public Vector3 Position;
        public Vector3 LookPoint;
        public float FieldOfView;

        public static ShotPose Lerp(ShotPose a, ShotPose b, float t) => new ShotPose
        {
            Position = Vector3.Lerp(a.Position, b.Position, t),
            LookPoint = Vector3.Lerp(a.LookPoint, b.LookPoint, t),
            FieldOfView = Mathf.Lerp(a.FieldOfView, b.FieldOfView, t),
        };
    }

    /// <summary>演出の各段。数値はすべて <see cref="BossIntroStagingProfile"/> が持つ。</summary>
    public enum Shot
    {
        /// <summary>着地したボスの足元。見上げるローアングル。</summary>
        Feet = 0,

        /// <summary>顔の高さ。舐め上げの終点。</summary>
        Face = 1,

        /// <summary>咆哮しながら引いた位置。全身が入る。</summary>
        RoarWide = 2,

        /// <summary>斜めから主人公とボスを 1 枚に収める最終構図。</summary>
        TwoShot = 3,
    }

    CinemachineVirtualCamera vcam;
    Transform vcamTransform;
    BossIntroStagingProfile profile;

    Transform bossRoot;
    Transform player;
    Vector3 landingPosition;
    float bossHeight = 3f;

    /// <summary>
    /// 構図の基準になる「ボスの正面」。呼び出し側（director）が決めて渡す。
    ///
    /// <para>
    /// ボスの Transform から前方を読んではいけない。プレハブによってはルートの前方と
    /// 見た目の正面が 180° ずれているし、<c>EnemyController</c> は実行時に MotionRoot を
    /// 差し込んで子の向きを畳む。どちらが起きても前方が反転し、カメラは
    /// <b>ボスの背中側</b>に立って主人公を正面から撮ることになる。
    /// </para>
    /// </summary>
    Vector3 frontDirection = Vector3.forward;

    ShotPose currentPose;
    bool posed;

    /// <summary>演出に使う Virtual Camera。Brain へ渡す先。</summary>
    public CinemachineVirtualCamera Vcam => vcam;

    /// <summary>揺れを掛ける対象。移動を書く親ではなく、必ず子の Vcam を渡す。</summary>
    public Transform ShakeTarget => vcamTransform;

    /// <summary>実行時に測ったボスの身長（m）。</summary>
    public float BossHeight => bossHeight;

    /// <summary>
    /// 演出カメラを実行時に組み立てる。シーンに手置きするものが増えないので、
    /// ボスや部屋を足しても配線し直す必要がない。
    /// </summary>
    /// <param name="host">生成物を同じシーンへ置くための基準。呼び出し元のコンポーネントを渡す。</param>
    /// <param name="parent">生成物のぶら下げ先。層を抜けるときに一緒に消える場所を渡す。</param>
    public static BossIntroCameraMove Create(Component host, Transform parent)
    {
        var root = new GameObject("BossIntroCamera");
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(root, host);
        if (parent != null)
            root.transform.SetParent(parent, true);

        var move = root.AddComponent<BossIntroCameraMove>();

        var vcamGo = new GameObject("Vcam");
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(vcamGo, host);
        vcamGo.transform.SetParent(root.transform, false);

        CinemachineVirtualCamera cam = vcamGo.AddComponent<CinemachineVirtualCamera>();

        // Body も Aim も付けない。付けると Cinemachine 側が毎フレーム姿勢を作り直し、
        // こちらが書いた位置・向きを上書きしてしまう。
        // 何も付いていない Virtual Camera は、自分の Transform をそのまま出力する。
        cam.Follow = null;
        cam.LookAt = null;
        cam.Priority = 0;

        move.vcam = cam;
        move.vcamTransform = vcamGo.transform;

        return move;
    }

    /// <summary>今回の演出の対象を教える。ボスの体格はここで測る。</summary>
    /// <param name="heightOverride">
    /// 0 以下なら自動計測。自動計測が実物と合わないボスだけ、
    /// <see cref="DungeonGen.BossEncounterDefinition.bossHeightOverride"/> で明示する。
    /// </param>
    /// <param name="bossMoveRoot">
    /// 演出が実際に動かしている Transform（<c>&lt;名前&gt;_MotionRoot</c>）。
    /// 位置と診断はここから取る。null なら本体を使う。
    /// </param>
    /// <param name="bossFrontDirection">
    /// 構図の基準になる「ボスの正面」（水平方向）。部屋の入口から求めた値を渡す。
    /// <see cref="Vector3.zero"/> なら <paramref name="bossMoveRoot"/> の前方に落ちる。
    /// </param>
    public void Bind(
        GameObject bossInstance,
        Vector3 landing,
        Transform playerTransform,
        BossIntroStagingProfile stagingProfile,
        float heightOverride = 0f,
        Transform bossMoveRoot = null,
        Vector3 bossFrontDirection = default)
    {
        bossRoot = bossMoveRoot != null
            ? bossMoveRoot
            : (bossInstance != null ? bossInstance.transform : null);
        player = playerTransform;
        landingPosition = landing;
        profile = stagingProfile;

        bossFrontDirection.y = 0f;
        if (bossFrontDirection.sqrMagnitude > 1e-6f)
            frontDirection = bossFrontDirection.normalized;

        bool measured = heightOverride <= 0.01f;
        bossHeight = measured ? MeasureHeight(bossInstance) : heightOverride;

        if (profile != null && profile.logStaging)
            Debug.Log(
                $"[{nameof(BossIntroCameraMove)}] ボスの身長 = {bossHeight:F2}m"
                + (measured ? "（自動計測）" : "（Inspector の指定値）")
                + "。構図の高さと距離はこの値を基準に決まります。",
                this);
    }

    /// <summary>
    /// ボスの身長を測る。<b>コライダを最優先で見る。</b>
    ///
    /// <para>
    /// 構図の高さを固定値で持つと、体格が変わるたびに顔が切れたり床を映したりする。
    /// 「顔＝身長の 0.88 倍の高さ」のように比率で持てば、ボスを増やしても
    /// 数値を触らずに同じ絵になる。問題は「身長」をどう測るか。
    /// </para>
    ///
    /// <para>
    /// <see cref="SkinnedMeshRenderer"/> の <c>bounds</c> は使えない。あれは
    /// <b>全アニメーションのポーズを覆う</b>ように作られた箱で、実際の体より大きく、
    /// 床下にまで伸びていることも珍しくない（このプロジェクトのボスは実測 8.7m に対し
    /// Renderer 基準では 11.0m、床下 -2.25m まで箱が伸びていた）。
    /// その値で顔の高さを決めると、カメラは頭のはるか上の空を狙う。
    /// </para>
    ///
    /// <para>
    /// 当たり判定のコライダは「実際にそこに在る体」として手で調整されているので、
    /// 見た目の体格にずっと近い。トリガー（攻撃範囲・索敵範囲）は体ではないので除く。
    /// </para>
    /// </summary>
    public static float MeasureHeight(GameObject boss)
    {
        const float fallback = 3f;

        if (boss == null)
            return fallback;

        float rootY = boss.transform.position.y;

        // --- 1. 実体のコライダ（トリガーを除く） ---
        float top = rootY;
        bool found = false;

        foreach (Collider c in boss.GetComponentsInChildren<Collider>(true))
        {
            if (c == null || c.isTrigger)
                continue;

            // プレハブ資産では bounds が空なので、形状から直接組み立てる。
            float localTop = ResolveColliderTop(c);
            if (float.IsNaN(localTop))
                continue;

            if (!found || localTop > top)
            {
                top = localTop;
                found = true;
            }
        }

        if (found)
        {
            float h = top - rootY;
            if (h > 0.3f)
                return h;
        }

        // --- 2. コライダが無いボスだけ Renderer に落ちる ---
        foreach (Renderer r in boss.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer)
                continue;

            float y = r.bounds.max.y;
            if (!found || y > top)
            {
                top = y;
                found = true;
            }
        }

        if (!found)
            return fallback;

        // 落下中は上空にいるので、ワールドの絶対高さで引くと身長が 15m などになる。
        // ボスのルート原点（＝足元）からの高さで測る。
        float height = top - rootY;
        return height > 0.3f ? height : fallback;
    }

    /// <summary>コライダの天辺のワールド高さ。形が分からないものは NaN。</summary>
    static float ResolveColliderTop(Collider c)
    {
        Transform t = c.transform;
        float scaleY = Mathf.Abs(t.lossyScale.y);

        switch (c)
        {
            case CapsuleCollider cap:
            {
                // 高さが直径より小さいカプセルは球として扱われる。
                float half = Mathf.Max(cap.height * 0.5f, cap.radius);
                return t.TransformPoint(cap.center).y + (half * scaleY);
            }

            case BoxCollider box:
                return t.TransformPoint(box.center).y + (box.size.y * 0.5f * scaleY);

            case SphereCollider sph:
                return t.TransformPoint(sph.center).y + (sph.radius * scaleY);

            case CharacterController cc:
                return t.TransformPoint(cc.center).y + (Mathf.Max(cc.height * 0.5f, cc.radius) * scaleY);

            case MeshCollider mc when mc.sharedMesh != null:
                return t.TransformPoint(mc.sharedMesh.bounds.max).y;

            default:
                return float.NaN;
        }
    }

    /// <summary>指定のショットへ瞬時に置く。演出の 1 フレーム目に使う。</summary>
    public void SnapTo(Shot shot)
    {
        currentPose = Evaluate(shot);
        posed = true;
        Apply(currentPose);
    }

    /// <summary>
    /// <paramref name="from"/> から <paramref name="to"/> へ <paramref name="seconds"/> かけて移す。
    /// 姿勢は毎フレーム計算し直すので、途中でボスが向きを変えても構図が崩れない。
    /// </summary>
    public IEnumerator CoMove(Shot from, Shot to, float seconds, AnimationCurve ease = null)
    {
        float duration = Mathf.Max(0.01f, seconds);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float k = ease != null ? ease.Evaluate(t) : SmoothStep(t);

            currentPose = ShotPose.Lerp(Evaluate(from), Evaluate(to), k);
            posed = true;
            Apply(currentPose);

            yield return null;
        }

        SnapTo(to);
    }

    /// <summary>そのショットのまま <paramref name="seconds"/> 待つ。姿勢は追従し続ける。</summary>
    public IEnumerator CoHold(Shot shot, float seconds)
    {
        float duration = Mathf.Max(0f, seconds);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            SnapTo(shot);
            yield return null;
        }
    }

    /// <summary>緩やかに始まり緩やかに終わる。カメラの動き出しと止まり際を鈍らせる。</summary>
    static float SmoothStep(float t) => t * t * (3f - 2f * t);

    void LateUpdate()
    {
        // 走っている間は毎フレーム押さえ続ける。コルーチンの yield の隙間に
        // 他の何かが Transform を触っても、ここで元の構図へ戻る。
        if (posed)
            Apply(currentPose);
    }

    void Apply(ShotPose pose)
    {
        Vector3 forward = pose.LookPoint - pose.Position;
        if (forward.sqrMagnitude < 1e-6f)
            forward = transform.forward;

        transform.position = pose.Position;
        transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);

        if (vcam != null && pose.FieldOfView > 1f)
            vcam.m_Lens.FieldOfView = pose.FieldOfView;
    }

    /// <summary>ショットの姿勢を、そのときのボスとプレイヤーの位置から計算する。</summary>
    public ShotPose Evaluate(Shot shot)
    {
        BossIntroStagingProfile p = profile != null ? profile : BossIntroStagingProfile.Fallback;

        Vector3 ground = landingPosition;
        Vector3 forward = ResolveBossForward();
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        // 距離もボスの体格に合わせる。高さだけ比率にして距離を絶対値のままにすると、
        // 大きいボスは顔が画面から溢れ、小さいボスは寄りきらない。
        float s = p.ResolveDistanceScale(bossHeight);

        ShotPose pose = shot switch
        {
            Shot.Feet => new ShotPose
            {
                // 足元は「近くて低い」。見上げる角度が付くほど、そこに立っているものが大きく見える。
                // カメラの高さだけは伸ばさない。低いままだから見上げる絵になる。
                Position = ground
                    + (forward * (p.feetDistance * s))
                    + (right * (p.feetSideOffset * s))
                    + (Vector3.up * p.feetCameraHeight),
                LookPoint = ground + (Vector3.up * p.feetLookHeight),
                FieldOfView = p.feetFieldOfView,
            },

            Shot.Face => new ShotPose
            {
                Position = ground
                    + (forward * (p.faceDistance * s))
                    + (right * (p.faceSideOffset * s))
                    + (Vector3.up * (bossHeight * p.faceCameraHeightRatio)),
                LookPoint = ground + (Vector3.up * (bossHeight * p.faceLookHeightRatio)),
                FieldOfView = p.faceFieldOfView,
            },

            Shot.RoarWide => new ShotPose
            {
                Position = ground
                    + (forward * (p.roarWideDistance * s))
                    + (right * (p.roarWideSideOffset * s))
                    + (Vector3.up * (bossHeight * p.roarWideCameraHeightRatio)),
                LookPoint = ground + (Vector3.up * (bossHeight * p.roarWideLookHeightRatio)),
                FieldOfView = p.roarWideFieldOfView,
            },

            _ => EvaluateTwoShot(p, ground, s),
        };

        // 天井で頭打ちにする。壁抜け防止（水平方向）だけでは箱の上面が守れない。
        // 大きいボスの顔を狙うと、比率で決めた高さがそのまま天井を突き抜ける。
        float ceiling = ground.y + p.maxCameraHeight;
        if (pose.Position.y > ceiling)
            pose.Position.y = ceiling;

        if (p.avoidWalls)
            pose.Position = PullOutOfWalls(pose.LookPoint, pose.Position, p);


        return pose;
    }

    /// <summary>
    /// 主人公とボスを 1 枚に収める最終構図。
    ///
    /// <para>
    /// 2 人を結ぶ線に対して斜めから見る。真横だと図解みたいに平坦になり、
    /// 真後ろ（肩越し）だと主人公がボスを隠す。その間の角度に立つと、
    /// 手前に主人公・奥にボスという前後関係と、両者の大きさの差が同時に読める。
    /// </para>
    /// <para>
    /// カメラの距離は「2 人の間隔」と「ボスの身長」の両方が画角に収まるところから逆算する。
    /// 固定距離だと、部屋が広くて 2 人が離れたときに片方が画面外へ出る。
    /// </para>
    /// </summary>
    ShotPose EvaluateTwoShot(BossIntroStagingProfile p, Vector3 ground, float distanceScale)
    {
        Vector3 playerFeet = player != null ? player.position : ground - (ResolveBossForward() * -6f);

        Vector3 axis = ground - playerFeet;
        axis.y = 0f;
        if (axis.sqrMagnitude < 1e-4f)
            axis = ResolveBossForward() * -1f;
        axis.Normalize();

        // カメラは<b>主人公の後ろ</b>に立てる。2 人の中点から測ってはいけない。
        // 中点基準だと、注視点をボス寄りにしたぶんカメラ位置も前へ出て、
        // 肩越しのつもりが主人公を追い越して正面へ回り込む（実測で背面度 -0.40＝顔側）。
        // 背中を見せる構図は「主人公から見てどれだけ後ろか」でしか作れない。
        float yaw = p.twoShotPlayerOnScreenLeft
            ? -p.twoShotYawDegrees
            : p.twoShotYawDegrees;

        // 主人公の真後ろ（-axis）から水平に yaw だけ回した向き。
        // 0° = 真後ろ、90° = 真横。回る向きで画面の左右が決まるので、
        // 符号ではなく意図（どちらに写したいか）を設定に持たせている。
        Vector3 offsetDir = Quaternion.AngleAxis(yaw, Vector3.up) * (-axis);

        float camHeight = Mathf.Max(
            p.twoShotMinCameraHeight,
            bossHeight * p.twoShotCameraHeightRatio);

        float back = p.twoShotBackDistance * distanceScale;
        Vector3 position = playerFeet + (offsetDir * back) + (Vector3.up * camHeight);

        // ボスが縦に収まらないぶんだけ、さらに後ろへ下がる。
        // 「主人公の後ろ」という関係を保ったまま画角の要求を満たす唯一の逃げ方。
        Vector3 bossCenter = ground + (Vector3.up * (bossHeight * 0.5f));
        float needed = ((bossHeight * 0.5f) + (p.twoShotVerticalMargin * distanceScale))
            / Mathf.Max(0.05f, Mathf.Tan(p.twoShotFieldOfView * Mathf.Deg2Rad * 0.5f));
        float have = Vector3.Distance(position, bossCenter);

        if (have < needed)
            back += needed - have;

        back = Mathf.Clamp(back, p.twoShotMinBackDistance, p.twoShotMaxBackDistance);
        position = playerFeet + (offsetDir * back) + (Vector3.up * camHeight);

        return new ShotPose
        {
            Position = position,
            LookPoint = ResolveTwoShotLookPoint(p, position, playerFeet, ground),
            FieldOfView = p.twoShotFieldOfView,
        };
    }

    /// <summary>
    /// 2 ショットの注視点を、<b>ボスを画面のどこに置きたいか</b>から逆算する。
    ///
    /// <para>
    /// 素直にボスを見ると、ボスは必ず画面の中央に来る。カメラが主人公のほぼ真後ろに
    /// 立っている以上、主人公とボスは視線上にほぼ重なっているので、それでは
    /// 「左に主人公、右奥にボス」にならない（実測でボスは画面中央 x=0.03 だった）。
    /// </para>
    /// <para>
    /// そこでボスの方向から水平に少しだけ振った先を見る。振った角度ぶん、
    /// ボスは画面の反対側へずれる。<c>screenX</c> と角度の関係は
    /// <c>screenX = tan(θ) / tan(水平画角/2)</c> なので、逆に解けば
    /// 狙った位置へ正確に置ける。縦は別勘定（<c>twoShotFocusBias</c>）にしてある。
    /// </para>
    /// </summary>
    Vector3 ResolveTwoShotLookPoint(
        BossIntroStagingProfile p, Vector3 position, Vector3 playerFeet, Vector3 ground)
    {
        Vector3 bossAim = ground + (Vector3.up * (bossHeight * p.twoShotBossFocusRatio));

        Vector3 flat = bossAim - position;
        flat.y = 0f;

        float horizontal = flat.magnitude;
        if (horizontal < 0.05f)
            return bossAim;

        float tanV = Mathf.Tan(p.twoShotFieldOfView * Mathf.Deg2Rad * 0.5f);
        float tanH = tanV * ResolveAspect();

        float theta = Mathf.Atan(p.twoShotBossScreenX * tanH) * Mathf.Rad2Deg;

        // 主人公が画面左のときはカメラを左へ振る（＝ボスが右へ寄る）。逆なら鏡像。
        float sideSign = p.twoShotPlayerOnScreenLeft ? 1f : -1f;
        Vector3 aim = Quaternion.AngleAxis(-theta * sideSign, Vector3.up) * (flat / horizontal);

        float aimHeight = Mathf.Lerp(
            playerFeet.y + p.twoShotPlayerFocusHeight,
            bossAim.y,
            p.twoShotFocusBias);

        Vector3 look = position + (aim * horizontal);
        look.y = aimHeight;
        return look;
    }

    static float ResolveAspect()
    {
        Camera cam = Camera.main;
        return cam != null && cam.aspect > 0.1f ? cam.aspect : 16f / 9f;
    }

    /// <summary>
    /// カメラが壁に埋まらないよう、注視点側へ引き寄せる。
    ///
    /// <para>
    /// ボス部屋は閉じた箱なので、引きの構図ほど後ろの壁に刺さる。刺さると
    /// ニアクリップの向こう側＝壁の内側が映り、部屋が消えたように見える。
    /// 注視点からカメラへ向かって太さのある線を飛ばし、当たった手前で止める。
    /// </para>
    /// </summary>
    Vector3 PullOutOfWalls(Vector3 lookPoint, Vector3 desired, BossIntroStagingProfile p)
    {
        Vector3 dir = desired - lookPoint;
        float distance = dir.magnitude;

        if (distance < 0.05f)
            return desired;

        dir /= distance;

        // SphereCastAll で拾って自分で選り分ける。単発の SphereCast だと、
        // 一番近い当たりが「注視先のボス自身」になって毎フレーム潰れる。
        RaycastHit[] hits = Physics.SphereCastAll(
            lookPoint,
            p.wallProbeRadius,
            dir,
            distance,
            p.wallMask,
            QueryTriggerInteraction.Ignore);

        if (hits == null || hits.Length == 0)
            return desired;

        float nearest = float.MaxValue;

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null)
                continue;

            // 開始点がコライダの内側にあるとき、Unity は距離 0 の当たりを返す。
            // 注視先はボスの体の中なので、これを信じるとカメラが最短距離まで吸い寄せられる。
            if (hit.distance <= 0.01f)
                continue;

            // ボスと主人公は「壁」ではない。演出は両者を映すためのものなので、
            // 被写体を避けてカメラを寄せたら本末転倒になる。
            if (IsPartOfSubject(hit.collider.transform))
                continue;

            if (hit.distance < nearest)
                nearest = hit.distance;
        }

        if (nearest >= float.MaxValue)
            return desired;

        float safe = Mathf.Max(p.wallMinDistance, nearest - p.wallProbeRadius);
        return lookPoint + (dir * Mathf.Min(safe, distance));
    }

    /// <summary>
    /// 今このカメラが何をどう写しているかを 1 行で返す。
    /// 「思ったところに居るか」「被写体が画面に入っているか」を推測せずに確かめるためのもの。
    /// </summary>
    public string Describe(string beat, GameObject bossInstance, Camera liveCamera)
    {
        Vector3 pos = transform.position;
        Vector3 fwd = transform.forward;

        string bossInfo = "ボス=null";
        if (bossRoot != null)
        {
            Vector3 bossFeet = bossRoot.position;
            bossInfo = $"ボス足={bossFeet} 前方={ResolveBossForward()} 身長={bossHeight:F2}";
        }

        string screen = "（Camera.main 不明）";
        if (liveCamera != null && bossRoot != null)
        {
            Vector3 head = bossRoot.position + (Vector3.up * bossHeight);
            Vector3 vh = liveCamera.WorldToViewportPoint(head);
            Vector3 vf = liveCamera.WorldToViewportPoint(bossRoot.position);
            bool inView = vh.z > 0f && vh.x > 0f && vh.x < 1f && vh.y > 0f && vh.y < 1f;

            string playerView = "";
            if (player != null)
            {
                Vector3 vp = liveCamera.WorldToViewportPoint(player.position + (Vector3.up * 1.0f));
                playerView = $" / 主人公 vp=({vp.x:F2},{vp.y:F2},z={vp.z:F1})";
            }

            screen = $"ボス頭 vp=({vh.x:F2},{vh.y:F2},z={vh.z:F1}) 足 vp=({vf.x:F2},{vf.y:F2},z={vf.z:F1})"
                + $" 画面内={(inView ? "○" : "×")}{playerView}";

            // 実カメラとこの Rig がずれていたら、映っているのは別のカメラ。
            float gap = Vector3.Distance(liveCamera.transform.position, pos);
            if (gap > 0.5f)
                screen += $"\n      ★実カメラが Rig から {gap:F1}m ずれています"
                    + $"（実カメラ={liveCamera.transform.position} name={liveCamera.name}）"
                    + " ＝ この演出カメラの絵が出ていません";
        }

        return $"[{beat}] rig={pos} 向き={fwd} fov={(vcam != null ? vcam.m_Lens.FieldOfView : 0f):F1}"
            + $" vcamPriority={(vcam != null ? vcam.Priority : -1)}\n"
            + $"      {bossInfo}\n"
            + $"      {screen}";
    }

    /// <summary>そのコライダがボスか主人公の一部か。被写体は壁として扱わない。</summary>
    bool IsPartOfSubject(Transform t)
    {
        if (t == null)
            return false;

        if (bossRoot != null && t.IsChildOf(bossRoot))
            return true;

        if (player != null && t.IsChildOf(player))
            return true;

        return false;
    }

    /// <summary>
    /// 構図の基準になる向き。ボスの正面（＝プレイヤーの入口側）を返す。
    /// カメラはこの方向に立つので、必ずボスの顔を正面から捉える。
    /// </summary>
    Vector3 ResolveBossForward() => frontDirection;

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying)
            return;

        DrawShotGizmo(Shot.Feet, new Color(1f, 0.35f, 0.35f, 0.9f));
        DrawShotGizmo(Shot.Face, new Color(1f, 0.85f, 0.2f, 0.9f));
        DrawShotGizmo(Shot.RoarWide, new Color(0.35f, 0.9f, 1f, 0.9f));
        DrawShotGizmo(Shot.TwoShot, new Color(0.5f, 1f, 0.5f, 0.9f));
    }

    void DrawShotGizmo(Shot shot, Color color)
    {
        ShotPose pose = Evaluate(shot);
        Gizmos.color = color;
        Gizmos.DrawWireSphere(pose.Position, 0.22f);
        Gizmos.DrawLine(pose.Position, pose.LookPoint);
        UnityEditor.Handles.color = color;
        UnityEditor.Handles.Label(pose.Position + (Vector3.up * 0.35f), shot.ToString());
    }
#endif
}
