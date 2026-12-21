using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 壁・床・オブジェクトなど「ダメージ対象ではないもの」に攻撃が当たったときに、
/// 材質（<see cref="SurfaceType"/>）に応じたエフェクトと SE を出す共通の入口。
///
/// 呼び出し側は当たったコライダーと攻撃者の位置を渡すだけでよく、
/// 材質判定・接触点の解決・出しすぎ防止はここでまとめて面倒を見る。
/// </summary>
public static class SurfaceImpactSystem
{
    struct RecentImpact
    {
        public float UnscaledTime;
        public Vector3 Position;
    }

    static SurfaceImpactLibrary s_library;
    static bool s_libraryLookupDone;
    static bool s_warnedMissingLibrary;

    static readonly Dictionary<int, RecentImpact> s_recentImpacts = new();
    static readonly Queue<GameObject> s_liveEffects = new();
    static readonly RaycastHit[] s_normalProbeBuffer = new RaycastHit[8];
    static float s_nextPruneUnscaledTime;

    /// <summary>使用中の設定表。未設定なら Resources から自動ロードする。</summary>
    public static SurfaceImpactLibrary Library
    {
        get
        {
            if (s_library == null && !s_libraryLookupDone)
            {
                s_libraryLookupDone = true;
                s_library = Resources.Load<SurfaceImpactLibrary>(SurfaceImpactLibrary.ResourcesFileName);
            }

            return s_library;
        }
    }

    /// <summary>設定表を差し替える（テストや、ダンジョンごとに切り替えたい場合）。</summary>
    public static void OverrideLibrary(SurfaceImpactLibrary library)
    {
        s_library = library;
        s_libraryLookupDone = true;
        s_warnedMissingLibrary = false;
    }

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    static void ResetEditorCacheHook()
    {
        UnityEditor.EditorApplication.playModeStateChanged += state =>
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
                ResetRuntimeState();
        };
    }
#endif

    static void ResetRuntimeState()
    {
        s_recentImpacts.Clear();
        s_liveEffects.Clear();
        s_libraryLookupDone = false;
        s_library = null;
        s_warnedMissingLibrary = false;
    }

    /// <summary>
    /// このコライダーが「壁など、エフェクトを出してよい環境物」かどうか。
    /// 敵・味方・プレイヤー本体、トリガー判定、対象外レイヤーは false。
    /// </summary>
    public static bool IsImpactableSurface(Collider collider, Transform attackerRoot = null)
    {
        if (collider == null || !collider.gameObject.activeInHierarchy)
            return false;

        SurfaceImpactLibrary library = Library;
        if (library == null)
            return false;

        if (library.IgnoreTriggerColliders && collider.isTrigger)
            return false;

        if ((library.EnvironmentLayers.value & (1 << collider.gameObject.layer)) == 0)
            return false;

        Transform root = collider.transform.root;
        if (attackerRoot != null && root == attackerRoot)
            return false;

        // キャラクター（敵・味方・プレイヤー）はダメージ側の演出に任せる。
        if (collider.GetComponentInParent<Health>() != null)
            return false;
        if (collider.GetComponentInParent<BodyPart>() != null)
            return false;
        if (collider.GetComponentInParent<CharacterController>() != null)
            return false;
        if (collider.GetComponentInParent<PotCrusherCore.PotBreakable>() != null)
            return false;

        // 壺の破片・落とし物など、物理で転がっているものは「壁」ではない。
        // 破片は PotBreakable を持たない別プレハブとして生成されるので、
        // 上のチェックだけでは素通りしてしまい、剣を振るたびに大量に鳴っていた。
        if (library.IgnoreLoosePhysicsDebris)
        {
            Rigidbody body = collider.attachedRigidbody;
            if (body != null && !body.isKinematic)
                return false;
        }

        SurfaceType surface = SurfaceType.FindFor(collider);
        if (surface != null)
            return surface.SpawnImpactEffects;

        return library.SpawnOnUntaggedSurfaces;
    }

    /// <summary>
    /// 当たったコライダーに対して、接触点を推定してヒットエフェクトを出す。
    /// </summary>
    /// <param name="collider">当たった相手のコライダー。</param>
    /// <param name="sourceCenter">攻撃側の中心（剣のヒットボックス中心・拳の位置など）。接触点と法線の推定に使う。</param>
    /// <param name="strength">ヒットの強さ。</param>
    /// <param name="attackerRoot">攻撃者のルート。自分自身への誤ヒットを弾くのに使う。</param>
    /// <returns>エフェクトを出したら true。</returns>
    public static bool TryPlay(
        Collider collider,
        Vector3 sourceCenter,
        SurfaceImpactStrength strength = SurfaceImpactStrength.Normal,
        Transform attackerRoot = null)
    {
        if (!IsImpactableSurface(collider, attackerRoot))
            return false;

        ResolveContact(collider, sourceCenter, out Vector3 point, out Vector3 normal);
        return PlayAt(collider, point, normal, strength);
    }

    /// <summary>接触点と法線が既に分かっているとき用（Raycast のヒット結果など）。</summary>
    public static bool TryPlayAtHit(
        RaycastHit hit,
        SurfaceImpactStrength strength = SurfaceImpactStrength.Normal,
        Transform attackerRoot = null)
    {
        if (!IsImpactableSurface(hit.collider, attackerRoot))
            return false;

        return PlayAt(hit.collider, hit.point, hit.normal, strength);
    }
    /// <summary>
    /// 踏ん張り・ずり足用。接触点の求め方は同じだが、地面に沿って広がる
    /// <c>braceEffectPrefab</c> を優先して出す（未設定なら従来のヒットエフェクト）。
    /// </summary>
    public static bool TryPlayBraceAtHit(
        RaycastHit hit,
        SurfaceImpactStrength strength = SurfaceImpactStrength.Normal,
        Transform attackerRoot = null)
    {
        if (!IsImpactableSurface(hit.collider, attackerRoot))
            return false;

        return PlayAt(hit.collider, hit.point, hit.normal, strength, brace: true);
    }


    /// <summary>
    /// 判定済みの接触点にエフェクトを出す。フィルタは通した前提。
    /// </summary>
    public static bool PlayAt(
        Collider collider,
        Vector3 point,
        Vector3 normal,
        SurfaceImpactStrength strength = SurfaceImpactStrength.Normal,
        bool brace = false)
    {
        // 再生中以外では出さない。エディットモードだと Destroy() が効かず、
        // エフェクトや SE 用の一時オブジェクトがシーンに残り続けてしまうため。
        if (!Application.isPlaying)
            return false;

        SurfaceImpactLibrary library = Library;
        if (library == null)
        {
            WarnMissingLibraryOnce();
            return false;
        }

        if (!PassesSpamGuard(collider, point, library))
            return false;

        SurfaceType surface = SurfaceType.FindFor(collider);
        SurfaceKind kind = surface != null ? surface.Kind : SurfaceKind.Default;

        SurfaceImpactLibrary.Entry entry = library.Resolve(kind);
        if (entry == null)
            return false;

        if (normal.sqrMagnitude < 1e-6f)
            normal = Vector3.up;
        else
            normal.Normalize();

        bool heavy = strength == SurfaceImpactStrength.Heavy;

        // 踏ん張り専用プレハブがあれば最優先。無ければ従来の強／通常プレハブ。
        bool useBracePrefab = brace && entry.braceEffectPrefab != null;
        GameObject prefab;
        if (useBracePrefab)
            prefab = entry.braceEffectPrefab;
        else if (heavy && entry.heavyEffectPrefab != null)
            prefab = entry.heavyEffectPrefab;
        else
            prefab = entry.effectPrefab;

        float scale = Mathf.Max(0f, entry.effectScale);
        if (!useBracePrefab)
        {
            // 専用プレハブは踏ん張り用に調整済みなので、強ヒット倍率はかけない。
            if (heavy && entry.heavyEffectPrefab == null)
                scale *= Mathf.Max(0f, entry.heavyScaleMultiplier);
            else if (strength == SurfaceImpactStrength.Light)
                scale *= 0.7f;
        }


        if (surface != null)
            scale *= surface.EffectScaleMultiplier;

        Vector3 spawnPoint = point + normal * entry.surfaceOffset;
        bool spawnedAnything = false;

        if (prefab != null && scale > 0.0001f)
        {
            Quaternion rotation = Quaternion.LookRotation(normal, ResolveUpForNormal(normal));
            GameObject effect = VfxPrefabUtility.Instantiate(prefab, spawnPoint, rotation);
            if (effect != null)
            {
                if (!Mathf.Approximately(scale, 1f))
                    effect.transform.localScale *= scale;

                if (entry.lifetimeSeconds > 0f)
                    Object.Destroy(effect, entry.lifetimeSeconds);

                TrackLiveEffect(effect, library);
                spawnedAnything = true;
            }
        }

        AudioClip clip = PickClip(entry, strength);
        if (clip != null)
        {
            CombatOneShotAudio.PlayAtPoint(
                clip,
                spawnPoint,
                // 踏ん張りは 1 回のノックバックで数回鳴るので、単発ヒットより控えめにする。
                entry.volume * (heavy ? 1.15f : 1f) * (brace ? 0.8f : 1f),
                entry.pitchMin,
                entry.pitchMax);
            spawnedAnything = true;
        }

        return spawnedAnything;
    }

    static Vector3 ResolveUpForNormal(Vector3 normal)
    {
        // 法線が真上/真下に近いと LookRotation の up と平行になって崩れるので逃がす。
        return Mathf.Abs(Vector3.Dot(normal, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
    }

    /// <summary>
    /// ヒット強度に対応するクリップを選ぶ。強度別の枠が空なら通常クリップにフォールバックする。
    /// 同じクリップが連続しないよう、候補が 2 つ以上あるときは直前と違うものを選び直す。
    /// </summary>
    static AudioClip PickClip(SurfaceImpactLibrary.Entry entry, SurfaceImpactStrength strength)
    {
        AudioClip[] pool = entry.ResolveClips(strength);
        if (pool == null || pool.Length == 0)
            return null;

        for (int attempt = 0; attempt < 6; attempt++)
        {
            AudioClip clip = pool[Random.Range(0, pool.Length)];
            if (clip == null)
                continue;
            // 候補が 1 つしかないときは繰り返しを許す（Unity 側のピッチ揺らぎに任せる）。
            if (pool.Length > 1 && clip == lastPickedClip)
                continue;
            lastPickedClip = clip;
            return clip;
        }

        for (int i = 0; i < pool.Length; i++)
        {
            if (pool[i] != null)
            {
                lastPickedClip = pool[i];
                return pool[i];
            }
        }

        return null;
    }

    /// <summary>直前に鳴らしたクリップ。同じ音が 2 連続しないようにするためだけに保持する。</summary>
    static AudioClip lastPickedClip;

    /// <summary>
    /// 攻撃側の中心から見た接触点と面の向きを求める。
    /// ClosestPoint で当たり位置を出し、そこへ Raycast して正確な法線を拾う。
    /// </summary>
    public static void ResolveContact(
        Collider collider,
        Vector3 sourceCenter,
        out Vector3 point,
        out Vector3 normal)
    {
        // 非凸 MeshCollider と Terrain は ClosestPoint が使えない（エラーになる）ので、
        // AABB 上の最近点で代用してから Raycast で詰める。
        point = SupportsClosestPoint(collider)
            ? collider.ClosestPoint(sourceCenter)
            : collider.ClosestPointOnBounds(sourceCenter);

        normal = sourceCenter - point;

        // sourceCenter がコライダー内部にあると最近点が sourceCenter 自身になるので、
        // その場合は中心から外向きに取り直す。
        if (normal.sqrMagnitude < 1e-6f)
        {
            normal = sourceCenter - collider.bounds.center;
            if (normal.sqrMagnitude < 1e-6f)
                normal = Vector3.up;
        }

        normal.Normalize();

        // 1) 推定した接触点の少し外側から面へ撃ち、正確な位置と法線を取る。
        if (TryRefineContact(collider, point + normal * 0.6f, -normal, 1.2f, ref point, ref normal))
            return;

        // 2) 外れたら（非凸メッシュで AABB 上の点が面から離れているとき）、
        //    攻撃側からコライダーの中心へ向けて撃ち直す。
        Vector3 toCenter = collider.bounds.center - sourceCenter;
        float distance = toCenter.magnitude;
        if (distance < 1e-4f)
            return;

        float reach = distance + collider.bounds.extents.magnitude;
        TryRefineContact(collider, sourceCenter, toCenter / distance, reach, ref point, ref normal);
    }

    static bool TryRefineContact(
        Collider collider,
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        ref Vector3 point,
        ref Vector3 normal)
    {
        int count = Physics.RaycastNonAlloc(
            origin,
            direction,
            s_normalProbeBuffer,
            maxDistance,
            ~0,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            if (s_normalProbeBuffer[i].collider != collider)
                continue;

            point = s_normalProbeBuffer[i].point;
            normal = s_normalProbeBuffer[i].normal;
            return true;
        }

        return false;
    }

    /// <summary><see cref="Collider.ClosestPoint"/> が使えるコライダーか。</summary>
    static bool SupportsClosestPoint(Collider collider)
    {
        if (collider is MeshCollider mesh)
            return mesh.convex;

        return collider is not TerrainCollider;
    }

    static bool PassesSpamGuard(Collider collider, Vector3 point, SurfaceImpactLibrary library)
    {
        if (collider == null)
            return false;

        float now = Time.unscaledTime;
        PruneRecentImpactsIfNeeded(now, library);

        int id = collider.GetInstanceID();
        if (s_recentImpacts.TryGetValue(id, out RecentImpact previous))
        {
            bool tooSoon = now - previous.UnscaledTime < library.SameColliderCooldownSeconds;
            bool tooClose = (point - previous.Position).sqrMagnitude
                            < library.SameColliderMinDistance * library.SameColliderMinDistance;
            if (tooSoon && tooClose)
                return false;
        }

        s_recentImpacts[id] = new RecentImpact { UnscaledTime = now, Position = point };
        return true;
    }

    static void PruneRecentImpactsIfNeeded(float now, SurfaceImpactLibrary library)
    {
        if (now < s_nextPruneUnscaledTime)
            return;

        s_nextPruneUnscaledTime = now + 5f;

        float keepWindow = Mathf.Max(1f, library.SameColliderCooldownSeconds * 8f);
        List<int> stale = null;
        foreach (KeyValuePair<int, RecentImpact> pair in s_recentImpacts)
        {
            if (now - pair.Value.UnscaledTime <= keepWindow)
                continue;
            stale ??= new List<int>();
            stale.Add(pair.Key);
        }

        if (stale == null)
            return;

        for (int i = 0; i < stale.Count; i++)
            s_recentImpacts.Remove(stale[i]);
    }

    static void TrackLiveEffect(GameObject effect, SurfaceImpactLibrary library)
    {
        s_liveEffects.Enqueue(effect);

        int limit = library.MaxConcurrentEffects;
        while (s_liveEffects.Count > limit)
        {
            GameObject oldest = s_liveEffects.Dequeue();
            if (oldest != null)
                Object.Destroy(oldest);
        }
    }

    static void WarnMissingLibraryOnce()
    {
        if (s_warnedMissingLibrary)
            return;
        s_warnedMissingLibrary = true;
        Debug.LogWarning(
            "[SurfaceImpactSystem] SurfaceImpactLibrary が見つかりません。"
            + " Resources フォルダに 'SurfaceImpactLibrary.asset' を置いてください"
            + "（メニュー: Tools → RogueAI → 材質ヒットエフェクトを生成）。");
    }
}
