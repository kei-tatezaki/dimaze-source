using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// スタート部屋に飾りを置く（2026-11-15 夜・本人 01:47「スタート部屋のクオリティアップ」）。
    ///
    /// 前のスタート部屋は 16m 四方の平らな石の床に、真ん中の円い台・門・レバー・壁の灯りだけで、
    /// 「何も起きていない空き部屋」に見えていた。ここで古い塔の物（旗・火鉢・崩れた石・倒れた柱・落ちた像の頭・ろうそく・鎖）と
    /// 漂うほこりを足して、「長く閉じられていた塔の入口」に見せる。
    ///
    /// ・置く物と場所は <see cref="StartRoomDressingSet"/>（Resources/Dungeon/StartRoomDressing）。数字だけで直せる
    /// ・通り道（入口 → 円い台 → 門）と、レバー・門・壁の割れ目（日の差す所）の前には置かない
    /// ・床が無い所には置かない（下へ光線を飛ばして床を探す）
    /// ・層を作り直すたびに置き直す（1 秒おきに見回って、まだ飾っていないスタート部屋を飾る）
    /// 戻す: <see cref="Enabled"/> = false（次の見回りで全部消す）。
    /// </summary>
    public sealed class StartRoomDressing : MonoBehaviour
    {
        public static bool Enabled = true;
        /// <summary>ボス部屋の飾り（2026-11-15）。false にすると次に作るボス部屋から置かない（今ある物は <see cref="Enabled"/> で消す）。</summary>
        public static bool BossEnabled = true;
        const string RootName = "[StartRoomDressing]";

        static StartRoomDressing s_inst;
        StartRoomDressingSet _set, _bossSet;
        bool _setLoaded;
        StartRoomDressingSet _cur;   // 今飾っている部屋の一覧
        float _next;
        readonly List<GameObject> _roots = new List<GameObject>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (s_inst != null) return;
            var go = new GameObject("[StartRoomDressing Runner]");
            DontDestroyOnLoad(go);
            s_inst = go.AddComponent<StartRoomDressing>();
        }

        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;

            if (!Enabled)
            {
                foreach (var r in _roots) if (r != null) Destroy(r);
                _roots.Clear();
                return;
            }
            if (!_setLoaded)
            {
                _setLoaded = true;
                _set = Resources.Load<StartRoomDressingSet>("Dungeon/StartRoomDressing");
                _bossSet = Resources.Load<StartRoomDressingSet>("Dungeon/BossRoomDressing");
                if (_set == null) Debug.LogWarning("[StartRoomDressing] Resources/Dungeon/StartRoomDressing が無いので飾りを置けません");
            }

            foreach (var m in FindObjectsByType<DungeonModule>(FindObjectsSortMode.None))
            {
                if (m == null || !m.gameObject.activeInHierarchy) continue;
                StartRoomDressingSet set = m.kind == ModuleKind.Start ? _set : m.kind == ModuleKind.Boss ? (BossEnabled ? _bossSet : null) : null;
                if (set == null) continue;
                // スタート部屋は「門とレバーがある、いつもの形」だけ（置き場所がこの形の座標で書いてある）
                if (m.kind == ModuleKind.Start && (m.transform.Find("Gate") == null || m.transform.Find("Lever") == null)) continue;
                if (m.transform.Find(RootName) != null) continue;
                _cur = set;
                Dress(m);
            }
            _roots.RemoveAll(r => r == null);
        }

        void Dress(DungeonModule m)
        {
            var root = new GameObject(RootName);
            root.transform.SetParent(m.transform, false);
            _roots.Add(root);
            int placed = 0, skipped = 0;
            foreach (var it in _cur.items)
            {
                if (it == null || it.prefab == null) continue;
                if (Place(m.transform, root.transform, it)) placed++; else skipped++;
            }
            if (_cur.dustMotes) AddDust(root.transform);
            if (_cur.lightShaft) AddShaft(m.transform, root.transform);
            if (_cur.floorSigil) AddSigil(m.transform, root.transform);
            Debug.Log($"[StartRoomDressing] {m.name}: 飾り {placed} 個（床が無くて置かなかった {skipped}）");
        }

        bool Place(Transform room, Transform parent, StartRoomDressingSet.Item it)
        {
            Vector3 target = room.TransformPoint(new Vector3(it.localPos.x, 0f, it.localPos.z));
            float floorY;
            if (!FindFloor(target, room.position.y, _cur.maxFloorAbove, out floorY)) return false;

            var go = Instantiate(it.prefab, parent);
            go.name = it.prefab.name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            if (!it.keepCollider)
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);

            Vector3 ms = ModelSize(go);
            float k;
            if (it.mode == StartRoomDressingSet.Mode.LayDown)
            {
                // 長さ = height、太さ = sizeLongest。立っている柱を横に倒す
                float len = it.height > 0f ? it.height : 3f;
                go.transform.localScale = new Vector3(it.sizeLongest / Mathf.Max(0.01f, ms.x), len / Mathf.Max(0.01f, ms.y), it.sizeLongest / Mathf.Max(0.01f, ms.z));
                go.transform.rotation = room.rotation * Quaternion.Euler(0f, it.yaw, 0f) * Quaternion.Euler(0f, 0f, 90f);
            }
            else if (it.mode == StartRoomDressingSet.Mode.Hang && it.height > 0f && it.sizeLongest > 0f)
            {
                // 吊るす物（鎖）: 長さと太さを別々に（同じ倍率で伸ばすと、長い鎖ほど輪が太くなりすぎた）
                float kx = it.sizeLongest / Mathf.Max(0.01f, Mathf.Max(ms.x, ms.z));
                go.transform.localScale = new Vector3(kx, it.height / Mathf.Max(0.01f, ms.y), kx);
                go.transform.rotation = room.rotation * Quaternion.Euler(0f, it.yaw, 0f);
            }
            else
            {
                k = it.height > 0f ? it.height / Mathf.Max(0.01f, ms.y) : it.sizeLongest / Mathf.Max(0.01f, Mathf.Max(ms.x, ms.z));
                go.transform.localScale = Vector3.one * k;
                go.transform.rotation = room.rotation * Quaternion.Euler(0f, it.yaw, 0f);
            }

            Bounds b = WorldBounds(go);
            Vector3 want = new Vector3(target.x, floorY + it.localPos.y, target.z);
            if (it.mode == StartRoomDressingSet.Mode.Hang)
            {
                // 天井を探して、そこから吊るす（見つからなければ localPos.y の高さ）
                float topY = room.position.y + it.localPos.y;
                if (Physics.Raycast(new Vector3(want.x, floorY + 1f, want.z), Vector3.up, out RaycastHit ch, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    && ch.collider.GetComponentInParent<StartRoomDressing>() == null)
                    topY = ch.point.y + 0.05f;
                go.transform.position += new Vector3(want.x - b.center.x, topY - b.max.y, want.z - b.center.z);
            }
            else
                go.transform.position += new Vector3(want.x - b.center.x, want.y - b.min.y, want.z - b.center.z);

            if (it.flame) AddFlame(go, it);
            return true;
        }

        static bool FindFloor(Vector3 at, float roomY, float maxAbove, out float y)
        {
            y = roomY;
            var hits = Physics.RaycastAll(new Vector3(at.x, roomY + 2.5f, at.z), Vector3.down, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            foreach (var h in hits)
            {
                if (h.collider == null || h.collider.attachedRigidbody != null) continue;
                if (h.collider.GetComponentInParent<Health>() != null) continue;
                if (h.normal.y < 0.7f) continue;
                if (h.point.y > roomY + maxAbove) continue;   // 台や物の上には置かない
                if (h.point.y > best) best = h.point.y;
            }
            if (float.IsNegativeInfinity(best)) return false;
            y = best;
            return true;
        }

        void AddFlame(GameObject host, StartRoomDressingSet.Item it)
        {
            Bounds b = WorldBounds(host);
            Vector3 top = new Vector3(b.center.x, b.max.y - 0.05f, b.center.z);
            // 火の元: 松明の炎のプレハブ（壁の松明と同じ fire particle）。子に Flame があればそれだけを使う
            Transform flameSrc = _cur.flameSource != null ? (FindChild(_cur.flameSource.transform, "Flame") ?? _cur.flameSource.transform) : null;
            if (flameSrc != null)
            {
                var f = Instantiate(flameSrc.gameObject, host.transform.parent);
                f.name = "BrazierFlame";
                foreach (var fl in f.GetComponentsInChildren<Light>(true)) Destroy(fl);   // 明かりはこちらで 1 つだけ付ける
                f.transform.position = top;
                f.transform.rotation = flameSrc.rotation;
                f.transform.localScale = flameSrc.lossyScale * _cur.flameScale;
                foreach (var ps in f.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    ps.Play(true);
                }
            }
            var lg = new GameObject("BrazierLight");
            lg.transform.SetParent(host.transform.parent, false);
            lg.transform.position = top + Vector3.up * 0.45f;
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point; l.color = it.lightColor; l.intensity = it.lightIntensity; l.range = it.lightRange; l.shadows = LightShadows.None;
            lg.AddComponent<Flicker>().baseIntensity = it.lightIntensity;
        }

        static Transform FindChild(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindChild(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        void AddDust(Transform parent)
        {
            var go = new GameObject("DustMotes");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = _cur.dustCenter;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(9f, 14f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.08f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.06f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.93f, 0.8f, 0.55f), new Color(0.9f, 0.85f, 1f, 0.35f));
            main.maxParticles = Mathf.Max(220, Mathf.CeilToInt(_cur.dustRate * 15f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.prewarm = true;
            var em = ps.emission; em.rateOverTime = _cur.dustRate;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = _cur.dustSize;
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.12f; noise.frequency = 0.25f; noise.scrollSpeed = 0.1f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (_cur.dustMaterial != null) r.sharedMaterial = _cur.dustMaterial;
            ps.Play(true);
        }

        static Material s_vtxMat;
        /// <summary>頂点の色だけで描く半透明の材質（両面）。光の筋と床の紋に使う。</summary>
        static Material VertexColorMat()
        {
            if (s_vtxMat != null) return s_vtxMat;
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            s_vtxMat = new Material(sh) { name = "RoomDressing_VertexColor (Runtime)" };
            s_vtxMat.renderQueue = 3100;
            return s_vtxMat;
        }

        /// <summary>
        /// 天井の穴から差す光の筋（ボス部屋）。円すいの筒を頂点の色で上は薄く光らせ、下へ行くほど消す。
        /// 外側と内側の 2 枚にして、まっすぐな板に見えないようにする。
        /// </summary>
        void AddShaft(Transform room, Transform parent)
        {
            var go = new GameObject("LightShaft");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = _cur.shaftTop;
            var mesh = new Mesh { name = "LightShaft" };
            var v = new List<Vector3>(); var c = new List<Color>(); var tri = new List<int>();
            const int seg = 48, rings = 6;
            for (int layer = 0; layer < 2; layer++)
            {
                float rk = layer == 0 ? 1f : 0.62f;
                float ak = layer == 0 ? 1f : 0.8f;
                int start = v.Count;
                for (int j = 0; j <= rings; j++)
                {
                    float t = j / (float)rings;
                    float r = Mathf.Lerp(_cur.shaftTopRadius, _cur.shaftBottomRadius, t) * rk;
                    float a = _cur.shaftColor.a * ak * (1f - t) * (1f - t) * Mathf.Clamp01(t * 5f);   // 天井の穴の縁では消す（筒の口が板に見えた）
                    for (int i = 0; i <= seg; i++)
                    {
                        float ang = i / (float)seg * Mathf.PI * 2f;
                        // 縁をゆらがせる（きれいな円すいだと作り物に見える）
                        float wob = 1f + 0.06f * Mathf.Sin(ang * 5f + layer * 1.7f) + 0.04f * Mathf.Sin(ang * 11f + 0.6f);
                        v.Add(new Vector3(Mathf.Cos(ang) * r * wob, -_cur.shaftLength * t, Mathf.Sin(ang) * r * wob));
                        var col = _cur.shaftColor; col.a = a * (0.75f + 0.25f * Mathf.Sin(ang * 7f + layer));
                        c.Add(col);
                    }
                }
                for (int j = 0; j < rings; j++)
                    for (int i = 0; i < seg; i++)
                    {
                        int a0 = start + j * (seg + 1) + i, a1 = a0 + 1, b0 = a0 + seg + 1, b1 = b0 + 1;
                        tri.Add(a0); tri.Add(b0); tri.Add(a1);
                        tri.Add(a1); tri.Add(b0); tri.Add(b1);
                    }
            }
            mesh.SetVertices(v); mesh.SetColors(c); mesh.SetTriangles(tri, 0); mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = VertexColorMat();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;

            // 光の中をゆっくり落ちるほこり
            var dust = new GameObject("ShaftDust");
            dust.transform.SetParent(go.transform, false);
            dust.transform.localPosition = new Vector3(0f, -_cur.shaftLength * 0.5f, 0f);
            var ps = dust.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.loop = true; main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 12f);
            main.startSpeed = 0f; main.gravityModifier = 0.002f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startColor = new Color(0.8f, 0.88f, 1f, 0.6f);
            main.maxParticles = 400; main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 30f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 0f;
            sh.radius = (_cur.shaftTopRadius + _cur.shaftBottomRadius) * 0.4f; sh.length = 0f;
            sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(sh.radius * 1.6f, _cur.shaftLength * 0.9f, sh.radius * 1.6f);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.08f; noise.frequency = 0.2f;
            var col2 = ps.colorOverLifetime; col2.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            col2.color = g;
            var pr = dust.GetComponent<ParticleSystemRenderer>();
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
            if (_cur.dustMaterial != null) pr.sharedMaterial = _cur.dustMaterial;
            ps.Play(true);
        }

        /// <summary>
        /// 床の紋（ボス部屋の真ん中・光の筋の下）。同心の輪と、外周の刻み目と、輪をつなぐ線を、床にほんのり浮かせる。
        /// 床に貼るので当たりは無い。床の高さは下へ光線を飛ばして決める。
        /// </summary>
        void AddSigil(Transform room, Transform parent)
        {
            Vector3 c = room.TransformPoint(_cur.sigilCenter);
            float y = c.y;
            if (Physics.Raycast(c + Vector3.up * 3f, Vector3.down, out RaycastHit h, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) y = h.point.y;
            var go = new GameObject("FloorSigil");
            go.transform.SetParent(parent, true);
            go.transform.position = new Vector3(c.x, y + 0.025f, c.z);
            go.transform.rotation = room.rotation;
            var v = new List<Vector3>(); var col = new List<Color>(); var tri = new List<int>();
            float R = _cur.sigilRadius; Color sc = _cur.sigilColor;
            void Ring(float r, float w, float a)
            {
                const int seg = 96; int s0 = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float ang = i / (float)seg * Mathf.PI * 2f;
                    Vector3 d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    // 擦れて途切れたように（ところどころ薄く）
                    float worn = Mathf.Clamp01((Mathf.PerlinNoise(ang * 2.6f + r, r * 0.7f) - 0.2f) * 2.2f);   // 擦れて消えかけた所を作る（全部同じ濃さだと画面の飾りに見えた）
                    var cc = sc; cc.a = sc.a * a * worn;
                    v.Add(d * (r - w * 0.5f)); col.Add(cc);
                    v.Add(d * (r + w * 0.5f)); col.Add(cc);
                }
                for (int i = 0; i < seg; i++)
                {
                    int a0 = s0 + i * 2;
                    tri.Add(a0); tri.Add(a0 + 2); tri.Add(a0 + 1);
                    tri.Add(a0 + 1); tri.Add(a0 + 2); tri.Add(a0 + 3);
                }
            }
            void Bar(Vector3 p0, Vector3 p1, float w, float a)
            {
                Vector3 d = (p1 - p0).normalized; Vector3 n = new Vector3(-d.z, 0f, d.x) * (w * 0.5f);
                int s0 = v.Count; var cc = sc; cc.a = sc.a * a;
                v.Add(p0 - n); v.Add(p0 + n); v.Add(p1 - n); v.Add(p1 + n);
                col.Add(cc); col.Add(cc); col.Add(cc); col.Add(cc);
                tri.Add(s0); tri.Add(s0 + 2); tri.Add(s0 + 1); tri.Add(s0 + 1); tri.Add(s0 + 2); tri.Add(s0 + 3);
            }
            Ring(R, 0.16f, 1f);
            Ring(R * 0.93f, 0.05f, 0.7f);
            Ring(R * 0.62f, 0.1f, 0.85f);
            Ring(R * 0.25f, 0.07f, 0.8f);
            // 外周の刻み目（24）と、内の輪をつなぐ 6 本の線（星形）
            for (int i = 0; i < 24; i++)
            {
                float ang = i / 24f * Mathf.PI * 2f;
                Vector3 d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                float len = (i % 3 == 0) ? 0.55f : 0.25f;
                Bar(d * (R * 0.93f - len), d * (R * 0.93f), 0.06f, 0.8f);
            }
            for (int i = 0; i < 6; i++)
            {
                float a0 = i / 6f * Mathf.PI * 2f, a1 = ((i + 2) % 6) / 6f * Mathf.PI * 2f;
                Bar(new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * R * 0.62f, new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * R * 0.62f, 0.06f, 0.6f);
            }
            var mesh = new Mesh { name = "FloorSigil" };
            mesh.SetVertices(v); mesh.SetColors(col); mesh.SetTriangles(tri, 0); mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = VertexColorMat();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
        }

        static Vector3 ModelSize(GameObject go)
        {
            Bounds b = WorldBounds(go);
            return b.size;
        }

        static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            Bounds b = new Bounds(go.transform.position, Vector3.zero);
            bool init = false;
            foreach (var r in rs)
            {
                if (r is ParticleSystemRenderer) continue;
                if (!init) { b = r.bounds; init = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        /// <summary>火鉢の明かりのゆらぎ。</summary>
        sealed class Flicker : MonoBehaviour
        {
            public float baseIntensity = 2f;
            Light _l; float _seed;
            void Awake() { _l = GetComponent<Light>(); _seed = Random.value * 10f; }
            void Update()
            {
                if (_l == null) return;
                float t = Time.time * 7f + _seed;
                float n = Mathf.PerlinNoise(t, _seed) * 0.6f + Mathf.PerlinNoise(t * 2.3f, _seed + 3f) * 0.4f;
                _l.intensity = baseIntensity * (0.78f + 0.44f * n);
            }
        }
    }
}
