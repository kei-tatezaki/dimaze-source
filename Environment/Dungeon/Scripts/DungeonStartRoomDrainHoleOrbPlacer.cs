using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// スタート部屋の中央に <see cref="DrainHoleOrbPickup"/> を置く。
    /// <see cref="DungeonStartRoomLighting"/> と同じ場所（DungeonRunController の GameObject）に付ける。
    ///
    /// <b>置き直しの規則。</b>
    /// ラン中に一度でも拾っていれば置かない。まだ拾っていなければ、
    /// <b>層が変わるたびにその層のスタート部屋へ置き直す</b>。
    /// 1階で拾い忘れたままランを進めて、ドレインホール前提の敵に当たる、を作らないため。
    /// Start 部屋が無い層（階段から始まる層）では入口階段を開始部屋とみなす
    /// ―― これは <see cref="DungeonStartRoomLighting"/> と同じ判定。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonStartRoomDrainHoleOrbPlacer : MonoBehaviour
    {
        [SerializeField] DungeonRunController runController;

        [Header("有効化")]
        [Tooltip("OFF にすると球を一切置かない（ドレインホールは拾えないまま）。")]
        [SerializeField] bool enablePlacement = true;

        /// <summary>「部屋の中央」をどこと見なすか。</summary>
        public enum CenterAnchor
        {
            /// <summary>
            /// モジュールの原点。部屋が組まれたときの中心そのもので、
            /// Start 部屋ではプレイヤーが目を覚ます位置でもある（床の紋様の真上）。
            /// </summary>
            ModulePivot,

            /// <summary>
            /// 床メッシュの AABB 中心。<b>通路の床を巻き込むので中央からずれる。</b>
            /// <c>DungeonModule.IsFloorRenderer</c> は名前に floor を含む Renderer を
            /// 全部拾うため、start 部屋では Floor_Corr_0/1/2（部屋の外へ 12m 伸びる通路）
            /// まで数えてしまい、中心が通路側へ約 3m 寄る。
            /// 通路を持たない部屋でだけ正しい。
            /// </summary>
            FloorBoundsCenter,
        }

        [Header("置き場所")]
        [Tooltip("『部屋の中央』の決め方。既定の Module Pivot は部屋が組まれたときの中心で、"
            + "プレイヤーが目を覚ます位置と同じ。\n\n"
            + "Floor Bounds Center は床メッシュの中心だが、start 部屋のように通路の床が"
            + "続いている部屋では通路側へ数 m ずれる。")]
        [SerializeField] CenterAnchor centerAnchor = CenterAnchor.ModulePivot;

        [Tooltip("床からの浮き高さ(m)。手が届く高さに置く。")]
        [SerializeField, Min(0f)] float hoverHeight = 1.15f;

        /// <summary>
        /// 浮き高さの上書き（0 以上なら hoverHeight より優先。2026-11-15 本人「頭の上くらいにおいてある」）。
        /// 1.15m だと渦の上の端が 1.6m（主人公の頭の高さ）まで来ていた。0.75m で胸〜腰の前、渦の上の端が 1.2m。
        /// シーンに保存された値（1.15）を触らずに変えるため、ここで上書きする。戻す: -1。
        /// </summary>
        public static float HoverHeightOverride = 0.75f;
        float Hover => HoverHeightOverride >= 0f ? HoverHeightOverride : hoverHeight;

        [Tooltip("中央からずらす量(m)。x が右、y が奥。0 なら部屋の真ん中（床の紋様の真上）。\n\n"
            + "唯一の制約は『プレイヤーが目を覚ます位置と重ねない』こと。\n"
            + "DrainHoleOrbPickup の requireLeaveBeforeArm は『一度 touchRadius×1.7 より"
            + "離れるまで反応しない』ので、起床位置に重なっていると起きた直後に拾えず、"
            + "一度離れて戻る必要が出る。\n\n"
            + "起床位置は手置きの Dungeon_PlayerSpawn。ここから離れていれば 0 にしてよい。"
            + "近すぎる場合は Rebuild 時に警告を出す。")]
        [SerializeField] Vector2 centerOffsetXZ = Vector2.zero;

        [Header("球と演出")]
        [SerializeField] DrainHoleOrbPickup.Settings orb = DrainHoleOrbPickup.Settings.Default;

        [Header("シェーダー")]
        [Tooltip("未設定なら DIMAZE/Combat/DrainHole を自動で探す。")]
        [SerializeField] Shader vortexShader;

        DrainHoleOrbPickup _orb;
        Coroutine _waitRoutine;

        void Reset()
        {
            orb = DrainHoleOrbPickup.Settings.Default;
            AssignDefaultSfx();
        }

#if UNITY_EDITOR
        /// <summary>
        /// 空いている SE 枠に既定のクリップを入れる。
        ///
        /// ドレインホールは触手なので、素材も触手 VFX パックの音をそのまま使う。
        /// 別の音に差し替えたいときは Inspector で上書きすればよく、
        /// ここは<b>空欄のときだけ</b>触る（消したものを勝手に戻さない）。
        /// </summary>
        [ContextMenu("既定の SE を割り当てる")]
        void AssignDefaultSfx()
        {
            const string Tentacles = "Assets/Vefects/Tentacles VFX URP/Audio/WAV/";

            // 出現音だけは触手素材を使わない。触手の Activation は濡れた有機音で、
            // 「湧いた」ではなく「体液が出た」に聞こえる。ここは炎に置き換える。
            Fill(ref orb.emergeClip, "Assets/_Project/RogueAI/Audio/Sound/Skills/fire.mp3");
            Fill(ref orb.idleLoopClip, Tentacles + "SFX_Vefects_Tentacles_Body_Loop_01.wav");
            Fill(ref orb.absorbClip, Tentacles + "SFX_Vefects_Tentacles_In_01.wav");
            Fill(ref orb.grantClip, Tentacles + "SFX_Vefects_Tentacles_Body_Explode_01.wav");
            Fill(ref orb.slotLandClip,
                "Assets/_Project/RogueAI/Audio/Sound/SFX_ItemPickup_Legendary.wav");

            UnityEditor.EditorUtility.SetDirty(this);
        }

        static void Fill(ref AudioClip slot, string assetPath)
        {
            if (slot != null)
                return;

            slot = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (slot == null)
                Debug.LogWarning($"[DrainHoleOrb] 既定 SE が見つかりません: {assetPath}");
        }
#else
        void AssignDefaultSfx() { }
#endif

#if UNITY_EDITOR
        /// <summary>
        /// 保存済みのシーンを開いた／触った時点で、足したばかりの項目に既定値を入れて
        /// <b>その状態を永続化する</b>。
        ///
        /// 実行時だけ埋めると、Inspector には 0 が表示されたままで
        /// 「見えている値と実際に動いている値が違う」という一番厄介なズレになる。
        /// ここで一度上書きして刻んでおけば、以降は書いた値がそのまま尊重される
        /// （0 にすればちゃんと切れる）。
        /// </summary>
        void OnValidate()
        {
            int before = orb.settingsVersion;
            orb = DrainHoleOrbPickup.Upgrade(orb);

            if (before != orb.settingsVersion)
                UnityEditor.EditorUtility.SetDirty(this);
        }
#endif

        void Awake()
        {
            // 既存シーンに後から足したときなど、設定が空のまま来ることがある。
            // 直径 0 の球は「置いたのに見えない」になるので既定へ倒す。
            if (orb.diameter <= 0f)
                orb = DrainHoleOrbPickup.Settings.Default;

            orb = DrainHoleOrbPickup.Upgrade(orb);

            if (runController == null)
                runController = this.GetComponentOrNull<DungeonRunController>()
                    ?? DungeonRunController.FindActive();
        }

        void OnEnable()
        {
            DungeonRunController.LayoutChanged += Rebuild;
            DrainHoleGrantState.Changed += HandleGrantChanged;

            Rebuild();
            _waitRoutine = StartCoroutine(CoWaitForDungeonReady());
        }

        void OnDisable()
        {
            DungeonRunController.LayoutChanged -= Rebuild;
            DrainHoleGrantState.Changed -= HandleGrantChanged;

            if (_waitRoutine != null)
            {
                StopCoroutine(_waitRoutine);
                _waitRoutine = null;
            }

            ClearOrb();
        }

        void HandleGrantChanged()
        {
            // 拾われた側は片付けない。取得の瞬間の衝撃波と、手に巻きつく余韻が
            // まだ再生中で、球は自分で消える。ここで消すと演出が切れる。
            if (DrainHoleGrantState.IsGranted)
            {
                // セーブから戻った所持（拾った時刻が無い）なら、置いてあった球は誰にも拾われない。
                // 残すと「持っているのに球がある」になるのでここで片付ける。
                if (DrainHoleGrantState.GrantedAtUnscaledTime <= 0f)
                {
                    Vector3 orbPos = _orb != null ? _orb.transform.position : Vector3.zero;
                    bool hadOrb = _orb != null;
                    ClearOrb();
                    DrainHoleGrantState.NotifyOrbPlaced(false);
                    if (hadOrb) SpawnRespawnFairies(orbPos, null);
                    else Rebuild();
                    return;
                }

                _orb = null;
                return;
            }

            // 取り消された = 新しいランが始まった。ここで置き直す。
            //
            // LayoutChanged 任せにできない理由:
            // 取り消しは PlayerDrainHoleSkill.Awake / ResetSkillsOnDeath から来るので、
            // 層の生成より後になることがある。その場合 Rebuild は
            // 「まだ持っている」と判断して置かずに終わり、そのランは一度も拾えなくなる。
            Rebuild();
        }

        IEnumerator CoWaitForDungeonReady()
        {
            while (runController != null && runController.IsBootstrapPending)
                yield return null;

            // 生成直後は床メッシュの bounds が確定していないことがあるので 1 フレーム待つ。
            yield return null;
            Rebuild();
            _waitRoutine = null;
        }

        [ContextMenu("Rebuild Start Room Drain Hole Orb")]
        public void Rebuild()
        {
            ClearOrb();

            // 置けなかった層ではレバーがドレインホールを要求しなくなる（詰み防止）。
            // だから「置けたか」は必ず報告する ―― 黙って失敗させない。
            if (!enablePlacement || !isActiveAndEnabled)
            {
                DrainHoleGrantState.NotifyOrbPlaced(false);
                return;
            }

            // このランではもう持っている。置くと二度拾いになる。
            // ただし 1 層のスタート部屋（死んで起き上がった所）には妖精だけ置く（2026-10-21）。
            bool grantedAlready = DrainHoleGrantState.IsGranted;
            if (grantedAlready)
                DrainHoleGrantState.NotifyOrbPlaced(false);

            if (runController == null)
                runController = DungeonRunController.FindActive();

            if (runController == null)
            {
                DrainHoleGrantState.NotifyOrbPlaced(false);
                return;
            }

            // 生成前（Bootstrap 中）はまだ層が無い。失敗ではないので、
            // 「置けなかった」とは報告しない ―― CoWaitForDungeonReady が置き直す。
            if (!runController.TryGetActiveLayerModules(out IReadOnlyList<DungeonModule> modules)
                || modules == null)
                return;

            DungeonModule start = FindStartModule(modules);
            if (start == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonStartRoomDrainHoleOrbPlacer)}] 開始部屋が見つからず、"
                    + "ドレインホールの球を置けませんでした。この層ではレバーの要求を外します。",
                    this);
                DrainHoleGrantState.NotifyOrbPlaced(false);
                return;
            }

            Bounds bounds = start.WorldBoundsForOverlap();

            Vector3 center = centerAnchor == CenterAnchor.ModulePivot
                ? start.transform.position
                : bounds.center;

            Vector3 position = new Vector3(
                center.x + centerOffsetXZ.x,
                bounds.min.y + Hover,
                center.z + centerOffsetXZ.y);

            // 床が段差になっている部屋でも、必ず床の上に浮かせる。
            // 上から 4m 下ろすと、部屋によっては梁・アーチ・台の上を床と取って高く浮いた（11-15）。
            // 置きたい高さの少し上から下ろし、上向きの面だけを床と見なす
            float floorY = float.NegativeInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(position + Vector3.up * 0.6f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == null || hit.collider.attachedRigidbody != null || hit.normal.y < 0.7f) continue;
                if (hit.point.y > floorY) floorY = hit.point.y;
            }
            if (!float.IsNegativeInfinity(floorY))
                position.y = floorY + Hover;

            if (grantedAlready)
            {
                SpawnRespawnFairies(position, start.transform);
                return;
            }

            WarnIfTooCloseToWakeUpSpot(position);

            _orb = DrainHoleOrbPickup.Spawn(position, start.transform, this);
            _orb.Configure(orb, vortexShader);
            DrainHoleGrantState.NotifyOrbPlaced(true);
        }

        /// <summary>
        /// 球が起床位置に近すぎないか見る。
        ///
        /// <para>
        /// <c>requireLeaveBeforeArm</c> は「一度 touchRadius×1.7 より離れるまで反応しない」ので、
        /// 目を覚ました場所に球が重なっていると起きた直後に拾えず、
        /// プレイヤーは一度離れて戻る羽目になる。置けてはいるので止めはしないが、
        /// 黙って体験だけ悪くなるのは避けたいので必ず知らせる。
        /// </para>
        /// </summary>
        void WarnIfTooCloseToWakeUpSpot(Vector3 orbPosition)
        {
            if (!orb.requireLeaveBeforeArm)
                return;

            Transform spawn = FindWakeUpSpawn();
            if (spawn == null)
                return;

            float armDistance = orb.touchRadius * 1.7f;
            Vector3 flatDelta = orbPosition - spawn.position;
            flatDelta.y = 0f;

            if (flatDelta.magnitude >= armDistance)
                return;

            Debug.LogWarning(
                $"[{nameof(DungeonStartRoomDrainHoleOrbPlacer)}] 球が起床位置に近すぎます"
                + $"（{flatDelta.magnitude:F2}m / 必要 {armDistance:F2}m 以上）。"
                + "このままだと起きた直後には拾えず、一度離れて戻る必要があります。"
                + $"centerOffsetXZ をずらすか、'{spawn.name}' を離してください。",
                this);
        }

        /// <summary>起床位置＝手置きスポーン点。名前解決なので見つからなければ黙って null。</summary>
        static Transform FindWakeUpSpawn()
        {
            GameObject spawn = GameObject.Find("Dungeon_PlayerSpawn");
            return spawn != null ? spawn.transform : null;
        }

        /// <summary>Start が無い層（階段から始まる層）では入口階段を開始部屋とみなす。</summary>
        static DungeonModule FindStartModule(IReadOnlyList<DungeonModule> modules)
        {
            DungeonModule fallback = null;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                if (module.kind == ModuleKind.Start)
                    return module;

                if (fallback == null && module.kind == ModuleKind.Stair)
                    fallback = module;
            }

            return fallback;
        }

        /// <summary>
        /// 死んで 1 層から起き上がったとき（ドレインホールは持ったまま）にも、スタート部屋に妖精を出す（2026-10-21）。
        /// 球は無いので、自分のドレインホールで吸う。
        /// </summary>
        readonly List<DrainFairy> _respawnFairies = new List<DrainFairy>();

        void SpawnRespawnFairies(Vector3 center, Transform parent)
        {
            if (!Application.isPlaying || RunGoal.Depth != 0)
                return;

            for (int i = _respawnFairies.Count - 1; i >= 0; i--)
                if (_respawnFairies[i] == null) _respawnFairies.RemoveAt(i);
            if (_respawnFairies.Count > 0)
                return;

            // 球が出していた妖精がまだ漂っているなら、それをそのまま使う（二重に出さない）
            IReadOnlyList<DrainFairy> all = DrainFairy.All;
            for (int i = 0; i < all.Count; i++)
            {
                DrainFairy f = all[i];
                if (f != null && !f.IsFree && (f.Anchor - center).sqrMagnitude < 36f)
                {
                    f.MakeFree();
                    _respawnFairies.Add(f);
                }
            }
            if (_respawnFairies.Count > 0)
                return;

            List<DrainFairy> made = DrainFairy.SpawnAround(center, 5, parent, this);
            for (int i = 0; i < made.Count; i++)
            {
                made[i].MakeFree();
                _respawnFairies.Add(made[i]);
            }
        }

        void ClearOrb()
        {
            if (_orb == null)
                return;

            // まだ拾われていない球を消すだけ。付与は起きない（吸収に入る前なので）。
            Destroy(_orb.gameObject);
            _orb = null;
        }
    }
}
