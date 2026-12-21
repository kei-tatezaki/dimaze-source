using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 出していないあいだ、ドレインホールが<b>どこに居るか</b>を示す常駐の触手。
///
/// <b>なぜ常駐させるのか。</b>
/// 押した瞬間に手から湧いて、終わったら消える ―― では道具であって、
/// 生き物ではない。渦は拾ってプレイヤーに<b>棲みついた</b>ものなので、
/// 使っていないときも身体のどこかに居なければ嘘になる。
/// 心臓から腕を伝って手までへばりつかせるのは、
/// 「出どころは手だが、根は胸にある」を一目で見せるため。
///
/// <b>モデルには焼き込まない。</b>
/// <see cref="DrainHoleCoilMesh"/> がボーン鎖に沿った螺旋を実行時に作り、
/// 頂点を元のスケルトンのボーンへウェイト付けして <see cref="SkinnedMeshRenderer"/> に渡す。
/// 腕が曲がれば触手も曲がる。触手の形はインスペクタで動かせる。
///
/// <b>展開は「腕を流れ落ちる」。</b>
/// <see cref="SetDeploy01"/> が 0→1 に動くと、シェーダーの <c>_Trim</c> が
/// 胸側から手側へ上がっていき、触手が根元から順に消える。
/// 同じ時刻に手の中では渦が育っているので、<b>一本の墨が腕を伝って手から出た</b>ように見える。
/// 戻すときは同じ値を 1→0 へ返すだけ ―― 出したときと同じ規則で戻るので読める。
///
/// <b>スキニングと Transform の関係。</b>
/// <see cref="SkinnedMeshRenderer"/> の頂点位置はボーンとバインドポーズだけで決まり、
/// 自分の Transform は使われない。なので生成した瞬間の<b>ワールド座標</b>を頂点に、
/// <c>bindposes[i] = bones[i].worldToLocalMatrix</c> をバインドポーズにしておけば、
/// どんな姿勢で生成しても、その瞬間の形がそのまま基準になる。
/// </summary>
[DisallowMultipleComponent]
public sealed class DrainHoleArmCoil : MonoBehaviour
{
    /// <summary>触手の形と質。スキル側のインスペクタから丸ごと差し替えられるようにまとめてある。</summary>
    [System.Serializable]
    public struct Settings
    {
        [Tooltip("手のボーンから胸へ向かって、いくつ親を辿るか。"
            + " hero リグは hand.L ← forearm.L ← upper_arm.L ← shoulder.L ← chest なので 4。")]
        [Range(1, 8)] public int chainDepth;

        [Tooltip("ここに名前が一致するボーンへ届いたら、そこを根元にする。"
            + " 空なら Chain Depth ぶんだけ辿る。")]
        public string rootBoneName;

        [Tooltip("触手の本数。増やすほど『腕輪』寄り、減らすほど『一本の蔦』寄りになる。")]
        [Range(1, 8)] public int strands;

        [Tooltip("胸から手までに巻く回数。少ないと沿っているだけ、多いと包帯になる。")]
        [Range(0.5f, 8f)] public float turns;

        [Tooltip("根元（胸）で芯からどれだけ離れて巻くか（m）。\n\n"
            + "<b>ここは小さくする。</b>胸のボーンは背骨の中にあるので、"
            + "胴の太さぶんの半径で巻くと輪の半分が体の内側を通って、"
            + "前から見ると触手が胸から生えたり消えたりして見える。"
            + "根元は<b>心臓に食い込んだ一点</b>であって、胴を一周する腕輪ではない。")]
        [Range(0.005f, 0.2f)] public float rootWrapRadius;

        [Tooltip("中ほど（上腕〜肘）で芯からどれだけ離れて巻くか（m）。上腕の太さの半分あたり。"
            + " 巻きついている感じはここでいちばん出る。")]
        [Range(0.01f, 0.2f)] public float midWrapRadius;

        [Tooltip("先端（手）で芯からどれだけ離れて巻くか（m）。手首の太さの半分あたり。")]
        [Range(0.01f, 0.2f)] public float tipWrapRadius;

        [Tooltip("触手そのものの太さ（直径・m）。")]
        [Range(0.005f, 0.15f)] public float strokeWidth;

        [Tooltip("ジョイント間の分割数。少ないと肩・肘で角ばる。")]
        [Range(4, 32)] public int samplesPerSegment;

        [Tooltip("管の断面の角数。")]
        [Range(3, 16)] public int tubeSides;

        [Tooltip("根元を胸のボーンからどれだけずらすか（プレイヤーのローカル軸・m）。"
            + " ボーンの原点は背骨の中なので、そのままだと体の内側から生える。"
            + " 前へ・心臓側へ寄せて、胸の表面に置く。")]
        public Vector3 heartOffsetLocal;

        [Tooltip("待機中の発光の倍率。1 で渦と同じ明るさ。\n\n"
            + "<b>下げすぎるとダンジョンで完全に見えなくなる。</b>"
            + "触手の芯はほぼ黒で、形が読めるのは縁の光だけ。"
            + "ダンジョンのブルームはしきい値 1.35 なので、"
            + "渦の Glow Intensity(4) にこの倍率を掛けた値がそこを越えないと、"
            + "暗い部屋では黒い服の上の黒い紐になって一度も目に入らない。"
            + "0.4 未満にするなら、見えなくなることを承知で下げること。")]
        [Range(0f, 1f)] public float idleGlowScale;

        [Tooltip("待機中の蠕動の倍率。渦より遅くすると『眠っている』に見える。")]
        [Range(0f, 1f)] public float idlePulseScale;

        [Tooltip("呼吸の周期（秒）。この周期で明るさがゆっくり上下する。")]
        [Range(0.5f, 12f)] public float breathSeconds;

        [Tooltip("呼吸の深さ。0 で一定、上げるほど明滅が目立つ。")]
        [Range(0f, 1f)] public float breathDepth;

        public static Settings Default => new()
        {
            chainDepth = 4,
            rootBoneName = "chest",
            strands = 4,
            turns = 2.8f,
            rootWrapRadius = 0.038f,
            midWrapRadius = 0.072f,
            tipWrapRadius = 0.042f,
            strokeWidth = 0.040f,
            samplesPerSegment = 14,
            tubeSides = 7,
            heartOffsetLocal = new Vector3(-0.05f, 0.09f, 0.10f),
            idleGlowScale = 0.62f,
            idlePulseScale = 0.35f,
            breathSeconds = 4.5f,
            breathDepth = 0.45f,
        };
    }

    Settings settings;
    Transform handBone;
    Transform playerRoot;

    SkinnedMeshRenderer skinned;
    Mesh mesh;
    Material material;
    Transform[] bones;

    /// <summary>体の見え方を合わせる相手。演出でこれが消えたら触手も消す。</summary>
    SkinnedMeshRenderer bodyRenderer;

    float deploy01;
    float baseGlow = 4f;
    float basePulseSpeed = 2.2f;

    // ── 取得の瞬間 ─────────────────────────────────
    //
    // 拾ったとき、この触手は<b>初めて生える</b>。それまで何も無かった腕に
    // 一瞬で完成形が出ていると、増えたことに気づけない。
    // <see cref="SetDeploy01"/> と同じ <c>_Trim</c> を<b>逆向きに</b>使う ――
    // 1→0 は「手側から胸へ向かって伸びていく」。渦が手から胸へ潜っていく
    // 動きと同じ向きなので、渦が通った跡に触手が残ったように読める。

    enum AcquirePhase
    {
        /// <summary>取得演出は動いていない。展開量（deploy01）が _Trim を握る。</summary>
        None,

        /// <summary>手から胸へ巻き上がっている最中。進みは外から流し込まれる。</summary>
        Wrapping,

        /// <summary>巻き終わった。跳ね上がった発光が待機の暗さへ落ちていく。</summary>
        Settling,
    }

    AcquirePhase acquirePhase = AcquirePhase.None;
    float acquireWrap01;
    float acquirePeakGlow = 3.2f;
    float settleElapsed;
    float settleSeconds;

    static readonly int TrimId = Shader.PropertyToID("_Trim");
    static readonly int OpenId = Shader.PropertyToID("_Open");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int GlowIntensityId = Shader.PropertyToID("_GlowIntensity");
    static readonly int PulseSpeedId = Shader.PropertyToID("_PulseSpeed");
    static readonly int EdgeGainId = Shader.PropertyToID("_EdgeGain");
    static readonly int EdgeWidthId = Shader.PropertyToID("_EdgeWidth");

    float baseEdgeGain = 5f;

    /// <summary>取得の巻き付き中の明るさの倍率（取得演出 v3 の太い触手は 0.45。1 だと先端の光が白く飛んだ）。</summary>
    [System.NonSerialized] public float wrapGlowScale = 1f;
    float baseEdgeWidth = 0.16f;

    /// <summary>全体の濃さ（取得演出 v3: 体を覆った触手が腕へ集まるとき、体側を薄くして消す）。</summary>
    public void SetAlpha01(float a)
    {
        if (material != null)
            material.SetFloat(AlphaId, Mathf.Clamp01(a));
    }

    /// <summary>組み上がって、実際に描かれているか。</summary>
    public bool IsBuilt => skinned != null && mesh != null;

    /// <summary>
    /// 触手を生やす。
    ///
    /// <paramref name="materialTemplate"/> は渦と同じ材質を渡すこと。
    /// ここで<b>複製</b>して待機用に暗く落とすので、渡した側の材質は汚さない。
    /// </summary>
    public static DrainHoleArmCoil Attach(
        Transform playerRoot, Transform handBone, Material materialTemplate, Settings settings)
    {
        if (playerRoot == null || handBone == null || materialTemplate == null)
            return null;

        // SkinnedMeshRenderer は<b>コンストラクタで</b>付ける。
        // AddComponent<SkinnedMeshRenderer>() は環境によって黙って null を返し、
        // 付いていないのに例外だけが後から出る（追跡しづらい壊れ方をする）。
        var go = new GameObject("DrainHoleArmCoil",
            typeof(SkinnedMeshRenderer), typeof(DrainHoleArmCoil));
        go.transform.SetParent(playerRoot, worldPositionStays: false);

        var coil = go.GetComponent<DrainHoleArmCoil>();
        coil.playerRoot = playerRoot;
        coil.handBone = handBone;
        coil.settings = settings;
        coil.material = new Material(materialTemplate) { name = "DrainHoleArmCoilMat" };
        // 流れの筋（S_DrainHole の _FlowGain、2026-10-25）は渦だけ。腕に巻いている間は走らせない。
        coil.material.SetFloat(Shader.PropertyToID("_FlowGain"), 0f);
        coil.material.SetFloat(Shader.PropertyToID("_TipGlow"), 0f);

        if (!coil.Build())
        {
            Destroy(go);
            return null;
        }

        return coil;
    }

    /// <summary>
    /// 0 = 腕に巻きついたまま / 1 = 全て手から出ていって腕には何も残っていない。
    ///
    /// 途中の値は「胸側から順に手へ流れ落ちている」状態。
    /// </summary>
    public void SetDeploy01(float value)
    {
        deploy01 = Mathf.Clamp01(value);

        // 取得演出中は _Trim を演出が握っている。ここで書き込むと、
        // 巻き上がっている途中の切り口が毎フレーム 0 へ飛ばされて何も見えない。
        if (acquirePhase != AcquirePhase.None)
            return;

        if (material != null)
            material.SetFloat(TrimId, deploy01);

        // 完全に流れ切ったら描画そのものを止める。
        // clip で全部落としても頂点は回るので、長く続く状態では切ったほうがいい。
        // 体が隠れているときも同様（LateUpdate が毎フレーム見直す）。
        if (skinned != null)
            skinned.enabled = deploy01 < 0.999f && AreBonesAlive() && IsBodyVisible();
    }

    /// <summary>
    /// 骨格がまだ生きているか。持ち主が「作り直すべきか」を判断するための口。
    /// </summary>
    public bool IsSkeletonAlive() => AreBonesAlive();

    // ─────────────────────────────────────────────
    // 取得演出 ―― 初めて腕へ巻きつく
    // ─────────────────────────────────────────────

    /// <summary>取得演出（巻き付き or 落ち着き）がまだ動いているか。</summary>
    public bool IsAcquirePlaying => acquirePhase != AcquirePhase.None;

    /// <summary>
    /// 巻き付きを始める。呼んだ直後は<b>何も見えない</b>状態
    /// （<c>_Trim = 1</c>＝全部まだ無い）から始まる。
    ///
    /// 進みは <see cref="SetAcquireWrap01"/> で外から流し込む ――
    /// ここで独自の時計を持たせない。渦が手から胸へ潜っていく動きと
    /// 別々の時計で動かすと、渦は胸に着いたのに触手はまだ肘、という間ができる。
    /// </summary>
    /// <param name="peakGlowScale">巻き終わった瞬間の発光の跳ね上がり倍率。</param>
    public void BeginAcquireWrap(float peakGlowScale)
    {
        acquirePhase = AcquirePhase.Wrapping;
        acquireWrap01 = 0f;
        acquirePeakGlow = Mathf.Max(1f, peakGlowScale);
        settleElapsed = 0f;
        settleSeconds = 0f;

        // 巻き終わりは「全部巻きついている＝出ていない」状態。
        // ここを 0 にしておかないと、演出明けに腕が空のままになる。
        deploy01 = 0f;

        if (material != null)
        {
            material.SetFloat(OpenId, 1f);
            material.SetFloat(AlphaId, 1f);
            material.SetFloat(TrimId, 1f);
        }

        if (skinned != null)
            skinned.enabled = AreBonesAlive() && IsBodyVisible();
    }

    /// <summary>
    /// 巻き上がった量。0 = まだ何も無い / 1 = 手から胸まで巻き終わった。
    /// </summary>
    public void SetAcquireWrap01(float wrap01)
    {
        if (acquirePhase != AcquirePhase.Wrapping)
            return;

        acquireWrap01 = Mathf.Clamp01(wrap01);

        if (material != null)
            material.SetFloat(TrimId, 1f - acquireWrap01);
    }

    /// <summary>
    /// 胸へ届いた。ここから発光が一度跳ねて、待機の暗さへ落ちていく。
    ///
    /// <b>跳ねを入れる理由。</b>巻き終わりと待機が地続きだと、
    /// 「巻き終わった」という句読点が打たれない。着床の一瞬だけ明るくして
    /// そこから引くと、終わりが終わりとして読める。
    /// </summary>
    public void FinishAcquireWrap(float settleSecondsUnscaled)
    {
        if (acquirePhase == AcquirePhase.None)
            return;

        acquireWrap01 = 1f;
        acquirePhase = AcquirePhase.Settling;
        settleSeconds = Mathf.Max(0.05f, settleSecondsUnscaled);
        settleElapsed = 0f;

        if (material != null)
            material.SetFloat(TrimId, 0f);
    }

    /// <summary>演出を打ち切って、通常の展開量へ返す。</summary>
    public void CancelAcquire()
    {
        if (acquirePhase == AcquirePhase.None)
            return;

        acquirePhase = AcquirePhase.None;
        SetDeploy01(deploy01);
    }

    /// <summary>
    /// 取得演出中の見た目。<b>_Trim は書き換えない</b>
    /// （巻き付きは <see cref="SetAcquireWrap01"/> が、着床後は 0 のまま）。
    /// ここが触るのは発光だけ。
    /// </summary>
    void TickAcquire()
    {
        if (skinned != null)
            skinned.enabled = IsBodyVisible();

        if (material == null)
            return;

        float glowScale;

        // 0 = 待機の見た目 / 1 = 取得の見た目。縁の焼き込み量に使う。
        float hot;

        if (acquirePhase == AcquirePhase.Wrapping)
        {
            // 巻いている間はずっと明るい。見せたいのは<b>切り口の光</b>
            // （シェーダーが _Trim の縁に出す玉）が手から胸へ走るところなので、
            // 待機の暗さのままだと一番大事な線が暗いダンジョンで消える。
            glowScale = Mathf.Lerp(1.5f, acquirePeakGlow * 0.7f, acquireWrap01);
            hot = 1f;
        }
        else
        {
            settleElapsed += GameplayWorldPause.DeltaTime;
            float k = Mathf.Clamp01(settleElapsed / settleSeconds);

            // 最初に一番明るく、あとは一気に引く。等速で落とすと
            // 「ゆっくり消えていく物」に見えて、棲みついた感じにならない。
            glowScale = Mathf.Lerp(acquirePeakGlow, settings.idleGlowScale, k * k);
            hot = 1f - k;

            if (k >= 1f)
            {
                acquirePhase = AcquirePhase.None;

                // 待機の見た目へ戻す。ここで戻し忘れると、
                // 拾ったあとずっと縁が焼けたままの触手になる。
                material.SetFloat(EdgeGainId, baseEdgeGain);
                material.SetFloat(EdgeWidthId, baseEdgeWidth);

                SetDeploy01(deploy01);
                return;
            }
        }

        if (acquirePhase == AcquirePhase.Wrapping) { glowScale *= wrapGlowScale; hot *= Mathf.Lerp(0.35f, 1f, wrapGlowScale); }
        material.SetFloat(GlowIntensityId, Mathf.Max(1f, baseGlow * glowScale));
        material.SetFloat(PulseSpeedId, basePulseSpeed);

        // ── 細い紐を「光る綱」に見せる ──
        //
        // 触手の太さは 4cm しかない。5m 離れた三人称のカメラでは
        // 1080p でも 8px 程度の線で、<b>形をどう作っても読めない</b>。
        // メッシュを太くすると待機中の見た目まで変わってしまうので、
        // 縁の焼き込み（_EdgeGain）と縁の幅（_EdgeWidth）を上げて
        // ダンジョンのブルーム（しきい値 1.35）に確実に乗せる。
        // 滲みが線を実寸より太く見せるので、細いまま存在感だけ出せる。
        material.SetFloat(EdgeGainId, baseEdgeGain * Mathf.Lerp(1f, 3.2f, hot));
        material.SetFloat(EdgeWidthId, Mathf.Lerp(baseEdgeWidth, 0.42f, hot));
    }

    /// <summary>
    /// 体が描かれていないなら触手も描かない。
    ///
    /// <b>宙に浮く原因はここだった。</b>
    /// <see cref="SkinnedMeshRenderer"/> は自分の Transform を使わず、ボーンと
    /// バインドポーズだけで頂点位置を決める。つまり<b>体のレンダラーが消えても、
    /// 触手だけは消えずに残る</b> ―― 演出でプレイヤーを隠している間、
    /// 巻きついていた相手だけが居なくなって、触手が空中に取り残される。
    ///
    /// 参照している体のレンダラーに合わせて出し入れするだけで揃う。
    /// </summary>
    bool IsBodyVisible()
    {
        if (bodyRenderer == null)
            return true;    // 参照が取れないリグでは判断しない（出しっぱなしのほうが安全）

        return bodyRenderer.enabled && bodyRenderer.gameObject.activeInHierarchy;
    }

    /// <summary>
    /// ボーンがまだ生きているか。
    ///
    /// プレイヤーが作り直される場面（層移動・リスポーン・演出用の差し替え）では、
    /// ここが握っている Transform が破棄されて<b>古い骨格を指したまま</b>になる。
    /// そうなるとスキニングの元が無くなり、最後の姿勢のまま world 原点あたりに
    /// 貼り付いて見える ―― これも「空中に浮いている」の正体のひとつ。
    /// </summary>
    bool AreBonesAlive()
    {
        if (bones == null || bones.Length == 0)
            return false;

        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null)
                return false;
        }

        return true;
    }

    void LateUpdate()
    {
        // 骨格が死んでいたら描かない。掴み直しは持ち主（PlayerDrainHoleSkill）が
        // 作り直すことで行う ―― ここで勝手に生やすと、誰が持ち主か分からなくなる。
        if (!AreBonesAlive())
        {
            if (skinned != null)
                skinned.enabled = false;
            return;
        }

        // 取得演出が動いている間は、そちらが発光と表示を全部決める。
        if (acquirePhase != AcquirePhase.None)
        {
            TickAcquire();
            return;
        }

        if (skinned != null)
            skinned.enabled = deploy01 < 0.999f && IsBodyVisible();

        if (material == null)
            return;

        // 呼吸。待機中だけ、ゆっくり明るさが上下する。
        // 形は変えない ―― 形が動くと「今なにか起きた」に見えて、待機の記号にならない。
        float breath = 0.5f + 0.5f * Mathf.Sin(
            Time.unscaledTime * (Mathf.PI * 2f / Mathf.Max(0.5f, settings.breathSeconds)));

        float idle = 1f - deploy01;
        float glow = baseGlow
            * Mathf.Lerp(1f, settings.idleGlowScale, idle)
            * Mathf.Lerp(1f, Mathf.Lerp(1f - settings.breathDepth, 1f, breath), idle);

        material.SetFloat(GlowIntensityId, Mathf.Max(1f, glow));
        material.SetFloat(PulseSpeedId,
            basePulseSpeed * Mathf.Lerp(1f, settings.idlePulseScale, idle));
    }

    /// <summary>
    /// 触手を組み直す。ボーン鎖の解決からメッシュ生成まで。
    /// 生成した瞬間の姿勢がバインドポーズになるので、いつ呼んでも破綻しない。
    /// </summary>
    public bool Build()
    {
        Release();

        if (!ResolveChain(out Transform[] chain))
        {
            Debug.LogWarning(
                $"[{nameof(DrainHoleArmCoil)}] {name}: '{handBone?.name}' から"
                + " 胸までのボーン鎖が辿れません。腕の触手は出ません。", this);
            return false;
        }

        bones = chain;

        var jointsWorld = new List<Vector3>(chain.Length);
        var radii = new List<float>(chain.Length);

        for (int i = 0; i < chain.Length; i++)
        {
            Vector3 p = chain[i].position;

            // 根元だけ、胸のボーン原点（背骨の中）から体の表面へ寄せる。
            if (i == 0 && playerRoot != null)
                p += playerRoot.TransformVector(settings.heartOffsetLocal);

            jointsWorld.Add(p);

            float k = chain.Length > 1 ? i / (float)(chain.Length - 1) : 0f;
            radii.Add(WrapRadiusAt(k));
        }

        mesh = DrainHoleCoilMesh.Create(
            jointsWorld, radii, out BoneWeight[] weights,
            strands: settings.strands,
            turns: settings.turns,
            strokeWidth: settings.strokeWidth,
            samplesPerSegment: settings.samplesPerSegment,
            sides: settings.tubeSides);

        if (mesh == null || weights == null)
            return false;

        // 頂点はワールド座標のまま。バインドポーズを今の姿勢で撮れば辻褄が合う。
        var bindposes = new Matrix4x4[bones.Length];
        for (int i = 0; i < bones.Length; i++)
            bindposes[i] = bones[i].worldToLocalMatrix;

        mesh.boneWeights = weights;
        mesh.bindposes = bindposes;

        skinned = GetComponent<SkinnedMeshRenderer>();
        if (skinned == null)
            skinned = (SkinnedMeshRenderer)gameObject.AddComponent(typeof(SkinnedMeshRenderer));

        if (skinned == null)
        {
            Debug.LogWarning(
                $"[{nameof(DrainHoleArmCoil)}] {name}: SkinnedMeshRenderer を付けられません。", this);
            return false;
        }

        skinned.sharedMesh = mesh;
        skinned.bones = bones;
        skinned.rootBone = bones[0];
        skinned.sharedMaterial = material;
        skinned.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        skinned.receiveShadows = false;

        // 腕は大きく振れるので、境界は毎フレーム取り直させる。
        // 固定の箱にすると、振り上げた腕の先で消える。
        skinned.updateWhenOffscreen = true;

        // 体の見え方を合わせる相手を掴んでおく。演出で体が消えたとき、
        // 触手だけ空中に残らないようにするため（IsBodyVisible）。
        // 一番頂点数の多いものを本体とみなす ―― 髪や装備の小物を掴まないように。
        bodyRenderer = null;
        int bestVertices = -1;
        foreach (var r in playerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r == skinned || r.sharedMesh == null)
                continue;
            if (r.sharedMesh.vertexCount <= bestVertices)
                continue;

            bestVertices = r.sharedMesh.vertexCount;
            bodyRenderer = r;
        }

        if (material != null)
        {
            baseGlow = material.GetFloat(GlowIntensityId);
            basePulseSpeed = material.GetFloat(PulseSpeedId);
            baseEdgeGain = material.GetFloat(EdgeGainId);
            baseEdgeWidth = material.GetFloat(EdgeWidthId);

            // 待機中は全長が出ている。伸びる途中の演出は渦側の仕事。
            material.SetFloat(OpenId, 1f);
            material.SetFloat(AlphaId, 1f);

            // 取得演出の途中で組み直された（骨格の差し替えなど）なら、
            // 巻き上がっていた所まで戻す。0 を入れると一瞬で完成形が出てしまう。
            material.SetFloat(TrimId,
                acquirePhase == AcquirePhase.None ? 0f : 1f - acquireWrap01);
        }

        SetDeploy01(deploy01);
        return true;
    }

    /// <summary>
    /// 芯からどれだけ離れて巻くか。胸（k=0）→上腕（k=0.5）→手（k=1）。
    ///
    /// 3点で持つのは、これが<b>体の太さの断面図</b>だから。
    /// 胸は食い込んだ一点、上腕でいちばん大きく巻き、手首でまた締まる。
    /// 端から端への単純な補間にすると、必ずどちらかの端が体から浮くか埋まる。
    /// </summary>
    float WrapRadiusAt(float k)
    {
        return k < 0.5f
            ? Mathf.Lerp(settings.rootWrapRadius, settings.midWrapRadius,
                Mathf.SmoothStep(0f, 1f, k * 2f))
            : Mathf.Lerp(settings.midWrapRadius, settings.tipWrapRadius,
                Mathf.SmoothStep(0f, 1f, (k - 0.5f) * 2f));
    }

    /// <summary>
    /// 手のボーンから親を辿って、胸→…→手 の順に並べ替える。
    ///
    /// 名前で胸を探すのを優先するのは、リグによって肩と鎖骨の有無が違うため。
    /// 見つからなければ <see cref="Settings.chainDepth"/> ぶんだけ辿る。
    /// </summary>
    bool ResolveChain(out Transform[] chain)
    {
        chain = null;

        if (handBone == null)
            return false;

        var up = new List<Transform> { handBone };
        int depth = Mathf.Clamp(settings.chainDepth, 1, 8);
        bool wantName = !string.IsNullOrEmpty(settings.rootBoneName);

        Transform t = handBone.parent;
        for (int i = 0; i < depth && t != null; i++)
        {
            up.Add(t);

            if (wantName && t.name == settings.rootBoneName)
                break;

            t = t.parent;
        }

        if (up.Count < 2)
            return false;

        up.Reverse();      // 胸 → 手
        chain = up.ToArray();
        return true;
    }

    void OnDestroy() => Release(destroyMaterial: true);

    void Release(bool destroyMaterial = false)
    {
        if (skinned != null)
            skinned.sharedMesh = null;

        if (mesh != null)
            Destroy(mesh);
        mesh = null;

        if (destroyMaterial && material != null)
            Destroy(material);
        if (destroyMaterial)
            material = null;
    }
}
