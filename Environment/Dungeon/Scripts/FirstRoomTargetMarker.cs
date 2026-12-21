using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 「この敵を倒せ」の印（<see cref="FirstRoomLockdown"/> 用・2026-11-13）。
    /// 敵の頭の上に、下を向いた橙の三角（逆さの四角すい）が浮いて、上下に揺れながら回る。
    /// 体力のバーより上に出す。敵が倒れたら消える。
    /// </summary>
    public sealed class FirstRoomTargetMarker : MonoBehaviour
    {
        Health _target;
        Transform _shape;
        float _headOffset = 2.2f;
        float _spawnTime;

        static Mesh s_mesh;
        static Material s_mat;

        public Health Target => _target;

        public static FirstRoomTargetMarker Attach(Health target)
        {
            var go = new GameObject("FirstRoomTargetMarker");
            var m = go.AddComponent<FirstRoomTargetMarker>();
            m._target = target;
            m._spawnTime = Time.time;
            m._headOffset = MeasureHead(target) + 1.25f;

            var shape = new GameObject("Shape");
            shape.transform.SetParent(go.transform, false);
            shape.AddComponent<MeshFilter>().sharedMesh = Mesh();
            var r = shape.AddComponent<MeshRenderer>();
            r.sharedMaterial = Material();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            m._shape = shape.transform;
            m.LateUpdate();
            return m;
        }

        /// <summary>足元から頭のてっぺんまでの高さ。</summary>
        static float MeasureHead(Health target)
        {
            float top = 0f;
            bool any = false;
            foreach (var c in target.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger) continue;
                float y = c.bounds.max.y - target.transform.position.y;
                if (!any || y > top) { top = y; any = true; }
            }
            if (!any) top = 1.6f;
            return Mathf.Clamp(top, 0.8f, 4f);
        }

        void LateUpdate()
        {
            if (_target == null || _target.IsDead || !_target.gameObject.activeInHierarchy)
            {
                Destroy(gameObject);
                return;
            }
            float t = Time.time - _spawnTime;
            float pop = t < 0.35f ? Mathf.Lerp(0f, 1f, EaseOutBack(t / 0.35f)) : 1f;   // ぽんと出る
            float bob = Mathf.Sin(Time.time * 3.2f) * 0.13f;
            transform.position = _target.transform.position + Vector3.up * (_headOffset + bob);
            if (_shape != null)
            {
                _shape.localScale = Vector3.one * pop;
                _shape.localRotation = Quaternion.Euler(0f, Time.time * 110f, 0f);
            }
        }

        static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }

        static Mesh Mesh()
        {
            if (s_mesh != null) return s_mesh;
            // 先が下（原点）、上に四角い底（一辺 0.55m・高さ 0.6m）
            const float h = 0.6f, s = 0.3f;
            Vector3 tip = Vector3.zero;
            Vector3 a = new Vector3(-s, h, -s), b = new Vector3(s, h, -s), c = new Vector3(s, h, s), d = new Vector3(-s, h, s);
            var v = new[] { tip, b, a, tip, c, b, tip, d, c, tip, a, d, a, b, c, d };
            var tri = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 15, 14, 12, 14, 13 };
            s_mesh = new Mesh { name = "FirstRoomMarker" };
            s_mesh.vertices = v;
            s_mesh.triangles = tri;
            s_mesh.RecalculateNormals();
            s_mesh.RecalculateBounds();
            return s_mesh;
        }

        static Material Material()
        {
            if (s_mat != null) return s_mat;
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            s_mat = new Material(sh) { name = "M_FirstRoomMarker (Runtime)" };
            Color c = new Color(1f, 0.55f, 0.12f, 1f);
            if (s_mat.HasProperty("_BaseColor")) s_mat.SetColor("_BaseColor", c);
            if (s_mat.HasProperty("_Color")) s_mat.SetColor("_Color", c);
            if (s_mat.HasProperty("_Cull")) s_mat.SetFloat("_Cull", 0f);   // どちら向きの面も描く
            return s_mat;
        }
    }
}
