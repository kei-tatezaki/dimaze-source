using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 背丈より高い草むらを「お互い見えない・お互い聞こえる」場所にする。
    ///
    ///  ・草の中にいる敵は視界距離が目の前だけに絞られる
    ///  ・草の中を動くと、敵もプレイヤーもかき分ける音を出す
    ///  ・プレイヤーの音は WorldCombatSound へも流すので、既存の EnemyHearingSensor /
    ///    EnemyEngagementBrain がそのまま反応する（敵 AI 側の改造は不要）
    ///  ・敵の音は既定では WorldCombatSound へ流さない。流すと敵同士が延々と
    ///    互いの物音に反応して騒ぎ続けるため（DungeonGrassFieldRoom で切り替え可）
    ///
    /// 敵プレハブへコンポーネントを仕込まなくて済むよう、EnemyVisionSensor の
    /// 静的レジストリを走査する。草地が 1 つも無いシーンでは毎フレーム int 比較 1 回で抜ける。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-90)]   // EnemyVisionSensor(-80) が判定する前に上限をかける
    public sealed class GrassStealthSystem : MonoBehaviour
    {
        const float VisionCapHoldSeconds = 0.35f;
        const float MinStepSeconds = 0.12f;      // 同じ相手が音を連射しないための下限間隔

        static GrassStealthSystem _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (_instance != null) return;
            var go = new GameObject("[GrassStealthSystem]") { hideFlags = HideFlags.DontSave };
            _instance = go.AddComponent<GrassStealthSystem>();
            DontDestroyOnLoad(go);
        }

        sealed class Tracked
        {
            public Vector3 LastPosition;
            public float AccumulatedMeters;
            public float LastRustleTime;
            public bool Initialised;
        }

        readonly Dictionary<int, Tracked> _tracked = new Dictionary<int, Tracked>();
        readonly List<int> _seen = new List<int>();
        Transform _player;

        void Update()
        {
            if (DungeonGrassFieldRoom.Active.Count == 0)
            {
                if (_tracked.Count > 0) _tracked.Clear();
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            _seen.Clear();

            DungeonGrassFieldRoom playerField = TickPlayer(dt);
            TickEnemies(dt, playerField);

            PruneUntracked();
        }

        // ------------------------------------------------------------------
        //  プレイヤー: 草をかき分ける音を出し、それを敵に聞かせる
        // ------------------------------------------------------------------
        DungeonGrassFieldRoom TickPlayer(float dt)
        {
            if (_player == null)
            {
                GameObject go = GameObject.FindGameObjectWithTag("Player");
                _player = go != null ? go.transform : null;
                if (_player == null) return null;
            }

            Vector3 pos = _player.position;
            if (!DungeonGrassFieldRoom.TryGetFieldAt(pos, out DungeonGrassFieldRoom field))
            {
                Track(_player).Initialised = false;   // 草から出たら距離の蓄積をリセット
                return null;
            }

            Tracked t = Track(_player);
            _seen.Add(_player.GetInstanceID());
            float moved = Advance(t, pos, out float speed);

            if (moved > 0f && t.AccumulatedMeters >= field.rustleStepMeters && CanRustle(t))
            {
                t.AccumulatedMeters = 0f;
                t.LastRustleTime = Time.time;

                PlayRustle(field, pos);

                // 速いほど遠くまで聞こえる。ここが「急ぐと見つかる」の本体。
                float loud = Mathf.InverseLerp(0f, field.sprintSpeedThreshold, speed);
                float radius = Mathf.Lerp(field.playerNoiseRadiusWalk, field.playerNoiseRadiusSprint, loud);
                WorldCombatSound.Emit(pos, radius, WorldCombatSound.Kind.Footstep, _player);
            }

            return field;
        }

        // ------------------------------------------------------------------
        //  敵: 草の中では目の前しか見えない。動けば音が出る
        // ------------------------------------------------------------------
        void TickEnemies(float dt, DungeonGrassFieldRoom playerField)
        {
            IReadOnlyList<EnemyVisionSensor> sensors = EnemyVisionSensor.ActiveSensors;

            for (int i = 0; i < sensors.Count; i++)
            {
                EnemyVisionSensor sensor = sensors[i];
                if (sensor == null || !sensor.isActiveAndEnabled) continue;

                Transform tr = sensor.transform;
                Vector3 pos = tr.position;

                bool inGrass = DungeonGrassFieldRoom.TryGetFieldAt(pos, out DungeonGrassFieldRoom field);

                // プレイヤーが草に潜んでいるなら、通路側に立っている敵からも見えない
                DungeonGrassFieldRoom capSource = inGrass ? field : null;
                if (capSource == null && playerField != null && NearField(playerField, pos))
                    capSource = playerField;

                if (capSource != null)
                    sensor.ApplyConcealmentViewDistanceCap(
                        capSource.enemyViewDistanceInGrass, VisionCapHoldSeconds);

                if (!inGrass)
                {
                    Track(tr).Initialised = false;
                    continue;
                }

                Tracked t = Track(tr);
                _seen.Add(tr.GetInstanceID());
                float moved = Advance(t, pos, out _);

                if (moved > 0f && t.AccumulatedMeters >= field.rustleStepMeters && CanRustle(t))
                {
                    t.AccumulatedMeters = 0f;
                    t.LastRustleTime = Time.time;

                    PlayRustle(field, pos);

                    if (field.enemyRustleAlertsOtherEnemies)
                        WorldCombatSound.Emit(pos, field.playerNoiseRadiusWalk, WorldCombatSound.Kind.Footstep, tr);
                }
            }
        }

        // ------------------------------------------------------------------
        //  内部
        // ------------------------------------------------------------------
        static bool NearField(DungeonGrassFieldRoom field, Vector3 worldPos)
        {
            float r = field.hexApothem * 1.25f;
            Vector3 d = worldPos - field.transform.position;
            d.y = 0f;
            return d.sqrMagnitude <= r * r;
        }

        Tracked Track(Transform tr)
        {
            int id = tr.GetInstanceID();
            if (!_tracked.TryGetValue(id, out Tracked t))
            {
                t = new Tracked();
                _tracked[id] = t;
            }
            return t;
        }

        /// <summary>前フレームからの移動を積算する。初回は積算せずに基準だけ取る。</summary>
        static float Advance(Tracked t, Vector3 pos, out float speedPerSecond)
        {
            speedPerSecond = 0f;

            if (!t.Initialised)
            {
                t.Initialised = true;
                t.LastPosition = pos;
                t.AccumulatedMeters = 0f;
                return 0f;
            }

            Vector3 delta = pos - t.LastPosition;
            delta.y = 0f;
            float moved = delta.magnitude;
            t.LastPosition = pos;

            // ワープ・リスポーン等の飛びは音にしない
            if (moved > 4f) return 0f;

            t.AccumulatedMeters += moved;
            float dt = Mathf.Max(1e-4f, Time.deltaTime);
            speedPerSecond = moved / dt;
            return moved;
        }

        static bool CanRustle(Tracked t) => Time.time - t.LastRustleTime >= MinStepSeconds;

        static void PlayRustle(DungeonGrassFieldRoom field, Vector3 worldPos)
        {
            AudioClip[] clips = field.rustleClips;
            if (clips == null || clips.Length == 0) return;

            AudioClip clip = clips[Random.Range(0, clips.Length)];
            if (clip == null) return;

            // CombatOneShotAudio は再生と同時に WorldCombatSound も出してしまうため使わない。
            // ここでは「聞こえる音」と「敵に届く音」を別々に扱いたい。
            var go = new GameObject("GrassRustle")
            {
                hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
            };
            go.transform.position = worldPos;

            AudioSource src = go.AddComponent<AudioSource>();
            GameAudioRouter.RouteAsSfx(src);
            src.clip = clip;
            src.spatialBlend = 1f;
            src.minDistance = 2f;
            src.maxDistance = 26f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.pitch = Random.Range(0.85f, 1.15f);
            src.volume = field.rustleVolume;

            // 葉擦れは高域だけが妙に近く聞こえる。落として奥に置く。
            // ミキサー側ではなく音源ごとに掛けるのは、
            // 同じ SFX バスの中でもこの音だけ質感を変えたいため。
            if (field.rustleLowPassHz < GameAudioMixerService.NeutralCutoffHz)
            {
                var lowPass = go.AddComponent<AudioLowPassFilter>();
                lowPass.cutoffFrequency = field.rustleLowPassHz;
                lowPass.lowpassResonanceQ = field.rustleLowPassQ;
            }

            src.Play();

            go.AddComponent<CombatOneShotAudioAutoRelease>()
              .Arm(clip.length / Mathf.Max(0.01f, src.pitch) + 0.12f);
        }

        /// <summary>草から出た/消えた相手の記録を捨てる。放置すると辞書が伸び続ける。</summary>
        void PruneUntracked()
        {
            if (_tracked.Count < 64) return;

            var stale = new List<int>();
            foreach (KeyValuePair<int, Tracked> kv in _tracked)
                if (!_seen.Contains(kv.Key)) stale.Add(kv.Key);

            for (int i = 0; i < stale.Count; i++)
                _tracked.Remove(stale[i]);
        }
    }
}
