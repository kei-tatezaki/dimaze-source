using UnityEngine;

/// <summary>
/// 突進の見た目を「Inspector にプレハブを放り込むだけ」で差し替えられるようにする台。
///
/// コードで形を作ると、どうしても数式の見た目（左右対称・ソフトなグラデ）になり、
/// 手描きテクスチャの質感が出ない。ここは素材を差し替えて目で選ぶのが速い。
///
/// 3枠ある。
///   launch : 発射の瞬間に一度だけ出す（進行方向へ向ける）
///   during : 突進のあいだ体に付けておく（終わったら消す）
///   impact : 敵や壁に当たった位置に出す
///
/// 空の枠は何も出さない。1枠だけ試すこともできる。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerDashVfxRig : MonoBehaviour
{
    [Header("差し替え枠")]
    [Tooltip("発射の瞬間。進行方向へ向けて出す。")]
    [SerializeField] GameObject launchVfx;
    [Tooltip("突進中。体に追従させる。突進が終わると消える。")]
    [SerializeField] GameObject duringVfx;
    [Tooltip("命中・壁激突の位置に出す。")]
    [SerializeField] GameObject impactVfx;

    [Header("共通の置き方")]
    [Tooltip("足元からの高さ（m）。2D素材は足元だと埋まるので少し上げる。")]
    [SerializeField] float yOffset = 1f;
    [Tooltip("プレハブ全体の倍率。素材のスケールが合わないときに使う。")]
    [SerializeField, Min(0.01f)] float scale = 1f;
    [Tooltip("進行方向へ向ける。OFF ならプレハブの向きのまま。")]
    [SerializeField] bool alignToDashDirection = true;
    [Tooltip("カメラの方を向かせる。2D素材（板ポリ）はこれを ON にしないと横から見えなくなる。")]
    [SerializeField] bool billboardToCamera = true;
    [Tooltip("出したものを何秒で消すか。0 ならプレハブ側の寿命任せ。")]
    [SerializeField, Min(0f)] float autoDestroySeconds = 0.6f;
    [Tooltip("突進が終わったら launch も止める。OFF だと突進後もエフェクトが残る。")]
    [SerializeField] bool stopLaunchWhenDashEnds = true;
    [Tooltip("Transform の縮小に合わせて粒子の速度も縮める（scalingMode = Hierarchy）。"
        + " OFF だと形だけ縮んで、飛距離は素材のまま残る。")]
    [SerializeField] bool scaleParticleVelocity = true;
    [Tooltip("launch をプレイヤーに追従させる。"
        + " OFF だと発射した場所に置き去りになり、突進で離れると画面から消える。")]
    [SerializeField] bool parentLaunchToPlayer = true;
    [Tooltip("パーティクルを World シミュレーションから Local へ切り替える。"
        + " 追従させたいのに置き去りになる素材はここを ON にする。")]
    [SerializeField] bool forceLocalSimulation = true;

    static PlayerDashVfxRig _instance;
    GameObject _duringInstance;
    GameObject _launchInstance;

    void Awake() => _instance = this;

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void OnDisable() => EndDuringInternal();

    // ---- 外から呼ぶ入口 ----

    /// <summary>
    /// static 参照は「再生中のスクリプト再コンパイル」でリセットされ、
    /// 既に生きているオブジェクトの Awake は再実行されないため null のまま残る。
    /// そうなると入口が黙って何もしなくなり、原因が非常に追いにくい。
    /// 見つからなければ探し直す。
    /// </summary>
    static PlayerDashVfxRig ResolveInstance()
    {
        if (_instance != null)
            return _instance;

        _instance = FindFirstObjectByType<PlayerDashVfxRig>(FindObjectsInactive.Exclude);
        return _instance;
    }

    public static void PlayLaunch(Vector3 dashDirection)
    {
        PlayerDashVfxRig rig = ResolveInstance();
        if (rig == null)
            return;

        rig._launchInstance = rig.SpawnOneShot(
            rig.launchVfx,
            rig.transform.position,
            dashDirection,
            attachToPlayer: rig.parentLaunchToPlayer);
    }

    public static void BeginDuring(Vector3 dashDirection)
    {
        PlayerDashVfxRig rig = ResolveInstance();
        if (rig != null)
            rig.BeginDuringInternal(dashDirection);
    }

    public static void EndDuring()
    {
        PlayerDashVfxRig rig = ResolveInstance();
        if (rig != null)
            rig.EndDuringInternal();
    }

    public static void PlayImpact(Vector3 worldPosition, Vector3 dashDirection)
    {
        // 着弾は当たった場所に置き去りで正しい。追従させない。
        PlayerDashVfxRig rig = ResolveInstance();
        if (rig != null)
            rig.SpawnOneShot(rig.impactVfx, worldPosition, dashDirection, attachToPlayer: false);
    }

    // ---- 実処理 ----

    GameObject SpawnOneShot(GameObject prefab, Vector3 worldPosition, Vector3 dashDirection, bool attachToPlayer)
    {
        if (prefab == null)
            return null;

        GameObject go = attachToPlayer ? Instantiate(prefab, transform) : Instantiate(prefab);
        go.transform.position = worldPosition + Vector3.up * yOffset;
        go.transform.localScale = prefab.transform.localScale * scale;
        ApplyRotation(go.transform, dashDirection);

        PreparAndPlayParticles(go);

        if (autoDestroySeconds > 0f)
            Destroy(go, autoDestroySeconds);

        return go;
    }

    /// <summary>
    /// 素材によっては playOnAwake が OFF で、Instantiate しただけでは何も出ない。
    /// また renderMode が None のままのプレハブもあり、その場合は描画されない。
    /// 買ってきた素材をそのまま使えるよう、ここで面倒を見る。
    /// </summary>
    void PreparAndPlayParticles(GameObject root)
    {
        ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
        if (systems.Length == 0)
        {
            Debug.LogWarning(
                "[PlayerDashVfxRig] '" + root.name + "' に ParticleSystem がありません。", this);
            return;
        }

        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == null)
                continue;

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.enabled = true;

                // None は「描画しない」。素材側の設定漏れなのでビルボードへ倒す。
                if (renderer.renderMode == ParticleSystemRenderMode.None)
                    renderer.renderMode = ParticleSystemRenderMode.Billboard;
            }

            ParticleSystem.MainModule main = ps.main;

            // World シミュレーションのままだと、親に付けても粒子だけ置き去りになる。
            // 突進で本体が離れると画面外へ流れて「追従しない」ように見える。
            if (forceLocalSimulation && main.simulationSpace == ParticleSystemSimulationSpace.World)
                main.simulationSpace = ParticleSystemSimulationSpace.Local;

            // 既定の Local は「形は縮むが速度は縮まない」。
            // startSpeed=10 の素材は Transform を 0.07 にしても 9m 級に広がり続ける。
            // Hierarchy にすると速度・重力も一緒に縮み、scale が素直に効くようになる。
            if (scaleParticleVelocity)
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            ps.Clear(true);
            ps.Play(true);
        }
    }

    void BeginDuringInternal(Vector3 dashDirection)
    {
        EndDuringInternal();

        if (duringVfx == null)
            return;

        _duringInstance = Instantiate(duringVfx, transform);
        _duringInstance.transform.localPosition = Vector3.up * yOffset;
        _duringInstance.transform.localScale = duringVfx.transform.localScale * scale;
        ApplyRotation(_duringInstance.transform, dashDirection);
        PreparAndPlayParticles(_duringInstance);
    }

    void EndDuringInternal()
    {
        StopAndRelease(ref _duringInstance);

        if (stopLaunchWhenDashEnds)
            StopAndRelease(ref _launchInstance);
    }

    /// <summary>放出を止めて、残った粒が消えるだけの短い余韻を残してから破棄する。</summary>
    void StopAndRelease(ref GameObject instance)
    {
        if (instance == null)
            return;

        float tail = 0.35f;

        foreach (ParticleSystem ps in instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);

            tail = Mathf.Max(tail, ps.main.startLifetime.constantMax);
        }

        instance.transform.SetParent(null, true);
        Destroy(instance, Mathf.Min(tail, 0.8f));
        instance = null;
    }

    void ApplyRotation(Transform t, Vector3 dashDirection)
    {
        if (billboardToCamera)
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                // 2D 素材は板なので、カメラを向けないと真横から消える。
                t.rotation = Quaternion.LookRotation(t.position - cam.transform.position, Vector3.up);
                return;
            }
        }

        if (!alignToDashDirection)
            return;

        Vector3 dir = dashDirection;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f)
            return;

        t.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
    }
}
