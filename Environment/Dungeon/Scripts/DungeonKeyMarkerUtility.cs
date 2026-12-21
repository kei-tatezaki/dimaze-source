using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 鍵のメッシュを組み立てる共通処理。頭上アイコン・ドロップ品・扉に刺さる鍵の
    /// 3 箇所が同じ形を使うので、生成をここへ寄せる。
    ///
    /// プレハブが無い環境（Resources 未配置）でも「金色の何か」が出るように、
    /// プリミティブによる代替形状まで含めて面倒を見る。<b>見た目が無いことを
    /// 理由に進行が止まってはいけない</b>という設計方針の実装側。
    /// </summary>
    public static class DungeonKeyMarkerUtility
    {
        /// <summary>鍵のモデルを 1 つ作る。返るのは親に付ける前のルート Transform。</summary>
        public static Transform CreateKeyModel(DungeonKeyVisuals visuals, Transform parent, string name)
        {
            GameObject go;

            if (visuals != null && visuals.keyModelPrefab != null)
            {
                go = Object.Instantiate(visuals.keyModelPrefab, parent);
            }
            else
            {
                go = BuildFallbackKey();
                go.transform.SetParent(parent, false);
            }

            go.name = name;
            go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            StripColliders(go);
            return go.transform;
        }

        /// <summary>
        /// 鍵を「吊るした」姿勢にする回転。弓が上・刃が下で、<b>鍵の平らな面が親の -Z を向く</b>。
        ///
        /// 親（アイコンのピボット）はカメラと同じ yaw を向くので、-Z を向けておけば
        /// 常に鍵の面がこちらを向く＝いつでも鍵の形に見える。
        /// X 90 度だけだと軸は下を向くが、弓の輪が水平に寝てしまい、
        /// 横から見たときに「細い棒に円盤が乗っている物」になって鍵に見えない。
        /// </summary>
        public static readonly Quaternion HangingRotation = Quaternion.Euler(90f, 90f, 0f);

        /// <summary>プレハブが無いときの代替。輪＋軸＋刃で最低限「鍵」に見せる。</summary>
        static GameObject BuildFallbackKey()
        {
            var root = new GameObject("DungeonKey (Fallback)");

            Material mat = CreateGoldMaterial();

            // 弓（輪）: 薄い円柱を 8 本並べて輪にする。トーラスの代用。
            for (int i = 0; i < 10; i++)
            {
                float t = Mathf.PI * 2f * i / 10f;
                var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = "Bow";
                seg.transform.SetParent(root.transform, false);
                seg.transform.localPosition = new Vector3(Mathf.Cos(t) * 0.09f, Mathf.Sin(t) * 0.09f, 0f);
                seg.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Rad2Deg * t);
                seg.transform.localScale = new Vector3(0.045f, 0.045f, 0.045f);
                Apply(seg, mat);
            }

            var shaft = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shaft.name = "Shaft";
            shaft.transform.SetParent(root.transform, false);
            shaft.transform.localPosition = new Vector3(0f, 0f, 0.27f);
            shaft.transform.localScale = new Vector3(0.04f, 0.04f, 0.38f);
            Apply(shaft, mat);

            var bit = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bit.name = "Bit";
            bit.transform.SetParent(root.transform, false);
            bit.transform.localPosition = new Vector3(0f, -0.05f, 0.33f);
            bit.transform.localScale = new Vector3(0.026f, 0.08f, 0.055f);
            Apply(bit, mat);

            return root;
        }

        static Material CreateGoldMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { name = "M_Key_Gold (Fallback)" };
            SetColor(mat, "_BaseColor", new Color(0.95f, 0.75f, 0.28f, 1f));
            SetColor(mat, "_Color", new Color(0.95f, 0.75f, 0.28f, 1f));
            mat.EnableKeyword("_EMISSION");
            SetColor(mat, "_EmissionColor", new Color(1f, 0.78f, 0.32f, 1f) * 1.6f);
            return mat;
        }

        static void SetColor(Material mat, string prop, Color c)
        {
            if (mat != null && mat.HasProperty(prop))
                mat.SetColor(prop, c);
        }

        static void Apply(GameObject go, Material mat)
        {
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            var col = go.GetComponent<Collider>();
            if (col != null)
                Object.Destroy(col);
        }

        /// <summary>飾りの鍵に当たり判定は要らない。プレイヤーが引っかかる事故のほうが重い。</summary>
        public static void StripColliders(GameObject root)
        {
            Collider[] cols = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null)
                    Object.Destroy(cols[i]);
            }
        }

        /// <summary>階層内の全レンダラーのワールド境界。頭上アイコンの高さ決めに使う。</summary>
        public static bool TryGetWorldBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool any = false;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }

            return any;
        }

        /// <summary>プレイヤーの胸元。鍵の吸引先・鍵が飛び出す元として使う。</summary>
        public static bool TryGetPlayerChest(ref Transform cache, out Vector3 chest)
        {
            if (cache == null)
            {
                GameObject player = GameObject.FindGameObjectWithTag("Player");
                if (player != null)
                    cache = player.transform;
            }

            if (cache == null)
            {
                chest = Vector3.zero;
                return false;
            }

            chest = cache.position + Vector3.up * 1.05f;
            return true;
        }
    }
}
