using System;
using DungeonGen;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// 起き上がり演出のワンカットのカメラ（2026-10-17）。設計: claude/cinematics_plan_1017.md の B。
///
/// <para>
/// 気持ちの流れ: 混乱（何が起きた？）→ 安堵（生きてる）→ 不安（ここはどこ？）→ 決意（進むしかない）。
/// カメラは 1 台を切り替えずに動かす（<see cref="BossIntroOneTakeRig"/>）。
/// 引き → 手へ寄る（指がぴくっと動く）→ 頭の後ろへ滑って疑似主観（ぼやけ・まばたき）→
/// 横へ離れて起き上がりを横から → 一緒に上がって肩越し → 前へ回り込んで抜刀を見上げる → 操作カメラ。
/// </para>
///
/// <para>
/// 時刻は <see cref="DungeonWakeUpSequence"/> が毎フレーム渡す（倒れている秒数・起床クリップの秒数・抜刀中か）。
/// </para>
/// </summary>
public sealed class WakeUpOneTake : MonoBehaviour
{
    public enum Beat { Gate, Still, Twitch, Eyes, PushUp, Rise, LookAround, Draw, Done }

    // --- 演出から渡される状態 ---
    [NonSerialized] public bool Released;
    [NonSerialized] public float LyingSeconds;
    [NonSerialized] public bool ClipStarted;
    [NonSerialized] public float ClipSeconds;
    [NonSerialized] public bool Drawing;

    // --- 尺（倒れている間） ---
    public float twitchAt = 1.1f;
    public float eyesAt = 1.9f;

    BossIntroOneTakeRig rig;
    BossIntroCameraMove move;
    Transform player, head, chest, hips, hand;
    Vector3 fwd, side;
    Beat beat = (Beat)(-1);
    BossIntroBodyAccent body;

    /// <summary>
    /// 体に動きを足すか（指のぴくっ・起き上がりの腕の震え・立った後のふらつき）。既定 OFF（2026-10-21）。
    /// 本人「暴れてるようにしか見えないから、アニメーションをそのまま使ってほしい」。
    /// 足すと起床クリップの上で腕が震えて、バグに見えていた。
    /// </summary>
    public bool useBodyAccent = false;

    // まばたき・ぼかし
    Canvas lidCanvas;
    RectTransform lidTop, lidBottom;
    float lidOpen = 1f, lidTarget = 1f;
    float blinkStart = -1f;
    Volume volume;
    float blurWeight, blurTarget;

    public Beat CurrentBeat => beat;

    /// <summary>手続きカメラ（Vcam）を持つ。director.BeginProceduralShot に渡す。</summary>
    public Cinemachine.CinemachineVirtualCamera Vcam => move != null ? move.Vcam : null;

    public static WakeUpOneTake Create(Component host, Transform playerRoot, Vector3 camPos, Vector3 look, float fov)
    {
        BossIntroCameraMove m = BossIntroCameraMove.Create(host, null);
        var w = m.gameObject.AddComponent<WakeUpOneTake>();
        w.move = m;
        w.rig = m.gameObject.AddComponent<BossIntroOneTakeRig>();
        w.player = playerRoot;
        w.head = Find(playerRoot, "head");
        w.chest = Find(playerRoot, "chest");
        w.hips = Find(playerRoot, "hips");
        w.hand = Find(playerRoot, "forearm.R") ?? Find(playerRoot, "forearm.L");

        w.fwd = playerRoot.forward; w.fwd.y = 0f;
        if (w.fwd.sqrMagnitude < 1e-4f) w.fwd = Vector3.forward;
        w.fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, w.fwd);

        w.side = Vector3.Dot(camPos - playerRoot.position, right) >= 0f ? right : -right;
        // 最初の 1 フレームから真横・低めの据えの画（ゲートがせり上がる所から動かさない）
        w.rig.Init(m.Vcam, w.SidePos, w.SideLook, w.sideFov);
        w.rig.SetBounds(playerRoot.position, 999f, playerRoot.position.y - 0.2f, playerRoot.position.y + 30f, 0.2f);
        w.rig.SetCollision(true, playerRoot);
        w.BuildLids();
        w.BuildBlur();
        // 倒れた姿勢は、立ち姿で作られた境界箱からはみ出す。寄ったときに体ごと消えないよう、演出中は毎フレーム測らせる
        foreach (SkinnedMeshRenderer s in playerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (s != null && !s.updateWhenOffscreen)
            {
                s.updateWhenOffscreen = true;
                w.boundsFixed.Add(s);
            }
        }
        return w;
    }

    static Transform Find(Transform root, string n)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == n) return t;
        return null;
    }

    Vector3 HeadPos => head != null ? head.position : player.position + Vector3.up * 0.3f;
    Vector3 ChestPos => chest != null ? chest.position : player.position + Vector3.up * 0.3f;
    Vector3 HipsPos => hips != null ? hips.position : player.position;
    Vector3 HandPos => hand != null ? hand.position : player.position;

    Beat Decide()
    {
        if (Drawing) return Beat.Draw;
        if (!Released) return Beat.Gate;
        if (!ClipStarted)
        {
            if (LyingSeconds >= eyesAt) return Beat.Eyes;
            if (LyingSeconds >= twitchAt) return Beat.Twitch;
            return Beat.Still;
        }
        if (ClipSeconds < 1.9f) return Beat.PushUp;
        if (ClipSeconds < 4.3f) return Beat.Rise;
        return Beat.LookAround;
    }

    void Update()
    {
        // 段は先へ進むだけ（崩れてクリップが巻き戻っても、前の段へは戻らない）
        Beat b = Decide();
        if (b > beat)
            Enter(b);

        // まぶたとぼかし
        if (blinkStart >= 0f)
        {
            // 目が開く: 閉 → 半分 → 閉じかける → 開く
            float t = Time.time - blinkStart;
            float open;
            if (t < 0.35f) open = Mathf.Lerp(0f, 0.5f, Mathf.Clamp01(t / 0.35f));
            else if (t < 0.55f) open = Mathf.Lerp(0.5f, 0.18f, (t - 0.35f) / 0.2f);
            else if (t < 1.0f) open = Mathf.Lerp(0.18f, 0.9f, (t - 0.55f) / 0.45f);
            else open = Mathf.Lerp(0.9f, 1f, Mathf.Clamp01((t - 1.0f) / 0.3f));
            lidTarget = open;
        }
        lidOpen = Mathf.MoveTowards(lidOpen, lidTarget, Time.deltaTime * 4f);
        ApplyLids();
        blurWeight = Mathf.MoveTowards(blurWeight, blurTarget, Time.deltaTime * 0.9f);
        if (volume != null) volume.weight = blurWeight;
    }

    // 真横・低めの据えの画（①〜③）。体全体が入る
    Vector3 SidePos => HipsPos + side * sideDistance + fwd * 0.15f + Vector3.up * sideHeight;
    Vector3 SideLook => HipsPos + Vector3.up * 0.15f;
    // 肩越し（④の着地点〜⑤）。操作カメラに近い位置
    Vector3 ShoulderPos => HeadPos - fwd * 2.3f + side * 0.85f + Vector3.up * 0.25f;
    Vector3 ShoulderLook => HeadPos + fwd * 8f - Vector3.up * 0.7f;

    public float sideDistance = 3.6f;
    public float sideHeight = 0.6f;
    public float sideFov = 40f;
    public float riseMoveSeconds = 2.6f;

    void Enter(Beat b)
    {
        beat = b;
        switch (b)
        {
            case Beat.Gate:
                // ゲートがせり上がる間も、真横・低めの据えの画のまま動かさない
                break;
            case Beat.Still:
                // 動かない間。気づかないくらいゆっくり寄る（呼吸のような動き）
                rig.MoveTo(Vector3.Lerp(SidePos, SideLook, 0.08f), SideLook, sideFov - 2f, 6f, 0.9f);
                break;
            case Beat.Twitch:
                // 指がぴくっと動く。カメラは動かさない
                if (useBodyAccent)
                {
                    body = BossIntroBodyAccent.Attach(player.gameObject, fwd, 1f);
                    if (body != null) body.SetPhase(BossIntroBodyAccent.Phase.PlayerTwitch);
                    Invoke(nameof(TwitchSound), 0.05f);
                }
                break;
            case Beat.Eyes:
                // 目が覚める: 耳鳴り。画は変えない
                PlayClip("WakeUp/SFX_WakeUp_Tinnitus", 0.28f);
                break;
            case Beat.PushUp:
                // 起きようとして崩れ、もう一度。真横のシルエットのまま固定
                if (body != null) body.SetPhase(BossIntroBodyAccent.Phase.PlayerStruggle);
                break;
            case Beat.Rise:
                // ここで 1 回だけ大きく動く: 体が起きるのに合わせて、ゆっくり上がりながら背中側へ回る
                if (body != null) body.SetPhase(BossIntroBodyAccent.Phase.None);
                // 見る先は起き上がる頭に付けておく（膝をついている間に画から外れないように）
                rig.MoveTo(ShoulderPos, HeadPos + fwd * 0.5f, 50f, riseMoveSeconds, 0.55f);
                rig.FollowLook(() => HeadPos + fwd * 0.5f - Vector3.up * 0.2f);
                break;
            case Beat.LookAround:
                // 肩越しのまま。見回す（ふらつく）
                rig.MoveTo(ShoulderPos, ShoulderLook, 50f, 0.8f, 0.6f);
                rig.FollowPosition(() => ShoulderPos);
                // 見る先は主人公から少し先（遠すぎると、カメラが着く前に主人公が画から外れる）
                rig.FollowLook(() => HeadPos + fwd * 3.5f - Vector3.up * 0.45f);
                if (body != null) body.SetPhase(BossIntroBodyAccent.Phase.PlayerSway);
                break;
            case Beat.Draw:
                // 肩越しのまま剣を抜く。少しだけ寄る
                if (body != null) body.SetPhase(BossIntroBodyAccent.Phase.None);
                rig.MoveTo(ShoulderPos + fwd * 0.35f, ShoulderLook, 48f, 1.2f, 0.6f);
                rig.FollowPosition(() => ShoulderPos + fwd * 0.35f);
                rig.FollowLook(() => ShoulderLook);
                break;
        }
    }

    readonly System.Collections.Generic.List<SkinnedMeshRenderer> boundsFixed = new System.Collections.Generic.List<SkinnedMeshRenderer>();

    void OnDestroy()
    {
        foreach (SkinnedMeshRenderer s in boundsFixed)
            if (s != null) s.updateWhenOffscreen = false;
        boundsFixed.Clear();
    }

    void TwitchSound() => PlayClip("WakeUp/SFX_WakeUp_Twitch", 0.55f);

    void PlayClip(string resourcePath, float volume)
    {
        AudioClip c = Resources.Load<AudioClip>(resourcePath);
        if (c != null && player != null)
            GameSfx.PlayAtPoint(c, HeadPos, volume);
    }

    public void ReleaseBody()
    {
        if (body != null)
        {
            body.Release();
            body = null;
        }
    }

    // ------------------------------------------------------------ まぶた

    void BuildLids()
    {
        var go = new GameObject("[WakeUpLids]");
        go.transform.SetParent(transform, false);
        lidCanvas = go.AddComponent<Canvas>();
        lidCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        lidCanvas.sortingOrder = 300;
        lidTop = NewLid("Top", new Vector2(0.5f, 1f));
        lidBottom = NewLid("Bottom", new Vector2(0.5f, 0f));
        ApplyLids();
    }

    static Texture2D s_lidTex;

    /// <summary>まぶたの形（下の縁が弧を描き、ぼけている黒）。上まぶた用。下まぶたは上下を反転して使う。</summary>
    static Texture2D LidTexture
    {
        get
        {
            if (s_lidTex != null) return s_lidTex;
            const int w = 256, h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1) * 2f - 1f;
                    float edge = 0.42f * u * u;            // 中央が一番下へ垂れる弧
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((v - edge) / 0.16f));
                    tex.SetPixel(x, y, new Color(0f, 0f, 0f, a));
                }
            }
            tex.Apply();
            s_lidTex = tex;
            return tex;
        }
    }

    RectTransform NewLid(string n, Vector2 pivot)
    {
        var go = new GameObject(n, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(lidCanvas.transform, false);
        rt.anchorMin = new Vector2(-0.1f, pivot.y);
        rt.anchorMax = new Vector2(1.1f, pivot.y);
        rt.pivot = pivot;
        rt.sizeDelta = new Vector2(0f, 0f);
        var img = go.AddComponent<RawImage>();
        img.texture = LidTexture;
        img.raycastTarget = false;
        if (pivot.y < 0.5f)
            img.uvRect = new Rect(0f, 1f, 1f, -1f); // 下まぶたは上下反転
        return rt;
    }

    void ApplyLids()
    {
        if (lidTop == null) return;
        float h = Screen.height / Mathf.Max(0.01f, lidCanvas.scaleFactor);
        // 閉じきったときに中央で重なるよう、弧のぶん高めに取る
        float cover = Mathf.Pow(1f - Mathf.Clamp01(lidOpen), 0.85f) * h * 1.35f;
        lidTop.sizeDelta = new Vector2(0f, cover);
        lidBottom.sizeDelta = new Vector2(0f, cover);
        lidCanvas.enabled = cover > 0.5f;
    }

    // ------------------------------------------------------------ ぼかし

    void BuildBlur()
    {
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var dof = profile.Add<UnityEngine.Rendering.Universal.DepthOfField>(true);
        dof.mode.Override(UnityEngine.Rendering.Universal.DepthOfFieldMode.Gaussian);
        dof.gaussianStart.Override(0.6f);
        dof.gaussianEnd.Override(4f);
        dof.gaussianMaxRadius.Override(1.5f);
        dof.highQualitySampling.Override(true);
        var go = new GameObject("[WakeUpBlur]");
        go.transform.SetParent(transform, false);
        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 200f;
        volume.sharedProfile = profile;
        volume.weight = 0f;
    }
}
