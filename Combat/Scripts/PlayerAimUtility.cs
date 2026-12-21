using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 発射系スキル・投擲の共通照準。画面上のカーソル（＝照準点）が指す世界座標へ向ける。
///
/// Move モードでは <see cref="UiCursorPolicy"/> によりカーソルが画面中央にロックされるため
/// 照準スクリーン座標は画面中央。UI 操作モード等でカーソルが解放されている場合のみ
/// 実際のマウス座標を使う。
///
/// 方向は必ず「発射する瞬間」に解決すること（詠唱開始時に固定しない）。
/// </summary>
public static class PlayerAimUtility
{
    const float MinAimHorizontalDistance = 1.2f;
    static readonly RaycastHit[] s_hitBuffer = new RaycastHit[64];

    /// <summary>いま照準に使うべきスクリーン座標。</summary>
    public static Vector2 ResolveAimScreenPoint()
    {
        Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        // カーソルがロック（Move モード）なら、見た目上の照準は常に画面中央。
        if (Cursor.lockState == CursorLockMode.Locked)
            return center;

        Mouse mouse = Mouse.current;
        if (mouse == null)
            return center;

        Vector2 pos = mouse.position.ReadValue();
        if (float.IsNaN(pos.x) || float.IsNaN(pos.y))
            return center;
        if (pos.x < 0f || pos.y < 0f || pos.x > Screen.width || pos.y > Screen.height)
            return center;

        return pos;
    }

    /// <summary>照準カメラを解決する（引数のカメラが死んでいたら拾い直す）。</summary>
    public static Camera ResolveAimCamera(Camera preferred)
    {
        if (preferred != null && preferred.isActiveAndEnabled)
            return preferred;

        Camera main = Camera.main;
        if (main != null && main.isActiveAndEnabled)
            return main;

        Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < cameras.Length; i++)
        {
            if (cameras[i] != null && cameras[i].isActiveAndEnabled)
                return cameras[i];
        }

        return null;
    }

    /// <summary>
    /// カーソルが指す世界座標。自分自身のコライダーは無視する。
    ///
    /// <b>敵の体（<see cref="EnemyHurtVolume"/>）はトリガーだが、狙点として数える。</b>
    /// 敵の当たり判定は必ずトリガーなので、トリガーを無視すると照準のレイは敵をすり抜けて奥の床に刺さり、
    /// 魔法が敵の後ろへ飛ぶ（敵に照準を重ねて撃ったのに当たらない）。
    /// 敵以外のトリガー（出入口・範囲・拾い物）は従来どおり無視する。
    ///
    /// <paramref name="minRayDistance"/> は「当たった点をそのまま使わず、レイの上を
    /// 最低これだけ進んだ点にする」下限。<b>視差対策</b>で、発射基点がカメラと
    /// 離れている技（手元から出す、腰だめで撃つ等）では必須になる。
    ///
    /// カメラのレイは目の高さから出るが、弾は手から出る。近くの物にレイが当たると
    /// 狙点が手元のすぐ前に来て、わずかな高さの差が大きな仰角に化ける ――
    /// 目の前の敵にカーソルを合わせたのに真上へ飛ぶ、という壊れ方をする。
    /// 狙点をレイの十分先へ置けば、向きはカーソルが指す方向そのものに収束する。
    /// 同じレイ上の点なので、狙っている方向（ピッチ・ヨー）は変わらない。
    ///
    /// 0（既定）なら従来どおり当たった点をそのまま返す。
    /// </summary>
    public static Vector3 ResolveCursorWorldPoint(
        Camera camera,
        Transform selfRoot,
        float maxDistance,
        LayerMask mask,
        float minRayDistance = 0f)
    {
        Ray ray = camera.ScreenPointToRay(ResolveAimScreenPoint());
        return ResolveRayWorldPoint(ray, selfRoot, maxDistance, mask, minRayDistance);
    }

    /// <summary>
    /// レイが指す世界座標（<see cref="ResolveCursorWorldPoint"/> の本体）。
    /// カーソル位置からレイを作る部分と分けてあるのは、レイを直接渡して挙動を確かめられるようにするため。
    /// </summary>
    public static Vector3 ResolveRayWorldPoint(
        Ray ray,
        Transform selfRoot,
        float maxDistance,
        LayerMask mask,
        float minRayDistance = 0f)
    {
        float dist = Mathf.Max(1f, maxDistance);

        int layerMask = mask.value != 0 ? mask.value : Physics.DefaultRaycastLayers;
        int count = Physics.RaycastNonAlloc(
            ray, s_hitBuffer, dist, layerMask, QueryTriggerInteraction.Collide);

        Transform ignoreRoot = selfRoot != null ? selfRoot.root : null;
        float best = float.MaxValue;
        Vector3 bestPoint = ray.GetPoint(dist);
        bool found = false;

        for (int i = 0; i < count; i++)
        {
            Collider col = s_hitBuffer[i].collider;
            if (col == null)
                continue;
            // 自分（プレイヤー本体・武器・子オブジェクト）に吸い付かせない。
            if (ignoreRoot != null && col.transform.root == ignoreRoot)
                continue;

            // トリガーは<b>敵の体だけ</b>を狙点に数える。敵以外のトリガー（出入口・範囲・拾い物）は従来どおり無視する。
            if (col.isTrigger && !IsAimableEnemyVolume(col))
                continue;

            float d = s_hitBuffer[i].distance;
            if (d >= best)
                continue;

            best = d;
            bestPoint = s_hitBuffer[i].point;
            found = true;
        }

        if (!found)
            return ray.GetPoint(dist);

        // 当たった点が近すぎるときは、同じレイの上をもっと先まで進んだ点に置き換える。
        // 向き（ピッチ・ヨー）は変えずに、視差だけを消すための操作。
        float floor = Mathf.Clamp(minRayDistance, 0f, dist);
        if (best < floor)
            return ray.GetPoint(floor);

        return bestPoint;
    }

    /// <summary>
    /// まっすぐ飛ぶ弾が<b>最初に止まる点</b>。予兆の線と着弾サークルの終点に使う。
    /// 壁（環境）と、線上で最初の敵の体（<see cref="EnemyHurtVolume"/>）の、近いほう。
    ///
    /// <b>敵を数えないと、予兆が敵を素通りする。</b>弾は最初の敵で砕けるのに、輪が敵の奥の壁や射程の端に出るので、
    /// 敵に重ねて撃ったのに「後ろへ撃つ」ように見える（実弾は敵に当たっているのに、予兆だけが嘘をつく）。
    /// 壺は数えない（弾は壺では止まらず、壊しながら進む）。
    /// </summary>
    /// <param name="stopsAtEnemy">弾が最初の敵で止まるか。貫通する弾・光線は false。</param>
    public static Vector3 ResolveStraightImpactPoint(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        float environmentRadius,
        Transform ownerRoot,
        bool stopsAtEnemy)
    {
        Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
        float reach = Mathf.Max(0.1f, maxDistance);
        Vector3 end = origin + dir * reach;

        if (CombatLineOfSightUtility.TryGetEnvironmentBlockAlongMove(
                origin, dir * reach, environmentRadius, ownerRoot, out RaycastHit wall))
        {
            end = wall.point;
            reach = Mathf.Max(0.1f, wall.distance);
        }

        // 壁より手前に敵がいれば、そこで止まる。
        if (stopsAtEnemy && TryGetFirstEnemyAlongRay(new Ray(origin, dir), reach, ownerRoot, out RaycastHit enemy))
            return enemy.point;

        return end;
    }

    static readonly RaycastHit[] s_enemyLineBuffer = new RaycastHit[64];

    /// <summary>レイ上で最初の敵の体（生きている <see cref="EnemyHurtVolume"/>）。自分の体は数えない。</summary>
    public static bool TryGetFirstEnemyAlongRay(Ray ray, float maxDistance, Transform ignoreRoot, out RaycastHit enemyHit)
    {
        enemyHit = default;
        int count = Physics.RaycastNonAlloc(
            ray, s_enemyLineBuffer, Mathf.Max(0.1f, maxDistance), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);

        Transform ignore = ignoreRoot != null ? ignoreRoot.root : null;
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            Collider col = s_enemyLineBuffer[i].collider;
            if (col == null || !col.isTrigger)
                continue;
            if (ignore != null && col.transform.root == ignore)
                continue;
            if (!IsAimableEnemyVolume(col))
                continue;
            if (s_enemyLineBuffer[i].distance >= best)
                continue;

            best = s_enemyLineBuffer[i].distance;
            enemyHit = s_enemyLineBuffer[i];
            found = true;
        }

        return found;
    }

    /// <summary>
    /// 照準が狙点に数えてよい敵の体か。倒れた敵は数えない（死体に吸われて、その後ろの敵に届かなくなる）。
    /// </summary>
    static bool IsAimableEnemyVolume(Collider col)
    {
        if (!EnemyHurtVolume.IsWeaponDamageTarget(col))
            return false;

        Health health = col.GetComponentInParent<Health>();
        return health == null || !health.IsDead;
    }

    /// <summary>
    /// カーソル方向の水平向きを解決する。呼び出した瞬間の視点で計算されるので、
    /// 発射する直前に呼ぶこと。
    /// </summary>
    /// <param name="camera">照準カメラ。null なら自動解決。</param>
    /// <param name="origin">弾の発射基点（launchAnchor など）。</param>
    /// <param name="selfRoot">レイから除外する自分の root。</param>
    public static bool TryResolveCursorAimDirection(
        Camera camera,
        Transform origin,
        Transform selfRoot,
        float maxDistance,
        LayerMask mask,
        out Vector3 direction)
    {
        direction = Vector3.zero;

        Camera cam = ResolveAimCamera(camera);
        if (cam == null || origin == null)
            return false;

        Vector3 target = ResolveCursorWorldPoint(cam, selfRoot, maxDistance, mask);

        Vector3 flat = target - origin.position;
        flat.y = 0f;

        // カーソル先が足元すぎる（＝真下を指している等）ときは方向が暴れるので、
        // カメラ前方の水平成分で代替する。
        if (flat.sqrMagnitude < MinAimHorizontalDistance * MinAimHorizontalDistance)
        {
            flat = cam.transform.forward;
            flat.y = 0f;
        }

        if (flat.sqrMagnitude < 1e-6f)
            return false;

        direction = flat.normalized;
        return true;
    }

    /// <summary>
    /// カーソル方向を<b>上下を保ったまま</b>解決する。
    ///
    /// <see cref="TryResolveCursorAimDirection"/> との違いは <c>y</c> を捨てないことだけ。
    /// 分けてあるのは、水平固定のほうが正しい技（体ごと向き直る近接など）が残っているため。
    /// 縦を通すかどうかは技ごとの判断で、共通化してよいのは<b>解き方</b>だけ。
    ///
    /// <b>なぜ専用の口が要るのか。</b>
    /// 単純に <c>target - origin</c> を正規化するだけでは2つ壊れる。
    ///
    /// 1) <b>視差。</b> レイはカメラ（目の高さ）から出るが、弾は手や腰から出る。
    ///    近くの物にレイが当たると狙点が発射基点のすぐ前に来て、わずかな高さの差が
    ///    短い水平距離で割られて大きな仰角に化ける ―― 目の前の敵を狙ったのに
    ///    真上へ飛ぶ。<paramref name="minRayDistance"/> が同じレイの十分先へ
    ///    狙点を押し出してこれを消す（向きは同じレイ上なので変わらない）。
    ///
    /// 2) <b>ロール。</b> <c>Quaternion.LookRotation(dir)</c> は真上・真下付近で
    ///    上ベクトルが定まらず、向きが1フレームで回転する。
    ///    <see cref="BuildAimRotation"/> は水平右手を先に決めてから上を作り直す。
    /// </summary>
    /// <param name="maxPitchDegrees">上下に向けられる限界（度）。89 で真上・真下まで。</param>
    /// <param name="minRayDistance">狙点をレイ上で最低これだけ先に置く（視差対策）。</param>
    public static bool TryResolveCursorAimDirection3D(
        Camera camera,
        Vector3 originWorld,
        Transform selfRoot,
        float maxDistance,
        LayerMask mask,
        out Vector3 direction,
        float maxPitchDegrees = 89f,
        float minRayDistance = 0f)
    {
        direction = Vector3.zero;

        Camera cam = ResolveAimCamera(camera);
        if (cam == null)
            return false;

        Vector3 target = ResolveCursorWorldPoint(cam, selfRoot, maxDistance, mask, minRayDistance);

        Vector3 dir = target - originWorld;
        if (dir.sqrMagnitude < 1e-6f)
        {
            dir = cam.transform.forward;
            if (dir.sqrMagnitude < 1e-6f)
                return false;
        }

        direction = ClampPitch(dir.normalized, maxPitchDegrees);
        return true;
    }

    /// <summary>
    /// 上下の角度を制限する。水平成分の向きは変えない。
    ///
    /// 真上・真下まで許すと、足元へ技を出せてしまったり、
    /// 突進で天井に張り付いたりする。技ごとに上限を持たせるための共通処理。
    /// </summary>
    public static Vector3 ClampPitch(Vector3 direction, float maxPitchDegrees)
    {
        if (direction.sqrMagnitude < 1e-6f)
            return direction;

        direction.Normalize();

        float limit = Mathf.Clamp(maxPitchDegrees, 0f, 89f);
        float pitch = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
        if (Mathf.Abs(pitch) <= limit)
            return direction;

        Vector3 flat = new Vector3(direction.x, 0f, direction.z);
        if (flat.sqrMagnitude < 1e-6f)
            return direction;

        flat.Normalize();
        float clamped = Mathf.Clamp(pitch, -limit, limit) * Mathf.Deg2Rad;
        return (flat * Mathf.Cos(clamped) + Vector3.up * Mathf.Sin(clamped)).normalized;
    }

    /// <summary>
    /// 上下を向いても転ばない回転を作る。
    ///
    /// <c>Quaternion.LookRotation(dir, Vector3.up)</c> は dir が真上に近づくほど
    /// 上ベクトルとの外積が縮んで、向きが暴れる。水平の右手を先に決めてから
    /// 上を作り直すと、真上付近でも安定する。
    /// </summary>
    public static Quaternion BuildAimRotation(Vector3 direction, Vector3 fallbackForward)
    {
        if (direction.sqrMagnitude < 1e-6f)
            direction = fallbackForward.sqrMagnitude > 1e-6f ? fallbackForward : Vector3.forward;

        direction.Normalize();

        Vector3 right = Vector3.Cross(Vector3.up, direction);
        if (right.sqrMagnitude < 1e-6f)
            right = Vector3.Cross(fallbackForward, direction);
        if (right.sqrMagnitude < 1e-6f)
            return Quaternion.LookRotation(direction, Vector3.up);

        Vector3 up = Vector3.Cross(direction, right.normalized);
        return Quaternion.LookRotation(direction, up.normalized);
    }
}
