// 2026-10-07: _Prototypes/LightningDash から本編へ移植（絶対零度の演出）。名前空間を AbsoluteZeroFx に。
// 試作では地面の高さを 0 と決め打ちしていたので、中心の高さを使うように直してある。
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AbsoluteZeroFx
{
    /// <summary>
    /// 絶対零度の演出パーツ。予兆(冷気が集まる) → インパクト(床が凍って広がる・凍結の前線・霜の筋・地を這う冷気) →
    /// 持続(低く漂う冷気・床の脈動) → 余波(床が溶けて消える)。
    /// </summary>
    public static class FrostFX
    {
        public static Color FrostColor = new Color(0.55f, 0.9f, 1f);

        static Material _rim, _streak;

        static Material Unlit(Color c, float intensity)
        {
            var s = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (s == null) s = Shader.Find("Sprites/Default");
            var m = new Material(s);
            Color col = c * intensity; col.a = 1f;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Color")) m.SetColor("_Color", col);
            return m;
        }

        public static Material RimMat { get { if (_rim == null) _rim = Unlit(FrostColor, 2.4f); return _rim; } }
        public static Material StreakMat { get { if (_streak == null) _streak = Unlit(new Color(0.85f, 0.97f, 1f), 1.6f); return _streak; } }

        static ParticleSystem MakePS(string name, Vector3 pos, Material mat, bool stretch = false)
        {
            var go = new GameObject(name);
            go.transform.position = pos;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.Destroy;
            main.startColor = Color.white;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (stretch)
            {
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = 0.025f;
                r.lengthScale = 0.6f;
            }
            return ps;
        }

        static Gradient FadeGradient(Color c, float peakAlpha, float inT = 0.15f)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peakAlpha, inT), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        /// <summary>予兆：周りから冷気の粒が足元へ吸い込まれる。</summary>
        public static void Charge(Vector3 c, Material puff, float time)
        {
            var ps = MakePS("FrostCharge", c + Vector3.up * 0.8f, puff);
            var main = ps.main;
            main.duration = time;
            main.startLifetime = time;
            main.startSpeed = -3.6f / time;           // 半径ぶんを time 秒で戻る
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.35f);
            main.startColor = new Color(0.8f, 0.95f, 1f, 1f);
            var em = ps.emission;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 70) });
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 3.6f;
            sh.radiusThickness = 0f;                   // 球の表面から出す
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeGradient(Color.white, 1f, 0.3f);
            ps.Play();
        }

        /// <summary>インパクト：外へ飛ぶ霜の筋。</summary>
        public static void Streaks(Vector3 c, int count)
        {
            var ps = MakePS("FrostStreaks", c + Vector3.up * 0.6f, StreakMat, true);
            var main = ps.main;
            main.duration = 0.2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(8f, 18f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
            main.gravityModifier = 0.4f;
            var em = ps.emission;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Hemisphere;
            sh.radius = 0.3f;
            sh.rotation = new Vector3(-90f, 0f, 0f);   // 上向きの半球
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeGradient(Color.white, 1f, 0.05f);
            ps.Play();
        }

        /// <summary>インパクト：凍結の前線と一緒に地を這って広がる冷気。</summary>
        public static void MistWave(Vector3 groundCenter, Material puff, float radius, float speed)
        {
            var ps = MakePS("FrostMistWave", groundCenter + Vector3.up * 0.3f, puff);
            var main = ps.main;
            main.duration = 0.1f;
            float life = radius / speed * 1.25f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.8f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.75f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.6f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.9f, 0.97f, 1f, 1f);
            var em = ps.emission;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 90) });
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = 0.6f;
            sh.radiusThickness = 0f;
            sh.rotation = new Vector3(90f, 0f, 0f);    // 地面と平行
            var lim = ps.limitVelocityOverLifetime;      // 外周で減速して溜まる
            lim.enabled = true;
            lim.limit = speed * 0.25f;
            lim.dampen = 0.08f;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 1.6f)));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeGradient(Color.white, 0.55f, 0.1f);
            ps.Play();
        }

        /// <summary>持続：凍った床の上に低く漂う冷気。duration 秒出し続ける。</summary>
        public static void LingeringMist(Vector3 groundCenter, Material puff, float radius, float duration)
        {
            var ps = MakePS("FrostMistLinger", groundCenter + Vector3.up * 0.15f, puff);
            var main = ps.main;
            main.duration = Mathf.Max(0.1f, duration);
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.88f, 0.96f, 1f, 1f);
            var em = ps.emission;
            em.rateOverTime = radius * 4f;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = radius * 0.95f;
            sh.radiusThickness = 1f;
            sh.rotation = new Vector3(90f, 0f, 0f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(0.05f, 0.25f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeGradient(Color.white, 0.22f, 0.3f);
            ps.Play();
        }
    }

    /// <summary>
    /// 凍った床(デカール)。中心から一気に広がり(凍結の前線が光る)、hold 秒残って脈打ち、fade 秒で溶けて消える。
    /// 冷たい光も一緒に灯して、床の上を青く照らす。
    /// </summary>
    public class FrozenGround : MonoBehaviour
    {
        DecalProjector dp;
        LineRenderer rim;
        Light glow;
        float radius, grow, hold, fade, t;
        float groundY;
        const float Depth = 4f;
        const int RimSegments = 64;
        float[] rimJitter;

        public static FrozenGround Spawn(Vector3 groundCenter, Material decalMat, float radius, float growSeconds, float holdSeconds, float fadeSeconds)
        {
            var go = new GameObject("FrozenGround");
            go.transform.position = new Vector3(groundCenter.x, groundCenter.y + Depth * 0.5f, groundCenter.z); // 地面の上 Depth/2 から下向きに Depth
            go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f); // 下向きに投影。毎回向きを変えて同じ模様に見せない
            var fg = go.AddComponent<FrozenGround>();
            fg.Init(decalMat, radius, growSeconds, holdSeconds, fadeSeconds);
            return fg;
        }

        void Init(Material decalMat, float radius, float grow, float hold, float fade)
        {
            this.radius = radius; this.grow = Mathf.Max(0.05f, grow); this.hold = hold; this.fade = Mathf.Max(0.05f, fade);
            groundY = transform.position.y - Depth * 0.5f;

            dp = gameObject.AddComponent<DecalProjector>();
            dp.material = decalMat;
            dp.pivot = new Vector3(0f, 0f, Depth * 0.5f);
            dp.size = new Vector3(0.01f, 0.01f, Depth);
            dp.fadeFactor = 1f;

            // 凍結の前線(光る輪)
            var rgo = new GameObject("FrostRim");
            rgo.transform.SetParent(transform, false);
            rim = rgo.AddComponent<LineRenderer>();
            rim.sharedMaterial = FrostFX.RimMat;
            rim.useWorldSpace = true;
            rim.loop = true;
            rim.positionCount = RimSegments;
            rim.shadowCastingMode = ShadowCastingMode.Off;
            rim.receiveShadows = false;
            rim.alignment = LineAlignment.TransformZ;   // 地面に寝かせる
            rgo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            rimJitter = new float[RimSegments];
            for (int i = 0; i < RimSegments; i++) rimJitter[i] = Random.Range(0.95f, 1.04f);

            // 冷たい光
            var lgo = new GameObject("FrostGlow");
            lgo.transform.SetParent(transform, false);
            lgo.transform.position = new Vector3(transform.position.x, groundY + 1.5f, transform.position.z);
            glow = lgo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = FrostFX.FrostColor;
            glow.range = radius * 1.6f;
            glow.shadows = LightShadows.None;
            glow.intensity = 0f;
            Apply();
        }

        void Update()
        {
            t += Time.deltaTime;
            Apply();
            if (t >= grow + hold + fade) Destroy(gameObject);
        }

        void Apply()
        {
            float g = Mathf.Clamp01(t / grow);
            float eased = 1f - (1f - g) * (1f - g) * (1f - g);
            float d;
            float alpha;
            if (t < grow)
            {
                d = radius * 2f * eased;
                alpha = 1f;
            }
            else if (t < grow + hold)
            {
                float k = (t - grow);
                d = radius * 2f;
                alpha = 0.92f + 0.08f * Mathf.Sin(k * 5f);   // ゆっくり脈打つ
            }
            else
            {
                float k = Mathf.Clamp01((t - grow - hold) / fade);
                d = radius * 2f * (1f + 0.04f * k);
                alpha = 1f - k * k;
            }
            dp.size = new Vector3(d, d, Depth);
            dp.fadeFactor = Mathf.Clamp01(alpha);

            // 前線：広がっている間だけ光り、止まったら素早く消える
            float rimAlpha = t < grow ? 1f : Mathf.Clamp01(1f - (t - grow) / 0.25f);
            rim.enabled = rimAlpha > 0.01f;
            if (rim.enabled)
            {
                float rr = d * 0.5f * 0.95f;
                Vector3 c = new Vector3(transform.position.x, groundY + 0.06f, transform.position.z);
                for (int i = 0; i < RimSegments; i++)
                {
                    float a = (float)i / RimSegments * Mathf.PI * 2f;
                    float j = rimJitter[i] * Random.Range(0.985f, 1.015f);
                    rim.SetPosition(i, c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * rr * j);
                }
                rim.widthMultiplier = 0.28f * rimAlpha;
            }

            // 光：インパクトで強く、持続中は弱く残り、余波で消える
            float flash = Mathf.Exp(-t / 0.15f) * 3f;
            float sustain = t < grow + hold ? 1.2f : 1.2f * Mathf.Clamp01(1f - (t - grow - hold) / fade);
            glow.intensity = flash + sustain;
        }
    }
}
