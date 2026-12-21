using System;
using System.Collections;
using Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ゲームプレイは ThirdPersonFollowCamera、イベント演出は手置き <see cref="CinematicShotRig"/> を Brain で切り替える。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(65)]
public sealed class CinematicCameraDirector : MonoBehaviour
{
    const int GameplayPriority = 0;
    const int CinematicPriority = 40;

    [Header("Rig（シーン内 Main Camera へ Inspector で結線）")]
    [SerializeField] CinemachineBrain brain;
    [SerializeField] ThirdPersonFollowCamera gameplayCamera;

    [Header("共通")]
    [SerializeField, Min(0.05f)] float cinematicBlendSeconds = 0.55f;

    [Header("演出の終わり（ゲームプレイカメラへの戻り）")]
    [Tooltip("演出が終わってゲームプレイカメラへ戻すとき、この秒数かけてカメラを動かして繋ぐ。\n"
             + "0 で従来どおり即カット。暗転で畳む経路（スキップ・シーン遷移）には効かない。")]
    [SerializeField, Min(0f)] float returnBlendSeconds = 1.0f;

    [Tooltip("戻りの緩急（横軸 0..1 = 経過、縦軸 0..1 = 進み具合）。既定はゆっくり動き出してゆっくり止まる。")]
    [SerializeField] AnimationCurve returnBlendCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Tooltip("戻りの途中でカメラが壁の外へ出ないよう、主人公の頭から球で掃いて内側へ収める。")]
    [SerializeField] bool returnBlendAvoidWalls = true;

    bool busy;

    /// <summary>
    /// 戻りのブレンドの世代。外から打ち切る（<see cref="CancelCurrentShot"/> など）と進み、
    /// 走っていたブレンドはカメラに触らずに抜ける。
    /// </summary>
    int returnBlendGeneration;

    static readonly RaycastHit[] ReturnBlendHits = new RaycastHit[16];

    /// <summary>
    /// ゲームプレイカメラから演出カメラへ寄せるときの既定ブレンド秒数。
    /// 即カット（<c>cutToShotImmediately</c>）にした演出が、
    /// 尺の計算からこの秒数を差し引くために読む。
    /// </summary>
    public float CinematicBlendSeconds => cinematicBlendSeconds;

    /// <summary>演出の終わりにゲームプレイカメラへ戻すときの既定秒数。0 なら即カット。</summary>
    public float ReturnBlendSeconds => returnBlendSeconds;

    /// <summary>
    /// 手続きカメラ（<see cref="BossIntroCameraMove"/> など）に貸し出し中の Virtual Camera。
    /// Rig と違って <see cref="CinematicShotRig"/> の一括リセットに引っかからないので、
    /// 復帰処理で確実に降ろせるようここで覚えておく。
    /// </summary>
    CinemachineVirtualCamera proceduralVcam;

    public static bool IsBusy
    {
        get
        {
            CinematicCameraDirector director = TryResolve();
            return director != null && director.busy;
        }
    }

    /// <summary>演出 Rig が無いシーンでは null（エラーログなし）。</summary>
    public static CinematicCameraDirector TryResolve()
    {
        Scene active = SceneManager.GetActiveScene();
        if (active.IsValid())
        {
            foreach (GameObject root in active.GetRootGameObjects())
            {
                if (root == null)
                    continue;

                CinematicCameraDirector inScene = root.GetComponentInChildren<CinematicCameraDirector>(true);
                if (inScene != null)
                    return inScene;
            }
        }

        return FindFirstObjectByType<CinematicCameraDirector>(FindObjectsInactive.Include);
    }

    public static CinematicCameraDirector Resolve()
    {
        CinematicCameraDirector director = TryResolve();
        if (director == null)
        {
            Debug.LogError(
                "[CinematicCameraDirector] アクティブシーンに CinematicCameraRig がありません。"
                + " プレイヤー操作シーンへ Prefab を配置し、Main Camera の Brain / ThirdPersonFollowCamera を結線してください。",
                FindAnyObjectByType<SceneFlowCoordinator>());
        }

        return director;
    }

    void Awake()
    {
        BindSceneCameraReferencesIfNeeded();
        if (!ValidateRig())
            enabled = false;
    }

    /// <summary>ゲート通過など外部演出中にシネマ VC / Brain を止める。</summary>
    public void SuppressForExternalPassage()
    {
        returnBlendGeneration++;
        busy = false;
        RestoreGameplayCameraImmediate();
    }

    public static void SuppressCinematicCamerasForExternalPassage()
    {
        CinematicCameraDirector director = TryResolve();
        director?.SuppressForExternalPassage();

        CinematicShotRig[] shots = FindObjectsByType<CinematicShotRig>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < shots.Length; i++)
        {
            if (shots[i] != null)
                shots[i].ResetPriorities(GameplayPriority);
        }
    }

    public static void NotifyTransitionComplete()
    {
        CinematicCameraDirector director = Resolve();
        if (director == null)
            return;

        director.returnBlendGeneration++;
        director.BindSceneCameraReferencesIfNeeded();
        director.RestoreGameplayCameraImmediate();
        PlayerInputModeState.SetCinematicBlock(false);
        director.busy = false;
    }

    public void PlayPortalPassage(CinematicShotRig portalShot, Transform lookTarget, Action onReadyToTravel)
    {
        if (!enabled || lookTarget == null)
        {
            onReadyToTravel?.Invoke();
            return;
        }

        if (portalShot == null || !portalShot.IsConfigured)
        {
            onReadyToTravel?.Invoke();
            return;
        }

        portalShot.BindLookAt(lookTarget);
        StartCoroutine(CoPlayShotRig(portalShot, portalShot.SceneFadeLeadSeconds, onReadyToTravel));
    }

    /// <summary>
    /// ボス部屋入場などの場内演出を再生する。シーン遷移しないので暗転フェードは挟まない。
    /// 完了時に <paramref name="onComplete"/> を呼び、ゲームプレイカメラと入力を元に戻す。
    /// Rig が未設定・未構成の場合は即座に <paramref name="onComplete"/> を呼んで何もしない。
    /// </summary>
    /// <param name="introShot">Wide → Close の 2 台構成の演出リグ。</param>
    /// <param name="lookTarget">カメラの注視先（ボスの立ち位置など）。null なら Rig の設定に従う。</param>
    /// <param name="onComplete">演出完了コールバック。</param>
    /// <param name="cutToShotImmediately">
    /// true ならゲームプレイカメラからのブレンドを挟まず、1 フレーム目から演出カメラの絵にする。
    /// 落下登場のように「演出が始まった瞬間から見せたい」ものに使う。
    /// </param>
    /// <param name="overrideRigLookAt">
    /// true なら Rig の Inspector 設定を無視して <paramref name="lookTarget"/> を強制する。
    /// </param>
    /// <param name="holdWideUntil">
    /// 指定すると、これが true を返すまで Wide に居続け、<b>true になった瞬間から</b>
    /// 通常どおり wideHold → blendToClose → closeHold を進める。
    /// Wide の保持を「呼び出し側の出来事（1層ゲート到着の解放など）」に合わせたいとき用。
    /// 秒数の予測で延長すると、明転待ちなどのぶんだけ毎回ずれるのでこの形にしてある。
    /// null（既定）なら従来どおり即座に進む。ボス演出には影響しない。
    /// </param>
    /// <param name="holdWideTimeoutSeconds">
    /// <paramref name="holdWideUntil"/> を待つ上限（実時間）。呼び出し側が落ちて true が
    /// 返らなくなっても、カメラを握ったまま固まらないための保険。
    /// </param>
    /// <param name="holdLastShot">
    /// true なら尺を使い切っても Close の絵のまま止まり、ゲームプレイカメラへは戻さない
    /// （<paramref name="onComplete"/> は尺の終わりで呼ぶ）。呼び出し側が自分の区切り
    /// （アニメの終わりなど）で <see cref="BlendToGameplay"/> か <see cref="CancelCurrentShot"/> を呼んで返す。
    /// カメラとアニメの終わりが数フレームずれても、途中でゲームプレイカメラへ切り替わらない。
    /// </param>
    public void PlayBossIntro(
        CinematicShotRig introShot,
        Transform lookTarget,
        Action onComplete,
        bool cutToShotImmediately = false,
        bool overrideRigLookAt = false,
        Action onCutToClose = null,
        Func<bool> holdWideUntil = null,
        float holdWideTimeoutSeconds = 30f,
        bool holdLastShot = false)
    {
        if (!enabled || introShot == null || !introShot.IsConfigured)
        {
            onComplete?.Invoke();
            return;
        }

        if (lookTarget != null)
        {
            if (overrideRigLookAt)
                introShot.BindLookAtOverride(lookTarget);
            else
                introShot.BindLookAt(lookTarget);
        }

        StartCoroutine(CoPlayShotRig(
            introShot,
            0f,
            onComplete,
            cutToShotImmediately ? 0f : -1f,
            onCutToClose,
            holdWideUntil,
            holdWideTimeoutSeconds,
            holdLastShot));
    }

    /// <summary>
    /// 手続きカメラへ画を渡す。
    ///
    /// <para>
    /// <see cref="PlayBossIntro"/> は「据えた 2 台を順に上げる」再生器なので、
    /// カメラ自体がコードで動き続ける演出には使えない。こちらは Brain と入力の
    /// 面倒だけを見て、位置と向きの管理は呼び出し側に任せる。
    /// カットの割り方・尺・止め時は呼び出し側のコルーチンが決める。
    /// </para>
    ///
    /// <para>
    /// 終わったら必ず <see cref="EndProceduralShot"/> を呼ぶこと。呼ばないと
    /// 入力が塞がれたまま、ゲームプレイカメラも戻らない。
    /// </para>
    /// </summary>
    /// <param name="vcam">画を作る Virtual Camera。</param>
    /// <param name="openBlendSeconds">
    /// 0 ならゲームプレイカメラからブレンドせず、1 フレーム目から演出の絵になる。
    /// 暗転から始める登場演出は 0 でよい（ブレンド中の中途半端な絵を見せない）。
    /// </param>
    /// <returns>受け付けたら true。既に別の演出が走っていれば false。</returns>
    public bool BeginProceduralShot(CinemachineVirtualCamera vcam, float openBlendSeconds = 0f)
    {
        if (!enabled || vcam == null)
            return false;

        if (busy)
            return false;

        busy = true;
        proceduralVcam = vcam;

        PlayerInputModeState.SetCinematicBlock(true);

        // 手置きの Rig が残った Priority で割り込んでこないよう、先に全部降ろす。
        CinematicShotRig[] shots = FindObjectsByType<CinematicShotRig>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < shots.Length; i++)
            shots[i].ResetPriorities(GameplayPriority);

        BeginCinematicBrain(Mathf.Max(0f, openBlendSeconds));

        vcam.Priority = CinematicPriority + 2;
        return true;
    }

    /// <summary>手続きカメラから画を返す。ゲームプレイカメラと入力を元に戻す。</summary>
    /// <param name="snapBehindPlayer">
    /// true なら操作を返す時点でカメラを主人公の背面へ置き直す。
    /// 演出の最終ショットが斜めや横向きの場合、そのまま引き継ぐと
    /// 操作開始の瞬間に主人公が横を向いて立っているように見える。
    /// </param>
    public void EndProceduralShot(bool snapBehindPlayer = true)
    {
        returnBlendGeneration++;

        if (proceduralVcam != null)
        {
            proceduralVcam.Priority = GameplayPriority;
            proceduralVcam = null;
        }

        RestoreGameplayCameraImmediate();
        PlayerInputModeState.SetCinematicBlock(false);
        busy = false;

        if (snapBehindPlayer)
            SnapGameplayCameraBehindPlayer();
    }

    /// <summary>
    /// 演出カメラの今の絵から、操作開始時のゲームプレイカメラまで<b>カメラを動かして</b>繋ぎ、
    /// 着いたところで画と入力を返す。即カットの <see cref="EndProceduralShot"/> の代わりに使う。
    ///
    /// <para>
    /// 手続きカメラ（<see cref="BeginProceduralShot"/>）にも、<c>holdLastShot</c> で止めておいた
    /// <see cref="PlayBossIntro"/> にも使える。どちらでも「いま画面に出ている絵」から出発する。
    /// </para>
    ///
    /// <para>
    /// 行き先は追従カメラ自身に計算させる（壁判定込み）ので、着いた瞬間に段差は出ない。
    /// 途中は主人公の頭を中心に回り込むように動かす。まっすぐ補間すると、
    /// 顔の正面から背面へ戻るときにカメラが体を突き抜ける。
    /// </para>
    ///
    /// <para>
    /// 入力は<b>着いてから</b>返す。途中で主人公が動くと行き先がずれて、着いた瞬間に段差になるため。
    /// 返り値のコルーチンを待てば「操作が戻った瞬間」が分かる。
    /// </para>
    /// </summary>
    /// <param name="snapBehindPlayer">true なら行き先を主人公の背面にする（<see cref="EndProceduralShot"/> と同じ意味）。</param>
    /// <param name="seconds">繋ぐ秒数。負なら Inspector の <c>returnBlendSeconds</c>。0 なら即カット。</param>
    /// <returns>繋いでいる間のコルーチン。即カットで済んだとき・何も握っていなかったときは null。</returns>
    public Coroutine BlendToGameplay(bool snapBehindPlayer = true, float seconds = -1f)
    {
        if (!busy)
            return null;

        // 保持中・再生中のショットのコルーチンを止める。止めないと、
        // 後から Close の Priority を上げたり、尺の終わりで即カットの復帰を走らせたりする。
        StopAllCoroutines();

        float s = seconds < 0f ? returnBlendSeconds : seconds;
        if (!isActiveAndEnabled || s <= 0.001f)
        {
            EndProceduralShot(snapBehindPlayer);
            return null;
        }

        return StartCoroutine(CoBlendToGameplayAndRelease(s, snapBehindPlayer));
    }

    IEnumerator CoBlendToGameplayAndRelease(float seconds, bool snapBehindPlayer)
    {
        int generation = returnBlendGeneration + 1;
        yield return CoReturnBlend(seconds, snapBehindPlayer);

        // 途中で外から打ち切られたら、打ち切った側が後始末を済ませている。
        if (generation != returnBlendGeneration)
            yield break;

        PlayerInputModeState.SetCinematicBlock(false);
        busy = false;
    }

    /// <summary>
    /// いま画面に出ている絵 → ゲームプレイカメラの操作開始姿勢へ、<paramref name="seconds"/> かけて動かす。
    /// 着いたらゲームプレイカメラへ画を返す（入力と busy は呼び出し側が戻す）。
    /// </summary>
    IEnumerator CoReturnBlend(float seconds, bool snapBehindPlayer)
    {
        int generation = ++returnBlendGeneration;

        BindSceneCameraReferencesIfNeeded();
        Camera cam = gameplayCamera != null ? gameplayCamera.GetComponent<Camera>() : null;
        if (cam == null)
        {
            RestoreGameplayCameraImmediate();
            if (snapBehindPlayer)
                SnapGameplayCameraBehindPlayer();
            yield break;
        }

        Transform camTransform = cam.transform;

        // 出発点 = 前のフレームに Brain が出した絵（＝いま画面に映っている絵）。
        Vector3 startPos = camTransform.position;
        Quaternion startRot = camTransform.rotation;
        float startFov = cam.fieldOfView;

        // Brain を止める。止めないと LateUpdate で演出カメラの姿勢に書き戻される。
        // 演出カメラの Priority もここで降ろしておく（Brain を入れ直す経路で奪い返されないように）。
        CinematicShotRig[] shots = FindObjectsByType<CinematicShotRig>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < shots.Length; i++)
            shots[i].ResetPriorities(GameplayPriority);
        if (proceduralVcam != null)
            proceduralVcam.Priority = GameplayPriority;
        if (brain != null)
            brain.enabled = false;

        // 行き先 = 操作開始時のカメラ。追従カメラ自身に計算させる（壁判定込み）。
        // 追従カメラはまだ無効なので、書き込んだ姿勢はこのあと出発点で上書きされ、画面には出ない。
        gameplayCamera.RestoreFollowPoseAfterExternalCamera();
        if (snapBehindPlayer)
            gameplayCamera.SnapBehindTargetImmediate();

        Vector3 endPos = camTransform.position;
        Quaternion endRot = camTransform.rotation;
        float endFov = cam.fieldOfView;
        Vector3 pivot = gameplayCamera.GetFollowPivotWorld();
        Transform player = gameplayCamera.Target;

        camTransform.SetPositionAndRotation(startPos, startRot);
        cam.fieldOfView = startFov;

        // 向きは「見ている点」を補間して作る。回転を直接 Slerp すると、回り込みの途中で
        // 主人公から目線が外れて壁や床を見る瞬間ができる。
        Vector3 startLook = startPos + (startRot * Vector3.forward) * Mathf.Max(0.5f, Vector3.Distance(startPos, pivot));
        Vector3 endLook = endPos + (endRot * Vector3.forward) * Mathf.Max(0.5f, Vector3.Distance(endPos, pivot));

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            yield return null;

            if (generation != returnBlendGeneration)
                yield break;

            // 時間はヒットストップ等の影響を受けない実時間で数える。
            elapsed += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(elapsed / seconds);
            float k = returnBlendCurve != null && returnBlendCurve.length >= 2
                ? Mathf.Clamp01(returnBlendCurve.Evaluate(u))
                : u * u * (3f - 2f * u);

            Vector3 pos = OrbitLerp(pivot, startPos, endPos, k);

            // 両端はそれぞれ演出カメラ・追従カメラの位置そのものにしたいので、
            // 壁の押し戻しは途中だけ効かせる（端で効かせると着いた瞬間に段差が出る）。
            if (returnBlendAvoidWalls)
            {
                float w = Mathf.Clamp01(Mathf.Min(k, 1f - k) * 4f);
                if (w > 0f)
                    pos = Vector3.Lerp(pos, PullInsideWalls(pivot, pos, player), w);
            }

            Vector3 forward = Vector3.Lerp(startLook, endLook, k) - pos;
            Quaternion rot = forward.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(forward.normalized, Vector3.up)
                : Quaternion.Slerp(startRot, endRot, k);

            camTransform.SetPositionAndRotation(pos, rot);
            cam.fieldOfView = Mathf.Lerp(startFov, endFov, k);
        }

        // 着いた。追従カメラが計算した姿勢ぴったりに置いてから返す。
        camTransform.SetPositionAndRotation(endPos, endRot);
        cam.fieldOfView = endFov;

        RestoreGameplayCameraImmediate();
        if (snapBehindPlayer)
            SnapGameplayCameraBehindPlayer();
    }

    /// <summary>
    /// <paramref name="pivot"/> を中心に、方位角・仰角・距離を別々に補間する。
    /// 方位は近い回りを選ぶ。直線補間と違って、主人公を挟んだ 2 点の間でも体を突き抜けない。
    /// </summary>
    static Vector3 OrbitLerp(Vector3 pivot, Vector3 from, Vector3 to, float k)
    {
        Vector3 a = from - pivot;
        Vector3 b = to - pivot;
        float da = a.magnitude;
        float db = b.magnitude;
        if (da < 0.05f || db < 0.05f)
            return Vector3.Lerp(from, to, k);

        float yawA = Mathf.Atan2(a.x, a.z) * Mathf.Rad2Deg;
        float yawB = Mathf.Atan2(b.x, b.z) * Mathf.Rad2Deg;
        float pitchA = Mathf.Asin(Mathf.Clamp(a.y / da, -1f, 1f)) * Mathf.Rad2Deg;
        float pitchB = Mathf.Asin(Mathf.Clamp(b.y / db, -1f, 1f)) * Mathf.Rad2Deg;

        float yaw = yawA + (Mathf.DeltaAngle(yawA, yawB) * k);
        float pitch = Mathf.Lerp(pitchA, pitchB, k);
        float dist = Mathf.Lerp(da, db, k);

        Vector3 dir = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
        return pivot + (dir * dist);
    }

    /// <summary>主人公の頭から球で掃き、最初に当たった壁の手前まで引き寄せる。主人公自身は数えない。</summary>
    static Vector3 PullInsideWalls(Vector3 pivot, Vector3 pos, Transform player)
    {
        const float radius = 0.2f;
        const float skin = 0.05f;

        Vector3 delta = pos - pivot;
        float length = delta.magnitude;
        if (length < 1e-3f)
            return pos;

        Vector3 dir = delta / length;
        int count = Physics.SphereCastNonAlloc(
            pivot, radius, dir, ReturnBlendHits, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float nearest = length;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = ReturnBlendHits[i];
            if (hit.collider == null || hit.distance <= 0f)
                continue;

            Transform t = hit.collider.transform;
            if (player != null && (t == player || t.IsChildOf(player)))
                continue;

            if (hit.distance < nearest)
                nearest = hit.distance;
        }

        if (nearest >= length)
            return pos;

        return pivot + (dir * Mathf.Max(0f, nearest - skin));
    }

    /// <summary>
    /// 再生中の演出ショットを即座に打ち切り、ゲームプレイカメラと入力を元に戻す。
    /// スキップ可能な演出から呼ぶ。
    /// <para>
    /// 打ち切ると <c>onComplete</c> は呼ばれない。呼び出し側で後始末まで面倒を見ること。
    /// 単に busy を落とすだけだと、走り続けた内部コルーチンが後から
    /// Close の Priority を上げてカメラを奪い返してしまうため、コルーチンごと止める。
    /// </para>
    /// </summary>
    public void CancelCurrentShot()
    {
        if (!busy)
            return;

        returnBlendGeneration++;
        StopAllCoroutines();
        RestoreGameplayCameraImmediate();
        PlayerInputModeState.SetCinematicBlock(false);
        busy = false;
    }

    /// <summary>
    /// <see cref="PlayBossIntro"/> で再生したときの総再生秒数。
    /// 立ち上がりのブレンド（<c>cinematicBlendSeconds</c>）も含む。
    /// アニメーションの尺と突き合わせる用。
    /// </summary>
    public float GetShotRigTotalSeconds(CinematicShotRig shot)
    {
        if (shot == null)
            return 0f;

        return cinematicBlendSeconds
            + shot.WideHoldSeconds
            + shot.BlendToCloseSeconds
            + shot.CloseHoldSeconds;
    }

    void BindSceneCameraReferencesIfNeeded()
    {
        if (gameplayCamera == null)
            gameplayCamera = FindThirdPersonFollowCameraInOwnScene();

        if (brain == null && gameplayCamera != null)
        {
            Camera cam = gameplayCamera.GetComponent<Camera>();
            if (cam != null)
                brain = cam.GetComponent<CinemachineBrain>();
        }
    }

    ThirdPersonFollowCamera FindThirdPersonFollowCameraInOwnScene()
    {
        Scene scene = gameObject.scene;
        if (!scene.IsValid())
            return null;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root == null)
                continue;

            ThirdPersonFollowCamera follow = root.GetComponentInChildren<ThirdPersonFollowCamera>(true);
            if (follow != null)
                return follow;
        }

        return null;
    }

    bool ValidateRig()
    {
        BindSceneCameraReferencesIfNeeded();

        if (brain == null || gameplayCamera == null)
        {
            Debug.LogError(
                "[CinematicCameraDirector] Main Camera の Brain / ThirdPersonFollowCamera が未設定です。",
                this);
            return false;
        }

        brain.enabled = false;
        return true;
    }

    IEnumerator CoPlayShotRig(
        CinematicShotRig shot,
        float fadeLeadSeconds,
        Action onComplete,
        float openBlendSeconds = -1f,
        Action onCutToClose = null,
        Func<bool> holdWideUntil = null,
        float holdWideTimeoutSeconds = 30f,
        bool holdLastShot = false)
    {
        if (busy || shot == null || !shot.IsConfigured)
        {
            onComplete?.Invoke();
            yield break;
        }

        yield return CoPlayShotRigInternal(
            shot,
            fadeLeadSeconds,
            restoreGameplay: true,
            manageCinematicBlock: true,
            clearBusyOnFinish: true,
            openBlendSeconds: openBlendSeconds,
            onCutToClose: onCutToClose,
            holdWideUntil: holdWideUntil,
            holdWideTimeoutSeconds: holdWideTimeoutSeconds,
            holdAtEnd: holdLastShot);
        onComplete?.Invoke();
    }

    IEnumerator CoPlayShotRigInternal(
        CinematicShotRig shot,
        float fadeLeadSeconds,
        bool restoreGameplay,
        bool manageCinematicBlock,
        bool clearBusyOnFinish,
        float openBlendSeconds = -1f,
        Action onCutToClose = null,
        Func<bool> holdWideUntil = null,
        float holdWideTimeoutSeconds = 30f,
        bool holdAtEnd = false)
    {
        if (shot == null || !shot.IsConfigured)
            yield break;

        if (busy && clearBusyOnFinish)
            yield break;

        if (!busy)
            busy = true;
        if (manageCinematicBlock)
            PlayerInputModeState.SetCinematicBlock(true);
        float openBlend = openBlendSeconds < 0f ? cinematicBlendSeconds : Mathf.Max(0f, openBlendSeconds);

        shot.PrepareStaticVcams();
        shot.ResetPriorities(GameplayPriority);
        BeginCinematicBrain(openBlend);

        shot.WideVcam.Priority = CinematicPriority;

        // 呼び出し側の合図まで Wide に居続ける。合図の瞬間から先は従来と同じ尺で進む。
        if (holdWideUntil != null)
        {
            float waited = 0f;
            float limit = Mathf.Max(0f, holdWideTimeoutSeconds);
            while (!SafeInvoke(holdWideUntil) && waited < limit)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        yield return new WaitForSeconds(openBlend + shot.WideHoldSeconds);

        if (brain != null)
        {
            brain.m_DefaultBlend = new CinemachineBlendDefinition(
                CinemachineBlendDefinition.Style.EaseInOut,
                shot.BlendToCloseSeconds);
        }

        // 引き→寄りへ切り替わるまさにこの瞬間。
        // 体験版はここで打ち切るので、Priority を上げる前に知らせる。
        onCutToClose?.Invoke();

        shot.CloseVcam.Priority = CinematicPriority + 1;

        float closeDuration = shot.BlendToCloseSeconds + shot.CloseHoldSeconds;
        if (fadeLeadSeconds > 0f)
            closeDuration = Mathf.Max(0.05f, closeDuration - fadeLeadSeconds);

        yield return new WaitForSeconds(closeDuration);

        if (fadeLeadSeconds > 0f)
        {
            SceneTransitionScreenFade fade = SceneFlowCoordinator.Instance != null
                ? SceneFlowCoordinator.Instance.GetComponent<SceneTransitionScreenFade>()
                : null;
            if (fade == null)
                fade = FindFirstObjectByType<SceneTransitionScreenFade>(FindObjectsInactive.Include);

            if (fade != null)
                yield return fade.CoFadeOut();
        }

        // Close の絵のまま止めておく。画と入力は呼び出し側が
        // BlendToGameplay / CancelCurrentShot で返す（busy もそのとき落ちる）。
        if (holdAtEnd)
            yield break;

        if (restoreGameplay)
        {
            // 暗転で抜ける経路（ゲート通過）は画面が黒いので、動かして繋ぐ意味がない。
            if (fadeLeadSeconds <= 0f && returnBlendSeconds > 0.001f)
                yield return CoReturnBlend(returnBlendSeconds, snapBehindPlayer: false);
            else
                RestoreGameplayCameraImmediate();
        }

        if (manageCinematicBlock)
            PlayerInputModeState.SetCinematicBlock(false);

        if (clearBusyOnFinish)
            busy = false;
    }

    /// <summary>合図の判定で例外が出たら「合図あり」とみなして先へ進める（カメラを握ったまま固めない）。</summary>
    static bool SafeInvoke(Func<bool> predicate)
    {
        try
        {
            return predicate();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return true;
        }
    }

    void BeginCinematicBrain(float openBlendSeconds = -1f)
    {
        float blend = openBlendSeconds < 0f ? cinematicBlendSeconds : openBlendSeconds;

        BindSceneCameraReferencesIfNeeded();
        ApplyPlayerLockOnForCinematic(true);

        if (gameplayCamera != null)
        {
            gameplayCamera.SetFreezePoseWhileControlDisabled(true);
            gameplayCamera.SetControlEnabled(false);
            gameplayCamera.enabled = false;
        }

        if (brain != null)
        {
            brain.enabled = true;

            // 0 秒指定は「ブレンドせず即座に演出カメラの絵にする」。
            // ブレンドを挟むと、その最中はゲームプレイカメラ寄りの
            // 別方向を向いた絵になり、その間に落下と着地が終わってしまう。
            brain.m_DefaultBlend = blend <= 0.001f
                ? new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0f)
                : new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.EaseInOut, blend);
        }
    }

    /// <summary>
    /// ゲームプレイカメラをプレイヤーの背面へ強制的に置き直す。
    ///
    /// <para>
    /// 通常の復帰（<see cref="RestoreGameplayCameraImmediate"/>）は
    /// 演出カメラの向きをそのまま引き継ぐ。演出を最後まで見たときと途中でスキップしたときでは
    /// 引き継ぐ向きが違うため、操作開始時のカメラ位置が毎回変わってしまう。
    /// 「操作を返す時点では必ず背面」にしたい演出は、復帰のあとにこれを呼ぶ。
    /// </para>
    /// </summary>
    public void SnapGameplayCameraBehindPlayer()
    {
        BindSceneCameraReferencesIfNeeded();
        if (gameplayCamera == null)
            return;

        gameplayCamera.SnapBehindTargetImmediate();
    }

    void RestoreGameplayCameraImmediate()
    {
        CinematicShotRig[] allShots = FindObjectsByType<CinematicShotRig>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < allShots.Length; i++)
            allShots[i].ResetPriorities(GameplayPriority);

        // 手続きカメラは Rig ではないので、上の一括リセットでは降りない。
        // ここで降ろしておかないと、外部から打ち切られたときに Priority が残り、
        // Brain を入れ直した瞬間に演出カメラが画を奪い返す。
        if (proceduralVcam != null)
        {
            proceduralVcam.Priority = GameplayPriority;
            proceduralVcam = null;
        }

        if (brain != null)
            brain.enabled = false;

        BindSceneCameraReferencesIfNeeded();
        // 演出開始で止めたロックオン（視点リセット）の入力をここで戻す。
        // 以前は戻す処理が無く、ダンジョン入場の演出のあと InputEnabled=false のままになっていた（10/1）。
        ApplyPlayerLockOnForCinematic(false);
        if (gameplayCamera == null)
            return;

        // LateUpdate より先に距離を戻す。enabled=true の OnEnable より前に Restore する。
        if (gameplayCamera.enabled)
            gameplayCamera.enabled = false;

        gameplayCamera.SetFreezePoseWhileControlDisabled(false);
        gameplayCamera.SetControlEnabled(true);
        gameplayCamera.RestoreFollowPoseAfterExternalCamera();
        gameplayCamera.enabled = true;

        Camera cam = gameplayCamera.GetComponent<Camera>();
        if (cam != null && !cam.enabled)
            cam.enabled = true;

        GameViewFallbackCamera.Refresh();
    }

    /// <summary>
    /// 演出中はプレイヤーの視点リセット入力を止める。
    /// 保持ターゲットは無くなったので「解除」ではなく入力を殺すだけでよい。
    /// </summary>
    void ApplyPlayerLockOnForCinematic(bool cinematicActive)
    {
        Tageto.EnemyViewResetSystem viewReset = ResolvePlayerViewResetSystem();
        if (viewReset == null)
            return;

        viewReset.SetInputEnabled(!cinematicActive);
    }

    Tageto.EnemyViewResetSystem ResolvePlayerViewResetSystem()
    {
        BindSceneCameraReferencesIfNeeded();
        if (gameplayCamera != null && gameplayCamera.Target != null)
        {
            Tageto.EnemyViewResetSystem onTarget = gameplayCamera.Target.GetComponentOrNull<Tageto.EnemyViewResetSystem>()
                ?? gameplayCamera.Target.GetComponentInChildren<Tageto.EnemyViewResetSystem>(true);
            if (onTarget != null)
                return onTarget;
        }

        return FindFirstObjectByType<Tageto.EnemyViewResetSystem>(FindObjectsInactive.Exclude);
    }
}
