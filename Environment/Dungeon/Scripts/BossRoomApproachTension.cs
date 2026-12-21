using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス部屋に近づくほど、低い唸り（ドローン）と遠い心音が大きくなる（2026-10-17）。
    /// 入室して登場演出が始まったら、演出側（ワンカット版）へ引き継いで自分は消える。
    /// ボス部屋の Director と同じ GameObject に置く。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossRoomApproachTension : MonoBehaviour
    {
        [SerializeField] DungeonBossRoomDirector director;
        [Tooltip("ここからの距離で強さを決める。未設定なら入室トリガー。")]
        [SerializeField] Transform focus;
        [SerializeField] AudioClip droneLoop;
        [SerializeField] AudioClip heartbeatLoop;
        [Tooltip("この距離（m）より遠いと鳴らない。")]
        [SerializeField, Min(1f)] float startDistance = 26f;
        [Tooltip("この距離（m）で最大。")]
        [SerializeField, Min(0f)] float fullDistance = 4f;
        [SerializeField, Range(0f, 1f)] float droneMaxVolume = 0.32f;
        [SerializeField, Range(0f, 1f)] float heartbeatMaxVolume = 0.28f;
        [SerializeField, Min(0.01f)] float fadeOutSeconds = 0.8f;

        AudioSource drone, heart;
        Transform player;
        float nextLookup;
        float fadeOut = -1f;

        /// <summary>今の心音の音量（演出側が引き継ぐときに使う）。</summary>
        public float HeartbeatVolume => heart != null ? heart.volume : 0f;
        public AudioClip HeartbeatLoop => heartbeatLoop;
        public AudioClip DroneLoop => droneLoop;

        void Awake()
        {
            if (director == null)
                director = GetComponent<DungeonBossRoomDirector>();
            if (focus == null)
            {
                var trig = GetComponentInChildren<DungeonBossRoomTrigger>(true);
                focus = trig != null ? trig.transform : transform;
            }
            drone = MakeSource("TensionDrone", droneLoop);
            heart = MakeSource("TensionHeart", heartbeatLoop);
        }

        AudioSource MakeSource(string n, AudioClip clip)
        {
            if (clip == null)
                return null;
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.clip = clip;
            a.loop = true;
            a.playOnAwake = false;
            a.spatialBlend = 0f;
            a.volume = 0f;
            var g = GameAudioMixerService.SfxGroup;
            if (g != null)
                a.outputAudioMixerGroup = g;
            return a;
        }

        /// <summary>演出が始まったらゆっくり消す。</summary>
        public void FadeOut(float seconds)
        {
            fadeOut = Mathf.Max(0.01f, seconds);
        }

        void Update()
        {
            if (fadeOut > 0f)
            {
                float k = Time.unscaledDeltaTime / fadeOut;
                bool any = false;
                if (drone != null) { drone.volume = Mathf.Max(0f, drone.volume - droneMaxVolume * k); any |= drone.volume > 0f; }
                if (heart != null) { heart.volume = Mathf.Max(0f, heart.volume - heartbeatMaxVolume * k); any |= heart.volume > 0f; }
                if (!any) { if (drone) drone.Stop(); if (heart) heart.Stop(); enabled = false; }
                return;
            }

            if (director != null && director.State == BossRoomState.Cleared)
            {
                FadeOut(fadeOutSeconds);
                return;
            }

            if (player == null && Time.unscaledTime >= nextLookup)
            {
                nextLookup = Time.unscaledTime + 0.5f;
                var go = GameObject.FindGameObjectWithTag("Player");
                player = go != null ? go.transform : null;
            }
            if (player == null || focus == null)
                return;

            float d = Vector3.Distance(player.position, focus.position);
            float k01 = Mathf.Clamp01(Mathf.InverseLerp(startDistance, fullDistance, d));
            k01 = k01 * k01;
            Set(drone, droneMaxVolume * k01);
            Set(heart, heartbeatMaxVolume * k01 * k01);
        }

        static void Set(AudioSource a, float v)
        {
            if (a == null)
                return;
            a.volume = Mathf.MoveTowards(a.volume, v, Time.unscaledDeltaTime * 0.5f);
            if (a.volume > 0.001f && !a.isPlaying) a.Play();
            else if (a.volume <= 0.001f && a.isPlaying) a.Stop();
        }
    }
}
