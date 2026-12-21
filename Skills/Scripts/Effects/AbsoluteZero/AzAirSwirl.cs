// 2026-10-07: _Prototypes/LightningDash から本編へ移植（絶対零度の演出）。名前空間を AbsoluteZeroFx に。
// 試作では地面の高さを 0 と決め打ちしていたので、中心の高さを使うように直してある。
using UnityEngine;
using UnityEngine.Rendering;

namespace AbsoluteZeroFx
{
    /// <summary>
    /// 技の周りを回る空気の渦。半透明の白い弧が何本か、少し傾いて高さを変えながら中心の周りを回り、
    /// 速く回り始めて減速しつつ外へ広がり、薄くなって消える。
    /// </summary>
    public class AirSwirl : MonoBehaviour
    {
        struct Arc
        {
            public LineRenderer outer, inner;
            public float radius, height, start, span, speed, dir;
            public Quaternion tilt;
        }

        static Material _mat;
        static Material Mat
        {
            get
            {
                if (_mat != null) return _mat;
                var s = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (s == null) s = Shader.Find("Sprites/Default");
                _mat = new Material(s);
                Color c = new Color(1f, 1f, 1f, 1f);
                if (_mat.HasProperty("_BaseColor")) _mat.SetColor("_BaseColor", c);
                // 半透明(アルファ合成)
                if (_mat.HasProperty("_Surface")) _mat.SetFloat("_Surface", 1f);
                if (_mat.HasProperty("_Blend")) _mat.SetFloat("_Blend", 0f);
                if (_mat.HasProperty("_SrcBlend")) _mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (_mat.HasProperty("_DstBlend")) _mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                if (_mat.HasProperty("_ZWrite")) _mat.SetFloat("_ZWrite", 0f);
                _mat.SetOverrideTag("RenderType", "Transparent");
                _mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _mat.renderQueue = (int)RenderQueue.Transparent;
                return _mat;
            }
        }

        const int Points = 40;
        Arc[] arcs;
        Vector3 center;
        float life, t, width, alpha;
        Color tint;

        /// <summary>center の周りに count 本の弧を回す。radius は弧が回る半径の目安。</summary>
        public static AirSwirl Spawn(Vector3 center, float radius, int count, float life, float width, float alpha, Color tint)
        {
            var go = new GameObject("AirSwirl");
            var s = go.AddComponent<AirSwirl>();
            s.Init(center, radius, count, life, width, alpha, tint);
            return s;
        }

        void Init(Vector3 c, float radius, int count, float life, float width, float alpha, Color tint)
        {
            center = c; this.life = Mathf.Max(0.1f, life); this.width = width; this.alpha = alpha; this.tint = tint;
            arcs = new Arc[count];
            for (int i = 0; i < count; i++)
            {
                var a = new Arc();
                a.radius = radius * Random.Range(0.75f, 1.1f);
                a.height = Random.Range(0.4f, 3.0f);
                a.start = (float)i / count * 360f + Random.Range(-20f, 20f);
                a.span = Random.Range(110f, 200f);
                a.speed = Random.Range(420f, 640f);          // 度/秒(最初の速さ)
                a.dir = 1f;                                   // 全部同じ向きに回す(渦に見える)
                Vector3 axis = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
                a.tilt = Quaternion.AngleAxis(Random.Range(-24f, 24f), axis); // 上から見ても弧が流れて見えるよう、大きめに傾ける
                a.outer = MakeLine("SwirlOuter" + i);
                a.inner = MakeLine("SwirlInner" + i);
                arcs[i] = a;
            }
            Apply();
        }

        LineRenderer MakeLine(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = Mat;
            lr.useWorldSpace = true;
            lr.positionCount = Points;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.textureMode = LineTextureMode.Stretch;
            // 先端が太く、尻尾へ細くなる弧
            lr.widthCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.25f, 0.6f), new Keyframe(0.85f, 1f), new Keyframe(1f, 0f));
            return lr;
        }

        void Update()
        {
            t += Time.deltaTime;
            if (t >= life) { Destroy(gameObject); return; }
            Apply();
        }

        void Apply()
        {
            float k = Mathf.Clamp01(t / life);
            // 回転：速く回り始めて減速(回った角度 = 速さ × 時間の積分)
            float turnedK = life * (k - 0.5f * k * k);          // ∫(1 - x) dx
            float grow = Mathf.Lerp(0.8f, 1.15f, 1f - (1f - k) * (1f - k));
            float fade = Mathf.Clamp01(k / 0.12f) * (1f - k * k);

            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(tint, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(alpha * 0.5f * fade, 0.4f), new GradientAlphaKey(alpha * fade, 0.85f), new GradientAlphaKey(0f, 1f) });
            var gInner = new Gradient();
            gInner.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0f, 0.5f), new GradientAlphaKey(Mathf.Min(1f, alpha * 1.6f) * fade, 0.88f), new GradientAlphaKey(0f, 1f) });

            for (int i = 0; i < arcs.Length; i++)
            {
                var a = arcs[i];
                float r = a.radius * grow;
                float offset = a.speed * turnedK * a.dir;
                for (int p = 0; p < Points; p++)
                {
                    float u = (float)p / (Points - 1);          // 0 = 尻尾, 1 = 先端
                    float ang = (a.start + offset + a.span * u) * Mathf.Deg2Rad;
                    Vector3 local = new Vector3(Mathf.Cos(ang) * r, a.height + 0.25f * Mathf.Sin(u * Mathf.PI), Mathf.Sin(ang) * r);
                    Vector3 pos = center + a.tilt * local;
                    a.outer.SetPosition(p, pos);
                    a.inner.SetPosition(p, pos + Vector3.up * 0.02f);
                }
                a.outer.widthMultiplier = width;
                a.inner.widthMultiplier = width * 0.25f;
                a.outer.colorGradient = g;
                a.inner.colorGradient = gInner;
            }
        }
    }
}
