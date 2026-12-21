using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// DIM DECOY に攻撃を吸われた敵を、短時間だけ「バグらせる」。
///
/// <para>
/// <b>敵のマテリアルは触らない。</b>
/// 敵のメッシュを焼いたコピーを作り、そのコピーにだけグリッチ用シェーダーを貼って重ねる。
/// 元のレンダラーの共有マテリアルには一切書き込まないので、
/// 演出が途中で止まっても敵の見た目が壊れて残ることがない。
/// </para>
///
/// <para>
/// <b>セルの大きさは敵の体格から自動で決める。</b>
/// 固定値だと、小さい敵ではブロックが粗すぎ、大きい敵では肌理程度にしか見えない。
/// 敵の bounds の高さに対する比率で持つことで、比率1本で全敵に同じ粗さが出る。
/// 特別扱いしたい敵にだけ <see cref="EnemyDimGlitchProfile"/> を付けて上書きする。
/// </para>
///
/// 見せる順番は「敵が先、囮が後」。停止中はこのグリッチだけを見せ、
/// 囮の破砕（<see cref="PlayerDimDecoy"/>）は解放後に始まる。
/// 同時に出すと視線が割れて両方読めなくなるため。
///
/// 既存スクリプトは一切変更しない。Player に付けて使う。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(85)]
public sealed class EnemyDimGlitch : MonoBehaviour
{
    [Header("見た目")]
    [SerializeField]
    [Tooltip("未設定なら DIMAZE/Combat/DimGlitch を自動で探す。")]
    Shader glitchShader;

    [SerializeField]
    [Tooltip("バグったブロックの色。囮のホログラム（淡い青白）と分けること。"
        + " 同系色にすると『自分のもの』と『奪われた側』が画で分離しない。")]
    Color glitchColor = new(1f, 0.25f, 0.55f, 1f);

    [Header("粗さ（敵の体格から自動計算）")]
    [SerializeField]
    [Tooltip("ON: 敵の bounds の高さ × Cell Ratio でセルの大きさを決める。"
        + " OFF: Cell Size Fixed をそのまま使う。")]
    bool useAutoCellSize = true;

    [SerializeField, Range(0.01f, 0.4f)]
    [Tooltip("敵の高さに対するセルの比率。0.06 なら体を約16分割した粗さ。"
        + " 全敵に効く共通のつまみはここ。")]
    float cellRatio = 0.06f;

    [SerializeField, Range(0.005f, 0.5f)]
    [Tooltip("Use Auto Cell Size が OFF のときのセルの大きさ（m）。")]
    float cellSizeFixed = 0.075f;

    [SerializeField, Range(0f, 1f)]
    [Tooltip("敵の高さに対する横ずれ幅の比率。データが化けた感じの強さ。")]
    float sliceRatio = 0.09f;

    [SerializeField, Range(0f, 1f)]
    [Tooltip("消えるブロックの割合。バグ感の主成分。")]
    float dropAmount = 0.45f;

    [Header("時間")]
    [SerializeField, Min(0.05f)]
    [Tooltip("バグっている長さ（実時間）。停止（既定 0.08〜0.15秒）の中で完結させると"
        + " 『止まった世界で敵だけが壊れる』になる。")]
    float durationUnscaled = 0.22f;

    [SerializeField, Range(0f, 0.9f)]
    [Tooltip("最大の絵を保持する割合。0 だと1フレームしか最大が出ないので読めない。")]
    float holdRatio = 0.5f;

    [SerializeField, Range(0.1f, 3f)]
    [Tooltip("保持のあとの減衰の鋭さ。")]
    float decayPower = 1.2f;

    [Header("安全側の設定")]
    [SerializeField]
    [Tooltip("ON: 演出中だけ敵の元レンダラーを消す（ブロックの抜け落ちが見える）。"
        + " OFF: 元は出したままコピーを重ねるだけ。挙動が怪しいときはこちらへ。")]
    bool hideOriginalDuringGlitch = true;

    [SerializeField, Range(1, 32)]
    [Tooltip("焼くレンダラー数の上限。多パーツの敵で重くなるのを防ぐ。")]
    int maxRenderers = 12;

    [Header("デバッグ")]
    [SerializeField] bool enableDebugLog;

    readonly List<Renderer> hiddenOriginals = new();
    readonly List<GameObject> spawnedCopies = new();
    readonly List<Material> spawnedMaterials = new();
    readonly List<Mesh> spawnedMeshes = new();

    Coroutine routine;

    static Shader s_resolvedShader;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ProgressId = Shader.PropertyToID("_Progress");
    static readonly int CellSizeId = Shader.PropertyToID("_CellSize");
    static readonly int SliceStrengthId = Shader.PropertyToID("_SliceStrength");
    static readonly int SliceBandSizeId = Shader.PropertyToID("_SliceBandSize");
    static readonly int DropAmountId = Shader.PropertyToID("_DropAmount");

    void OnEnable()
    {
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += HandleJustSuccess;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= HandleJustSuccess;
        CleanUp();
    }

    void HandleJustSuccess(Transform dealerRoot)
    {
        // 最小版（2026-11-12 本人「吸ったとき敵の見た目がバグり散らかす」）: 吸われた敵のグリッチは出さない
        if (SpellEaterMinimalRules.Enabled)
            return;
        Transform enemyRoot = ResolveEnemyRoot(dealerRoot);
        if (enemyRoot == null)
        {
            Log("敵ルートが解決できなかったのでグリッチをスキップ。");
            return;
        }

        if (!EnsureShader())
            return;

        // 前回が残っていたら必ず戻してから始める。
        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
        }
        CleanUp();

        routine = StartCoroutine(CoGlitch(enemyRoot));
    }

    /// <summary>
    /// 攻撃してきた敵の本体。<c>.root</c> はダンジョン親になり得るので使わない。
    /// </summary>
    static Transform ResolveEnemyRoot(Transform dealerRoot)
    {
        if (dealerRoot == null)
            return null;

        // ?? は使わない（エディタの「偽の null」で親を探しに行かなくなる）。解決は吸収キャンセルと共通にする。
        Transform single = EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(dealerRoot);
        if (single != null && single != dealerRoot)
            return single;

        // 敵の本体が見つからないのに、子に複数の敵を抱えている＝部屋やダンジョンの親。
        // そのまま焼くと部屋じゅうの敵がグリッチするので、何もしない（2026-10-16）。
        if (dealerRoot.GetComponentsInChildren<EnemyCombatVitality>(true).Length > 1)
            return null;

        return single;
    }

    IEnumerator CoGlitch(Transform enemyRoot)
    {
        try
        {
            EnemyDimGlitchProfile profile = enemyRoot.GetComponentOrNull<EnemyDimGlitchProfile>()
                ?? enemyRoot.GetComponentInChildren<EnemyDimGlitchProfile>(true);

            float height = ResolveEnemyHeight(enemyRoot);

            float ratio = profile != null && profile.overrideCellRatio ? profile.cellRatio : cellRatio;
            float cell = useAutoCellSize
                ? Mathf.Clamp(height * ratio, 0.005f, 0.5f)
                : cellSizeFixed;

            float slice = profile != null && profile.overrideSliceRatio ? profile.sliceRatio : sliceRatio;
            float sliceMeters = Mathf.Clamp(height * slice, 0f, 1f);

            float drop = profile != null && profile.overrideDropAmount ? profile.dropAmount : dropAmount;
            Color color = profile != null && profile.overrideColor ? profile.color : glitchColor;
            float duration = profile != null && profile.overrideDuration
                ? profile.durationUnscaled
                : durationUnscaled;

            int made = BuildGlitchCopies(enemyRoot, color, cell, sliceMeters, drop);
            if (made == 0)
            {
                Log("焼けるレンダラーが無かった。");
                yield break;
            }

            Log($"グリッチ開始。root={enemyRoot.name} height={height:F2}m cell={cell:F3}m "
                + $"slice={sliceMeters:F3}m drop={drop:F2} copies={made} profile={(profile != null ? "有" : "無")}");

            duration = Mathf.Max(0.05f, duration);
            float hold = Mathf.Clamp01(holdRatio);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += GameplayWorldPause.DeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);

                // 最大を holdRatio ぶん保持してから落とす。
                // いきなり減衰させると最大の絵が1フレームしか出ず、何が起きたか読めない。
                float progress = t <= hold
                    ? 1f
                    : Mathf.Pow(1f - (t - hold) / Mathf.Max(1e-4f, 1f - hold), Mathf.Max(0.1f, decayPower));

                for (int i = 0; i < spawnedMaterials.Count; i++)
                {
                    Material material = spawnedMaterials[i];
                    if (material != null)
                        material.SetFloat(ProgressId, progress);
                }

                yield return null;
            }
        }
        finally
        {
            // 例外でも中断でも必ず元へ戻す。
            CleanUp();
            routine = null;
        }
    }

    /// <summary>敵のレンダラー bounds を合成した高さ。セルの大きさの基準にする。</summary>
    static float ResolveEnemyHeight(Transform enemyRoot)
    {
        Renderer[] renderers = enemyRoot.GetComponentsInChildren<Renderer>(true);
        bool has = false;
        Bounds combined = default;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled)
                continue;
            if (renderer.GetComponentInParent<Canvas>(true) != null)
                continue;

            if (!has)
            {
                combined = renderer.bounds;
                has = true;
            }
            else
            {
                combined.Encapsulate(renderer.bounds);
            }
        }

        if (!has)
            return 1.8f;

        // 高さが極端に小さい（横長の敵など）ときは最大辺で代用する。
        float height = combined.size.y;
        float longest = Mathf.Max(combined.size.x, Mathf.Max(combined.size.y, combined.size.z));
        if (height < longest * 0.4f)
            height = longest;

        return Mathf.Clamp(height, 0.2f, 20f);
    }

    int BuildGlitchCopies(Transform enemyRoot, Color color, float cell, float sliceMeters, float drop)
    {
        int made = 0;
        int cap = Mathf.Clamp(maxRenderers, 1, 32);

        SkinnedMeshRenderer[] skinned = enemyRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int i = 0; i < skinned.Length && made < cap; i++)
        {
            SkinnedMeshRenderer source = skinned[i];
            // forceRenderingOff: 別の演出（ウィザードの転移など）で姿を消している最中。コピーだけ浮かせない。
            if (source == null || !source.enabled || source.forceRenderingOff || source.sharedMesh == null)
                continue;
            if (source.GetComponentInParent<Canvas>(true) != null)
                continue;

            var baked = new Mesh { name = source.sharedMesh.name + "_DimGlitch" };
            // useScale は true。false だと「拡大済みの形」を焼いたうえに、コピーを親（拡大 32 倍など）の下に置くので
            // 二重に拡大される（ウィザードで 2.9m の体が 80m 以上になり、壁の青い破片のように画面を覆っていた。2026-10-19）。
            source.BakeMesh(baked, true);
            if (baked.vertexCount <= 0)
            {
                Destroy(baked);
                continue;
            }

            SpawnCopy(source.transform, baked, source.renderingLayerMask, color, cell, sliceMeters, drop);
            HideOriginal(source);
            made++;
        }

        MeshRenderer[] statics = enemyRoot.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < statics.Length && made < cap; i++)
        {
            MeshRenderer source = statics[i];
            if (source == null || !source.enabled || source.forceRenderingOff)
                continue;
            if (source.GetComponentInParent<Canvas>(true) != null)
                continue;

            var filter = source.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                continue;

            // 自分が生成したコピーを拾わない
            if (source.sharedMaterial != null && source.sharedMaterial.shader == s_resolvedShader)
                continue;

            Mesh snapshot = Instantiate(filter.sharedMesh);
            snapshot.name = filter.sharedMesh.name + "_DimGlitch";

            SpawnCopy(source.transform, snapshot, source.renderingLayerMask, color, cell, sliceMeters, drop);
            HideOriginal(source);
            made++;
        }

        return made;
    }

    void SpawnCopy(
        Transform sourceTransform,
        Mesh mesh,
        uint renderingLayerMask,
        Color color,
        float cell,
        float sliceMeters,
        float drop)
    {
        var go = new GameObject("DimGlitchCopy");

        // 敵に追従させる（スロー中も敵は少し動くので、置き去りにすると剥がれて見える）。
        go.transform.SetParent(sourceTransform, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;

        var renderer = go.AddComponent<MeshRenderer>();
        var material = new Material(s_resolvedShader) { name = "DimGlitchMat" };
        material.SetColor(BaseColorId, color);
        material.SetFloat(ProgressId, 1f);
        material.SetFloat(CellSizeId, cell);
        material.SetFloat(SliceStrengthId, sliceMeters);
        material.SetFloat(SliceBandSizeId, Mathf.Max(0.01f, cell * 1.6f));
        material.SetFloat(DropAmountId, drop);

        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.renderingLayerMask = renderingLayerMask;

        spawnedCopies.Add(go);
        spawnedMaterials.Add(material);
        spawnedMeshes.Add(mesh);
    }

    void HideOriginal(Renderer source)
    {
        if (!hideOriginalDuringGlitch || source == null || !source.enabled)
            return;

        source.enabled = false;
        hiddenOriginals.Add(source);
    }

    void CleanUp()
    {
        // 何があっても元のレンダラーは戻す。
        for (int i = 0; i < hiddenOriginals.Count; i++)
        {
            Renderer renderer = hiddenOriginals[i];
            if (renderer != null)
                renderer.enabled = true;
        }
        hiddenOriginals.Clear();

        for (int i = 0; i < spawnedCopies.Count; i++)
        {
            if (spawnedCopies[i] != null)
                Destroy(spawnedCopies[i]);
        }
        for (int i = 0; i < spawnedMaterials.Count; i++)
        {
            if (spawnedMaterials[i] != null)
                Destroy(spawnedMaterials[i]);
        }
        for (int i = 0; i < spawnedMeshes.Count; i++)
        {
            if (spawnedMeshes[i] != null)
                Destroy(spawnedMeshes[i]);
        }

        spawnedCopies.Clear();
        spawnedMaterials.Clear();
        spawnedMeshes.Clear();
    }

    bool EnsureShader()
    {
        if (s_resolvedShader != null)
            return true;

        if (glitchShader != null)
        {
            s_resolvedShader = glitchShader;
            return true;
        }

        s_resolvedShader = Shader.Find("DIMAZE/Combat/DimGlitch");
        if (s_resolvedShader != null)
            return true;

        Debug.LogError(
            $"[{nameof(EnemyDimGlitch)}] {name}: シェーダー 'DIMAZE/Combat/DimGlitch' が見つかりません。" +
            " S_DimGlitch.shader が Assets 内にあるか、Glitch Shader に直接割り当ててください。",
            this);
        return false;
    }

    void Log(string message)
    {
        if (!enableDebugLog)
            return;

        Debug.Log($"[EnemyDimGlitch] {message}", this);
    }
}
