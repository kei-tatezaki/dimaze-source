using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 奪ったスキルを、プレイヤーの体に「敵の部位」として生やす。
///
/// 狙いは、持ち物を UI ではなく体で見せること。
/// ホイールの4枠に入っているだけだと外から何も見えないが、体に生えていれば
/// 静止画1枚で「こいつ敵の寄せ集めになっている」が伝わる。
///
/// 配置は完全ランダム（ボーンをランダムに選び、その周りにランダムなオフセット）。
/// 固定ソケット方式にすると枠を使い切った時点で増やせなくなるため。
///
/// 生えている数は「スキルの総ストック数」に同期する。
/// 奪えば増え、撃って消費すれば減る。売却で抜き取る演出も、この同期に乗せられる。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerStolenPartGrowth : MonoBehaviour
{
    [Header("生やすもの")]
    [Tooltip("部位のプレハブ。未設定ならプリミティブで代用する（プロトタイプ用）。")]
    [SerializeField] GameObject[] partPrefabs;

    [Header("配置")]
    // 配置はボーン位置そのもの。オフセットは持たない。
    // 体にめり込む・貫通するのは許容する（そのほうが「生えている」感じが出る）。
    [Tooltip("部位のスケール範囲。プレイヤーの体の高さ（約1.8m）に対する比率。"
        + " 0.15〜0.30 で 27〜54cm 相当。")]
    [SerializeField, Range(0.02f, 0.8f)] float partScaleMin = 0.15f;
    [SerializeField, Range(0.02f, 0.8f)] float partScaleMax = 0.3f;

    [Header("生え方")]
    [Tooltip("生えるまでの時間（秒・実時間）。0 で即座に出現。")]
    [SerializeField, Min(0f)] float growSeconds = 0.35f;
    [Tooltip("灰になって消えるまでの時間（秒・実時間）。縮むのではなく溶ける。")]
    [SerializeField, Min(0f)] float shrinkSeconds = 0.45f;

    [Header("生えやすくするボーン")]
    [Tooltip("名前にこれらを含むボーンは、抽選リストに weight 回ぶん入れて出やすくする。"
        + " 頭はボーンが1本しかないので、そのままだと 1/41 でしか生えない。")]
    [SerializeField]
    string[] preferredBoneNameHints = { "head", "neck", "chest", "spine", "shoulder" };
    [Tooltip("上のボーンを何倍出やすくするか。")]
    [SerializeField, Range(1, 12)] int preferredBoneWeight = 6;

    [Tooltip("ボーン位置からのばらつき（m・ワールド）。"
        + " 頭のように1本しかないボーンでも、複数生やしたときに同じ場所に重ならないようにする。"
        + " 大きくしすぎると浮くので、体の厚みの半分くらいまで。")]
    [SerializeField, Range(0f, 0.3f)] float boneSpreadRadius = 0.09f;

    [Header("生やさないボーン")]
    [Tooltip("名前にこれらを含むボーンは対象外。小文字で部分一致。"
        + " 髪は揺れる上にボーン原点が毛先寄りなので、付けると頭から離れて泳ぐ。"
        + " 顔のフェイシャルリグも密すぎて、放置すると顔だらけになる。")]
    [SerializeField]
    string[] excludedBoneNameHints =
    {
        "hair", "eye", "brow", "lip", "mouth", "teeth", "tongue", "hitomi",
        "ik", "ctrl", "control", "target", "pole", "twist",
    };

    [Header("上限")]
    [Tooltip("見た目が潰れないための保険。0 で無制限。")]
    [SerializeField, Min(0)] int maxParts = 40;

    [Header("デバッグ")]
    [SerializeField] bool logChanges;

    static PlayerStolenPartGrowth _instance;

    readonly List<PlayerStolenPartInstance> _parts = new();
    float _bodyHeight = 1.8f;

    public static PlayerStolenPartGrowth Instance => _instance;

    void Awake()
    {
        _instance = this;
        CacheBodyBones();
    }

    void OnEnable()
    {
        PlayerSkillRegistry.SkillsChanged += OnSkillsChanged;
        SyncToRegistry();
    }

    void OnDisable()
    {
        PlayerSkillRegistry.SkillsChanged -= OnSkillsChanged;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void OnSkillsChanged() => SyncToRegistry();

    /// <summary>スキルの総ストック数に、生えている数を合わせる。</summary>
    public void SyncToRegistry()
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
            return;

        int total = 0;
        for (int i = 0; i < 4; i++)
        {
            if (registry.GetWheelSkillAt(i) == null)
                continue;

            total += Mathf.Max(0, registry.GetStockAt(i));
        }

        if (maxParts > 0)
            total = Mathf.Min(total, maxParts);

        SetPartCount(total);
    }

    void SetPartCount(int target)
    {
        PruneDeadParts();

        int alive = CountGrowing();
        if (alive == target)
            return;

        if (logChanges)
            Debug.Log($"[PlayerStolenPartGrowth] parts {alive} → {target}", this);

        while (alive < target)
        {
            GrowOne();
            alive++;
        }

        while (alive > target)
        {
            ShrinkOne();
            alive--;
        }
    }

    int CountGrowing()
    {
        int n = 0;
        for (int i = 0; i < _parts.Count; i++)
        {
            if (_parts[i] != null && !_parts[i].IsShrinking)
                n++;
        }

        return n;
    }

    void PruneDeadParts()
    {
        for (int i = _parts.Count - 1; i >= 0; i--)
        {
            if (_parts[i] == null)
                _parts.RemoveAt(i);
        }
    }

    void GrowOne()
    {
        // ボーンの位置にそのまま生やす。
        //
        // メッシュ頂点から生やす方式もあるが、髪・まつげ・装飾など
        // 体から突き出しているメッシュの頂点を拾うと空中に出る。
        // ボーンは必ず体の内側にあるので、原理的に浮かない。
        // 多少めり込む・貫通するのは許容する（そのほうが「生えている」感じが出る）。
        Transform bone = PickBodyBone();
        if (bone == null)
            return;

        GameObject go = CreatePartObject();
        go.transform.SetParent(bone, worldPositionStays: false);

        // ばらつきはワールド座標で足す。localPosition に入れるとボーンのスケール
        // （このリグは 100 倍）が掛かって桁が変わる。
        go.transform.position = bone.position + Random.insideUnitSphere * boneSpreadRadius;

        // 体の中心軸から外向きに立てる。
        Vector3 outward = bone.position - ResolveBodyAxisPoint(bone.position);
        outward.y = 0f;
        if (outward.sqrMagnitude < 1e-4f)
            outward = bone.position - transform.position;
        if (outward.sqrMagnitude < 1e-4f)
            outward = Vector3.up;

        go.transform.rotation = Quaternion.FromToRotation(Vector3.up, outward.normalized)
            * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

        // 欲しいのはワールドでの大きさ。localScale はボーンのスケールが乗るので、
        // そのまま入れるとリグの倍率ぶん巨大化する（このプレイヤーはボーンが 100 倍）。
        float worldScale = _bodyHeight * Random.Range(partScaleMin, partScaleMax);
        float localScale = worldScale / GetBoneScale(bone);

        var part = go.AddComponent<PlayerStolenPartInstance>();
        part.Configure(localScale, growSeconds, shrinkSeconds);

        _parts.Add(part);
    }

    void ShrinkOne()
    {
        // 新しいものから抜く（最後に奪ったものが最初に出ていく）。
        for (int i = _parts.Count - 1; i >= 0; i--)
        {
            PlayerStolenPartInstance part = _parts[i];
            if (part == null || part.IsShrinking)
                continue;

            part.BeginShrink();
            return;
        }
    }

    Transform[] _bodyBones;
    float _bodyBonesCachedAt = -999f;

    /// <summary>
    /// 生やす先のボーンを1本選ぶ。
    ///
    /// 有効なスキンのボーンだけを対象にし、さらに体のバウンズから離れているものを捨てる。
    /// リグには IK ターゲットや制御用など、体から数メートル離れた場所に置かれたボーンが
    /// 混ざっており、それを引くと空中に生える。
    /// </summary>
    Transform PickBodyBone()
    {
        // ポーズで多少動くので定期的に取り直す。
        if (_bodyBones == null || _bodyBones.Length == 0 || Time.unscaledTime - _bodyBonesCachedAt > 2f)
            CacheBodyBones();

        if (_bodyBones == null || _bodyBones.Length == 0)
            return null;

        return _bodyBones[Random.Range(0, _bodyBones.Length)];
    }

    void CacheBodyBones()
    {
        _bodyBonesCachedAt = Time.unscaledTime;

        if (!TryGetBodyBounds(out Bounds body))
        {
            _bodyBones = null;
            return;
        }

        // 体の外周から少しだけ広げた範囲に入っているボーンのみ採用する。
        Bounds allowed = body;
        allowed.Expand(0.1f);

        var kept = new List<Transform>();
        var seen = new HashSet<Transform>();
        foreach (SkinnedMeshRenderer skinned in GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: false))
        {
            if (skinned == null || !skinned.enabled || skinned.bones == null)
                continue;

            foreach (Transform bone in skinned.bones)
            {
                if (bone == null || seen.Contains(bone))
                    continue;

                seen.Add(bone);

                if (!allowed.Contains(bone.position))
                    continue;

                if (IsExcludedBone(bone))
                    continue;

                // 出やすくしたいボーンは、抽選リストに重複して入れる。
                int weight = IsPreferredBone(bone) ? Mathf.Max(1, preferredBoneWeight) : 1;
                for (int w = 0; w < weight; w++)
                    kept.Add(bone);
            }
        }

        _bodyBones = kept.ToArray();
        _bodyHeight = Mathf.Max(0.5f, body.size.y);

        if (logChanges)
            Debug.Log($"[PlayerStolenPartGrowth] 体内ボーン {kept.Count} 本 / 体の高さ {_bodyHeight:F2}m", this);
    }

    /// <summary>
    /// 揺れもの・フェイシャル・制御用ボーンを弾く。
    /// 髪はアニメーションで大きく動き、ボーン原点も毛先寄りなので、
    /// そこに付けると頭から離れた位置で泳ぐ。
    /// </summary>
    bool IsPreferredBone(Transform bone)
    {
        if (preferredBoneNameHints == null || preferredBoneNameHints.Length == 0)
            return false;

        string name = bone.name.ToLowerInvariant();
        for (int i = 0; i < preferredBoneNameHints.Length; i++)
        {
            string hint = preferredBoneNameHints[i];
            if (!string.IsNullOrEmpty(hint) && name.Contains(hint))
                return true;
        }

        return false;
    }

    bool IsExcludedBone(Transform bone)
    {
        if (excludedBoneNameHints == null || excludedBoneNameHints.Length == 0)
            return false;

        string name = bone.name.ToLowerInvariant();
        for (int i = 0; i < excludedBoneNameHints.Length; i++)
        {
            string hint = excludedBoneNameHints[i];
            if (!string.IsNullOrEmpty(hint) && name.Contains(hint))
                return true;
        }

        return false;
    }

    bool TryGetBodyBounds(out Bounds bounds)
    {
        bounds = new Bounds(transform.position, Vector3.zero);
        bool has = false;

        foreach (SkinnedMeshRenderer skinned in GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: false))
        {
            if (skinned == null || !skinned.enabled)
                continue;

            if (!has)
            {
                bounds = skinned.bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(skinned.bounds);
            }
        }

        return has;
    }

    /// <summary>体の中心軸（そのボーンと同じ高さの、体の中心線上の点）。</summary>
    Vector3 ResolveBodyAxisPoint(Vector3 worldPos)
    {
        if (!TryGetBodyBounds(out Bounds body))
            return new Vector3(transform.position.x, worldPos.y, transform.position.z);

        return new Vector3(body.center.x, worldPos.y, body.center.z);
    }

    /// <summary>
    /// ボーンにかかっているワールドスケール。
    /// FBX のインポート倍率でリグが 100 倍になっていることがあり、
    /// これを無視して localScale を入れると部位が 100 倍で生える。
    /// </summary>
    static float GetBoneScale(Transform bone)
    {
        if (bone == null)
            return 1f;

        Vector3 s = bone.lossyScale;
        float max = Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        return max > 1e-5f ? max : 1f;
    }

    GameObject CreatePartObject()
    {
        if (partPrefabs != null && partPrefabs.Length > 0)
        {
            GameObject prefab = partPrefabs[Random.Range(0, partPrefabs.Length)];
            if (prefab != null)
                return Instantiate(prefab);
        }

        // プロトタイプ用。アートが無くても「生えている」が確認できる。
        GameObject primitive = GameObject.CreatePrimitive(
            Random.value < 0.5f ? PrimitiveType.Capsule : PrimitiveType.Sphere);
        primitive.name = "StolenPart";

        Collider col = primitive.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        Renderer r = primitive.GetComponent<Renderer>();
        if (r != null)
            r.material.color = new Color(0.55f, 0.72f, 0.35f);

        return primitive;
    }
}

/// <summary>
/// 1つの部位。生えるアニメと、消えるときの灰化を持つ。
///
/// 消えるときは縮めるのではなく、敵の死亡と同じ <c>RogueAI/Combat/EnemyAshDissolve</c> で
/// 灰にして溶かす。「使って燃え尽きた」が伝わり、世界の中の表現言語も揃う。
/// </summary>
[DisallowMultipleComponent]
sealed class PlayerStolenPartInstance : MonoBehaviour
{
    const string DissolveShaderName = "RogueAI/Combat/EnemyAshDissolve";

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int AshColorId = Shader.PropertyToID("_AshColor");
    static readonly int AshBlendId = Shader.PropertyToID("_AshBlend");
    static readonly int DissolveAmountId = Shader.PropertyToID("_DissolveAmount");
    static readonly int DissolveEdgeWidthId = Shader.PropertyToID("_DissolveEdgeWidth");
    static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
    static readonly int EdgeIntensityId = Shader.PropertyToID("_EdgeIntensity");
    static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    static readonly int DissolveOriginYId = Shader.PropertyToID("_DissolveOriginY");
    static readonly int DissolveHeightId = Shader.PropertyToID("_DissolveHeight");

    float _targetScale = 1f;
    float _growSeconds;
    float _shrinkSeconds;
    float _startedUnscaled;
    bool _shrinking;

    Material[] _dissolveMaterials;

    public bool IsShrinking => _shrinking;

    public void Configure(float targetScale, float growSeconds, float shrinkSeconds)
    {
        _targetScale = Mathf.Max(0.001f, targetScale);
        _growSeconds = Mathf.Max(0f, growSeconds);
        _shrinkSeconds = Mathf.Max(0.01f, shrinkSeconds);
        _startedUnscaled = Time.unscaledTime;
        transform.localScale = Vector3.zero;
    }

    public void BeginShrink()
    {
        if (_shrinking)
            return;

        _shrinking = true;
        _startedUnscaled = Time.unscaledTime;
        PrepareDissolveMaterials();
    }

    /// <summary>描画中のマテリアルを灰化シェーダー版へ差し替える。</summary>
    void PrepareDissolveMaterials()
    {
        Shader shader = Shader.Find(DissolveShaderName);
        if (shader == null)
            return;

        var made = new List<Material>();
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || renderer is ParticleSystemRenderer)
                continue;

            Material[] sources = renderer.sharedMaterials;
            if (sources == null || sources.Length == 0)
                continue;

            var runtime = new Material[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                var mat = new Material(shader);

                Material src = sources[i];
                if (src != null)
                {
                    if (src.HasProperty(BaseMapId))
                        mat.SetTexture(BaseMapId, src.GetTexture(BaseMapId));
                    else if (src.HasProperty("_MainTex"))
                        mat.SetTexture(BaseMapId, src.GetTexture("_MainTex"));

                    if (src.HasProperty(BaseColorId))
                        mat.SetColor(BaseColorId, src.GetColor(BaseColorId));
                }

                mat.SetColor(AshColorId, new Color(0.82f, 0.82f, 0.82f, 1f));
                mat.SetColor(EdgeColorId, Color.white);
                mat.SetFloat(DissolveEdgeWidthId, 0.06f);
                mat.SetFloat(EdgeIntensityId, 2f);
                mat.SetFloat(NoiseScaleId, 22f);
                mat.SetFloat(AshBlendId, 0f);
                mat.SetFloat(DissolveAmountId, 0f);

                Bounds b = renderer.bounds;
                mat.SetFloat(DissolveOriginYId, b.min.y);
                mat.SetFloat(DissolveHeightId, Mathf.Max(b.size.y, 0.01f));

                runtime[i] = mat;
                made.Add(mat);
            }

            renderer.materials = runtime;
        }

        _dissolveMaterials = made.ToArray();
    }

    void OnDestroy()
    {
        if (_dissolveMaterials == null)
            return;

        for (int i = 0; i < _dissolveMaterials.Length; i++)
        {
            if (_dissolveMaterials[i] != null)
                Destroy(_dissolveMaterials[i]);
        }
    }

    void LateUpdate()
    {
        float elapsed = Time.unscaledTime - _startedUnscaled;

        if (_shrinking)
        {
            float t = Mathf.Clamp01(elapsed / _shrinkSeconds);

            // 灰化が主役。縮小は最後に少しだけ効かせる。
            if (_dissolveMaterials != null && _dissolveMaterials.Length > 0)
            {
                float ash = Mathf.Clamp01(t / 0.35f);
                for (int i = 0; i < _dissolveMaterials.Length; i++)
                {
                    if (_dissolveMaterials[i] == null)
                        continue;

                    _dissolveMaterials[i].SetFloat(AshBlendId, ash);
                    _dissolveMaterials[i].SetFloat(DissolveAmountId, t);
                }

                transform.localScale = Vector3.one * Mathf.Lerp(_targetScale, _targetScale * 0.85f, t);
            }
            else
            {
                // シェーダーが見つからない環境向けのフォールバック。
                transform.localScale = Vector3.one * Mathf.Lerp(_targetScale, 0f, t);
            }

            if (t >= 1f)
                Destroy(gameObject);
            return;
        }

        if (_growSeconds <= 0f)
        {
            transform.localScale = Vector3.one * _targetScale;
            enabled = false;
            return;
        }

        float g = Mathf.Clamp01(elapsed / _growSeconds);
        // 少し行き過ぎて戻る。生えた瞬間が見えるように。
        float overshoot = 1f + 0.25f * Mathf.Sin(g * Mathf.PI);
        transform.localScale = Vector3.one * (_targetScale * g * overshoot);

        if (g >= 1f)
        {
            transform.localScale = Vector3.one * _targetScale;
            enabled = false;
        }
    }
}
