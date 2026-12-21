using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DungeonGen
{
    /// <summary>
    /// ボス登場ワンカットの「v2」追加演出（2026-10-17 午後）。<see cref="BossIntroOneTakeProfile.v2"/> を OFF にすると一切使われない。
    /// 赤い目・刃が縁に掛かる溜め・落下の筋とスロー・床のひび/衝撃波/飛ぶ岩・松明の煽り・
    /// 咆哮の画面圧（色収差・歪み・白飛び）・天井の砂・光の色・刃の火花・重ねた音。
    /// 設計: claude/cinematics_handoff_1017.md の A〜D。
    /// </summary>
    public sealed partial class DungeonBossRoomDirector
    {
        Volume v2Volume;
        ChromaticAberration v2Ca;
        LensDistortion v2Ld;
        ColorAdjustments v2Color;
        AudioReverbZone v2ReverbZone;
        AudioSource v2Hum;
        Light v2FireLight;
        readonly List<GameObject> v2Spawned = new List<GameObject>();
        readonly List<TrailRenderer> v2Trails = new List<TrailRenderer>();
        float v2ListenerVolume = 1f;
        bool v2ListenerTouched;

        // ------------------------------------------------------------------ 共通

        void V2Begin(BossIntroOneTakeProfile p, Vector3 roomCenter, float roomRadius)
        {
            var go = new GameObject("BossIntroV2Volume");
            go.transform.SetParent(transform, false);
            v2Spawned.Add(go);
            v2Volume = go.AddComponent<Volume>();
            v2Volume.isGlobal = true;
            v2Volume.priority = 200f;
            VolumeProfile prof = ScriptableObject.CreateInstance<VolumeProfile>();
            v2Volume.sharedProfile = prof;
            v2Ca = prof.Add<ChromaticAberration>(true);
            v2Ca.intensity.Override(0f);
            v2Ld = prof.Add<LensDistortion>(true);
            v2Ld.intensity.Override(0f);
            v2Color = prof.Add<ColorAdjustments>(false);
            v2Color.active = true;

            if (p.v2Reverb)
            {
                var rz = new GameObject("BossIntroV2Reverb");
                rz.transform.position = roomCenter + Vector3.up * 2f;
                v2Spawned.Add(rz);
                v2ReverbZone = rz.AddComponent<AudioReverbZone>();
                v2ReverbZone.reverbPreset = p.v2ReverbPreset;
                v2ReverbZone.minDistance = Mathf.Max(8f, roomRadius);
                v2ReverbZone.maxDistance = roomRadius + 12f;
            }

            v2ListenerVolume = AudioListener.volume;
        }

        void V2End()
        {
            foreach (GameObject g in v2Spawned)
                if (g != null)
                    Destroy(g);
            v2Spawned.Clear();
            V2RemoveTrails();
            if (v2Hum != null) Destroy(v2Hum.gameObject);
            v2Hum = null;
            if (v2FireLight != null) Destroy(v2FireLight.gameObject);
            v2FireLight = null;
            if (v2ListenerTouched)
                AudioListener.volume = v2ListenerVolume;
            v2ListenerTouched = false;
            if (torchSequencer != null)
                torchSequencer.TintAll(Color.white, 0f);
            v2Volume = null;
            v2FireScale = 1f;
        }

        /// <summary>大きい音: 距離で痩せないよう、減衰をほぼ無くしてから少しだけ 3D に（部屋の残響が乗る）。</summary>
        AudioSource V2PlayBig(AudioClip clip, Vector3 at, float volume, float pitch = 1f)
        {
            if (clip == null || volume <= 0.001f)
                return null;
            AudioSource src = GameSfx.CreateEphemeral("BossIntroV2 Big", at, GameSfxBus.Sfx, pitch, clip.length + 0.5f);
            src.spatialBlend = 0.4f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 40f;
            src.maxDistance = 400f;
            src.dopplerLevel = 0f;
            src.volume = 1f;
            src.PlayOneShot(clip, volume);
            return src;
        }

        IEnumerator CoV2DuckListener(float to, float fall, float hold, float rise)
        {
            if (!v2ListenerTouched)
            {
                v2ListenerVolume = AudioListener.volume;
                v2ListenerTouched = true;
            }
            float from = AudioListener.volume, t = 0f;
            while (t < fall) { t += Time.unscaledDeltaTime; AudioListener.volume = Mathf.Lerp(from, v2ListenerVolume * to, t / Mathf.Max(0.001f, fall)); yield return null; }
            AudioListener.volume = v2ListenerVolume * to;
            if (hold > 0f) yield return new WaitForSecondsRealtime(hold);
            if (rise >= 0f) yield return CoV2RestoreListener(rise);
        }

        IEnumerator CoV2RestoreListener(float rise)
        {
            float from = AudioListener.volume, t = 0f;
            while (t < rise) { t += Time.unscaledDeltaTime; AudioListener.volume = Mathf.Lerp(from, v2ListenerVolume, t / Mathf.Max(0.001f, rise)); yield return null; }
            AudioListener.volume = v2ListenerVolume;
        }

        void V2RestoreListenerNow()
        {
            if (v2ListenerTouched)
                AudioListener.volume = v2ListenerVolume;
        }

        /// <summary>画面の圧: 色収差・樽型の歪み・白飛びを一瞬で上げて戻す。</summary>
        IEnumerator CoV2ScreenPulse(float ca, float ld, float exposure, float seconds)
        {
            if (v2Ca == null)
                yield break;
            float baseExp = 0f;
            ColorAdjustments stackColor = VolumeManager.instance.stack.GetComponent<ColorAdjustments>();
            if (stackColor != null && !v2Color.postExposure.overrideState)
                baseExp = stackColor.postExposure.value;
            float t = 0f;
            while (t < seconds && v2Ca != null)
            {
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / seconds);
                float att = Mathf.Clamp01(t / 0.04f);
                float k = att * (1f - u) * (1f - u);
                v2Ca.intensity.Override(Mathf.Clamp01(ca * k));
                v2Ld.intensity.Override(ld * k);
                float flash = exposure * att * Mathf.Exp(-t / 0.09f);
                v2Color.postExposure.Override(baseExp + flash);
                yield return null;
            }
            if (v2Ca != null)
            {
                v2Ca.intensity.Override(0f);
                v2Ld.intensity.Override(0f);
                v2Color.postExposure.overrideState = false;
            }
        }

        static GameObject V2Quad(string name, Material mat, Color color)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            Object.Destroy(q.GetComponent<Collider>());
            var r = q.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (mat != null)
            {
                var m = new Material(mat);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                r.sharedMaterial = m;
            }
            return q;
        }

        static void V2SetQuadColor(GameObject q, Color c)
        {
            if (q == null) return;
            var r = q.GetComponent<MeshRenderer>();
            if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_BaseColor"))
                r.sharedMaterial.SetColor("_BaseColor", c);
        }

        // ------------------------------------------------------------------ ③ ゲート: 部屋が赤く染まる・うなり

        IEnumerator CoV2RoomTint(Color c, float to, float seconds)
        {
            if (torchSequencer == null)
                yield break;
            float t = 0f;
            while (t < seconds)
            {
                t += Time.deltaTime;
                torchSequencer.TintAll(c, to * Mathf.SmoothStep(0f, 1f, t / Mathf.Max(0.01f, seconds)));
                yield return null;
            }
            torchSequencer.TintAll(c, to);
        }

        void V2StartGateHum(BossIntroOneTakeProfile p)
        {
            if (p.v2GateHumLoop == null)
                return;
            v2Hum = MakeLoop("BossIntroV2GateHum", p.v2GateHumLoop);
            StartCoroutine(CoLoopVolume(v2Hum, p.v2GateHumVolume, 1.2f, -1f));
        }

        // ------------------------------------------------------------------ ④ 赤い目

        static float GateRimRadius(GameObject gate)
        {
            if (gate == null)
                return 2f;
            float best = 0f;
            foreach (MeshFilter mf in gate.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Vector3 s = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale);
                best = Mathf.Max(best, Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y)) * 0.5f);
            }
            return best > 0.1f ? best : 2f;
        }

        IEnumerator CoV2Eyes(GameObject gate, Vector3 gatePos, Vector3 normal, BossIntroOneTakeProfile p, System.Action onGlare, System.Func<bool> keep, System.Func<Vector3> headPos = null)
        {
            if (p.v2EyeMaterial == null)
                yield break;
            var root = new GameObject("BossIntroV2Eyes");
            v2Spawned.Add(root);
            float rim = GateRimRadius(gate);
            Vector3 up = gate != null ? gate.transform.up : Vector3.forward;
            root.transform.position = gatePos + normal * 0.12f + up * rim * 0.05f;
            GameObject l = V2Quad("EyeL", p.v2EyeMaterial, Color.black);
            GameObject r = V2Quad("EyeR", p.v2EyeMaterial, Color.black);
            l.transform.SetParent(root.transform, false);
            r.transform.SetParent(root.transform, false);
            l.transform.localPosition = Vector3.left * p.v2EyeSpacing * 0.5f;
            r.transform.localPosition = Vector3.right * p.v2EyeSpacing * 0.5f;
            // 目尻を少し吊り上げる（睨み）
            l.transform.localRotation = Quaternion.Euler(0f, 0f, -12f);
            r.transform.localRotation = Quaternion.Euler(0f, 0f, 12f);

            float total = Mathf.Max(0.5f, p.v2EyeSeconds);
            float t = 0f;
            bool glared = false;
            Camera cam = Camera.main;
            while (keep())
            {
                t += Time.deltaTime;
                float u = t / total;
                // 開き方: 細く開く(0〜0.28) → 保つ → まばたき(0.42〜0.5) → 見開く(0.5〜0.62) → 睨み続ける
                float open, glow;
                if (u < 0.28f) { open = 0.16f * Mathf.SmoothStep(0f, 1f, u / 0.28f); glow = Mathf.SmoothStep(0f, 0.6f, u / 0.28f); }
                else if (u < 0.42f) { open = 0.16f; glow = 0.6f; }
                else if (u < 0.45f) { open = Mathf.Lerp(0.16f, 0f, (u - 0.42f) / 0.03f); glow = 0.6f; }
                else if (u < 0.5f) { open = Mathf.Lerp(0f, 0.2f, (u - 0.45f) / 0.05f); glow = 0.65f; }
                else if (u < 0.6f) { float k = Mathf.SmoothStep(0f, 1f, (u - 0.5f) / 0.1f); open = Mathf.Lerp(0.2f, 0.62f, k); glow = Mathf.Lerp(0.65f, 1.35f, k); }
                else { open = 0.62f + 0.02f * Mathf.Sin(t * 9f); glow = 1.1f + 0.15f * Mathf.Sin(t * 13f) + 0.1f * Mathf.PerlinNoise(t * 7f, 0.2f); }
                if (!glared && u >= 0.5f) { glared = true; onGlare?.Invoke(); }

                Vector3 s = new Vector3(p.v2EyeWidth, p.v2EyeWidth * 0.5f * Mathf.Max(0.001f, open), 1f);
                l.transform.localScale = s;
                r.transform.localScale = s;
                Color c = p.v2EyeColor * glow;
                c.a = 1f;
                V2SetQuadColor(l, c);
                V2SetQuadColor(r, c);
                if (cam == null) cam = Camera.main;
                if (cam != null)
                {
                    Vector3 away = root.transform.position - cam.transform.position;
                    root.transform.rotation = Quaternion.LookRotation(away, Vector3.up);
                }
                yield return null;
            }
            // v5: 落ちていく頭について、目もゲートの闇の中を下がっていく。
            // 頭がゲートの面を抜けて本物の顔が見える所で消す（本人 17:22「目が見えていたのに急に消える」）
            if (headPos != null && root != null)
            {
                Vector3 h0 = headPos();
                Vector3 e0 = root.transform.position;
                float tt = 0f;
                while (root != null && tt < 2.5f)
                {
                    tt += Time.deltaTime;
                    Vector3 h = headPos();
                    Vector3 off = h - h0;
                    off -= normal * Vector3.Dot(off, normal);
                    Vector3 pos = e0 + off;
                    root.transform.position = pos;
                    Vector3 fromC = pos - gatePos; fromC -= normal * Vector3.Dot(fromC, normal);
                    // 頭が面の手前へ出た、または目が縁まで来た
                    if (Vector3.Dot(normal, h - gatePos) > -0.15f || fromC.magnitude > rim * 0.92f)
                        break;
                    float glow = 1.15f + 0.15f * Mathf.Sin(tt * 13f);
                    Color c = p.v2EyeColor * glow; c.a = 1f;
                    V2SetQuadColor(l, c); V2SetQuadColor(r, c);
                    if (cam == null) cam = Camera.main;
                    if (cam != null)
                        root.transform.rotation = Quaternion.LookRotation(root.transform.position - cam.transform.position, Vector3.up);
                    yield return null;
                }
            }
            // 落下: 一瞬強く光って消える
            float f = 0f;
            while (f < 0.18f && root != null)
            {
                f += Time.deltaTime;
                Color c = p.v2EyeColor * Mathf.Lerp(2.2f, 0f, f / 0.18f);
                c.a = 1f;
                V2SetQuadColor(l, c);
                V2SetQuadColor(r, c);
                yield return null;
            }
            if (root != null) Destroy(root);
        }

        // ------------------------------------------------------------------ C2 溜め: 刃が縁に掛かる・石と砂が落ちる

        IEnumerator CoV2Grip(GameObject gate, Vector3 gatePos, Vector3 normal, BossIntroOneTakeProfile p, float bossH)
        {
            float rim = GateRimRadius(gate);
            Vector3 right = gate != null ? gate.transform.right : Vector3.right;
            Vector3 up = gate != null ? gate.transform.up : Vector3.forward;
            // 縁のカメラ側（下側）2 か所
            var points = new List<Vector3>();
            // gate.up はカメラから遠い側を向くので、手前（下側）は -up の反対… 実測で +側が手前の縁になる
            foreach (float deg in new[] { p.v2GripAngleA, p.v2GripAngleB })
            {
                float a = deg * Mathf.Deg2Rad;
                points.Add(gatePos + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * rim * p.v2GripRimFactor);
            }

            // ボスの両手の刃を写し取る
            var blades = new List<Transform>();
            var bladeLen = new List<float>();
            var bladeBaseLocal = new List<Vector3>();
            GameObject holder = new GameObject("BossIntroV2GripBlades");
            v2Spawned.Add(holder);
            foreach (string bn in new[] { "Cube", "Cube.002" })
            {
                Transform src = FindBossBone(bn);
                MeshFilter mf = src != null ? src.GetComponent<MeshFilter>() : null;
                MeshRenderer mr = src != null ? src.GetComponent<MeshRenderer>() : null;
                if (mf == null || mr == null || mf.sharedMesh == null) continue;
                var go = new GameObject("GripBlade_" + bn);
                go.transform.SetParent(holder.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = mr.sharedMaterials;
                r.shadowCastingMode = ShadowCastingMode.Off;
                Vector3 ls = src.lossyScale;
                go.transform.localScale = new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z));
                Bounds b = mf.sharedMesh.bounds;
                blades.Add(go.transform);
                bladeLen.Add(b.size.y * Mathf.Abs(ls.y));
                bladeBaseLocal.Add(new Vector3(b.center.x, b.min.y, b.center.z));
            }
            var mask = new GateRevealMask(holder.transform);
            mask.ShowOnSideOfPlane(gatePos, normal);

            if (p.log)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] v2 溜め rim={rim:F2} blades={blades.Count} len={(bladeLen.Count > 0 ? bladeLen[0] : 0f):F2}", this);

            if (p.v2GripSfx != null)
                StartCoroutine(CoV2SfxDelay(p.v2GripSfx, (points[0] + points[1]) * 0.5f, p.v2ImpactVolume * 1.0f, 0.22f));

            float dur = Mathf.Max(0.3f, p.v2GripSeconds);
            float t = 0f;
            bool debris = false;
            while (t < dur)
            {
                t += Time.deltaTime;
                float u = t / dur;
                for (int i = 0; i < blades.Count && i < points.Count; i++)
                {
                    float L = Mathf.Clamp(bladeLen[i], 0.6f, 4f);
                    Vector3 radial = (points[i] - gatePos).normalized;
                    // 0〜0.25: 面の奥から突き出る / 0.25〜0.4: 縁へ倒れて掛かる / 以後: 掛けたまま力む
                    float pierce = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - (i * 0.08f)) / 0.25f));
                    float hook = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.25f - i * 0.08f) / 0.15f));
                    Vector3 dir = Vector3.Slerp(normal, (radial * 0.75f + normal * 0.5f).normalized, hook).normalized;
                    Vector3 basePt = points[i] - radial * L * 0.15f - normal * L * Mathf.Lerp(1.0f, 0.35f, pierce) + normal * 0.0f;
                    float strain = Mathf.Sin(t * 31f + i) * 0.02f * hook;
                    Quaternion rot = Quaternion.FromToRotation(Vector3.up, dir);
                    blades[i].rotation = rot;
                    blades[i].position = basePt - rot * Vector3.Scale(bladeBaseLocal[i], blades[i].localScale) + radial * strain;
                }
                mask.Reapply();
                if (!debris && u > 0.3f)
                {
                    debris = true;
                    ShakeIntroCamera(0.05f, 0.35f, 20f, 0.4f);
                    foreach (Vector3 pt in points)
                    {
                        V2SpawnRocks(pt, Vector3.down, 7, 0.05f, 0.2f, 0.5f, 2.0f, p.v2RockMaterial, 0.8f);
                        V2SpawnGrainFall(pt, 0.6f, 1.8f, 160f, p.v2SandMaterial, new Color(0.55f, 0.48f, 0.4f, 0.8f));
                    }
                    if (p.v2DebrisSfx != null)
                        V2PlayBig(p.v2DebrisSfx, points[0], p.v2ImpactVolume * 0.7f);
                }
                yield return null;
            }
            // 刃はそのまま落下まで掛けておく（落下の瞬間に外す）
            v2GripHolder = holder;
            v2GripMask = mask;
            v2GripPlanePos = gatePos;
            v2GripPlaneNormal = normal;
        }

        Vector3 v2GripPlanePos, v2GripPlaneNormal;

        /// <summary>
        /// v5: 落下の瞬間に刃をその場で消さず、縁から外れてゲートの奥（面の向こう）へ引き込まれるように動かす。
        /// 面で切るマスクが掛かっているので、奥へ入った所から順に見えなくなる（本人 17:22「剣も出てたのに急に消える」）。
        /// </summary>
        IEnumerator CoV5GripPullIn(GameObject holder, GateRevealMask mask, Vector3 gatePos, Vector3 normal, float seconds)
        {
            if (holder == null) yield break;
            var starts = new List<Vector3>();
            var rots = new List<Quaternion>();
            foreach (Transform b in holder.transform) { starts.Add(b.position); rots.Add(b.rotation); }
            float t = 0f;
            while (holder != null && t < seconds)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / seconds);
                float e = u * u; // 引っ張られて加速する
                int i = 0;
                foreach (Transform b in holder.transform)
                {
                    Vector3 toC = gatePos - starts[i]; toC -= normal * Vector3.Dot(toC, normal);
                    // 縁から内側へ外れつつ、面の奥（-normal）と下へ引き込む
                    b.position = starts[i] + toC * 0.35f * e - normal * 3.2f * e + Vector3.down * 1.2f * e;
                    b.rotation = Quaternion.Slerp(rots[i], Quaternion.LookRotation(-normal, Vector3.up) * Quaternion.Euler(90f, 0f, 0f), e * 0.5f);
                    i++;
                }
                mask?.Reapply();
                yield return null;
            }
            mask?.Clear();
            if (holder != null) Destroy(holder);
        }

        GameObject v2GripHolder;
        GateRevealMask v2GripMask;

        void V2ReleaseGrip(bool pullIn = false)
        {
            if (pullIn && v2GripHolder != null)
            {
                StartCoroutine(CoV5GripPullIn(v2GripHolder, v2GripMask, v2GripPlanePos, v2GripPlaneNormal, 0.28f));
                v2GripHolder = null;
                v2GripMask = null;
                return;
            }
            if (v2GripMask != null) v2GripMask.Clear();
            if (v2GripHolder != null) Destroy(v2GripHolder);
            v2GripHolder = null;
            v2GripMask = null;
        }

        IEnumerator CoV2SfxDelay(AudioClip c, Vector3 at, float v, float delay)
        {
            yield return new WaitForSeconds(delay);
            V2PlayBig(c, at, v);
        }

        void V2SpawnRocks(Vector3 at, Vector3 baseDir, int count, float minSize, float maxSize, float speedMin, float speedMax, Material mat, float spread = 1f, float life = 5f)
        {
            int ignore = LayerMask.NameToLayer("Ignore Raycast");
            for (int i = 0; i < count; i++)
            {
                GameObject r = GameObject.CreatePrimitive(PrimitiveType.Cube);
                r.name = "BossIntroV2Rock";
                if (ignore >= 0) r.layer = ignore;
                float s = Random.Range(minSize, maxSize);
                r.transform.localScale = new Vector3(s, s * Random.Range(0.5f, 0.9f), s * Random.Range(0.6f, 1f));
                r.transform.position = at + Random.insideUnitSphere * 0.3f * spread;
                r.transform.rotation = Random.rotation;
                var mr = r.GetComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                var rb = r.AddComponent<Rigidbody>();
                rb.mass = s * 10f;
                Vector3 d = (baseDir + Random.insideUnitSphere * 0.55f * spread).normalized;
                rb.linearVelocity = d * Random.Range(speedMin, speedMax);
                rb.angularVelocity = Random.insideUnitSphere * 12f;
                rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                Destroy(r, life + Random.Range(0f, 1f));
                v2Spawned.Add(r);
            }
        }

        /// <summary>細かい砂粒が降る（パーティクル）。</summary>
        void V2SpawnGrainFall(Vector3 at, float radius, float seconds, float rate, Material mat, Color color)
        {
            if (mat == null) return;
            var go = new GameObject("BossIntroV2Sand");
            go.transform.position = at;
            go.transform.rotation = Quaternion.LookRotation(Vector3.down);
            v2Spawned.Add(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = seconds;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.07f);
            main.startColor = color;
            main.gravityModifier = 0.9f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 2000;
            var em = ps.emission;
            em.rateOverTime = new ParticleSystem.MinMaxCurve(rate, new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 0)));
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = Mathf.Max(0.05f, radius);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.renderMode = ParticleSystemRenderMode.Stretch;
            pr.velocityScale = 0.04f;
            pr.lengthScale = 1.5f;
            ps.Play();
            Destroy(go, seconds + 2.5f);
        }

        // ------------------------------------------------------------------ ⑤ 落下: 風を切る筋

        void V2AddTrails(BossIntroOneTakeProfile p, float bossH)
        {
            if (p.v2StreakMaterial == null || bossInstance == null)
                return;
            foreach (string n in new[] { "hand.L", "hand.R", "head", "upper_arm.L", "upper_arm.R", "spine", "hair" })
            {
                Transform b = FindBossBone(n);
                if (b == null) continue;
                var go = new GameObject("BossIntroV2Trail");
                go.transform.SetParent(b, false);
                var tr = go.AddComponent<TrailRenderer>();
                tr.sharedMaterial = p.v2StreakMaterial;
                tr.time = 0.16f;
                tr.minVertexDistance = 0.05f;
                float w = bossH * (n == "spine" ? 0.22f : 0.09f);
                tr.widthCurve = new AnimationCurve(new Keyframe(0f, w), new Keyframe(1f, 0f));
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.75f), 0f), new GradientColorKey(new Color(1f, 0.5f, 0.3f), 1f) },
                          new[] { new GradientAlphaKey(0.45f, 0f), new GradientAlphaKey(0f, 1f) });
                tr.colorGradient = g;
                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.Clear();
                v2Trails.Add(tr);
            }
        }

        void V2RemoveTrails()
        {
            foreach (TrailRenderer t in v2Trails)
                if (t != null)
                {
                    t.emitting = false;
                    Destroy(t.gameObject, 0.3f);
                }
            v2Trails.Clear();
        }

        // ------------------------------------------------------------------ ⑥ 着地

        void V2Landing(Vector3 landing, BossIntroOneTakeProfile p, float bossH)
        {
            // 見える床の高さを取り直す（ボス・主人公・トリガーの当たり判定は除く）
            Vector3 floor = landing;
            float bestY = float.MinValue;
            foreach (RaycastHit hit in Physics.RaycastAll(landing + Vector3.up * 3f, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (bossInstance != null && hit.collider.transform.IsChildOf(bossInstance.transform)) continue;
                if (hit.collider.GetComponentInParent<CharacterController>() != null) continue;
                if (hit.collider.attachedRigidbody != null) continue;
                if (hit.point.y > bestY) bestY = hit.point.y;
            }
            if (bestY > float.MinValue)
                floor.y = bestY;
            if (p.log)
                Debug.Log($"[{nameof(DungeonBossRoomDirector)}] v2 着地の床 y={floor.y:F2}（landing y={landing.y:F2}）", this);

            if (p.v2GroundCrack && p.v2CrackMaterial != null)
            {
                GameObject c = V2Quad("BossIntroV2Crack", p.v2CrackMaterial, Color.white);
                c.transform.position = floor + Vector3.up * 0.05f;
                c.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f);
                c.transform.localScale = Vector3.one * p.v2CrackSize;
                // 演出のあとも残しておき、戦闘の途中でゆっくり消す
                StartCoroutine(CoV2FadeQuad(c, 1f, 25f, 6f));
                if (p.v2CrackGlowMaterial != null)
                {
                    // 着地の直後だけ、ひびの奥が熱く光る（すぐ冷める）
                    GameObject g = V2Quad("BossIntroV2CrackGlow", p.v2CrackGlowMaterial, new Color(4f, 1.4f, 0.4f, 1f));
                    g.transform.SetPositionAndRotation(c.transform.position + Vector3.up * 0.01f, c.transform.rotation);
                    g.transform.localScale = c.transform.localScale;
                    StartCoroutine(CoV2CoolGlow(g, new Color(4f, 1.4f, 0.4f, 1f), 1.8f));
                }
            }

            if (p.v2ShockRing && p.v2RingMaterial != null)
                StartCoroutine(CoV2Ring(floor + Vector3.up * 0.08f, p));

            if (p.v2FlyingRocks)
                V2SpawnRocks(floor + Vector3.up * 0.4f, Vector3.up * 0.7f, p.v2RockCount, 0.06f, 0.3f, 5f, 12f, p.v2RockMaterial, 2.2f, 4f);

            if (p.v2TorchGustOnLand && torchSequencer != null)
                torchSequencer.GustAll(landing, 7f, p.v2TorchGustDim, 1.5f);

            if (p.v2LightColor)
            {
                // 顔を白く飛ばさないよう、体の後ろ上に置いて部屋を照らす
                var lg = new GameObject("BossIntroV2FireLight");
                lg.transform.SetParent(bossInstance != null ? bossInstance.transform : transform, true);
                lg.transform.position = landing + Vector3.up * bossH * 1.15f - bossIntroFrontDirection.normalized * 1.8f;
                v2FireLight = lg.AddComponent<Light>();
                v2FireLight.type = LightType.Point;
                v2FireLight.color = p.v2BossFireColor;
                v2FireLight.range = p.v2BossFireRange;
                v2FireLight.shadows = LightShadows.None;
                StartCoroutine(CoV2FireLight(p));
                StartCoroutine(CoV2RoomTint(p.v2BossFireColor, 0.4f, 0.8f));
            }

            if (p.v2LandScreenPulse)
                StartCoroutine(CoV2ScreenPulse(0.7f, -0.22f, 0.5f, 0.55f));

            float v = p.v2ImpactVolume;
            V2PlayBig(p.v2LandHeavySfx, landing, p.v2LandHeavyVolume);
            V2PlayBig(p.v2LandBoomSfx, landing, v * 0.85f);
            V2PlayBig(p.v2RockCrushSfx, landing, v * 0.65f);
            if (p.v2BossHitSfx != null)
                GameSfx.Play2D(p.v2BossHitSfx, v * 0.75f);
            if (p.v2DebrisSfxAfterGrip && p.v2DebrisSfx != null)
                StartCoroutine(CoV2SfxDelay(p.v2DebrisSfx, landing, v * 0.6f, 0.35f));
        }

        IEnumerator CoV2FireLight(BossIntroOneTakeProfile p)
        {
            float t = 0f;
            while (v2FireLight != null && t < 0.9f)
            {
                t += Time.deltaTime;
                float spike = Mathf.Exp(-t / 0.12f) * 2.5f;
                v2FireLight.intensity = v2FireScale * p.v2BossFireIntensity * (Mathf.SmoothStep(0f, 1f, t / 0.05f) + spike);
                yield return null;
            }
            while (v2FireLight != null)
            {
                t += Time.deltaTime;
                v2FireLight.intensity = v2FireScale * p.v2BossFireIntensity * (0.85f + 0.15f * Mathf.PerlinNoise(t * 6f, 0.5f));
                yield return null;
            }
        }

        float v2FireScale = 1f;

        IEnumerator CoV2DimFireLight(float to, float seconds)
        {
            float from = v2FireScale, t = 0f;
            while (t < seconds) { t += Time.deltaTime; v2FireScale = Mathf.Lerp(from, to, t / seconds); yield return null; }
            v2FireScale = to;
        }

        IEnumerator CoV2FadeFireLight(float seconds)
        {
            Light l = v2FireLight;
            v2FireLight = null;
            if (l == null) yield break;
            float from = l.intensity, t = 0f;
            while (l != null && t < seconds)
            {
                t += Time.deltaTime;
                l.intensity = Mathf.Lerp(from, 0f, t / seconds);
                yield return null;
            }
            if (l != null) Destroy(l.gameObject);
        }

        IEnumerator CoV2FadeQuad(GameObject q, float alpha, float wait, float fade)
        {
            if (q == null) yield break;
            var r = q.GetComponent<MeshRenderer>();
            Color c = r.sharedMaterial.HasProperty("_BaseColor") ? r.sharedMaterial.GetColor("_BaseColor") : Color.white;
            yield return new WaitForSeconds(wait);
            float t = 0f;
            while (q != null && t < fade)
            {
                t += Time.deltaTime;
                c.a = alpha * (1f - t / fade);
                V2SetQuadColor(q, c);
                yield return null;
            }
            if (q != null) Destroy(q);
        }

        IEnumerator CoV2CoolGlow(GameObject g, Color c, float seconds)
        {
            float t = 0f;
            while (g != null && t < seconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Pow(1f - t / seconds, 2f);
                Color cc = c * k; cc.a = k;
                V2SetQuadColor(g, cc);
                yield return null;
            }
            if (g != null) Destroy(g);
        }

        IEnumerator CoV2Ring(Vector3 at, BossIntroOneTakeProfile p)
        {
            GameObject ring = V2Quad("BossIntroV2Ring", p.v2RingMaterial, new Color(1f, 0.8f, 0.6f, 1f));
            ring.transform.position = at;
            ring.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            v2Spawned.Add(ring);
            float t = 0f, dur = 0.55f;
            while (ring != null && t < dur)
            {
                t += Time.deltaTime;
                float u = t / dur;
                float k = 1f - (1f - u) * (1f - u) * (1f - u);
                ring.transform.localScale = Vector3.one * Mathf.Lerp(1f, p.v2RingRadius * 2f, k);
                V2SetQuadColor(ring, new Color(2.4f, 1.6f, 1.1f, Mathf.Clamp01((1f - u) * 1.3f)));
                yield return null;
            }
            if (ring != null) Destroy(ring);
        }

        // ------------------------------------------------------------------ ⑦ 刃の火花

        void V2BladeSparks(BossIntroOneTakeProfile p)
        {
            if (p.v2SparkMaterial == null) return;
            Transform a = FindBossBone("Cube");
            Transform b = FindBossBone("Cube.002");
            Vector3 pa = a != null ? a.GetComponent<Renderer>().bounds.center : bossLandingPosition + Vector3.up;
            Vector3 pb = b != null ? b.GetComponent<Renderer>().bounds.center : pa;
            Vector3 mid = (pa + pb) * 0.5f;
            foreach (Vector3 at in new[] { mid, pa, pb })
                V2SparkBurst(at, p.v2SparkMaterial, at == mid ? 110 : 45);
            V2PlayBig(p.v2BladeClashSfx, mid, p.v2ImpactVolume * 0.85f);
            ShakeIntroCamera(0.04f, 0.25f, 26f, 0.3f);
            if (v2FireLight != null)
                StartCoroutine(CoFlashLight(v2FireLight, p.v2BossFireIntensity * 2.2f, 0.25f));
        }

        void V2SparkBurst(Vector3 at, Material mat, int count)
        {
            var go = new GameObject("BossIntroV2Sparks");
            go.transform.position = at;
            v2Spawned.Add(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.2f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 12f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
            main.startColor = new Color(6f, 2.6f, 0.7f, 1f);
            main.gravityModifier = 1.6f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.15f;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.renderMode = ParticleSystemRenderMode.Stretch;
            pr.velocityScale = 0.06f;
            pr.lengthScale = 2f;
            ps.Play();
            Destroy(go, 2f);
        }

        // ------------------------------------------------------------------ ⑨ 咆哮の圧

        IEnumerator CoV2RoarPressure(BossIntroOneTakeProfile p, GameObject player, Vector3 fwd, float ceiling, Vector3 roomCenter, float roomRadius)
        {
            yield return new WaitForSeconds(Mathf.Max(0f, p.v2RoarPeakDelay));
            V2RestoreListenerNow();
            StartCoroutine(CoV2ScreenPulse(p.v2ChromaticPeak, p.v2LensDistortionPeak, p.v2WhiteFlashExposure, 1.1f));
            V2PlayBig(p.v2RoarSubSfx, bossLandingPosition, p.v2ImpactVolume);
            RumbleIntroCamera(0.12f, 0.02f, 1.6f, 9f, 0.6f);
            if (torchSequencer != null && !suppressOldRoarVfx) // v4 は距離で遅れる波で倒す
                torchSequencer.GustAll(bossLandingPosition, 10f, 0.35f, 1.8f);
            if (p.v2BgmOnRoar)
                StartCoroutine(CoFadeBgm(1f, 0.25f));

            // 天井から砂が落ちる
            Vector3 camPos = Camera.main != null ? Camera.main.transform.position : roomCenter;
            int made = 0;
            for (int i = 0; i < 20 && made < 6 && p.v2CeilingSand; i++)
            {
                Vector2 d = Random.insideUnitCircle * roomRadius * 0.75f;
                Vector3 at = new Vector3(roomCenter.x + d.x, ceiling - 0.3f, roomCenter.z + d.y);
                Vector2 flat = new Vector2(at.x - camPos.x, at.z - camPos.z);
                if (flat.magnitude < 6f)
                    continue; // カメラの目の前には降らせない
                V2SpawnGrainFall(at, Random.Range(0.5f, 1.2f), 1.6f, 120f, p.v2SandMaterial, new Color(0.6f, 0.53f, 0.44f, 0.85f));
                made++;
            }
            if (p.v2DebrisSfxAfterGrip && p.v2DebrisSfx != null)
                StartCoroutine(CoV2SfxDelay(p.v2DebrisSfx, roomCenter, p.v2ImpactVolume * 0.5f, 0.4f));

            if (p.v2PlayerShield && player != null)
            {
                if (oneTakePlayerBody == null)
                    oneTakePlayerBody = BossIntroBodyAccent.Attach(player, fwd, 1f);
                if (oneTakePlayerBody != null)
                    oneTakePlayerBody.SetPhase(BossIntroBodyAccent.Phase.PlayerShield);
                StartCoroutine(CoV2PlayerPushed(player, fwd, 0.45f, 0.5f));
            }

            // 咆哮の VFX の「RisingGrit」はテクスチャが無く白い四角に見えるので、演出中だけ丸い砂粒に差し替える
            yield return new WaitForSeconds(0.12f);
            if (p.v2SandMaterial != null)
            {
                foreach (ParticleSystemRenderer pr in Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None))
                {
                    if (pr == null || pr.name != "RisingGrit" || !pr.transform.root.name.StartsWith("VFX_BossRoarBlast"))
                        continue;
                    var m = new Material(p.v2SandMaterial);
                    m.SetColor("_BaseColor", new Color(0.75f, 0.68f, 0.58f, 1f));
                    pr.sharedMaterial = m;
                }
            }

            yield return new WaitForSeconds(0.88f);
            if (p.v2TinnitusSfx != null)
                GameSfx.Play2D(p.v2TinnitusSfx, p.v2TinnitusVolume);
        }

        IEnumerator CoV2PlayerPushed(GameObject player, Vector3 fwd, float dist, float dur)
        {
            var cc = player.GetComponent<CharacterController>();
            float t = 0f, moved = 0f;
            while (t < dur && player != null)
            {
                t += Time.deltaTime;
                float target = dist * (1f - Mathf.Pow(1f - Mathf.Clamp01(t / dur), 3f));
                float step = target - moved;
                moved = target;
                if (cc != null && cc.enabled)
                    cc.Move(-fwd * step + Vector3.down * 0.02f);
                yield return null;
            }
        }
    }
}
