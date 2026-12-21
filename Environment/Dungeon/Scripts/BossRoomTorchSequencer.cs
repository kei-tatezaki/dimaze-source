using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス部屋の松明を「決めた順に 1 本ずつ」点けていく。
    ///
    /// <para>
    /// 演出の頭では全部消えていて、部屋は暗い。ビートが進むごとに
    /// <see cref="IgniteNext"/> を叩かれ、そのたびに重い着火音（ボォッ）と一緒に
    /// 1 本ずつ点いていく。最後のショットで部屋の全景が見えるのは、
    /// そのころには全部の松明が点いているから。
    /// </para>
    ///
    /// <para>
    /// 順番は <see cref="BossRoomTorch.IgniteOrder"/> の決め打ちに従う。
    /// 実行時に空間順を計算しないのは、プレイヤーの入場位置もカメラも毎回同じで、
    /// 「どこから点けば気持ちいいか」は作る側が絵を見て決められるから。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossRoomTorchSequencer : MonoBehaviour
    {
        [Header("収集")]
        [Tooltip("この配下の BossRoomTorch を集める。未設定なら自分の配下。")]
        [SerializeField] Transform searchRoot;

        [Tooltip("非アクティブな松明も集める。")]
        [SerializeField] bool includeInactive = true;

        [Header("着火音")]
        [Tooltip("点くたびに鳴らす重い音。松明側に Override があればそちらが優先される。")]
        [SerializeField] AudioClip igniteSfx;

        [Tooltip("着火音の音量。")]
        [SerializeField, Range(0f, 1.5f)] float igniteSfxVolume = 0.95f;

        [Tooltip("着火音のピッチ幅。低いほど重い。毎回わずかに散らして機械的な反復を避ける。")]
        [SerializeField] Vector2 ignitePitchRange = new Vector2(0.82f, 0.94f);

        [Tooltip("本数が進むほどピッチを上げる。1 本目が一番低く重く、後半ほど軽くなる。\n"
            + "0 で全部同じ帯。0.25 くらいで「最初の一本だけ別格」に聞こえる。")]
        [SerializeField, Range(0f, 0.6f)] float pitchRiseOverSequence = 0.22f;

        [Header("最初の 1 本")]
        [Tooltip("1 本目だけ音量を持ち上げる倍率。静寂を破る一発なので他より重くする。")]
        [SerializeField, Range(1f, 2f)] float firstTorchVolumeMultiplier = 1.25f;

        [Header("デバッグ")]
        [SerializeField] bool logIgnitions;

        readonly List<BossRoomTorch> torches = new();
        Coroutine trickleRoutine;
        bool collected;

        /// <summary>集まった松明の本数。</summary>
        public int TorchCount
        {
            get
            {
                EnsureCollected();
                return torches.Count;
            }
        }

        /// <summary>点灯済みの本数。</summary>
        public int LitCount { get; private set; }

        /// <summary>まだ点いていない本数。</summary>
        public int RemainingCount => Mathf.Max(0, TorchCount - LitCount);

        void Awake() => EnsureCollected();

        void EnsureCollected()
        {
            if (collected)
                return;

            Collect();
        }

        /// <summary>
        /// 配下の松明を集め直し、点灯順に並べる。
        /// 部屋を実行時に生成する場合は、生成が終わってから呼ぶ。
        /// </summary>
        public void Collect()
        {
            collected = true;
            torches.Clear();

            Transform root = searchRoot != null ? searchRoot : transform;
            root.GetComponentsInChildren(includeInactive, torches);

            // 決め打ちの順。同値になったときだけ Hierarchy の並びで決める
            // （List.Sort は不安定ソートなので、並びを明示しないと実行のたびに入れ替わる）。
            torches.Sort(CompareIgniteOrder);

            LitCount = 0;

            if (logIgnitions)
                Debug.Log($"[{nameof(BossRoomTorchSequencer)}] 松明を {torches.Count} 本収集しました。", this);
        }

        static int CompareIgniteOrder(BossRoomTorch a, BossRoomTorch b)
        {
            if (a == null || b == null)
                return 0;

            int byOrder = a.IgniteOrder.CompareTo(b.IgniteOrder);
            if (byOrder != 0)
                return byOrder;

            return a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex());
        }

        /// <summary>全部消す。演出の開始直前に呼ぶ。</summary>
        public void ExtinguishAll()
        {
            EnsureCollected();
            StopTrickle();

            foreach (BossRoomTorch torch in torches)
                if (torch != null)
                    torch.ExtinguishImmediate();

            LitCount = 0;

            if (logIgnitions)
                Debug.Log($"[{nameof(BossRoomTorchSequencer)}] 全松明を消灯しました（{torches.Count} 本）。", this);
        }

        /// <summary>次の 1 本を点ける。もう残っていなければ false。</summary>
        public bool IgniteNext()
        {
            EnsureCollected();

            while (LitCount < torches.Count)
            {
                BossRoomTorch torch = torches[LitCount];
                LitCount++;

                if (torch == null)
                    continue;

                torch.Ignite();
                PlayIgniteSfx(torch, LitCount);

                if (logIgnitions)
                    Debug.Log(
                        $"[{nameof(BossRoomTorchSequencer)}] 松明点灯 {LitCount}/{torches.Count}"
                        + $"（{torch.name}）", torch);

                return true;
            }

            return false;
        }

        /// <summary>次の <paramref name="count"/> 本をまとめて点ける。実際に点いた本数を返す。</summary>
        public int IgniteNext(int count)
        {
            int lit = 0;
            for (int i = 0; i < count; i++)
            {
                if (!IgniteNext())
                    break;
                lit++;
            }

            return lit;
        }

        /// <summary>
        /// 残り全部を <paramref name="intervalSeconds"/> 間隔で順に点けていく。
        /// カメラが引いていく尺に重ねると、絵が広がるのと明かりが増えるのが同時に起きる。
        /// </summary>
        public Coroutine IgniteRemainingOverTime(float intervalSeconds)
        {
            EnsureCollected();
            StopTrickle();

            if (!isActiveAndEnabled)
            {
                IgniteAllImmediate();
                return null;
            }

            trickleRoutine = StartCoroutine(CoTrickle(intervalSeconds));
            return trickleRoutine;
        }

        IEnumerator CoTrickle(float intervalSeconds)
        {
            float wait = Mathf.Max(0.02f, intervalSeconds);

            while (IgniteNext())
                yield return new WaitForSeconds(wait);

            trickleRoutine = null;
        }

        /// <summary>残り全部を即座に点ける。演出のスキップや、戦闘開始時の保険に使う。</summary>
        /// <summary>
        /// 点いている松明を全部、咆哮に煽られて燃え上がらせる。
        ///
        /// <para>
        /// 揺らす順番は付けない。声は部屋中に同時に届くので、
        /// 順に伝播させると波打って見えてしまう。
        /// </para>
        /// </summary>
        public int FlareAllLitTorches(float scale = 1f)
        {
            EnsureCollected();

            int flared = 0;
            for (int i = 0; i < torches.Count; i++)
            {
                BossRoomTorch torch = torches[i];
                if (torch == null || !torch.IsLit)
                    continue;

                torch.RoarFlare(scale);
                flared++;
            }

            return flared;
        }

        /// <summary>点いている松明を全部、<paramref name="from"/> から吹く風で煽る（2026-10-17）。</summary>
        public void GustAll(Vector3 from, float force, float dim, float seconds)
        {
            EnsureCollected();
            for (int i = 0; i < torches.Count; i++)
            {
                BossRoomTorch torch = torches[i];
                if (torch == null || !torch.IsLit)
                    continue;
                Vector3 d = torch.FlamePosition - from;
                d.y = 0f;
                if (d.sqrMagnitude < 1e-4f) d = Vector3.forward;
                torch.Gust(d.normalized * force, dim, seconds);
            }
        }

        /// <summary>松明の光の色を全部寄せる。</summary>
        public void TintAll(Color c, float k)
        {
            EnsureCollected();
            for (int i = 0; i < torches.Count; i++)
                if (torches[i] != null)
                    torches[i].TintLight(c, k);
        }

        public void IgniteAllImmediate()
        {
            EnsureCollected();
            StopTrickle();

            while (LitCount < torches.Count)
            {
                BossRoomTorch torch = torches[LitCount];
                LitCount++;

                if (torch != null)
                    torch.IgniteImmediate();
            }
        }

        void StopTrickle()
        {
            if (trickleRoutine == null)
                return;

            StopCoroutine(trickleRoutine);
            trickleRoutine = null;
        }

        void PlayIgniteSfx(BossRoomTorch torch, int litIndex)
        {
            AudioClip clip = torch.IgniteSfxOverride != null ? torch.IgniteSfxOverride : igniteSfx;
            if (clip == null || igniteSfxVolume <= 0.001f)
                return;

            // 本数が進むほどわずかに軽くする。1 本目が一番低く、静寂を殴る一発になる。
            float progress = torches.Count > 1
                ? Mathf.Clamp01((litIndex - 1) / (float)(torches.Count - 1))
                : 0f;

            float pitch = Random.Range(ignitePitchRange.x, ignitePitchRange.y)
                + (progress * pitchRiseOverSequence);

            float volume = igniteSfxVolume;
            if (litIndex == 1)
                volume *= firstTorchVolumeMultiplier;

            GameSfx.PlayAtPoint(clip, torch.FlamePosition, volume, Mathf.Max(0.05f, pitch));
        }

        /// <summary>再生中に点灯の絵だけ確認したいとき用。</summary>
        [ContextMenu("次の1本を点ける")]
        void DebugIgniteNext()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning($"[{nameof(BossRoomTorchSequencer)}] 再生中のみ実行できます。", this);
                return;
            }

            IgniteNext();
        }

        [ContextMenu("全部消す")]
        void DebugExtinguishAll()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning($"[{nameof(BossRoomTorchSequencer)}] 再生中のみ実行できます。", this);
                return;
            }

            ExtinguishAll();
        }
    }
}
