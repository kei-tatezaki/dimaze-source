using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の出入口 1 つ分（2026-11-09 出入口 8m・折れ曲がりトンネル）。
    ///
    /// トンネルが曲がっていて、つなぎ目（ソケット）が出入口の正面にないので、
    /// 生成器が「ソケットの正面の壁の板」を探して塞ぐ従来のやり方（TryCloseDoorway）が使えない。
    /// そこで部屋を組むときに、塞ぐための壁の板（fills）を非表示で用意しておき、
    /// 使わない出入口は <see cref="Close"/> でトンネルと枠を消して板を出すだけにする。
    ///
    /// この物の位置 = 出入口の真ん中・壁の線・床の高さ。前（+Z）= 部屋の外向き。
    /// 名前は Wall_ で始める（苔の飾りで壁の材質に替わる・大広間の天井上げで縦に伸びる）。
    /// </summary>
    public sealed class DungeonDoorway : MonoBehaviour
    {
        [Tooltip("この出入口のつなぎ目（トンネルの先）")]
        public DungeonSocket socket;

        [Tooltip("柱・鴨居・見張りの止まり木など、出入口を塞ぐときに消す物")]
        public List<GameObject> openingParts = new List<GameObject>();

        [Tooltip("トンネル（床・壁・天井・明かり・霧の幕）")]
        public List<GameObject> tunnelParts = new List<GameObject>();

        [Tooltip("塞ぐときに出す壁の板（ふだんは非表示）")]
        public List<GameObject> fills = new List<GameObject>();

        [Tooltip("つなぎ足し（洞窟など、元のトンネルの先に新しいトンネルを付けた出入口）。塞ぐときは新しい分だけ消し、元のトンネルは生成器の従来のやり方で塞ぐ")]
        public bool legacyClose;
        public Vector3 legacySocketLocal;

        public bool IsClosed { get; private set; }

        // ── 曲がりの通路（2026-11-11 本人「トンネルごとじゃなくて、部屋を接続する時に抽選すればいいんじゃない？それと確率をもっと下げよう」）──
        // 部屋の型では、どの出入口もまっすぐのトンネル（tunnelParts）を出しておき、曲がったトンネルを非表示で用意しておく（bentParts）。
        // 生成器が部屋をつなぐときにくじを引き、当たった通路だけ、すでに置いた側の出入口を曲げる（SetBent）。
        // 生成が終わったら、使わなかった方は消す（FinalizeVariant）。
        [Tooltip("曲がったトンネル（ふだんは非表示）。生成器のくじで当たったときだけ使う")]
        public List<GameObject> bentParts = new List<GameObject>();
        [Tooltip("曲げたときのソケットの位置（この物から見た位置）")]
        public Vector3 bentSocketLocal;
        [SerializeField, HideInInspector] Vector3 straightSocketLocal;
        [SerializeField, HideInInspector] bool straightSocketSaved;

        public bool HasBentVariant => bentParts != null && bentParts.Count > 0 && !legacyClose;
        public bool IsBent { get; private set; }

        /// <summary>曲げる（true）／まっすぐに戻す（false）。ソケットも動く。生成器が部屋をつなぐ前に呼ぶ。</summary>
        public void SetBent(bool bent)
        {
            if (!HasBentVariant || IsClosed || socket == null || bent == IsBent) return;
            if (!straightSocketSaved)
            {
                straightSocketLocal = transform.InverseTransformPoint(socket.transform.position);
                straightSocketSaved = true;
            }
            IsBent = bent;
            foreach (var g in tunnelParts) if (g != null) g.SetActive(!bent);
            foreach (var g in bentParts) if (g != null) g.SetActive(bent);
            socket.transform.position = transform.TransformPoint(bent ? bentSocketLocal : straightSocketLocal);
        }

        /// <summary>曲げた時のトンネルの範囲（重なりの確認用）。</summary>
        public bool TryGetBentBounds(out Bounds b) => TryGetBounds(bentParts, out b);

        /// <summary>生成が終わったら呼ぶ。使わなかった方のトンネルを消す。</summary>
        public void FinalizeVariant()
        {
            if (bentParts == null || bentParts.Count == 0) return;
            if (IsBent)
            {
                Kill(tunnelParts);
                tunnelParts.AddRange(bentParts);
                bentParts.Clear();
            }
            else
            {
                Kill(bentParts);
            }
        }

        /// <summary>つなぎ足しの出入口: 新しいトンネルと枠を消し、ソケットを元の位置へ戻す（この後、生成器が従来のやり方で塞ぐ）。</summary>
        public void CloseTunnelOnly()
        {
            if (IsClosed) return;
            IsClosed = true;
            bool has = TryGetBounds(tunnelParts, out Bounds gone);
            Kill(tunnelParts);
            Kill(bentParts);
            Kill(openingParts);
            if (has) SweepPlacedInside(gone);
            if (socket != null)
                socket.transform.localPosition = legacySocketLocal;
        }

        /// <summary>使わない出入口を塞ぐ。トンネルごと消して、壁の板を出し、ソケットは壁の中へ移す。</summary>
        public void Close()
        {
            if (IsClosed) return;
            IsClosed = true;
            bool has = TryGetBounds(IsBent ? bentParts : tunnelParts, out Bounds gone);
            Kill(tunnelParts);
            Kill(bentParts);
            Kill(openingParts);
            if (has) SweepPlacedInside(gone);
            foreach (var f in fills)
                if (f != null) f.SetActive(true);
            if (socket != null)
                socket.transform.position = transform.position;
        }

        // ── 消したトンネルに置かれていた物を片付ける（2026-11-10）──
        // 壺・宝箱・鉱石・飾り・草木は部屋ごとの入れ物の子なので、トンネルを消しても残り、
        // 床の無い所に壺が宙に浮いていた（見回りで見つけた）。消した範囲の中にある物を一緒に消す。
        static readonly string[] PlacedRoots = { "Pots", "Chests", "ElementOres", "Dressing_Solid", "Dressing_Deco", "Nature", "WallCracks" };

        static bool TryGetBounds(List<GameObject> parts, out Bounds b)
        {
            b = default(Bounds);
            bool first = true;
            foreach (var g in parts)
            {
                if (g == null) continue;
                foreach (var r in g.GetComponentsInChildren<Renderer>(true))
                {
                    if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
                }
                foreach (var c in g.GetComponentsInChildren<Collider>(true))
                {
                    if (first) { b = c.bounds; first = false; } else b.Encapsulate(c.bounds);
                }
            }
            return !first;
        }

        void SweepPlacedInside(Bounds gone)
        {
            var mod = GetComponentInParent<DungeonModule>();
            if (mod == null) return;
            gone.Expand(new Vector3(0.2f, 1f, 0.2f));
            // 出入口の柱から部屋の内側は残す（トンネルの境界が部屋に少しはみ出すことがある）
            Vector3 outward = transform.forward; outward.y = 0f; outward.Normalize();
            foreach (var t in mod.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t.parent == null) continue;
                if (System.Array.IndexOf(PlacedRoots, t.parent.name) < 0) continue;
                Vector3 p = t.position;
                if (!gone.Contains(p)) continue;
                if (Vector3.Dot(p - transform.position, outward) < 0.3f) continue;
                if (Application.isPlaying) { t.gameObject.SetActive(false); Destroy(t.gameObject); }
                else DestroyImmediate(t.gameObject);
            }
        }

        static void Kill(List<GameObject> list)
        {
            foreach (var g in list)
            {
                if (g == null) continue;
                if (Application.isPlaying) { g.SetActive(false); Destroy(g); }
                else DestroyImmediate(g);
            }
            list.Clear();
        }

        /// <summary>このソケットの出入口（無ければ null）。</summary>
        public static DungeonDoorway FindFor(DungeonSocket s)
        {
            if (s == null) return null;
            var mod = s.GetComponentInParent<DungeonModule>();
            if (mod == null) return null;
            foreach (var d in mod.GetComponentsInChildren<DungeonDoorway>(true))
                if (d.socket == s) return d;
            return null;
        }
    }
}
