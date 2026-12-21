using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 回復の妖精（2026-10-17）。渦の球（<see cref="DrainHoleOrbPickup"/>）のまわりを漂う、小さな水色のしずく。
    ///
    /// <b>一目で「吸える」と分かるように、3 つをそろえる。</b>
    /// 1. 色: 吸えるもの全部（敵の吸える魔法陣・吸える予告）と同じ水色
    /// 2. 動き: 漂うときに、渦を巻く光の尾を引く
    /// 3. 反応: ドレインホールを溜める・出すと、体が渦の方へ引き寄せられる
    /// 魔法陣は使わない（魔法陣は「技」の印なので、吸うと魔法を覚えると読まれる）。
    ///
    /// 赤（体力）と青（魔力）の 2 種類。赤を吸うと HP が全回復、青を吸うと魔力が上限の半分戻る。中の渦の筋と尾はどちらも水色（吸える印）。
    /// 取得の演出では、手から開いた渦が 3 匹を吸い込み、1 匹ごとに HP が 1/4 ずつ戻る。残りは振り切って逃げる（<see cref="BeginTugAndFlee"/>）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DrainFairy : MonoBehaviour
    {
        public static readonly Color Cyan = new Color(0.55f, 0.85f, 1f, 1f);

        List<DrainFairy> _group;
        bool _eaten;

        static bool GroupAllEaten(List<DrainFairy> group)
        {
            for (int i = 0; i < group.Count; i++)
            {
                DrainFairy f = group[i];
                if (f != null && !f._eaten)
                    return false;
            }
            return true;
        }
        static readonly List<DrainFairy> s_all = new List<DrainFairy>();
        public static IReadOnlyList<DrainFairy> All => s_all;

        enum State { Hover, Sucked, Absorbed, Flee }

        Vector3 _anchor;
        float _seed;
        float _age;
        State _state = State.Hover;
        Transform _body;
        Transform _wingL;
        Transform _wingR;
        Transform _trailEmitter;
        Light _light;
        ParticleSystem _trail;
        ParticleSystem _halo;
        Vector3 _pull;
        readonly List<Object> _owned = new List<Object>();

        // 吸い込まれ中
        System.Func<Vector3> _suckTarget;
        System.Action _onArrive;
        float _suckT;
        float _suckSeconds;
        Vector3 _suckFrom;
        bool _healOnArrive;
        float _healFraction = 1f;

        // 逃げる（取得演出で、吸われかけて振り切る）
        System.Func<Vector3> _fleeFrom;
        float _fleeT;
        float _fleeTug;
        Vector3 _fleeStart;
        Vector3 _fleeDir;

        PlayerDrainHoleSkill _hole;
        Transform _player;

        public bool IsHovering => _state == State.Hover;
        public Vector3 Anchor => _anchor;

        /// <summary>何を回復するか（2026-10-17 本人「妖精の色は複数。赤は体力、青は魔力」）。</summary>
        public enum Kind { Health, Mana }

        Kind _kind = Kind.Health;
        AudioSource _hoverAudio;
        float _hoverAudioBase;
        bool _withLight = true;
        public Kind FairyKind => _kind;

        /// <summary>体力（赤）の妖精の色。HP ゲージと回復の光と同じ赤。</summary>
        public static readonly Color Red = new Color(1f, 0.42f, 0.40f, 1f);

        /// <summary>赤い妖精を V で吸ったときに戻る HP（最大値に対する割合）。</summary>
        public static float HealthCatchFraction = 0.25f;

        /// <summary>V で吸ったときの回復量（最大値に対する割合）。体力は <see cref="HealthCatchFraction"/>、魔力は設定（既定 10%）。</summary>
        public float CatchFraction
        {
            get
            {
                if (_catchOverride >= 0f) return _catchOverride;
                // 2026-11-15 本人「妖精 1 匹吸っただけで全回復する」→ 1 匹で最大 HP の 1/4。
                // 取得演出（DrainOrbRitualDirector / SpellEaterAcquireCinematic の HealPerFairy）・宝箱の妖精と同じ量にそろえた。
                // スタート部屋の妖精と、演出の外で V で吸った妖精が、ここで 1（全回復）のまま残っていた
                if (_kind == Kind.Health) return HealthCatchFraction;
                DrainFairySettings s = DrainFairySettings.Load();
                return s != null ? s.manaFairyFraction : 0.1f;
            }
        }

        // ------------------------------------------------------------------ 野良の妖精（2026-10-21）

        float _catchOverride = -1f;

        /// <summary>取得演出の外にいる妖精（宝箱のまわり・死んで起きた所）。演出はこれを使わない。</summary>
        public bool IsFree { get; private set; }

        /// <summary>演出に使わない妖精にする。<paramref name="catchFraction"/> &lt; 0 なら吸ったときの量は既定のまま。</summary>
        public DrainFairy MakeFree(float catchFraction = -1f)
        {
            IsFree = true;
            _catchOverride = catchFraction;
            return this;
        }

        // ------------------------------------------------------------------ 生成

        public static List<DrainFairy> SpawnAround(Vector3 center, int count, Transform parent, Component host)
        {
            var list = new List<DrainFairy>();
            var group = new List<DrainFairy>();   // 一緒に出た群れ（全部吸ったら目標を進める）
            for (int i = 0; i < count; i++)
            {
                float a = (i / (float)count) * Mathf.PI * 2f + 0.4f;
                float r = Mathf.Lerp(1.0f, 1.7f, (i * 0.37f) % 1f);
                float h = Mathf.Lerp(0.5f, 1.5f, (i * 0.61f) % 1f);
                Vector3 p = center + new Vector3(Mathf.Cos(a) * r, h, Mathf.Sin(a) * r);
                // 5 匹なら 赤 3・青 2 を交互に（0,2,4 = 赤 / 1,3 = 青）。光る（点光源を持つ）のは 2 匹だけ
                Kind kind = (i % 2 == 1) ? Kind.Mana : Kind.Health;
                bool lit = i == 0 || i == 3;
                DrainFairy f = Spawn(p, parent, host, i * 1.7f, kind, lit);
                if (f != null)
                {
                    f._group = group;
                    group.Add(f);
                }
                list.Add(f);
            }
            return list;
        }

        public static DrainFairy Spawn(Vector3 position, Transform parent, Component host, float seed)
            => Spawn(position, parent, host, seed, Kind.Health, true);

        public static DrainFairy Spawn(Vector3 position, Transform parent, Component host, float seed, Kind kind, bool withLight)
        {
            var go = new GameObject("DrainFairy");
            go.transform.position = position;
            if (host != null)
                RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(go, host);
            if (parent != null)
                go.transform.SetParent(parent, true);
            var f = go.AddComponent<DrainFairy>();
            f._anchor = position;
            f._seed = seed;
            f._kind = kind;
            f._withLight = withLight;
            f.Build();
            return f;
        }

        void OnEnable()
        {
            if (!s_all.Contains(this))
                s_all.Add(this);
        }

        void OnDisable() => s_all.Remove(this);

        void OnDestroy()
        {
            for (int i = 0; i < _owned.Count; i++)
                if (_owned[i] != null)
                    Destroy(_owned[i]);
        }

        // ------------------------------------------------------------------ 演出から吸い込ませる

        /// <summary>渦の口へ吸い込まれて消える。<paramref name="heal"/> なら着いた瞬間に HP 全回復。</summary>
        public void BeginSuckInto(System.Func<Vector3> target, float seconds, System.Action onArrive, bool heal)
            => BeginSuckInto(target, seconds, onArrive, heal ? 1f : 0f);

        /// <summary>
        /// 渦の口へ吸い込まれて消える。着いた瞬間に HP を最大値の <paramref name="healFraction"/> 割だけ回復する（0 = 回復しない / 1 = 全回復）。
        /// </summary>
        public void BeginSuckInto(System.Func<Vector3> target, float seconds, System.Action onArrive, float healFraction)
        {
            if (_state != State.Hover && _state != State.Flee)
                return;
            bool heal = healFraction > 0f;
            _healFraction = Mathf.Clamp01(healFraction);
            _state = State.Sucked;
            _suckTarget = target;
            _onArrive = onArrive;
            _suckSeconds = Mathf.Max(0.05f, seconds);
            _suckT = 0f;
            _suckFrom = transform.position;
            _healOnArrive = heal;
        }

        /// <summary>
        /// 渦に引っ張られかけて、振り切って逃げる（2026-10-17 本人「妖精が吸い込まれて、一部は逃げるみたいな感じ」）。
        /// <paramref name="tugSeconds"/> の間は渦の方へ引かれながら暴れ、そのあと渦と反対へ飛んで、着いた所でまた漂う。
        /// </summary>
        public void BeginTugAndFlee(System.Func<Vector3> vortex, float tugSeconds)
        {
            if (_state != State.Hover)
                return;
            _state = State.Flee;
            _fleeFrom = vortex;
            _fleeT = 0f;
            _fleeTug = Mathf.Max(0.1f, tugSeconds);
            _fleeStart = transform.position;
            Vector3 away = transform.position - (vortex != null ? vortex() : transform.position);
            away.y = 0f;
            if (away.sqrMagnitude < 1e-3f)
                away = Random.insideUnitSphere;
            away.y = 0f;
            _fleeDir = (away.normalized + Vector3.up * 0.55f).normalized;
            _fleeWhooshed = false;
            DrainFairySettings s = DrainFairySettings.Load();
            if (s != null)
                PlaySoft(s.tugClip, s.tugVolume, _kind == Kind.Mana ? 1.08f : 0.94f);
        }

        bool _fleeWhooshed;

        /// <summary>妖精の短い音。体の位置で、柔らかく（ピッチは少しだけ揺らす）。敵には聞こえない。</summary>
        void PlaySoft(AudioClip clip, float volume, float pitch)
        {
            if (clip == null || volume <= 0f)
                return;
            CombatOneShotAudio.PlayAtPoint(clip, transform.position, volume * AbsorbFeel.FairyOwnVolume, pitch * 0.97f, pitch * 1.03f, emitWorldSound: false, spatialBlend: 0.7f);
        }

        void TickFlee(float dt)
        {
            _fleeT += dt;
            Vector3 v = _fleeFrom != null ? _fleeFrom() : transform.position;
            if (_fleeT < _fleeTug)
            {
                // 引かれる（少しずつ口へ近づく）。体を震わせて抵抗する
                float k = _fleeT / _fleeTug;
                Vector3 toward = Vector3.Lerp(_fleeStart, v, 0.32f * k * k);
                Vector3 shake = new Vector3(Mathf.Sin(_age * 61f + _seed), Mathf.Sin(_age * 47f), Mathf.Cos(_age * 53f + _seed)) * (0.05f + 0.06f * k);
                transform.position = toward + shake;
                if (_body != null)
                    _body.rotation = Quaternion.FromToRotation(Vector3.up, (v - transform.position).normalized) * Quaternion.Euler(0f, _age * 600f, 0f);
                return;
            }

            // 振り切って、渦と反対へ一気に飛ぶ（最初が速く、だんだん減速）
            if (!_fleeWhooshed)
            {
                _fleeWhooshed = true;
                DrainFairySettings fs = DrainFairySettings.Load();
                if (fs != null)
                    PlaySoft(fs.fleeClip, fs.fleeVolume, _kind == Kind.Mana ? 1.06f : 0.96f);
            }
            float f = Mathf.Clamp01((_fleeT - _fleeTug) / 0.9f);
            float e = 1f - (1f - f) * (1f - f) * (1f - f);
            Vector3 from = Vector3.Lerp(_fleeStart, v, 0.32f);
            transform.position = from + _fleeDir * (3.2f * e);
            if (_body != null)
                _body.rotation = Quaternion.Slerp(_body.rotation, Quaternion.FromToRotation(Vector3.up, _fleeDir), 1f - Mathf.Exp(-dt * 10f));
            if (f >= 1f)
            {
                _anchor = transform.position;
                _pull = Vector3.zero;
                _state = State.Hover;
            }
        }

        // ------------------------------------------------------------------ 毎フレーム

        void Update()
        {
            float dt = GameplayWorldPause.DeltaTime;
            dt = Mathf.Min(dt, 1f / 20f);
            _age += dt;

            // 羽ばたき（速く小さく）
            float flap = Mathf.Sin(_age * 30f + _seed) * 38f;
            if (_wingL != null) _wingL.localRotation = Quaternion.Euler(0f, 0f, 20f + flap);
            if (_wingR != null) _wingR.localRotation = Quaternion.Euler(0f, 180f, 20f + flap);

            // 尾の出どころを体のまわりで回す → 動くと尾が渦を巻く
            if (_trailEmitter != null)
            {
                float a = _age * 15f + _seed;
                _trailEmitter.localPosition = new Vector3(Mathf.Cos(a) * 0.09f, -0.02f, Mathf.Sin(a) * 0.09f);
            }

            switch (_state)
            {
                case State.Hover: TickHover(dt); break;
                case State.Sucked: TickSucked(dt); break;
                case State.Flee: TickFlee(dt); break;
            }

            if (_light != null)
                _light.intensity = 1.3f + Mathf.Sin(_age * 3.1f + _seed) * 0.25f;

            // 吸い込まれていく間は、きらめきを小さくしていく
            if (_hoverAudio != null)
            {
                float want = _state == State.Sucked ? _hoverAudioBase * (1f - _suckT) : (_state == State.Absorbed ? 0f : _hoverAudioBase);   // 回復待ちで残る間も鳴らさない
                _hoverAudio.volume = Mathf.MoveTowards(_hoverAudio.volume, want, dt * 1.5f);
            }
        }

        float _suctionAccum;

        void TickHover(float dt)
        {
            // ふわふわ漂う
            float t = _age * 0.55f + _seed;
            Vector3 drift = new Vector3(
                (Mathf.PerlinNoise(t, _seed) - 0.5f) * 0.9f,
                Mathf.Sin(_age * 1.6f + _seed) * 0.12f,
                (Mathf.PerlinNoise(_seed, t) - 0.5f) * 0.9f);

            // ドレインホールを溜めている・出しているあいだは、渦の方へ引かれる（反応）
            Vector3 pullTarget = Vector3.zero;
            bool suctionNow = false;
            Vector3 suctionDir = Vector3.up;
            ResolveHole();
            if (_hole != null && (_hole.IsCharging || _hole.IsNetActive))
            {
                Vector3 src = _hole.IsNetActive ? _hole.CurrentBoxCenter : _hole.HandWorldPosition;
                Vector3 to = src - transform.position;
                float dist = to.magnitude;
                if (dist < 9f && dist > 0.01f)
                    pullTarget = to.normalized * Mathf.Lerp(0.7f, 0.2f, dist / 9f);
                // 吸い込み（2026-11-13 本人「妖精とかの軽いものは吸い込める様にしたい」）: 口が開いていて、範囲の中なら口へ引き寄せる。
                // 前は渦の箱に入った物しか食べられず、ふわふわ動く妖精は 3 回くらい出し直していた。範囲は枝の「吸い込み」で広がる
                if (_hole.IsNetActive && SpellEaterMinimalRules.Enabled)
                {
                    // 距離は足元の点線の弧と同じ測り方（2026-11-19。弧の端の妖精も引き寄せる）
                    if (_hole.IsWithinSuction(transform.position, out float sd, out float radius) && dist > 0.05f)
                    {
                        float speed = SpellEaterTree.SuctionSpeed * Mathf.Lerp(1.6f, 0.6f, Mathf.Clamp01(sd / radius));   // 近いほど速い
                        _anchor += to.normalized * Mathf.Min(dist, speed * dt);
                        _hole.NotifySuctionPulling();   // 届くまで口を開けておいてもらう
                        suctionNow = true;
                        suctionDir = to / dist;
                        // 吸われている筋（2026-11-19）
                        PlayerDrainHoleSkill holeFx = _hole;
                        SpellEaterSuctionFx.Pull(transform.position, () => holeFx != null ? holeFx.CurrentBoxCenter : Vector3.zero,
                            _kind == Kind.Mana ? Cyan : Red, dt, ref _suctionAccum);
                    }
                }
            }
            _pull = Vector3.Lerp(_pull, pullTarget, 1f - Mathf.Exp(-dt * 4f));

            transform.position = _anchor + drift + _pull;

            // 引かれる側へ体を傾ける
            if (_body != null)
            {
                Vector3 lean = _pull.sqrMagnitude > 1e-4f ? _pull.normalized : Vector3.up;
                Quaternion target = Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, lean, Mathf.Clamp01(_pull.magnitude * 1.6f)));
                // 吸い寄せられている間は、口の方へ引き伸ばされる（2026-11-19。前はそのままの形で横に滑るだけで、吸われて見えなかった）
                if (StretchWhenPulled)
                {
                    _stretch = Mathf.Lerp(_stretch, suctionNow ? 1f : 0f, 1f - Mathf.Exp(-dt * 10f));
                    if (!_bodyScaleKnown) { _bodyBaseScale = _body.localScale; _bodyScaleKnown = true; }
                    if (suctionNow) target = Quaternion.FromToRotation(Vector3.up, suctionDir);
                    float wob = 1f + 0.12f * Mathf.Sin(_age * 38f) * _stretch;   // 抵抗して震える
                    _body.localScale = Vector3.Scale(_bodyBaseScale, new Vector3(1f - 0.3f * _stretch, (1f + 0.75f * _stretch) * wob, 1f - 0.3f * _stretch));
                }
                _body.rotation = Quaternion.Slerp(_body.rotation, target * Quaternion.Euler(0f, _age * 40f, 0f), 1f - Mathf.Exp(-dt * 6f));
            }

            TryCatchByPlayerHole();
        }

        void TryCatchByPlayerHole()
        {
            if (_hole == null || !_hole.IsNetActive)
                return;

            Vector3 local = Quaternion.Inverse(_hole.CastRotation) * (transform.position - _hole.CurrentBoxCenter);
            Vector3 half = _hole.CurrentBoxSize * 0.5f;
            const float margin = 0.55f;
            bool inside = Mathf.Abs(local.x) <= half.x + margin
                && Mathf.Abs(local.y) <= half.y + margin
                && Mathf.Abs(local.z) <= half.z + margin + 0.4f;
            if (!inside)
                return;
            // 口のすぐ前まで来てから「食べた」にする（2026-11-19）。前は箱の端（口から 2 m 先）に触れた瞬間に口が閉じ始め、
            // 妖精がまだ飛んでいる途中なのに絡め取る形になっていた。吸い寄せている最中の妖精だけ（必ず口まで来る）。
            bool nearMouth = true;
            // この 1 回でもう何か食べた後は待たない（口が閉じ始めるので、一緒に来た妖精は前と同じく箱に触れた所で食べる）
            if (CatchAtMouth && SpellEaterMinimalRules.Enabled && _hole.AutoAimEnabled && !_hole.AteThisCast
                && _hole.IsWithinSuction(transform.position, out _, out _))
            {
                nearMouth = (transform.position - _hole.CurrentBoxCenter).sqrMagnitude <= CatchAtMouthRadius * CatchAtMouthRadius;
                if (!nearMouth)
                    return;
            }

            PlayerDrainHoleSkill hole = _hole;
            // 吸えた手応えは渦の側（吸収の成立）でまとめて出す。魔法壁と同じ経路。
            if (!PlayerAbsorbState.IsAbsorbWindowActive())
            {
                PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                    AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
            }
            PlayerDrainHoleSkill.NextEatColorOverride = (_kind == Kind.Mana ? Cyan : Red) * 1.8f;   // 口の光を妖精の色に（2026-11-19）
            PlayerAbsorbState.NotifyAbsorbSuccess(transform, null, this);
            // 目標「妖精をすべて吸え」: 最初の群れ（スペルイーターの周りの妖精）を全部吸ったときだけ進める（2026-11-06）
            _eaten = true;
            if (_group != null && GroupAllEaten(_group))
                QuestSignals.Raise(QuestSignalTypes.FairyAbsorbed);

            BeginSuckInto(() => hole != null ? SpellEaterSuctionFx.Mouth(hole.CurrentBoxCenter) : transform.position, CatchAtMouth ? 0.10f : 0.22f, null, CatchFraction);
            _gainAfterGulp = true;   // スペルイーターで吸われた: 回復はゴクンが手元に着いた瞬間に入れる（2026-11-19）
        }

        // true: 回復を口に入った瞬間でなく、ゴクンが手元に着いた瞬間まで待つ（スペルイーターで吸われた時だけ）
        bool _gainAfterGulp;
        /// <summary>ON: 吸い寄せている妖精は、口のすぐ前（この半径）まで来てから食べたことにする。OFF: 前のまま（箱に触れた瞬間）。</summary>
        public static bool CatchAtMouth = true;
        public static float CatchAtMouthRadius = 0.75f;
        /// <summary>ON: 吸い寄せられている間、口の方へ細長く伸びて震える。</summary>
        public static bool StretchWhenPulled = true;
        float _stretch;
        Vector3 _bodyBaseScale;
        bool _bodyScaleKnown;

        void TickSucked(float dt)
        {
            _suckT = Mathf.Min(1f, _suckT + dt / _suckSeconds);
            Vector3 target = _suckTarget != null ? _suckTarget() : transform.position;

            // 渦を巻きながら口へ落ちる
            float e = _suckT * _suckT;
            Vector3 straight = Vector3.Lerp(_suckFrom, target, e);
            Vector3 axis = (target - _suckFrom);
            Vector3 side = Vector3.Cross(axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.up, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
            side.Normalize();
            Vector3 side2 = Vector3.Cross(axis.normalized, side);
            float ang = _suckT * Mathf.PI * 3f + _seed;
            float rad = (1f - e) * Mathf.Min(0.8f, axis.magnitude * 0.25f);
            transform.position = straight + (side * Mathf.Cos(ang) + side2 * Mathf.Sin(ang)) * rad;
            transform.localScale = Vector3.one * Mathf.Lerp(1f, 0.15f, e);

            if (_suckT < 1f)
                return;

            _state = State.Absorbed;
            DrainFairySettings ps = DrainFairySettings.Load();
            if (ps != null)
                PlaySoft(_kind == Kind.Mana ? ps.popManaClip : ps.popHealthClip, ps.popVolume, 1f);
            try { _onArrive?.Invoke(); } catch (System.Exception ex) { Debug.LogException(ex, this); }
            if (_healOnArrive && _gainAfterGulp && SpellEaterSuctionFx.GainOnGulp)
            {
                // 回復はゴクンが着いた瞬間まで待つ。それまで妖精（回復の処理の持ち主）を消さず、見た目だけ消す。
                // _state は Absorbed のままで、Update は Absorbed では何も動かさない（二重に回復しない）
                HideForGulp();
                float gain = _healFraction;
                SpellEaterSuctionFx.AfterGulp(() =>
                {
                    if (this == null) return;
                    if (_kind == Kind.Mana) RestoreMana(gain);
                    else HealPlayer(gain);
                    Destroy(gameObject);
                }, 0.05f, 3f);   // 上限は保険（遅い PC でも、ゴクンより先に回復が出ないよう長め）
                return;
            }
            if (_healOnArrive)
            {
                if (_kind == Kind.Mana)
                    RestoreMana(_healFraction);
                else
                    HealPlayer(_healFraction);
            }
            Destroy(gameObject);
        }

        /// <summary>回復を待つ間、見た目と音と当たりだけ消す（物は残す）。</summary>
        void HideForGulp()
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            foreach (Light l in GetComponentsInChildren<Light>(true)) l.enabled = false;
            foreach (ParticleSystem p in GetComponentsInChildren<ParticleSystem>(true)) p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach (Collider c in GetComponentsInChildren<Collider>(true)) c.enabled = false;
            if (_hoverAudio != null) _hoverAudio.volume = 0f;
        }

        // ------------------------------------------------------------------ 回復

        void HealPlayerFull() => HealPlayer(1f);

        void HealPlayer(float fraction)
        {
            if (!DungeonKeyMarkerUtility.TryGetPlayerChest(ref _player, out _) || _player == null)
                return;
            Health health = _player.GetComponentOrNull<Health>() ?? _player.GetComponentInChildren<Health>(true);
            if (health == null || health.IsDead)
                return;

            health.SyncMaxHealthFromCombatStatsPublic();
            float before = health.CurrentHealth;
            health.Heal(Mathf.Max(1f, health.maxHealth * Mathf.Clamp01(fraction)));
            float healed = Mathf.Max(0f, health.CurrentHealth - before);

            DrainFairySettings s = DrainFairySettings.Load();
            if (s != null)
            {
                // 取得演出の間は世界の時間が止まっている。回復の光は実時間で動かす
                var existing = new HashSet<ParticleSystem>(_player.GetComponentsInChildren<ParticleSystem>(true));
                HealPresentation.Play(_player, s.healVfxPrefab, s.healVfxAnchor, s.healVfxLocalOffset, s.healVfxLifetime, s.bodyGlow);
                if (Time.timeScale <= 0f)
                {
                    foreach (ParticleSystem ps in _player.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (existing.Contains(ps))
                            continue;
                        var main = ps.main;
                        main.useUnscaledTime = true;
                    }
                }
                if (s.healSfx != null && s.healSfxVolume > 0f)
                    GameSfx.Play2D(s.healSfx, s.healSfxVolume * AbsorbFeel.FairyOwnVolume);   // 妖精の音は小さく（2026-11-12）
            }
            if (healed > 0.01f)
            {
                PlayerHpGaugeHud.FlashHealOnPlayer();
                DamagePopupSpawner spawner = SuppressPopups ? null : DamagePopupSpawner.Ensure();
                if (spawner != null)
                    spawner.TrySpawn(healed, _player.position + Vector3.up * 2.1f, 0.9f, new Color(1f, 0.45f, 0.42f, 1f));
            }
            Debug.Log($"[DrainFairy] 妖精を吸って回復 +{healed:F0}（{health.CurrentHealth:F0}/{health.maxHealth:F0}）", this);
        }

        /// <summary>青い妖精: 魔力を上限の <paramref name="fraction"/> 割だけ戻す。HUD の魔力の輪へ光の粒が飛ぶ（吸ったときと同じ見せ方）。</summary>
        void RestoreMana(float fraction)
        {
            if (!DungeonKeyMarkerUtility.TryGetPlayerChest(ref _player, out _) || _player == null)
                return;
            float before = PlayerMana.Current;
            PlayerMana.Add(PlayerMana.Cap * Mathf.Clamp01(fraction), PlayerMana.Reason.Absorb, transform.position);
            float gained = PlayerMana.Current - before;

            DrainFairySettings s = DrainFairySettings.Load();
            if (s != null && s.manaVfxPrefab != null)
            {
                var existing = new HashSet<ParticleSystem>(_player.GetComponentsInChildren<ParticleSystem>(true));
                HealPresentation.Play(_player, s.manaVfxPrefab, s.healVfxAnchor, s.healVfxLocalOffset, s.healVfxLifetime, s.manaBodyGlow);
                if (Time.timeScale <= 0f)
                {
                    foreach (ParticleSystem ps in _player.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (existing.Contains(ps))
                            continue;
                        var main = ps.main;
                        main.useUnscaledTime = true;
                    }
                }
            }
            if (gained > 0.01f)
            {
                DamagePopupSpawner spawner = SuppressPopups ? null : DamagePopupSpawner.Ensure();
                if (spawner != null)
                    spawner.TrySpawn(gained, _player.position + Vector3.up * 2.1f, 0.9f, new Color(0.55f, 0.85f, 1f, 1f));
            }
            Debug.Log($"[DrainFairy] 青い妖精を吸って魔力 +{gained:F0}（{PlayerMana.Current:F0}/{PlayerMana.Cap:F0}）", this);
        }

        /// <summary>取得演出 v3 の間は回復の数字を出さない（赤い数字がダメージに見えた。光とゲージで見せる）。</summary>
        public static bool SuppressPopups;

        void ResolveHole()
        {
            if (_hole != null)
                return;
            if (DungeonKeyMarkerUtility.TryGetPlayerChest(ref _player, out _) && _player != null)
                _hole = _player.GetComponentInChildren<PlayerDrainHoleSkill>(true);
        }

        // ------------------------------------------------------------------ 見た目

        // 形と材質は全部の妖精で使い回す（2026-10-17 本人「ランごとに自動生成されるなら重くない？」）。
        // 1 匹ごとに作ると メッシュ 4・材質 4 が毎回増える。最初の 1 匹で作って、あとは参照するだけ。
        static Mesh s_dropMesh, s_wingMesh, s_swirlMesh;
        static readonly Material[][] s_mats = new Material[2][];

        Material[] SharedMaterials()
        {
            int k = (int)_kind;
            if (s_mats[k] != null && s_mats[k][0] != null)
                return s_mats[k];
            bool red = _kind == Kind.Health;
            s_mats[k] = new[]
            {
                // しずく本体
                MakeTransparent(red ? new Color(1f, 0.62f, 0.60f, 0.62f) : new Color(0.72f, 0.92f, 1f, 0.62f), additive: false),
                // 芯
                MakeTransparent(new Color(1f, 1f, 1f, 1f), additive: true),
                // 羽
                MakeTransparent(red ? new Color(1f, 0.90f, 0.88f, 0.42f) : new Color(0.85f, 0.98f, 1f, 0.42f), additive: false),
                // 中の渦の筋は、どちらも水色（「吸える」の印。赤い妖精でも吸えると分かるように）
                MakeTransparent(new Color(0.35f, 0.65f, 0.95f, 0.9f), additive: false),
            };
            return s_mats[k];
        }

        void Build()
        {
            Material[] mats = SharedMaterials();
            Material drop = mats[0], core = mats[1], wing = mats[2], swirl = mats[3];
            Color tint = _kind == Kind.Health ? Red : Cyan;
            if (s_dropMesh == null) s_dropMesh = BuildTeardrop();
            if (s_wingMesh == null) s_wingMesh = BuildLeaf();
            if (s_swirlMesh == null) s_swirlMesh = BuildSpiral();

            var body = new GameObject("Body");
            body.transform.SetParent(transform, false);
            _body = body.transform;

            AddMesh("Drop", _body, s_dropMesh, drop, Vector3.zero, Vector3.one * 0.28f);
            AddMesh("Core", _body, s_dropMesh, core, new Vector3(0f, -0.006f, 0f), Vector3.one * 0.11f);
            // しずくの中の渦の筋（ドレインホールと同じ「渦」の印）
            AddMesh("Swirl", _body, s_swirlMesh, swirl, new Vector3(0f, -0.016f, 0f), Vector3.one * 0.14f);

            Mesh leaf = s_wingMesh;
            _wingL = AddMesh("WingL", _body, leaf, wing, new Vector3(-0.055f, 0.05f, 0f), Vector3.one * 0.24f).transform;
            _wingR = AddMesh("WingR", _body, leaf, wing, new Vector3(0.055f, 0.05f, 0f), Vector3.one * 0.24f).transform;

            // 点光源は毎フレームの描画に効くので、全員には付けない（群れのうち 2 匹だけ）
            if (_withLight)
            {
                var lightGo = new GameObject("FairyLight");
                lightGo.transform.SetParent(transform, false);
                _light = lightGo.AddComponent<Light>();
                _light.type = LightType.Point;
                _light.color = tint;
                _light.range = 2.4f;
                _light.intensity = 1.3f;
                _light.shadows = LightShadows.None;
            }

            DrainFairySettings s = DrainFairySettings.Load();
            Material glow = s != null ? s.glowMaterial : null;

            // 漂う音: 近くでだけ聞こえる小さな鈴のきらめき。1 匹ずつ再生位置と高さをずらして、重なっても揃わないように
            if (s != null && s.hoverLoop != null && s.hoverLoopVolume > 0f)
            {
                var ag = new GameObject("FairyHum");
                ag.transform.SetParent(transform, false);
                _hoverAudio = ag.AddComponent<AudioSource>();
                _hoverAudio.clip = s.hoverLoop;
                _hoverAudio.loop = true;
                _hoverAudio.playOnAwake = false;
                _hoverAudio.spatialBlend = 1f;
                _hoverAudio.rolloffMode = AudioRolloffMode.Linear;
                _hoverAudio.minDistance = 0.8f;
                _hoverAudio.maxDistance = s.hoverLoopMaxDistance;
                _hoverAudio.dopplerLevel = 0f;
                _hoverAudio.pitch = (_kind == Kind.Mana ? 1.06f : 0.94f) * (1f + ((_seed * 0.37f) % 0.06f) - 0.03f);
                _hoverAudioBase = s.hoverLoopVolume;
                _hoverAudio.volume = _hoverAudioBase;
                if (GameAudioMixerService.SfxGroup != null)
                    _hoverAudio.outputAudioMixerGroup = GameAudioMixerService.SfxGroup;
                _hoverAudio.time = (_seed * 1.37f) % Mathf.Max(0.1f, s.hoverLoop.length - 0.1f);
                _hoverAudio.Play();
            }
            if (glow != null)
            {
                _halo = BuildHalo(glow, tint);
                var em = new GameObject("TrailEmitter");
                em.transform.SetParent(transform, false);
                _trailEmitter = em.transform;
                _trail = BuildTrail(glow, _trailEmitter);
            }
        }

        GameObject AddMesh(string name, Transform parent, Mesh mesh, Material mat, Vector3 localPos, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        Material MakeTransparent(Color c, bool additive)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null)
                sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "DrainFairyMat" };
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = 3000;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            return m; // 全員で使い回すので、1 匹が消えても壊さない
        }

        ParticleSystem BuildHalo(Material glow, Color tint)
        {
            var go = new GameObject("Halo");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = 100000f;
            main.startSpeed = 0f;
            main.startSize = 0.5f;
            main.startColor = new Color(tint.r, tint.g, tint.b, 0.6f);
            main.maxParticles = 1;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.playOnAwake = false;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.enabled = false; // 既定のコーン形だと、後光が体から最大 1m ずれた所に出る
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = glow;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            ps.Emit(1);
            return ps;
        }

        ParticleSystem BuildTrail(Material glow, Transform parent)
        {
            var go = new GameObject("SwirlTrail");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.1f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.065f);
            main.startColor = new ParticleSystem.MinMaxGradient(Cyan, new Color(0.9f, 0.98f, 1f, 1f));
            main.maxParticles = 60;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.useUnscaledTime = true;
            main.playOnAwake = false;
            var em = ps.emission;
            em.rateOverTime = 22f;
            var shape = ps.shape;
            shape.enabled = false;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.5f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = glow;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        // ------------------------------------------------------------------ メッシュ

        /// <summary>しずく（先が上）。高さ 1、太さ 0.5 くらい。</summary>
        Mesh BuildTeardrop()
        {
            const int rings = 18, segs = 20;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int i = 0; i <= rings; i++)
            {
                float u = i / (float)rings;            // 0 = 下, 1 = 先
                float y, r;
                if (u < 0.5f)
                {
                    float a = Mathf.Lerp(-Mathf.PI * 0.5f, 0f, u / 0.5f);
                    y = Mathf.Sin(a) * 0.32f;
                    r = Mathf.Cos(a) * 0.32f;
                }
                else
                {
                    float k = (u - 0.5f) / 0.5f;
                    y = k * 0.62f;
                    r = 0.32f * Mathf.Pow(1f - k, 1.6f);
                }
                for (int s = 0; s <= segs; s++)
                {
                    float b = s / (float)segs * Mathf.PI * 2f;
                    verts.Add(new Vector3(Mathf.Cos(b) * r, y, Mathf.Sin(b) * r));
                }
            }
            for (int i = 0; i < rings; i++)
                for (int s = 0; s < segs; s++)
                {
                    int a = i * (segs + 1) + s, b = a + segs + 1;
                    tris.Add(a); tris.Add(b); tris.Add(a + 1);
                    tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
                }
            var m = new Mesh { name = "FairyDrop" };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            return m;
        }

        /// <summary>羽（葉の形）。根元が原点、+X へ伸びる平たい形。</summary>
        Mesh BuildLeaf()
        {
            const int n = 14;
            var verts = new List<Vector3> { Vector3.zero };
            var tris = new List<int>();
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float a = t * Mathf.PI * 2f;
                float x = 0.5f - Mathf.Cos(a) * 0.5f;
                float y = Mathf.Sin(a) * 0.32f * Mathf.Sin(t * Mathf.PI);
                verts.Add(new Vector3(x, y + x * 0.35f, 0f));
            }
            for (int i = 1; i <= n; i++)
            {
                tris.Add(0); tris.Add(i); tris.Add(i + 1);
            }
            var m = new Mesh { name = "FairyWing" };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            return m;
        }

        /// <summary>しずくの中の渦の筋（平たいらせんの帯）。カメラの向きを問わず見えるよう、縦と横の 2 枚。</summary>
        Mesh BuildSpiral()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int plane = 0; plane < 2; plane++)
            {
                int start = verts.Count;
                const int n = 40;
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n;
                    float a = t * Mathf.PI * 3.2f;
                    float r = Mathf.Lerp(0.05f, 0.5f, t);
                    float w = Mathf.Lerp(0.03f, 0.09f, t);
                    Vector3 p = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f);
                    Vector3 o = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * w;
                    Vector3 v0 = p - o, v1 = p + o;
                    if (plane == 1) { v0 = new Vector3(v0.x, 0f, v0.y); v1 = new Vector3(v1.x, 0f, v1.y); }
                    verts.Add(v0); verts.Add(v1);
                }
                for (int i = 0; i < n; i++)
                {
                    int a = start + i * 2;
                    tris.Add(a); tris.Add(a + 2); tris.Add(a + 1);
                    tris.Add(a + 1); tris.Add(a + 2); tris.Add(a + 3);
                }
            }
            var m = new Mesh { name = "FairySwirl" };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            return m;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_all.Clear();
            s_dropMesh = s_wingMesh = s_swirlMesh = null;
            s_mats[0] = s_mats[1] = null;
        }
    }
}
