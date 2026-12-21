using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 宝物庫の松明（2026-11-04）。頭巾の石像が持つ松明で、器の形と頭上のアイコンが欲しい魔法のタイプを表す
    /// （2026-11-06〜: 炭の入った火鉢＋炎のアイコン＝炎の魔法（火球・ビーム）／霜の付いた水盤＋氷のアイコン＝氷の魔法（氷槍））。
    ///
    /// <para>
    /// 合う魔法を当てると、その魔法が器に収まって点き、扉（<see cref="VaultDoor"/>）へ光が飛ぶ。
    /// 合わない魔法は弾く。剣・突進は石の音だけ。攻撃は <see cref="IOreHittable"/> として受ける
    /// （弾が鉱石に当たる経路と同じ）。魔法の種類は <see cref="OreHitContext.CurrentSpell"/>。ビームは <see cref="NotifyBeamHit"/>。
    /// </para>
    ///
    /// <para>
    /// <b>しっかり届くように</b>: 合う魔法の弾は、器の近く（<see cref="PullRadius"/>）で器へ曲がる（<see cref="TryGetPull"/>）。
    /// 当たり判定の球は器より一回り大きい。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VaultTorch : MonoBehaviour, IOreHittable
    {
        public const float PullRadius = 4.5f;
        const float PullConeDegrees = 60f;

        static readonly List<VaultTorch> s_live = new List<VaultTorch>();

        VaultSpell _wants;
        Transform _head;
        float _headRadius;
        VaultDoor _door;
        Light _hint;
        Light _litLight;
        AudioClip[] _litClips, _rejectClips, _stoneClips;
        GameObject _litVisual;
        Transform _icon;
        SpriteRenderer _iconSprite, _iconBack;
        Color _iconColor;
        bool _lit;
        float _flash;
        float _shake;
        Vector3 _headBase;

        public VaultSpell Wants => _wants;
        public bool IsLit => _lit;
        public Vector3 HeadCenter => _head != null ? _head.position : transform.position;

        // IOreHittable
        public bool IsBroken => _lit;
        public int Remaining => _lit ? 0 : 1;
        public int MaxDurability => 1;

        public static IReadOnlyList<VaultTorch> Live => s_live;

        /// <summary>
        /// 石像と器を組んで置く。<paramref name="statueModel"/> は高さ約 1m の石像、器も高さ約 1m（どちらも Tripo の出力）。
        /// 石像は <paramref name="statueHeight"/> m に縮め、柱の先の台（一番高い所）に器を載せる。
        /// </summary>
        public static VaultTorch Create(Transform parent, Vector3 floorPoint, Quaternion facing, VaultSpell wants,
            GameObject statueModel, GameObject headModel, float statueHeight, float headHeight, VaultDoor door,
            GameObject litVisualPrefab, AudioClip[] litClips, AudioClip[] rejectClips, AudioClip[] stoneClips)
            => Create(parent, floorPoint, facing, wants, statueModel, headModel, statueHeight, headHeight, door,
                litVisualPrefab, litClips, rejectClips, stoneClips, null);

        public static VaultTorch Create(Transform parent, Vector3 floorPoint, Quaternion facing, VaultSpell wants,
            GameObject statueModel, GameObject headModel, float statueHeight, float headHeight, VaultDoor door,
            GameObject litVisualPrefab, AudioClip[] litClips, AudioClip[] rejectClips, AudioClip[] stoneClips,
            Sprite icon)
        {
            var root = new GameObject($"VaultTorch_{wants}");
            root.transform.SetParent(parent, true);
            root.transform.SetPositionAndRotation(floorPoint, facing);

            var torch = root.AddComponent<VaultTorch>();
            torch._wants = wants;
            torch._door = door;
            torch._litClips = litClips;
            torch._rejectClips = rejectClips;
            torch._stoneClips = stoneClips;

            // 石像
            Vector3 topLocal = Vector3.up * statueHeight;
            if (statueModel != null)
            {
                GameObject statue = Instantiate(statueModel, root.transform);
                statue.name = "Statue";
                Bounds b = LocalBounds(statue, root.transform);
                float k = b.size.y > 1e-3f ? statueHeight / b.size.y : 1f;
                statue.transform.localScale *= k;
                b = LocalBounds(statue, root.transform);
                statue.transform.localPosition += new Vector3(0f, -b.min.y, 0f);
                topLocal = FindTopCenter(statue, root.transform);

                // 骨入りの石像（2026-11-06）: 松明の先の骨に器を付け、灯すと掲げる
                torch._statue = statue;
                torch._torchTop = FindDeep(statue.transform, "torch_top");
                // 古い形式のアニメの部品が付いてくると勝手に掲げてしまう（Play で確認）。動きはこちらで出す
                foreach (var an in statue.GetComponentsInChildren<Animation>(true))
                {
                    an.playAutomatically = false;
                    an.Stop();
                    Destroy(an);
                }
                if (StatueMaterial != null)
                    foreach (var sk in statue.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        sk.sharedMaterial = StatueMaterial;
                if (torch._torchTop != null)
                {
                    torch._raiseClip = StatueRaiseClip;
                    if (torch._raiseClip != null)
                        torch._raiseClip.SampleAnimation(statue, 0f);
                    topLocal = root.transform.InverseTransformPoint(torch._torchTop.position);
                }

                // 体の当たり判定（人は通れない・弾も止まる）
                var body = root.AddComponent<CapsuleCollider>();
                b = LocalBounds(statue, root.transform);
                body.center = new Vector3(b.center.x, b.size.y * 0.42f, b.center.z);
                body.height = b.size.y * 0.84f;
                body.radius = Mathf.Max(0.25f, Mathf.Min(b.extents.x, b.extents.z) * 0.8f);
            }

            // 器
            var headRoot = new GameObject("Head");
            headRoot.transform.SetParent(root.transform, false);
            float vesselTall = headHeight;
            float vesselWide = headHeight;
            if (headModel != null)
            {
                GameObject head = Instantiate(headModel, headRoot.transform);
                head.name = "Vessel";
                foreach (var c in head.GetComponentsInChildren<Collider>(true)) Destroy(c);
                Bounds hb = LocalBounds(head, headRoot.transform);
                // 一番長い辺を headHeight×1.5 にそろえる（火鉢は背が高く、水盤は平たいので、高さだけで合わせると水盤が巨大になる）
                float longest = Mathf.Max(hb.size.y, Mathf.Max(hb.size.x, hb.size.z));
                float hk = longest > 1e-3f ? headHeight * 1.5f / longest : 1f;
                head.transform.localScale *= hk;
                hb = LocalBounds(head, headRoot.transform);
                head.transform.localPosition += new Vector3(-hb.center.x, -hb.min.y, -hb.center.z);
                vesselTall = hb.size.y;
                vesselWide = Mathf.Max(hb.size.x, hb.size.z);
                if (DressVessels)
                    DressVessel(head, wants, vesselTall, vesselWide, headRoot.transform);
            }
            headRoot.transform.localPosition = topLocal;
            if (torch._torchTop != null)
                headRoot.transform.SetParent(torch._torchTop, true);   // 松明と一緒に上がる
            // 器の真ん中（光・当たり判定・魔法が収まる所）
            var center = new GameObject("VesselCenter");
            center.transform.SetParent(headRoot.transform, false);
            center.transform.localPosition = Vector3.up * Mathf.Max(0.2f, vesselTall * 0.75f);
            torch._head = center.transform;
            torch._headBase = headRoot.transform.localPosition;
            torch._headRadius = Mathf.Max(0.45f, vesselWide * 0.7f);
            torch._vesselTall = vesselTall;
            torch._vesselWide = vesselWide;

            // 器の当たり判定は一回り大きく（しっかり当たるように）
            var hit = center.AddComponent<SphereCollider>();
            hit.radius = torch._headRadius;

            // 手がかり: 器の奥のかすかな光
            var hintGo = new GameObject("Hint");
            hintGo.transform.SetParent(center.transform, false);
            torch._hint = hintGo.AddComponent<Light>();
            torch._hint.type = LightType.Point;
            torch._hint.color = SpellColor(wants) * 0.8f + Color.white * 0.2f;
            torch._hint.range = 2.2f;
            torch._hint.intensity = 0.5f;
            torch._hint.shadows = LightShadows.None;

            // 頭上のアイコン（属性の強化と同じ絵）。遠くから「どの魔法を当てるか」が分かるように
            if (icon != null)
                torch.CreateIcon(icon, headRoot.transform, vesselTall);

            torch._litVisualPrefab = litVisualPrefab;
            return torch;
        }

        GameObject _litVisualPrefab;

        /// <summary>宝物庫が扉を作ったあとに渡す。</summary>
        public void SetDoor(VaultDoor door) => _door = door;

        void OnEnable() => s_live.Add(this);
        void OnDisable() => s_live.Remove(this);

        // ------------------------------------------------------------------ 当たる

        public bool ApplyOreHit(int amount, Vector3 hitPoint, Transform attacker)
        {
            if (_lit)
                return false;
            VaultSpell spell = OreHitContext.CurrentSpell;
            if (spell == VaultSpell.None)
            {
                // 剣・突進: 石の音と小さな火花だけ
                _shake = 0.4f;
                PlayOne(_stoneClips, hitPoint, 0.8f);
                return true;
            }
            Receive(spell, hitPoint);
            return true;
        }

        /// <summary>ビームが何かに当たった（<see cref="PlayerSustainedLaserBeam"/> から毎フレーム）。器なら受ける。</summary>
        public static void NotifyBeamHit(Collider c, Vector3 point)
        {
            if (c == null)
                return;
            VaultTorch t = c.GetComponentInParent<VaultTorch>();
            if (t != null && !t._lit)
                t.Receive(VaultSpell.Beam, point);
        }

        float _lastRejectAt = -9f;

        void Receive(VaultSpell spell, Vector3 point)
        {
            if (_lit)
                return;
            if (!Accepts(_wants, spell))
            {
                // 違う魔法: 弾く。器が一瞬強く光り、震える
                if (Time.time - _lastRejectAt < 0.25f)
                    return;   // ビームは毎フレーム来るので間引く
                _lastRejectAt = Time.time;
                _flash = 1f;
                _shake = 1f;
                PlayOne(_rejectClips, point, 0.8f);
                return;
            }
            LightUp();
        }

        /// <summary>この器がその魔法で点くか。炎の器は火球もビームも受ける（ビームは炎の魔法。2026-11-06）。</summary>
        public static bool Accepts(VaultSpell wants, VaultSpell spell)
        {
            if (spell == VaultSpell.None)
                return false;
            if (spell == wants)
                return true;
            return wants == VaultSpell.Fireball && spell == VaultSpell.Beam;
        }

        void LightUp()
        {
            _lit = true;
            _flash = 2f;
            _shake = 0.6f;
            PlayOne(_litClips, HeadCenter, 1f);

            // 灯った見た目（2026-11-06 本人のスケッチ: 氷は桶から氷の結晶が突き出す・炎は桶から炎が燃え上がる）
            bool built = false;
            if (!DressVessels)
            {
                if (_wants == VaultSpell.IceSpear)
                    built = BuildLitIce();
                else if (_wants == VaultSpell.Fireball)
                    built = BuildLitFlame();
            }

            // 魔法そのものが器に収まる（灯った見た目を作れなかったときの代わり）
            if (!built && _litVisualPrefab != null)
            {
                _litVisual = Instantiate(_litVisualPrefab, _head);
                _litVisual.transform.localPosition = Vector3.zero;
                _litVisual.transform.localRotation = _wants == VaultSpell.IceSpear
                    ? Quaternion.LookRotation(Vector3.up, Vector3.forward)
                    : Quaternion.identity;
                StripBehaviour(_litVisual);
                FitVisual(_litVisual, _headRadius * 1.1f);
            }

            var lit = new GameObject("LitLight");
            lit.transform.SetParent(_head, false);
            _litLight = lit.AddComponent<Light>();
            _litLight.type = LightType.Point;
            _litLight.color = SpellColor(_wants);
            _litLight.range = 7f;
            _litLight.intensity = 3f;
            _litLight.shadows = LightShadows.None;
            if (_hint != null)
                _hint.enabled = false;

            var col = _head.GetComponent<Collider>();
            if (col != null)
                col.enabled = false;   // もう受けない（後ろの物に当たるように）

            if (_raiseClip != null && _statue != null)
            {
                _raiseT = 0f;          // 掲げ終わってから扉へ光を伸ばす（Update）
            }
            else
            {
                _door?.OnTorchLit(this);
                StartBeam();
            }
        }

        // ------------------------------------------------------------------ 掲げる・扉へ光の線

        public static AnimationClip StatueRaiseClip;
        // 掲げるときの石の音（2026-11-06 本人「3 かな」）: 溜めでこすれる → 持ち上がりながら石が擦れる → 頂で「ゴッ」と止まる
        public static AudioClip StatueDipClip, StatueGrindClip, StatueThudClip;
        const float RaiseGrindStart = 0.16f;   // 溜めが終わって持ち上がり始める（5/30 秒）
        const float RaiseThudAt = 0.52f;       // 一番上で止まる（16/30 秒）
        AudioSource _grind;
        float _raisePrev;
        public static Material StatueMaterial;
        public static Material BeamMaterial;

        GameObject _statue;
        Transform _torchTop;
        AnimationClip _raiseClip;
        float _raiseT = -1f;
        LineRenderer _beamCore, _beamGlow;
        float _beamT = -1f, _beamSeconds = 1f;
        Color _beamColor;

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindDeep(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        void TickRaise()
        {
            if (_raiseT < 0f || _raiseClip == null || _statue == null)
                return;
            // 最後の松明で時間が止まる演出があるので、時間の止まらない時計で動かす
            float prev = _raiseT;
            _raiseT += Time.unscaledDeltaTime;
            float t = Mathf.Min(_raiseT, _raiseClip.length);
            _raiseClip.SampleAnimation(_statue, t);
            TickRaiseSound(prev, _raiseT);
            if (_raiseT >= _raiseClip.length)
            {
                _raiseT = -1f;
                _door?.OnTorchLit(this);
                StartBeam();
            }
        }

        void TickRaiseSound(float prev, float now)
        {
            Vector3 at = _head != null ? _head.position : transform.position;
            if (prev <= 0.001f && StatueDipClip != null)
                CombatOneShotAudio.PlayAtPoint(StatueDipClip, transform.position + Vector3.up * 1.2f, 0.75f, 0.68f, 0.74f, emitWorldSound: false);
            if (prev < RaiseGrindStart && now >= RaiseGrindStart && StatueGrindClip != null)
            {
                var go = new GameObject("RaiseGrind");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = Vector3.up * 1.6f;
                _grind = go.AddComponent<AudioSource>();
                _grind.clip = StatueGrindClip;
                _grind.spatialBlend = 1f;
                _grind.rolloffMode = AudioRolloffMode.Linear;
                _grind.minDistance = 4f;
                _grind.maxDistance = 38f;
                _grind.pitch = 1.25f;
                _grind.volume = 0.9f;
                _grind.dopplerLevel = 0f;
                GameAudioRouter.RouteAsSfx(_grind);
                _grind.Play();
            }
            if (prev < RaiseThudAt && now >= RaiseThudAt)
            {
                if (StatueThudClip != null)
                    CombatOneShotAudio.PlayAtPoint(StatueThudClip, at, 1f, 0.9f, 0.95f, emitWorldSound: false);
                if (_grind != null)
                    _grindFadeFrom = Time.unscaledTime;   // 止まった音に合わせて擦れる音を切る
            }
        }

        /// <summary>擦れる音を切る（掲げ終わった後も毎フレーム。重いフレームで頂を飛び越えても必ず消えるように）。</summary>
        void TickGrindFade()
        {
            if (_grind == null)
                return;
            if (_grindFadeFrom < 0f && _raiseT < 0f)
                _grindFadeFrom = Time.unscaledTime;
            if (_grindFadeFrom < 0f)
                return;
            float k = 1f - (Time.unscaledTime - _grindFadeFrom) / 0.12f;
            _grind.volume = 0.9f * Mathf.Clamp01(k);
            if (k <= 0f)
            {
                Destroy(_grind.gameObject);
                _grind = null;
                _grindFadeFrom = -1f;
            }
        }

        float _grindFadeFrom = -1f;

        /// <summary>掲げた器から封印の扉の数字へ、壁を突き抜けて見える光の線を伸ばす。灯っている間は残る。</summary>
        void StartBeam()
        {
            if (_door == null || BeamMaterial == null || _head == null)
                return;
            _beamColor = SpellColor(_wants);
            _beamCore = MakeBeamLine("BeamCore", 0.07f, 1f);
            _beamGlow = MakeBeamLine("BeamGlow", 0.32f, 0.35f);
            float dist = Vector3.Distance(_head.position, _door.NumeralPosition);
            _beamSeconds = Mathf.Clamp(dist / 18f, 0.6f, 2.2f);   // 扉の光の玉と同じ速さ
            _beamT = 0f;
        }

        LineRenderer MakeBeamLine(string name, float width, float alpha)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.widthMultiplier = width;
            lr.numCapVertices = 4;
            lr.textureMode = LineTextureMode.Stretch;
            lr.alignment = LineAlignment.View;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = BeamMaterial;
            Color c = _beamColor * 2.2f; c.a = alpha;
            lr.startColor = c;
            lr.endColor = c;
            lr.SetPosition(0, _head.position);
            lr.SetPosition(1, _head.position);
            return lr;
        }

        void TickBeam()
        {
            if (_beamCore == null)
                return;
            bool doorGone = _door == null || !_door.isActiveAndEnabled || _door.IsOpening;
            Vector3 from = _head.position;
            Vector3 to = _door != null ? _door.NumeralPosition : from;
            if (_beamT >= 0f)
            {
                _beamT += Time.unscaledDeltaTime / _beamSeconds;
                float e = Mathf.Clamp01(_beamT);
                e = e * e * (3f - 2f * e);
                to = Vector3.Lerp(from, to, e);
                if (_beamT >= 1f) _beamT = -1f;
            }
            float pulse = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 3.1f + transform.position.x);
            _beamFade = doorGone ? Mathf.MoveTowards(_beamFade, 0f, Time.unscaledDeltaTime * 1.2f) : 1f;
            foreach (var lr in new[] { _beamCore, _beamGlow })
            {
                if (lr == null) continue;
                lr.SetPosition(0, from);
                lr.SetPosition(1, to);
                Color c = lr.startColor;
                float baseA = lr == _beamCore ? 1f : 0.35f;
                c.a = baseA * pulse * _beamFade;
                lr.startColor = c; lr.endColor = c;
            }
            if (_beamFade <= 0f)
            {
                Destroy(_beamCore.gameObject);
                if (_beamGlow != null) Destroy(_beamGlow.gameObject);
                _beamCore = null; _beamGlow = null;
            }
        }

        float _beamFade = 1f;

        void Update()
        {
            float dt = Time.deltaTime;
            _flash = Mathf.MoveTowards(_flash, 0f, dt * 2.5f);
            _shake = Mathf.MoveTowards(_shake, 0f, dt * 4f);

            Transform headRoot = _head != null ? _head.parent : null;
            if (headRoot != null)
            {
                float s = _shake * 0.03f;
                headRoot.localPosition = _headBase + new Vector3(Mathf.Sin(Time.time * 80f) * s, 0f, Mathf.Cos(Time.time * 67f) * s);
            }

            if (!_lit && _hint != null)
            {
                // かすかに息をする光。弾かれたときは一瞬強く。
                float breath = 0.5f + 0.5f * Mathf.Sin(Time.time * 1.7f + transform.position.x);
                _hint.intensity = 0.35f + 0.25f * breath + _flash * 3f;
            }
            else if (_litLight != null)
            {
                _litLight.intensity = 2.4f + 0.4f * Mathf.Sin(Time.time * 5f) + _flash * 2f;
            }

            TickIcon(dt);
            TickLitGrow(dt);
            TickRaise();
            TickGrindFade();
            TickBeam();
        }

        // ------------------------------------------------------------------ 頭上のアイコン

        float _iconFade = 1f;
        float _vesselTall = 0.3f, _vesselWide = 0.8f;
        Transform _litGrow;
        float _litGrowT = -1f;

        // ------------------------------------------------------------------ 灯った見た目

        // 宝物庫が渡す: 炎の粒の絵（Brackeys の flame_05_a / flame_02_a）と加算の粒の材質
        public static Texture2D FlameTongueTexture;
        public static Texture2D FlameBodyTexture;
        public static Material ParticleAddMaterial;
        /// <summary>灯った氷の結晶の材質（氷晶石と同じ）。空なら凍らせる氷の材質。</summary>
        public static Material LitIceMaterial;

        /// <summary>
        /// 桶の中から、敵を凍らせたときと同じ「太い氷の柱を束ねた塊」が突き上がる（FrostStatus.SpawnIceBlock と同じ作り）。
        /// 2026-11-06 本人「なんで氷はそんなにスカスカなん？敵を凍らせた時と同じぐらいの容量で」
        /// </summary>
        bool BuildLitIce()
        {
            Material mat = IceShellMaterial != null ? IceShellMaterial : (LitIceMaterial != null ? LitIceMaterial : IceCrystalMaterial);
            if (mat == null || _head == null)
                return false;
            Transform headRoot = _head.parent;
            var root = new GameObject("LitIce");
            root.transform.SetParent(headRoot, false);
            root.transform.localPosition = Vector3.up * _vesselTall * 0.45f;
            var rng = new System.Random(GetInstanceID());

            // 桶の口いっぱいの幅で、桶の高さの数倍まで盛り上がる
            float width = _vesselWide * 0.8f;
            float height = Mathf.Max(0.7f, _vesselWide * 1.15f);
            int count = 12;
            int coreCount = 3;
            _icePillars.Clear();
            for (int i = 0; i < count; i++)
            {
                bool core = i < coreCount;
                float angle = i * 137.5f + (float)rng.NextDouble() * 40f;
                float dist = core ? width * Mathf.Lerp(0.02f, 0.14f, (float)rng.NextDouble()) : width * Mathf.Lerp(0.22f, 0.36f, (float)rng.NextDouble());
                Vector3 offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * dist;
                float radius = core ? width * Mathf.Lerp(0.3f, 0.36f, (float)rng.NextDouble()) : width * Mathf.Lerp(0.18f, 0.26f, (float)rng.NextDouble());
                float h01 = core ? Mathf.Lerp(0.95f, 1.12f, (float)rng.NextDouble()) : Mathf.Lerp(0.5f, 0.9f, (float)rng.NextDouble());
                float tilt = core ? (float)rng.NextDouble() * 6f : Mathf.Lerp(8f, 20f, (float)rng.NextDouble());

                Mesh mesh = FrostStatus.BuildCrystalPillarMesh(radius, height * h01, rng);
                var go = new GameObject(core ? "IceCore" : "IcePillar");
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = offset;
                Vector3 outward = offset.sqrMagnitude > 1e-4f ? offset.normalized : Vector3.forward;
                go.transform.localRotation = Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, outward)) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.transform.localScale = new Vector3(0.55f, 0.0001f, 0.55f);
                _icePillars.Add(go.transform);
                _icePillarDelay.Add(core ? (float)rng.NextDouble() * 0.15f : Mathf.Lerp(0.05f, 0.45f, (float)rng.NextDouble()));
            }
            _litGrowT = 0f;
            return true;
        }

        readonly List<Transform> _icePillars = new List<Transform>();
        readonly List<float> _icePillarDelay = new List<float>();

        /// <summary>桶の中から炎が燃え上がる（炎の舌が上へ伸び、根元に柔らかい炎）。</summary>
        bool BuildLitFlame()
        {
            if (FlameTongueTexture == null || ParticleAddMaterial == null || _head == null)
                return false;
            Transform headRoot = _head.parent;
            var root = new GameObject("LitFlame");
            root.transform.SetParent(headRoot, false);
            root.transform.localPosition = Vector3.up * _vesselTall * 0.7f;

            MakeFlameLayer(root.transform, "Tongues", FlameTongueTexture, 16f, new Vector2(0.55f, 0.85f), new Vector2(0.9f, 1.5f),
                new Vector2(0.45f, 0.8f), _vesselWide * 0.22f, 1.0f);
            if (FlameBodyTexture != null)
                MakeFlameLayer(root.transform, "Body", FlameBodyTexture, 12f, new Vector2(0.35f, 0.55f), new Vector2(0.5f, 0.9f),
                    new Vector2(0.4f, 0.65f), _vesselWide * 0.25f, 0.7f);

            _litGrow = root.transform;
            _litGrow.localScale = Vector3.one * 0.01f;
            _litGrowT = 0f;
            return true;
        }

        static void MakeFlameLayer(Transform parent, string name, Texture2D tex, float rate, Vector2 life, Vector2 speed,
            Vector2 size, float radius, float alpha)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // 上へ吹く
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startRotation = new ParticleSystem.MinMaxCurve(-12f * Mathf.Deg2Rad, 12f * Mathf.Deg2Rad);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = 64;
            main.gravityModifier = -0.05f;

            var em = ps.emission;
            em.rateOverTime = rate;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 8f;
            sh.radius = Mathf.Max(0.02f, radius);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.95f, 0.6f), 0f), new GradientColorKey(new Color(1f, 0.55f, 0.15f), 0.35f), new GradientColorKey(new Color(0.9f, 0.18f, 0.05f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(alpha, 0.12f), new GradientAlphaKey(alpha * 0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.7f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.25f)));

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.25f;
            noise.frequency = 1.2f;
            noise.scrollSpeed = 0.8f;

            var r = go.GetComponent<ParticleSystemRenderer>();
            var mat = new Material(ParticleAddMaterial) { name = "VaultFlame_" + name };
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
        }

        void TickLitGrow(float dt)
        {
            if (_litGrowT < 0f)
                return;
            if (_icePillars.Count > 0)
            {
                // 柱を桶の底から突き上げる。少し行き過ぎてから戻る（FrostStatus.ApplyBlockGrow と同じ動き）
                _litGrowT += dt / 0.45f;
                float g = Mathf.Clamp01(_litGrowT);
                for (int i = 0; i < _icePillars.Count; i++)
                {
                    Transform p = _icePillars[i];
                    if (p == null) continue;
                    float d = _icePillarDelay[i];
                    float pt = Mathf.Clamp01((g - d) / Mathf.Max(0.05f, 1f - d));
                    float e = pt <= 0f ? 0f : 1f + 2.2f * Mathf.Pow(pt - 1f, 3f) + 1.2f * Mathf.Pow(pt - 1f, 2f);
                    float xz = Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(pt * 1.6f));
                    p.localScale = new Vector3(xz, Mathf.Max(0.0001f, e), xz);
                }
                if (g >= 1f)
                    _litGrowT = -1f;
                return;
            }
            if (_litGrow == null)
                return;
            _litGrowT += dt / 0.4f;
            float t = Mathf.Clamp01(_litGrowT);
            // 少し行き過ぎてから戻る（パキッと伸びる）
            float s = t < 1f ? 1f - Mathf.Pow(1f - t, 3f) * Mathf.Cos(t * 6f) : 1f;
            _litGrow.localScale = Vector3.one * Mathf.Max(0.01f, s);
            if (t >= 1f)
                _litGrowT = -1f;
        }

        void CreateIcon(Sprite icon, Transform headRoot, float vesselTall)
        {
            var go = new GameObject("TypeIcon");
            go.transform.SetParent(headRoot, false);
            go.transform.localPosition = Vector3.up * (vesselTall + 0.75f);
            _icon = go.transform;
            _iconColor = Color.Lerp(SpellColor(_wants), Color.white, 0.15f);

            // 黒い縁取り（暗い部屋でも明るい部屋でも形が読めるように、少し大きい黒の影を後ろに）
            var back = new GameObject("Back");
            back.transform.SetParent(go.transform, false);
            back.transform.localPosition = new Vector3(0f, 0f, 0.01f);
            back.transform.localScale = Vector3.one * 1.18f;
            _iconBack = back.AddComponent<SpriteRenderer>();
            _iconBack.sprite = icon;
            _iconBack.color = new Color(0f, 0f, 0f, 0.75f);
            _iconBack.sortingOrder = 0;

            _iconSprite = go.AddComponent<SpriteRenderer>();
            _iconSprite.sprite = icon;
            _iconSprite.color = _iconColor;
            _iconSprite.sortingOrder = 1;

            // 0.6m 四方にそろえる
            float px = Mathf.Max(icon.rect.width, icon.rect.height) / Mathf.Max(1f, icon.pixelsPerUnit);
            go.transform.localScale = Vector3.one * (px > 1e-3f ? 0.6f / px : 1f);
        }

        void TickIcon(float dt)
        {
            if (_icon == null)
                return;
            if (_lit)
            {
                _iconFade = Mathf.MoveTowards(_iconFade, 0f, dt * 1.5f);
                if (_iconFade <= 0f)
                {
                    _icon.gameObject.SetActive(false);
                    return;
                }
            }

            Camera cam = Camera.main;
            if (cam != null)
                _icon.rotation = Quaternion.LookRotation(_icon.position - cam.transform.position, Vector3.up);

            // ゆっくり上下。弾かれたら赤く点滅して横に震える
            Transform hr = _icon.parent;
            float bob = Mathf.Sin(Time.time * 1.8f + transform.position.z) * 0.06f;
            float shake = _lit ? 0f : _shake * 0.12f * Mathf.Sin(Time.time * 70f);
            Vector3 basePos = _icon.localPosition;
            basePos.y = _iconBaseY + bob + (_lit ? (1f - _iconFade) * 0.5f : 0f);
            basePos.x = shake;
            _icon.localPosition = basePos;

            Color c;
            if (_lit)
                c = Color.Lerp(Color.white, _iconColor, 0.3f);
            else
            {
                float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 2.6f);
                c = _iconColor * pulse;
                if (_flash > 0.01f)
                    c = Color.Lerp(c, new Color(1f, 0.15f, 0.1f), Mathf.Clamp01(_flash) * (0.5f + 0.5f * Mathf.Sign(Mathf.Sin(Time.time * 40f))));
            }
            c.a = _iconFade;
            _iconSprite.color = c;
            if (_iconBack != null)
                _iconBack.color = new Color(0f, 0f, 0f, 0.75f * _iconFade);
            float s = _lit ? 1f + (1f - _iconFade) * 0.6f : 1f + Mathf.Clamp01(_flash) * 0.15f;
            _icon.localScale = _iconBaseScale * s;
        }

        float _iconBaseY;
        Vector3 _iconBaseScale = Vector3.one;

        void Start()
        {
            if (_icon != null)
            {
                _iconBaseY = _icon.localPosition.y;
                _iconBaseScale = _icon.localScale;
            }
        }

        // ------------------------------------------------------------------ 器の飾り

        /// <summary>
        /// 炎の器（火鉢）には炭を入れ、奥をかすかに赤く。氷の器（水盤）は霜の色にする。
        /// 「何を入れる器か」を形と中身で分かるように（2026-11-06）。
        /// </summary>
        static void DressVessel(GameObject vessel, VaultSpell wants, float tall, float wide, Transform space)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null)
                return;
            if (wants == VaultSpell.Fireball)
            {
                var coalMat = new Material(lit) { name = "VaultCoal" };
                coalMat.SetColor("_BaseColor", new Color(0.07f, 0.06f, 0.06f));
                coalMat.SetFloat("_Smoothness", 0.15f);
                coalMat.EnableKeyword("_EMISSION");
                coalMat.SetColor("_EmissionColor", new Color(0.9f, 0.18f, 0.03f) * 0.35f);
                var rng = new System.Random(vessel.GetInstanceID());
                var coals = new GameObject("Coals");
                coals.transform.SetParent(space, false);
                coals.transform.localPosition = Vector3.up * tall * 0.82f;
                for (int i = 0; i < 9; i++)
                {
                    var c = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Destroy(c.GetComponent<Collider>());
                    c.name = "Coal";
                    c.transform.SetParent(coals.transform, false);
                    float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float r = (float)Mathf.Sqrt((float)rng.NextDouble()) * wide * 0.28f;
                    c.transform.localPosition = new Vector3(Mathf.Cos(a) * r, (float)rng.NextDouble() * tall * 0.06f, Mathf.Sin(a) * r);
                    float sz = wide * (0.16f + 0.08f * (float)rng.NextDouble());
                    c.transform.localScale = new Vector3(sz, sz * 0.6f, sz * (0.8f + 0.4f * (float)rng.NextDouble()));
                    c.transform.localRotation = Quaternion.Euler((float)rng.NextDouble() * 40f, (float)rng.NextDouble() * 360f, 0f);
                    c.GetComponent<Renderer>().sharedMaterial = coalMat;
                }
            }
            else if (wants == VaultSpell.IceSpear)
            {
                // 敵を凍らせたときと同じ氷で包む（器ごと凍りついている。2026-11-06）
                Material shell = IceShellMaterial;
                if (shell == null)
                {
                    shell = new Material(lit) { name = "VaultFrost" };
                    shell.SetColor("_BaseColor", new Color(0.72f, 0.86f, 0.95f));
                    shell.SetFloat("_Smoothness", 0.75f);
                }
                foreach (var r in vessel.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = shell;
                    r.sharedMaterials = mats;
                }

                // 水面が凍って盛り上がった氷の塊
                var top = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(top.GetComponent<Collider>());
                top.name = "FrozenSurface";
                top.transform.SetParent(space, false);
                top.transform.localPosition = Vector3.up * tall * 0.85f;
                top.transform.localScale = new Vector3(wide * 0.82f, tall * 0.45f, wide * 0.82f);
                top.GetComponent<Renderer>().sharedMaterial = shell;
                top.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                SpawnIceCrystals(space, tall, wide, vessel.GetInstanceID());
            }
        }

        // 宝物庫が渡す: 敵を凍らせる氷（FrostStatus と同じ氷柱のメッシュと材質）
        /// <summary>器をタイプごとに飾るか（炭・氷）。2026-11-06 21:09 本人「全部桶の上にアイコンだけでいい」→ 既定は飾らない。</summary>
        public static bool DressVessels;
        public static Mesh[] IceCrystalMeshes;
        public static Material IceCrystalMaterial;
        public static Material IceShellMaterial;

        /// <summary>縁から上へ突き出す氷の結晶と、縁の下に垂れる氷柱。</summary>
        static void SpawnIceCrystals(Transform space, float tall, float wide, int seed)
        {
            if (IceCrystalMeshes == null || IceCrystalMeshes.Length == 0 || IceCrystalMaterial == null)
                return;
            var rng = new System.Random(seed);
            var root = new GameObject("IceCrystals");
            root.transform.SetParent(space, false);
            float rim = wide * 0.5f;
            int up = 9, hang = 7;
            for (int i = 0; i < up + hang; i++)
            {
                bool hanging = i >= up;
                Mesh mesh = null;
                for (int k = 0; k < 6 && mesh == null; k++)
                {
                    Mesh m = IceCrystalMeshes[rng.Next(IceCrystalMeshes.Length)];
                    if (m == null) continue;
                    bool pointsDown = m.bounds.center.y < 0f;
                    if (pointsDown == hanging) mesh = m;
                }
                if (mesh == null)
                    continue;

                float angle = (i * 137.5f + (float)rng.NextDouble() * 25f) * Mathf.Deg2Rad;
                Vector3 n = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 pos;
                Vector3 dir;
                float len;
                if (!hanging)
                {
                    // 縁の少し内側から、外へ開きながら上へ
                    pos = n * rim * Mathf.Lerp(0.45f, 0.85f, (float)rng.NextDouble()) + Vector3.up * tall * 0.8f;
                    dir = (n * Mathf.Lerp(0.5f, 1.1f, (float)rng.NextDouble()) + Vector3.up).normalized;
                    len = wide * Mathf.Lerp(0.35f, 0.75f, (float)rng.NextDouble());
                }
                else
                {
                    // 縁の外側から真下へ垂れる
                    pos = n * rim * 0.93f + Vector3.up * tall * 0.9f;
                    dir = (Vector3.down + n * 0.08f).normalized;
                    len = wide * Mathf.Lerp(0.25f, 0.55f, (float)rng.NextDouble());
                }

                var go = new GameObject(hanging ? "Icicle" : "Crystal");
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = pos;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = IceCrystalMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Vector3 axis = mesh.bounds.center.y >= 0f ? Vector3.up : Vector3.down;
                go.transform.localRotation = Quaternion.FromToRotation(axis, dir) * Quaternion.AngleAxis((float)rng.NextDouble() * 360f, axis);
                float meshLen = Mathf.Max(1e-3f, mesh.bounds.size.y);
                go.transform.localScale = Vector3.one * (len / meshLen);
            }
        }

        // ------------------------------------------------------------------ 弾を吸い寄せる

        /// <summary>
        /// 合う魔法の弾が、まだ点いていない松明の近く（<see cref="PullRadius"/> 以内で、進む向きから 60° 以内）を飛んでいれば、
        /// 寄せる先（器の真ん中）を返す。
        /// </summary>
        public static bool TryGetPull(Vector3 position, Vector3 velocity, VaultSpell spell, out Vector3 target)
        {
            target = default;
            if (spell == VaultSpell.None || s_live.Count == 0 || velocity.sqrMagnitude < 1e-4f)
                return false;
            float best = float.MaxValue;
            Vector3 dir = velocity.normalized;
            for (int i = 0; i < s_live.Count; i++)
            {
                VaultTorch t = s_live[i];
                if (t == null || t._lit || !Accepts(t._wants, spell))
                    continue;
                Vector3 to = t.HeadCenter - position;
                float d = to.magnitude;
                if (d > PullRadius || d < 1e-3f)
                    continue;
                if (Vector3.Angle(dir, to) > PullConeDegrees)
                    continue;
                if (d < best) { best = d; target = t.HeadCenter; }
            }
            return best < float.MaxValue;
        }

        // ------------------------------------------------------------------ 道具

        public static Color SpellColor(VaultSpell s)
        {
            switch (s)
            {
                case VaultSpell.Fireball: return new Color(1f, 0.55f, 0.2f);
                case VaultSpell.IceSpear: return new Color(0.45f, 0.8f, 1f);
                case VaultSpell.Beam: return new Color(1f, 0.85f, 0.55f);
                default: return Color.white;
            }
        }

        static void StripBehaviour(GameObject go)
        {
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                // 見た目の小物（粒・光の揺れ）は残してよいが、弾の本体（飛ぶ・当たる）は外す。
                if (mb is PlayerSwordQiProjectile || mb is IOreHittable)
                    Destroy(mb);
            }
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.loop = true;
                main.stopAction = ParticleSystemStopAction.None;
                if (!ps.isPlaying) ps.Play();
            }
        }

        static void FitVisual(GameObject go, float radius)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0)
                return;
            Bounds b = rs[0].bounds;
            foreach (var r in rs) if (!(r is ParticleSystemRenderer)) b.Encapsulate(r.bounds);
            float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            if (size > 1e-3f)
                go.transform.localScale *= Mathf.Clamp(radius * 2f / size, 0.05f, 3f);
        }

        static Bounds LocalBounds(GameObject go, Transform space)
        {
            var rs = go.GetComponentsInChildren<MeshFilter>(true);
            bool any = false;
            Bounds b = new Bounds();
            var items = new List<KeyValuePair<Mesh, Transform>>();
            foreach (var mf in rs) items.Add(new KeyValuePair<Mesh, Transform>(mf.sharedMesh, mf.transform));
            foreach (var sk in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) items.Add(new KeyValuePair<Mesh, Transform>(sk.sharedMesh, sk.transform));
            foreach (var it in items)
            {
                if (it.Key == null) continue;
                Bounds mb = it.Key.bounds;
                Matrix4x4 m = space.worldToLocalMatrix * it.Value.localToWorldMatrix;
                Vector3 c = mb.center, e = mb.extents;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = m.MultiplyPoint3x4(c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            return b;
        }

        /// <summary>石像の一番高い所（柱の先の台）の真ん中。上 3cm の頂点の平均。</summary>
        static Vector3 FindTopCenter(GameObject go, Transform space)
        {
            float maxY = float.MinValue;
            var pts = new List<Vector3>(4096);
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh m = mf.sharedMesh;
                if (m == null || !m.isReadable) continue;
                Matrix4x4 mx = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                foreach (var v in m.vertices)
                {
                    Vector3 p = mx.MultiplyPoint3x4(v);
                    pts.Add(p);
                    if (p.y > maxY) maxY = p.y;
                }
            }
            if (pts.Count == 0)
                return LocalBounds(go, space).max.y * Vector3.up;
            Vector3 sum = Vector3.zero; int n = 0;
            foreach (var p in pts) if (p.y > maxY - 0.03f) { sum += p; n++; }
            Vector3 top = n > 0 ? sum / n : new Vector3(0f, maxY, 0f);
            top.y = maxY;
            return top;
        }

        static void PlayOne(AudioClip[] clips, Vector3 at, float volume)
        {
            if (clips == null || clips.Length == 0)
                return;
            AudioClip clip = clips[Random.Range(0, clips.Length)];
            if (clip != null)
                CombatOneShotAudio.PlayAtPoint(clip, at, volume, 0.95f, 1.05f);
        }
    }
}
