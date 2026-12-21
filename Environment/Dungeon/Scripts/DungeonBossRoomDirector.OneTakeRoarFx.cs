using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonGen
{
    /// <summary>
    /// 咆哮のエフェクト v4（2026-10-17）。調べた結果（claude/majak_research_anim_vfx_1017.md）に沿って作り直した。
    /// <list type="bullet">
    /// <item>吸気: 火の粉が口へ吸い寄せられる。松明がボスの方へ傾いて暗くなる。</item>
    /// <item>山: 口の中の光（顔を内側から照らす）。口から球の衝撃波（縁だけが歪む）。</item>
    /// <item>持続: 弱いパルスを 3 回（大きさ・間隔・強さをばらつかせ、前へずらして向きを出す）。</item>
    /// <item>地面: 頭の真下から低く這って広がる土埃と小石。松明は距離に応じて遅れて外へ倒れる。</item>
    /// <item>炎の髪から火の粉を後ろ・上へ吹き流す。</item>
    /// </list>
    /// 同じ大きさのリングを並べる・画面全体をぼかす、はやらない（安っぽく見える原因）。
    /// </summary>
    public sealed partial class DungeonBossRoomDirector
    {
        /// <summary>
        /// メイキング動画の撮影用（2026-10-20）。咆哮のエフェクトを 1 枚ずつ切って撮るための切り替え。
        /// 保存されない static で、既定はすべて ON（ゲームの見た目は変わらない）。エディタのコードから一時的に変えるだけ。
        /// </summary>
        [System.Flags]
        public enum MakingOfRoarLayer
        {
            None = 0,
            Inhale = 1 << 0,        // 吸い込む火の粉・松明が吸い寄せられる
            MouthLight = 1 << 1,    // 口の中の光
            Shock = 1 << 2,         // 空気の衝撃波
            Burst = 1 << 3,         // 口から噴き出す火の粉・熱の光・髪の炎の燃え上がり
            Dust = 1 << 4,          // 地面を這う土埃
            Rocks = 1 << 5,         // 小石
            TorchWave = 1 << 6,     // 松明が外へ倒れる波
            HairEmbers = 1 << 7,    // 髪から吹き流す火の粉
            Pressure = 1 << 8,      // 画面の圧（色ずれ・歪み・白飛び）
            Shake = 1 << 9,         // カメラの揺れ
            FlameReaction = 1 << 10,// 部屋と本人の炎の煽り
            All = ~0,
        }

        public static MakingOfRoarLayer MakingOfLayers = MakingOfRoarLayer.All;

        static bool Mk(MakingOfRoarLayer layer) => (MakingOfLayers & layer) != 0;

        IEnumerator CoV4RoarFx(BossIntroOneTakeProfile p, GameObject player, float peakDelay)
        {
            Transform head = FindBossBone("maxilar");
            if (head == null) head = FindBossBone("head");
            if (head == null) yield break;
            Vector3 toPlayer = player != null ? player.transform.position - bossLandingPosition : bossIntroFrontDirection;
            toPlayer.y = 0f;
            Vector3 fwd = toPlayer.sqrMagnitude > 1e-3f ? toPlayer.normalized : bossIntroFrontDirection;
            float s = encounter != null ? Mathf.Max(0.5f, encounter.bossScale) : 1f;

            // ---- 吸気（山の 0.6 秒前から）
            float inhaleLead = Mathf.Min(0.6f, peakDelay);
            yield return new WaitForSeconds(Mathf.Max(0f, peakDelay - inhaleLead));
            if (p.v4EmberMaterial != null && Mk(MakingOfRoarLayer.Inhale))
                V4InhaleEmbers(head, p.v4EmberMaterial, inhaleLead, s, p.v5RoarFx ? 2f : 1f);
            if (torchSequencer != null && Mk(MakingOfRoarLayer.Inhale))
                torchSequencer.GustAll(bossLandingPosition, -2.5f, 0.6f, inhaleLead + 0.15f); // 吸い寄せられて少し暗くなる
            yield return new WaitForSeconds(inhaleLead);

            // ---- 山
            Vector3 mouth = head.position + fwd * 0.5f * s;
            if (Mk(MakingOfRoarLayer.MouthLight))
            {
                Light ml = V4MouthLight(head, fwd, s);
                StartCoroutine(CoV4MouthLight(ml, p));
            }
            if (p.v4ShockwaveMaterial != null && Mk(MakingOfRoarLayer.Shock))
            {
                StartCoroutine(CoV4Shock(mouth, fwd, p.v4ShockwaveMaterial, 0.5f, 12f * s, 0.45f, p.v4ShockStrength, 1f, 0f));
                // 持続のパルス: 間隔・大きさ・強さをばらつかせ、少しずつ前へ
                float[] at = { 0.28f, 0.55f, 0.92f };
                float[] k = { 0.6f, 0.4f, 0.25f };
                for (int i = 0; i < at.Length; i++)
                {
                    float jitter = Random.Range(-0.05f, 0.05f);
                    float r = Random.Range(7f, 10f) * s;
                    StartCoroutine(CoV4ShockDelayed(at[i] + jitter, mouth, fwd, p.v4ShockwaveMaterial, 0.4f, r, Random.Range(0.4f, 0.55f), p.v4ShockStrength * k[i], 1.25f, (i + 1) * 0.9f * s));
                }
            }
            if (p.v5RoarFx && bossInstance != null && Mk(MakingOfRoarLayer.Burst))
            {
                // 頭の炎も声と一緒に燃え上がる（MajakFlameHairFx が付いているときだけ）
                var flame = bossInstance.GetComponentInChildren<MajakFlameHairFx>();
                if (flame != null && flame.isActiveAndEnabled) flame.Flare(1f, 2.2f);
            }
            if (p.v5RoarFx && p.v4EmberMaterial != null && Mk(MakingOfRoarLayer.Burst))
            {
                V5MouthBurst(head, fwd, p.v4EmberMaterial, s, p.v5BurstCount);
                V5MouthFlash(head, fwd, p.v4EmberMaterial, s);
            }
            Vector3 floor = new Vector3(head.position.x, bossLandingPosition.y + 0.05f, head.position.z) + fwd * 0.8f * s;
            if (p.v4DustMaterial != null && Mk(MakingOfRoarLayer.Dust))
                StartCoroutine(CoV4GroundDust(floor, p.v4DustMaterial, s, p.v5RoarFx));
            if (Mk(MakingOfRoarLayer.Rocks))
                V2SpawnRocks(floor + Vector3.up * 0.2f, Vector3.up * 0.8f, 10, 0.04f, 0.12f, 1.8f, 3.8f, p.v2RockMaterial, 2.5f, 2.5f);
            if (torchSequencer != null && Mk(MakingOfRoarLayer.TorchWave))
                StartCoroutine(CoV4TorchWave(bossLandingPosition, 40f, 9f, 0.35f, 1.8f));
            Transform hair = FindBossBone("hair");
            if (hair != null && p.v4EmberMaterial != null && Mk(MakingOfRoarLayer.HairEmbers))
                V4BlowEmbers(hair, fwd, p.v4EmberMaterial, 1.6f, s);
        }

        IEnumerator CoV4ShockDelayed(float delay, Vector3 at, Vector3 fwd, Material mat, float r0, float r1, float dur, float strength, float stretch, float forward)
        {
            yield return new WaitForSeconds(delay);
            yield return CoV4Shock(at, fwd, mat, r0, r1, dur, strength, stretch, forward);
        }

        IEnumerator CoV4Shock(Vector3 at, Vector3 fwd, Material mat, float r0, float r1, float dur, float strength, float stretch, float forward)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            g.name = "BossIntroV4Shock";
            Destroy(g.GetComponent<Collider>());
            var mr = g.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var m = new Material(mat);
            mr.sharedMaterial = m;
            v2Spawned.Add(g);
            g.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            float t = 0f;
            while (g != null && t < dur)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / dur);
                float e = 1f - Mathf.Pow(1f - u, 3f); // 速く出て、ゆっくり広がる
                float r = Mathf.Lerp(r0, r1, e);
                g.transform.position = at + fwd * forward * e;
                g.transform.localScale = new Vector3(r, r * 0.9f, r * stretch) * 2f;
                m.SetFloat("_Strength", strength * (1f - u * 0.6f));
                m.SetFloat("_Fade", Mathf.Clamp01(u / 0.06f) * (1f - u) * (1f - u * 0.3f));
                yield return null;
            }
            if (g != null) Destroy(g);
        }

        Light V4MouthLight(Transform head, Vector3 fwd, float s)
        {
            var go = new GameObject("BossIntroV4MouthLight");
            go.transform.SetParent(head, false);
            go.transform.position = head.position + fwd * 0.6f * s;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.62f, 0.32f);
            l.range = 9f * s;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            v2Spawned.Add(go);
            return l;
        }

        IEnumerator CoV4MouthLight(Light l, BossIntroOneTakeProfile p)
        {
            float t = 0f, peak = p.v4MouthLightIntensity;
            while (l != null && t < 1.9f)
            {
                t += Time.deltaTime;
                float spike = Mathf.Clamp01(t / 0.04f) * Mathf.Exp(-t / 0.15f);
                float sustain = 0.25f * Mathf.SmoothStep(1f, 0f, (t - 0.8f) / 1.0f) * (0.8f + 0.2f * Mathf.PerlinNoise(t * 18f, 0.1f));
                l.intensity = peak * (spike + sustain);
                yield return null;
            }
            if (l != null) Destroy(l.gameObject);
        }

        ParticleSystem V4Particles(string name, Vector3 at, Material mat, out ParticleSystemRenderer pr)
        {
            var go = new GameObject(name);
            go.transform.position = at;
            v2Spawned.Add(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            return ps;
        }

        void V4InhaleEmbers(Transform head, Material mat, float seconds, float s, float boost = 1f)
        {
            var ps = V4Particles("BossIntroV4Inhale", head.position, mat, out var pr);
            ps.transform.SetParent(head, true);
            var main = ps.main;
            main.duration = seconds; main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(-9f * s, -5f * s); // 中心へ
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f * s * boost, 0.14f * s * boost);
            main.startColor = new Color(1f, 0.62f, 0.3f, 1f);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 2.6f * s; sh.radiusThickness = 0.2f;
            var em = ps.emission; em.rateOverTime = 260f * boost;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            pr.renderMode = ParticleSystemRenderMode.Stretch; pr.velocityScale = 0.05f; pr.lengthScale = 1.5f;
            ps.Play();
            Destroy(ps.gameObject, seconds + 1f);
        }

        void V4BlowEmbers(Transform hair, Vector3 fwd, Material mat, float seconds, float s)
        {
            var ps = V4Particles("BossIntroV4Embers", hair.position, mat, out var pr);
            ps.transform.SetParent(hair, true);
            ps.transform.rotation = Quaternion.LookRotation((-fwd + Vector3.up * 0.9f).normalized);
            var main = ps.main;
            main.duration = seconds; main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f * s, 9f * s);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f * s, 0.16f * s);
            main.startColor = new Color(3.0f, 1.3f, 0.45f, 1f);
            main.gravityModifier = -0.15f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 28f; sh.radius = 0.5f * s;
            var em = ps.emission; em.rateOverTime = new ParticleSystem.MinMaxCurve(280f, new AnimationCurve(new Keyframe(0, 1), new Keyframe(0.6f, 0.5f), new Keyframe(1, 0)));
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.drag = 1.6f; lim.multiplyDragByParticleSize = false;
            var noise = ps.noise; noise.enabled = true; noise.strength = 1.2f; noise.frequency = 0.6f; noise.scrollSpeed = 0.8f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.5f, 0.3f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            pr.renderMode = ParticleSystemRenderMode.Stretch; pr.velocityScale = 0.03f; pr.lengthScale = 1.2f;
            ps.Play();
            Destroy(ps.gameObject, seconds + 2.5f);
        }

        IEnumerator CoV4GroundDust(Vector3 at, Material mat, float s, bool v5 = false)
        {
            var ps = V4Particles("BossIntroV4Dust", at, mat, out var pr);
            ps.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // 円は地面に沿って
            var main = ps.main;
            main.duration = 0.65f; main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.4f * s * (v5 ? 1.5f : 1f), 2.8f * s * (v5 ? 1.5f : 1f));
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = v5 ? new Color(0.66f, 0.56f, 0.56f, 1f) : new Color(0.42f, 0.38f, 0.44f, 1f);
            main.gravityModifier = v5 ? -0.07f : -0.015f; // v5: 低い位置のカメラにも入るよう、少し立ち上がる
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 1f * s; sh.radiusThickness = 0f;
            var em = ps.emission; em.rateOverTime = 170f;
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.drag = 1.2f;
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(1, 1.4f)));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(v5 ? 0.8f : 0.55f, 0.12f), new GradientAlphaKey(v5 ? 0.45f : 0.3f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            pr.sortMode = ParticleSystemSortMode.Distance;
            ps.Play();
            // 発生範囲そのものを広げる（煙を速度で撃ち出さない）
            float t = 0f;
            while (ps != null && t < 0.65f)
            {
                t += Time.deltaTime;
                var shp = ps.shape;
                shp.radius = Mathf.Lerp(1f, 8f, 1f - Mathf.Pow(1f - t / 0.65f, 2f)) * s;
                yield return null;
            }
            if (ps != null) Destroy(ps.gameObject, 3.5f);
        }

        IEnumerator CoV4TorchWave(Vector3 from, float speed, float force, float dim, float seconds)
        {
            if (torchSequencer == null) yield break;
            foreach (BossRoomTorch torch in Object.FindObjectsByType<BossRoomTorch>(FindObjectsSortMode.None))
            {
                if (torch == null || !torch.IsLit) continue;
                Vector3 d = torch.FlamePosition - from; d.y = 0f;
                float delay = d.magnitude / Mathf.Max(1f, speed);
                StartCoroutine(CoV4TorchGustAfter(torch, d.normalized * force, dim, seconds, delay));
            }
        }

        IEnumerator CoV4TorchGustAfter(BossRoomTorch torch, Vector3 wind, float dim, float seconds, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (torch != null) torch.Gust(wind, dim, seconds);
        }

        /// <summary>v5: 口から前へ噴き出す火の粉。顔に寄ったカメラの中で「声が出た」ことを見せる主役。</summary>
        void V5MouthBurst(Transform head, Vector3 fwd, Material mat, float s, int count)
        {
            var ps = V4Particles("BossIntroV5Burst", head.position + fwd * 0.35f * s, mat, out var pr);
            ps.transform.rotation = Quaternion.LookRotation((fwd + Vector3.up * 0.12f).normalized);
            var main = ps.main;
            main.duration = 0.9f; main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(9f * s, 24f * s);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f * s, 0.32f * s);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.5f, 1f), new Color(1f, 0.45f, 0.18f, 1f));
            main.gravityModifier = 0.25f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(64, count + 64);
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 34f; sh.radius = 0.25f * s;
            var em = ps.emission; em.rateOverTime = 0f;
            // 最初の 1 発で大半、残りは声の持続に合わせて細く出し続ける
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)(count * 0.6f)), new ParticleSystem.Burst(0.12f, (short)(count * 0.25f)) });
            em.rateOverTime = new ParticleSystem.MinMaxCurve(count * 0.25f, new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 0)));
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.drag = 2.4f; lim.multiplyDragByParticleSize = false;
            var noise = ps.noise; noise.enabled = true; noise.strength = 1.6f; noise.frequency = 0.8f; noise.scrollSpeed = 1.2f;
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 0.2f)));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.4f, 0.2f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            pr.renderMode = ParticleSystemRenderMode.Stretch; pr.velocityScale = 0.045f; pr.lengthScale = 1.2f;
            ps.Play();
            Destroy(ps.gameObject, 3f);
        }

        /// <summary>v5: 口の前に一瞬だけ膨らむ熱の光（大きい柔らかい玉 1 つ）。白く飛ばさず橙で短く。</summary>
        void V5MouthFlash(Transform head, Vector3 fwd, Material mat, float s)
        {
            var ps = V4Particles("BossIntroV5Flash", head.position + fwd * 0.6f * s, mat, out var pr);
            ps.transform.SetParent(head, true);
            var main = ps.main;
            main.duration = 0.1f; main.loop = false;
            main.startLifetime = 0.32f;
            main.startSpeed = 0f;
            main.startSize = 3.2f * s;
            main.startColor = new Color(1f, 0.55f, 0.25f, 0.85f);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var sh = ps.shape; sh.enabled = false;
            var em = ps.emission; em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.35f), new Keyframe(0.25f, 1f), new Keyframe(1, 1.25f)));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.3f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
            Destroy(ps.gameObject, 1.5f);
        }
    }
}
