using System;
using UnityEngine;

/// <summary>
/// 「今その相手をちゃんと見ているか」の共通判定。
///
/// 原神型（出来事で出す）のビートはどれも同じことを聞く ――
/// 近いか・画面に入っているか・壁越しではないか・今止めてよい場面か。
/// <see cref="GameplayGuideAttackWatcher"/> だけが持っていた判定を、
/// 鍵持ち／ロックオンのビートを足すにあたってここへ移した（2026-09-04）。
///
/// 数値の意味は元のコメントごと持ってきてある。半径と高さ差だけは
/// ビートごとに変えたいので引数にした。
/// </summary>
public static class GameplayGuideSightUtility
{
    /// <summary>遮蔽レイの始点。プレイヤー足元からの高さ。</summary>
    public const float PlayerEyeHeight = 1.35f;

    /// <summary>敵側の狙い点の高さ。専用の当たりが無い敵のフォールバック。</summary>
    public const float EnemyAimHeight = 1.35f;

    /// <summary>画面端の除外幅。端にわずかに映り込んだだけでは「見えている」と見なさない。</summary>
    const float ViewportMargin = 0.06f;

    static Transform cachedPlayer;

    /// <summary>
    /// 今このタイミングで画面を止めてよいか。
    /// 起床演出・会話・バックパック・システムメニュー・別のビート再生中はすべて除く。
    /// </summary>
    public static bool IsSafeMomentToInterrupt()
    {
        if (!GameSettings.GameplayGuideEnabled || GameplayGuideDirector.IsDebugSuppressed)
            return false;

        if (GameplayGuideDirector.IsPlaying || GameplayGuidePresentation.IsLocked)
            return false;

        // Gameplay 以外（Inventory / Dialogue / SystemMenu / 演出カメラ / 入場ロード）は出さない。
        return PlayerInputModeState.IsGameplay;
    }

    /// <summary>
    /// Player タグの生きた個体のルート。敵の一部も Player タグを持つ構成があるので、
    /// EnemyCombatVitality を持つものは除く。
    /// ルートを返すのは、遮蔽レイの自己除外（observerRoot）と視点高さの起点を
    /// LockOnSystem（transform.root を使う）と揃えるため。
    /// </summary>
    public static Transform ResolvePlayer()
    {
        if (cachedPlayer != null && cachedPlayer.gameObject.activeInHierarchy)
            return cachedPlayer;

        cachedPlayer = null;

        GameObject[] tagged = GameObject.FindGameObjectsWithTag("Player");
        for (int i = 0; i < tagged.Length; i++)
        {
            GameObject go = tagged[i];
            if (go == null || !go.activeInHierarchy)
                continue;
            if (go.CompareTag("Enemy") || go.GetComponentInParent<EnemyCombatVitality>() != null)
                continue;

            cachedPlayer = go.transform.root;
            break;
        }

        return cachedPlayer;
    }

    /// <summary>死亡中は何も出さない。リザルトの上にヒントが乗る事故を防ぐ。</summary>
    public static bool IsPlayerAlive(Transform player)
    {
        if (player == null)
            return false;

        Health health = player.GetComponentOrNull<Health>() ?? player.GetComponentInChildren<Health>(true);
        return health == null || !health.IsDead;
    }

    /// <summary>水平距離で測る。高さ差は別枠で切る（階段や段差で距離が伸びるのを避ける）。</summary>
    public static bool IsWithinRange(Vector3 playerPos, Vector3 targetPos, float radius, float maxHeightDelta)
    {
        if (Mathf.Abs(targetPos.y - playerPos.y) > maxHeightDelta)
            return false;

        Vector3 flat = targetPos - playerPos;
        flat.y = 0f;
        return flat.sqrMagnitude <= radius * radius;
    }

    public static bool IsOnScreen(Camera cam, Vector3 worldPos)
    {
        if (cam == null)
            return false;

        Vector3 vp = cam.WorldToViewportPoint(worldPos);
        if (vp.z <= 0f)
            return false;

        float min = ViewportMargin;
        float max = 1f - ViewportMargin;
        return vp.x >= min && vp.x <= max && vp.y >= min && vp.y <= max;
    }

    /// <summary>
    /// 条件を満たす敵を 1 体さがす。近い・画面内・壁越しでない、の 3 つを同時に満たすもの。
    ///
    /// Overlap ではなく生存 Vitality の総なめ。ダンジョン地形で Overlap バッファが
    /// 埋まって敵を取り逃す事故が LockOnSystem で実際に起きており、同じ轍を踏まない。
    /// 呼ぶのは 0.15 秒に1回、しかもビートが出るまでの一度きりなので、この頻度なら許容できる。
    /// </summary>
    /// <param name="filter">追加条件。null なら敵なら何でも。鍵持ちだけを見たいときに使う。</param>
    public static bool TryFindVisibleEnemy(
        Transform player,
        float radius,
        float maxHeightDelta,
        Predicate<EnemyCombatVitality> filter,
        out Transform enemyRoot)
    {
        enemyRoot = null;

        if (player == null || !IsPlayerAlive(player))
            return false;

        Camera cam = Camera.main;
        if (cam == null || !cam.isActiveAndEnabled)
            return false;

        Vector3 eye = player.position + Vector3.up * PlayerEyeHeight;

        EnemyCombatVitality[] vitals = UnityEngine.Object.FindObjectsByType<EnemyCombatVitality>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        for (int i = 0; i < vitals.Length; i++)
        {
            EnemyCombatVitality vitality = vitals[i];
            if (vitality == null || !vitality.isActiveAndEnabled || vitality.IsDead)
                continue;
            if (!vitality.gameObject.activeInHierarchy)
                continue;
            if (filter != null && !filter(vitality))
                continue;

            Transform root = CombatLockOnUtility.ResolveLockOnEnemyRootFromVitality(vitality, player);
            if (root == null)
                continue;

            if (!IsWithinRange(player.position, root.position, radius, maxHeightDelta))
                continue;

            Vector3 aim = CombatLockOnUtility.ResolveAimPoint(root, EnemyAimHeight);

            if (!IsOnScreen(cam, aim))
                continue;

            if (!CombatLineOfSightUtility.HasClearLineOfSight(
                    eye,
                    aim,
                    player,
                    root,
                    Physics.DefaultRaycastLayers))
            {
                continue;
            }

            enemyRoot = root;
            return true;
        }

        return false;
    }
}
