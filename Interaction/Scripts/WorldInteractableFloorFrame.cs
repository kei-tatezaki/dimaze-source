using UnityEngine;

/// <summary>
/// 調べられる区域（BoxCollider）の床面に真鍮の縁取りを敷き、操作できる間だけ縁を光らせる。
/// </summary>
/// <remarks>
/// 以前は <see cref="WorldInteractableBoxFrame"/>（判定の箱の 12 辺を黄色い線で描く）だった。
/// 高さ 3 m の縦線と天井の線が開発用の表示に見えたので、2026-09-11 に置き換えた。
///
/// 設計: Docs/Hub_ShopScene_Design.md §4-11「真鍮＝触れる」／§4-12「光らないが照らす」
///   - 空中には何も描かない。床に埋め込んだ部屋の一部として、いつも見えている
///   - 近づくとわずかに灯り、中に入る（＝E が効く）と縁が光る。入った瞬間だけ強く一度光る
///   - 紫は使わない（§4-10 規則4）。光は真鍮の暖色
///
/// 縁の外側が判定の境目にぴったり一致する（内側へ幅ぶん寄せて敷く）。
/// 奥の辺は台座の手前に接するので、台の前に敷いた敷居に見える。
/// </remarks>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class WorldInteractableFloorFrame : MonoBehaviour
{
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    const string FrameObjectName = "FloorFrame";

    [Header("形")]
    [Tooltip("縁の幅（m）。外側の辺が判定の境目になる")]
    [SerializeField, Min(0.01f)] float rimWidth = 0.09f;
    [Tooltip("床から上に出る高さ（m）。敷石の帯（厚み 0.02）より上に出す")]
    [SerializeField, Min(0.005f)] float rimHeight = 0.034f;
    [Tooltip("床にめり込ませる深さ（m）。斜面の足元を床に隠す")]
    [SerializeField, Min(0f)] float sinkDepth = 0.006f;
    [Tooltip("上面の角を落とす割合（幅に対して）。0 で箱、0.5 で三角")]
    [SerializeField, Range(0f, 0.45f)] float bevel = 0.3f;
    [Tooltip("四隅の角板の一辺（m）。縁の幅以下なら付けない")]
    [SerializeField, Min(0f)] float cornerSize = 0.34f;
    [Tooltip("角板を縁より高くする分（m）")]
    [SerializeField, Min(0f)] float cornerRaise = 0.012f;
    [Tooltip("床を探すレイヤー。見つからなければ判定の底に敷く")]
    [SerializeField] LayerMask floorMask = ~0;

    [Header("見た目")]
    [Tooltip("真鍮（Emission 有効）。未設定なら URP Lit で作る")]
    [SerializeField] Material rimMaterial;

    [Header("光")]
    [SerializeField, ColorUsage(false, true)] Color glowColor = new(1f, 0.64f, 0.28f, 1f);
    [Tooltip("近づいたとき（区域の外、nearDistance 以内）の明るさ")]
    [SerializeField, Min(0f)] float nearGlow = 0.18f;
    [Tooltip("中にいる（E が効く）ときの明るさ")]
    [SerializeField, Min(0f)] float insideGlow = 1.1f;
    [Tooltip("入った瞬間に上乗せする明るさ。すぐ引く")]
    [SerializeField, Min(0f)] float enterPulse = 1.6f;
    [SerializeField, Min(0.1f)] float nearDistance = 2.2f;
    [SerializeField, Min(0.1f)] float riseSpeed = 10f;
    [SerializeField, Min(0.1f)] float fallSpeed = 4f;
    [SerializeField, Min(0.1f)] float pulseDecay = 3.5f;

    BoxCollider volume;
    GameObject frameObject;
    MeshRenderer frameRenderer;
    Mesh frameMesh;
    Material fallbackMaterial;
    MaterialPropertyBlock block;

    bool available;
    float playerDistance = float.PositiveInfinity;
    float glow;
    float pulse;
    float appliedGlow = -1f;

    /// <summary>区域の持ち主（<see cref="GuildShopInteractable"/> など）が毎フレーム渡す。</summary>
    /// <param name="isAvailable">今 E を押せば開くか</param>
    /// <param name="distance">区域の外側からプレイヤーまでの距離（中なら 0）</param>
    public void SetPlayerState(bool isAvailable, float distance)
    {
        if (isAvailable && !available)
            pulse = enterPulse;

        available = isAvailable;
        playerDistance = distance;
    }

    /// <summary>判定の大きさを変えたあとに呼ぶ。</summary>
    public void Rebuild()
    {
        if (!isActiveAndEnabled)
            return;

        EnsureFrameObject();
        BuildMesh();
    }

    void OnEnable()
    {
        volume = GetComponent<BoxCollider>();
        Rebuild();
        appliedGlow = -1f;
        ApplyGlow(0f);
    }

    void OnDisable()
    {
        DestroyGenerated();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        // OnValidate の中では子を作れないので次のエディタ更新で組み直す
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this != null && isActiveAndEnabled)
            {
                Rebuild();
                appliedGlow = -1f;
            }
        };
    }
#endif

    void LateUpdate()
    {
        if (frameRenderer == null)
            return;

        if (!Application.isPlaying)
        {
            ApplyGlow(0f);
            return;
        }

        float target;
        if (available)
            target = insideGlow;
        else if (playerDistance < nearDistance)
            target = nearGlow * (1f - playerDistance / nearDistance);
        else
            target = 0f;

        float speed = target > glow ? riseSpeed : fallSpeed;
        glow = Mathf.Lerp(glow, target, 1f - Mathf.Exp(-speed * Time.unscaledDeltaTime));
        pulse = Mathf.Lerp(pulse, 0f, 1f - Mathf.Exp(-pulseDecay * Time.unscaledDeltaTime));

        ApplyGlow(glow + pulse);
    }

    void ApplyGlow(float intensity)
    {
        if (frameRenderer == null)
            return;

        if (Mathf.Abs(intensity - appliedGlow) < 0.002f)
            return;

        appliedGlow = intensity;
        block ??= new MaterialPropertyBlock();
        frameRenderer.GetPropertyBlock(block);
        block.SetColor(EmissionColorId, glowColor * intensity);
        frameRenderer.SetPropertyBlock(block);
    }

    // ------------------------------------------------------------ 生成

    void EnsureFrameObject()
    {
        if (frameObject == null)
        {
            Transform existing = transform.Find(FrameObjectName);
            frameObject = existing != null ? existing.gameObject : null;
        }

        if (frameObject == null)
        {
            frameObject = new GameObject(FrameObjectName);
            frameObject.transform.SetParent(transform, false);
        }

        // シーンには保存しない（毎回 BoxCollider から組み直す）
        frameObject.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
        frameObject.layer = gameObject.layer;
        frameObject.transform.SetPositionAndRotation(transform.position, transform.rotation);
        frameObject.transform.localScale = Vector3.one;

        var filter = frameObject.GetComponent<MeshFilter>();
        if (filter == null)
            filter = frameObject.AddComponent<MeshFilter>();

        frameRenderer = frameObject.GetComponent<MeshRenderer>();
        if (frameRenderer == null)
            frameRenderer = frameObject.AddComponent<MeshRenderer>();

        frameRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        frameRenderer.receiveShadows = true;
        frameRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        frameRenderer.sharedMaterial = ResolveMaterial();

        if (frameMesh == null)
        {
            frameMesh = new Mesh { name = "InteractableFloorFrame" };
            frameMesh.hideFlags = HideFlags.DontSave;
        }

        filter.sharedMesh = frameMesh;
    }

    Material ResolveMaterial()
    {
        if (rimMaterial != null)
            return rimMaterial;

        if (fallbackMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            fallbackMaterial = new Material(shader) { name = "InteractableFloorFrame (fallback)", hideFlags = HideFlags.DontSave };
            Color brass = new(0.72f, 0.55f, 0.26f, 1f);
            if (fallbackMaterial.HasProperty("_BaseColor")) fallbackMaterial.SetColor("_BaseColor", brass);
            if (fallbackMaterial.HasProperty("_Color")) fallbackMaterial.SetColor("_Color", brass);
            if (fallbackMaterial.HasProperty("_Metallic")) fallbackMaterial.SetFloat("_Metallic", 0.85f);
            if (fallbackMaterial.HasProperty("_Smoothness")) fallbackMaterial.SetFloat("_Smoothness", 0.55f);
            fallbackMaterial.EnableKeyword("_EMISSION");
            fallbackMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            fallbackMaterial.SetColor(EmissionColorId, Color.black);
        }

        return fallbackMaterial;
    }

    void BuildMesh()
    {
        if (volume == null || frameMesh == null)
            return;

        Transform t = volume.transform;
        Vector3 center = t.TransformPoint(volume.center);
        Vector3 half = Vector3.Scale(volume.size * 0.5f, t.lossyScale);
        Vector3 right = t.right;
        Vector3 fwd = t.forward;

        float floorY = ResolveFloorY(center, half.y);
        float y0 = floorY - sinkDepth;
        float y1 = floorY + rimHeight;

        float w = Mathf.Min(rimWidth, Mathf.Min(half.x, half.z));
        float bw = w * bevel;

        // 断面: 外の足元 → 外の肩 → 内の肩 → 内の足元
        float[] inset = { 0f, bw, w - bw, w };
        float[] height = { y0, y1, y1, y0 };

        // 4 つの角（-,-）(+,-)(+,+)(-,+) を inset ごとに求める
        Vector3 Corner(int corner, float d, float y)
        {
            float sx = corner == 1 || corner == 2 ? 1f : -1f;
            float sz = corner >= 2 ? 1f : -1f;
            Vector3 p = center + right * (sx * (half.x - d)) + fwd * (sz * (half.z - d));
            p.y = y;
            return p;
        }

        var verts = new System.Collections.Generic.List<Vector3>(96);
        var normals = new System.Collections.Generic.List<Vector3>(96);
        var uvs = new System.Collections.Generic.List<Vector2>(96);
        var tris = new System.Collections.Generic.List<int>(144);

        Transform ft = frameObject.transform;
        Vector3 flatCenter = new(center.x, 0f, center.z);

        // p0-p1 が一辺、p3-p2 が向かいの辺。expected 側を表にする
        void AddQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 expected)
        {
            Vector3 n = Vector3.Cross(p1 - p0, p3 - p0).normalized;
            bool flip = Vector3.Dot(n, expected) < 0f;
            if (flip)
                n = -n;

            int baseIndex = verts.Count;
            AddVertex(p0, n); AddVertex(p1, n); AddVertex(p2, n); AddVertex(p3, n);

            // Unity の表面は cross(b-a, c-a) の向き
            if (!flip)
            {
                tris.Add(baseIndex); tris.Add(baseIndex + 1); tris.Add(baseIndex + 2);
                tris.Add(baseIndex); tris.Add(baseIndex + 2); tris.Add(baseIndex + 3);
            }
            else
            {
                tris.Add(baseIndex); tris.Add(baseIndex + 2); tris.Add(baseIndex + 1);
                tris.Add(baseIndex); tris.Add(baseIndex + 3); tris.Add(baseIndex + 2);
            }
        }

        void AddVertex(Vector3 p, Vector3 n)
        {
            verts.Add(ft.InverseTransformPoint(p));
            normals.Add(ft.InverseTransformDirection(n));
            // 1 UV = 2 m（StartRoom と同じ密度）
            uvs.Add(new Vector2(p.x, p.z) * 0.5f);
        }

        // 縁（角は留め継ぎ）
        for (int edge = 0; edge < 4; edge++)
        {
            int a = edge;
            int b = (edge + 1) % 4;

            Vector3 mid = (Corner(a, 0f, 0f) + Corner(b, 0f, 0f)) * 0.5f;
            Vector3 outward = (new Vector3(mid.x, 0f, mid.z) - flatCenter).normalized;

            for (int band = 0; band < 3; band++)
            {
                Vector3 expected = band == 0 ? (Vector3.up + outward) : band == 2 ? (Vector3.up - outward) : Vector3.up;
                AddQuad(
                    Corner(a, inset[band], height[band]),
                    Corner(b, inset[band], height[band]),
                    Corner(b, inset[band + 1], height[band + 1]),
                    Corner(a, inset[band + 1], height[band + 1]),
                    expected);
            }
        }

        // 四隅の金具（縁より一段高い角板）。縁だけだと線に見えるので、床に打ち込んだ金物にする
        float s = Mathf.Min(cornerSize, Mathf.Min(half.x, half.z));
        if (s > w)
        {
            float cy1 = floorY + rimHeight + cornerRaise;
            float cb = Mathf.Min(s * 0.18f, (cy1 - y0));
            for (int corner = 0; corner < 4; corner++)
            {
                // 角板の四隅（外側の角を判定の角に合わせる）
                Vector3 outer = Corner(corner, 0f, 0f);
                Vector3 inner = Corner(corner, s, 0f);
                Vector3 cc = (outer + inner) * 0.5f;
                Vector3 ax = right * (s * 0.5f);
                Vector3 az = fwd * (s * 0.5f);
                Vector3 axTop = right * (s * 0.5f - cb);
                Vector3 azTop = fwd * (s * 0.5f - cb);

                Vector3 B(float i, float j) { Vector3 p = cc + ax * i + az * j; p.y = y0; return p; }
                Vector3 T(float i, float j) { Vector3 p = cc + axTop * i + azTop * j; p.y = cy1; return p; }

                // 上面
                AddQuad(T(-1, -1), T(1, -1), T(1, 1), T(-1, 1), Vector3.up);
                // 斜面 4 つ
                AddQuad(B(-1, -1), B(1, -1), T(1, -1), T(-1, -1), Vector3.up - fwd);
                AddQuad(B(1, -1), B(1, 1), T(1, 1), T(1, -1), Vector3.up + right);
                AddQuad(B(1, 1), B(-1, 1), T(-1, 1), T(1, 1), Vector3.up + fwd);
                AddQuad(B(-1, 1), B(-1, -1), T(-1, -1), T(-1, 1), Vector3.up - right);
            }
        }

        frameMesh.Clear();
        frameMesh.SetVertices(verts);
        frameMesh.SetNormals(normals);
        frameMesh.SetUVs(0, uvs);
        frameMesh.SetTriangles(tris, 0);
        frameMesh.RecalculateTangents();
        frameMesh.RecalculateBounds();
    }

    float ResolveFloorY(Vector3 center, float halfHeight)
    {
        float bottom = center.y - halfHeight;
        // 判定の中心から下へ（上の照明や導管に当てない）
        Vector3 origin = center;
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, halfHeight * 2f + 1f, floorMask, QueryTriggerInteraction.Ignore))
            return hit.point.y;

        return bottom;
    }

    void DestroyGenerated()
    {
        if (frameObject != null)
            DestroySafe(frameObject);
        if (frameMesh != null)
            DestroySafe(frameMesh);
        if (fallbackMaterial != null)
            DestroySafe(fallbackMaterial);

        frameObject = null;
        frameRenderer = null;
        frameMesh = null;
        fallbackMaterial = null;
    }

    static void DestroySafe(Object o)
    {
        if (Application.isPlaying)
            Destroy(o);
        else
            DestroyImmediate(o);
    }
}
