// 2026-10-07: _Prototypes/LightningDash から本編へ移植（絶対零度の演出）。名前空間を AbsoluteZeroFx に。
// 試作では地面の高さを 0 と決め打ちしていたので、中心の高さを使うように直してある。
using UnityEngine;
using UnityEngine.Rendering;

namespace AbsoluteZeroFx
{
    /// <summary>
    /// 地面を走る氷の亀裂。中心から外へ、凍結の波と同じ速さで伸びていき、しばらく残って薄れて消える。
    /// 層：水色の光の膜(加算) + 白いベタ塗りの芯(固体感)。角ばった折れと枝分かれ。
    /// </summary>
    public class IceCrack : MonoBehaviour
    {
        static Texture2D _glowTex, _coreTex;
        static Material _glow, _core;

        static Texture2D MakeStrip(bool solid)
        {
            const int W = 8, H = 32;
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var c = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = Mathf.Abs((y + 0.5f) / H - 0.5f);
                float a;
                if (solid) { a = Mathf.Clamp01((0.5f - v) / 0.15f); a = a * a * (3f - 2f * a); }
                else { a = Mathf.Exp(-(v / 0.2f) * (v / 0.2f)) * Mathf.Clamp01((0.5f - v) / 0.15f); }
                for (int x = 0; x < W; x++) c[y * W + x] = new Color(1f, 1f, 1f, a);
            }
            t.SetPixels(c); t.Apply();
            return t;
        }

        static Material MakeMat(Texture tex, Color col, bool additive)
        {
            var s = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var m = new Material(s);
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", col);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }

        static Material GlowMat { get { if (_glow == null) { if (_glowTex == null) _glowTex = MakeStrip(false); var c = new Color(0.45f, 0.85f, 1f) * 1.6f; c.a = 1f; _glow = MakeMat(_glowTex, c, true); } return _glow; } }
        static Material CoreMat { get { if (_core == null) { if (_coreTex == null) _coreTex = MakeStrip(true); _core = MakeMat(_coreTex, new Color(0.88f, 0.97f, 1f, 1f), false); } return _core; } }

        /// <summary>中心から count 本の亀裂を走らせる。</summary>
        public static void Spawn(Vector3 groundCenter, float radius, int count, float waveSpeed, float hold, float fade)
        {
            for (int i = 0; i < count; i++)
            {
                float ang = (float)i / count * 360f + Random.Range(-12f, 12f);
                var go = new GameObject("IceCrack");
                go.AddComponent<IceCrack>().Init(groundCenter, ang, radius * Random.Range(0.75f, 1.02f), 0.6f, waveSpeed, hold, fade, 0.36f, 0.09f, 2);
            }
        }

        LineRenderer glow, core;
        Vector3[] pts;
        float[] dists;
        float waveSpeed, hold, fade, t, glowW, coreW;
        float endTime;

        void Init(Vector3 center, float angleDeg, float length, float startR, float waveSpeed, float hold, float fade, float glowW, float coreW, int branches)
        {
            this.waveSpeed = waveSpeed; this.hold = hold; this.fade = Mathf.Max(0.05f, fade); this.glowW = glowW; this.coreW = coreW;

            // 角ばった折れ線を外へ伸ばす
            var list = new System.Collections.Generic.List<Vector3>();
            var dl = new System.Collections.Generic.List<float>();
            float a = angleDeg;
            Vector3 c = new Vector3(center.x, center.y + 0.04f, center.z);
            Vector3 p = c + Quaternion.Euler(0f, a, 0f) * Vector3.forward * startR;
            list.Add(p); dl.Add(startR);
            float travelled = startR;
            while (travelled < length)
            {
                a += Random.Range(-28f, 28f);
                float seg = Random.Range(0.4f, 0.9f);
                p += Quaternion.Euler(0f, a, 0f) * Vector3.forward * seg;
                p.y = c.y;
                travelled += seg;
                list.Add(p);
                dl.Add(Vector3.Distance(new Vector3(p.x, 0f, p.z), new Vector3(c.x, 0f, c.z)));
            }
            pts = list.ToArray();
            dists = dl.ToArray();
            endTime = dists[dists.Length - 1] / waveSpeed;

            glow = MakeLine(GlowMat, 0, glowW);
            core = MakeLine(CoreMat, 1, coreW);

            // 枝分かれ(細く短く)
            for (int b = 0; b < branches && pts.Length > 3; b++)
            {
                int idx = Random.Range(1, pts.Length - 1);
                var go = new GameObject("IceCrackBranch");
                float dirAng = Mathf.Atan2(pts[idx].x - c.x, pts[idx].z - c.z) * Mathf.Rad2Deg + Random.Range(30f, 60f) * (Random.value < 0.5f ? -1f : 1f);
                float startDist = dists[idx];
                go.AddComponent<IceCrack>().InitBranch(pts[idx], dirAng, Random.Range(0.8f, 2f), startDist, waveSpeed, hold, fade, glowW * 0.6f, coreW * 0.6f);
            }
            Apply();
        }

        void InitBranch(Vector3 from, float angleDeg, float length, float startDist, float waveSpeed, float hold, float fade, float glowW, float coreW)
        {
            this.waveSpeed = waveSpeed; this.hold = hold; this.fade = Mathf.Max(0.05f, fade); this.glowW = glowW; this.coreW = coreW;
            var list = new System.Collections.Generic.List<Vector3> { from };
            var dl = new System.Collections.Generic.List<float> { startDist };
            float a = angleDeg, travelled = 0f;
            Vector3 p = from;
            while (travelled < length)
            {
                a += Random.Range(-25f, 25f);
                float seg = Random.Range(0.3f, 0.6f);
                p += Quaternion.Euler(0f, a, 0f) * Vector3.forward * seg;
                p.y = from.y;
                travelled += seg;
                list.Add(p); dl.Add(startDist + travelled);
            }
            pts = list.ToArray(); dists = dl.ToArray();
            endTime = dists[dists.Length - 1] / waveSpeed;
            glow = MakeLine(GlowMat, 0, glowW);
            core = MakeLine(CoreMat, 1, coreW);
            Apply();
        }

        LineRenderer MakeLine(Material mat, int order, float w)
        {
            var go = new GameObject("Line" + order);
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = mat;
            lr.useWorldSpace = true;
            lr.alignment = LineAlignment.TransformZ;   // 地面に寝かせる
            lr.numCornerVertices = 0;
            lr.numCapVertices = 1;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sortingOrder = order;
            lr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.25f));
            lr.widthMultiplier = w;
            return lr;
        }

        void Update()
        {
            t += Time.deltaTime;
            if (t >= endTime + hold + fade) { Destroy(gameObject); return; }
            Apply();
        }

        void Apply()
        {
            // 波が届いたところまで伸ばす
            float reach = t * waveSpeed;
            int n = 1;
            while (n < pts.Length && dists[n] <= reach) n++;
            Vector3 tip = pts[n - 1];
            bool partial = n < pts.Length;
            if (partial)
            {
                float k = Mathf.InverseLerp(dists[n - 1], dists[n], reach);
                tip = Vector3.Lerp(pts[n - 1], pts[n], k);
            }
            int count = partial ? n + 1 : n;
            if (count < 2) { glow.enabled = core.enabled = false; return; }
            glow.enabled = core.enabled = true;
            glow.positionCount = core.positionCount = count;
            for (int i = 0; i < n; i++) { glow.SetPosition(i, pts[i]); core.SetPosition(i, pts[i]); }
            if (partial) { glow.SetPosition(n, tip); core.SetPosition(n, tip); }

            // 伸びている先端だけ明るく、その後は保って、最後に薄れて消える
            float sinceEnd = t - endTime;
            float alpha = sinceEnd < hold ? 1f : 1f - Mathf.Clamp01((sinceEnd - hold) / fade);
            float glowA = partial ? 1f : Mathf.Lerp(1f, 0.55f, Mathf.Clamp01(sinceEnd / 0.3f));
            Color gc = new Color(1f, 1f, 1f, alpha * glowA);
            Color cc = new Color(1f, 1f, 1f, alpha);
            glow.startColor = glow.endColor = gc;
            core.startColor = core.endColor = cc;
        }
    }
}
