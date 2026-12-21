using System.Collections;
using System.Collections.Generic;
using DungeonGen;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// スペルイーターの取得演出（2026-11-05 作り直し）。スタート部屋の眠ったつぼみに触れたとき、
/// <see cref="SpellEaterVisual"/> が有効なら古い取得演出（DrainOrbRitualDirector）の代わりにこれが流れる。
///
/// <para>本人 03:13「触る演出全然クオリティ低くない？なんか閉じてないし」→ 03:14「演出変えよう」→ 03:19「蕾が大きすぎてカメラが隠れてる。プレイヤーのアニメーションも blender でクオリティ上げてもいい」</para>
///
/// 流れ（約 10.3 秒。主人公は手付けのクリップ hero_spellEaterAcquire、Blender の Hero_RushMagic.blend で作った）
/// <list type="number">
/// <item>触れる（0〜2.9 秒・横から寄り）: 恐る恐る手を伸ばし、指が触れる。つぼみがドクンと脈打つ</item>
/// <item>飛びつく（2.9 秒・一瞬止める）: つぼみが弾けて開き、触手が手首から肩までらせんに巻き上がる。花は手の甲へ縮んで小さなつぼみになる</item>
/// <item>静けさ（引き）: 片膝をついて、右手で左腕を押さえる</item>
/// <item>最初のひと口（真横から）: 手の甲のつぼみが勝手に開き、漂ってきた妖精に首を伸ばして噛みつく → 絡め取って粒にし、吸いながら閉じる → ゴクン → 光が肩へ</item>
/// <item>立ち上がる（肩越し）: 手を見つめると、つぼみが一度だけ開いて閉じる。名前「スペルイーター」→ 操作へ</item>
/// </list>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(32200)]   // SpellEaterVisual（32100）が前のコマを消した後に組み立てる
public sealed class SpellEaterAcquireCinematic : MonoBehaviour
{
    public static bool IsPlaying { get; private set; }

    // 時間割（秒）。クリップ hero_spellEaterAcquire（60fps）のフレーム / 60
    const float TClipEnd = 10.333f;
    const float THeart = 2.48f;     // f149: ドクン
    const float TBurst = 2.92f;     // f175: 弾ける
    const float TLand = 3.40f;      // 花が手の甲に収まる
    const float TKneel = 4.05f;     // f245
    const float TRise = 5.75f;      // f345: 腕が勝手に上がり始める
    const float TBite = 6.55f;      // f392: 噛みつく
    const float TLook = 9.05f;      // f545: 手を見つめる
    const float TName = 9.2f;
    const float TTouch = 2.02f;   // クリップで手がつぼみに触れる時刻（キー 122）
    const float CamOut = 0.6f;
    const float HealPerFairy = 0.25f;
    const float FirstBiteHeadScale = 0.55f;

    static readonly Color FairyColor = new Color(1f, 0.42f, 0.40f, 1f);
    static readonly Color Purple = new Color(0.62f, 0.26f, 1f, 1f);

    DrainHoleOrbPickup _orb;
    SpellEaterVisual _vis;
    Animator _animator;
    PlayableGraph _graph;
    AnimationClipPlayable _clip;
    AnimationMixerPlayable _mixer;
    bool _graphOk;

    Vector3 _P, _F, _R;
    Vector3 _budPos;
    Transform _bud;
    SpellEaterBudDeformer _budDeform;
    float _spinAtBurst = float.NaN;
    float _wall, _wallAtBurst;
    float _budH = 0.36f;
    Light _flash;
    DrainFairy _fairy;
    Vector3 _fairyFrom, _fairyPos;
    DrainMawConcept.Frame _biteFrame;
    Vector3 _bitePoint;
    float _biteLen;
    bool _bitten;
    System.Action _acquire;

    GameObject _camGo, _ui;
    Camera _cam, _hiddenMain;
    RectTransform _barTop, _barBottom;
    Image _impact;
    GameObject _weaponRoot;
    bool _weaponWasActive;
    PlayerWeaponSwapInput _swap;
    bool _hudHidden;
    float _t;
    readonly List<(SkinnedMeshRenderer smr, bool was)> _offscreen = new List<(SkinnedMeshRenderer, bool)>();

    /// <summary>流せたら true（流せないときは呼んだ側が古い演出を流す）。</summary>
    public static bool TryPlay(Transform player, DrainHoleOrbPickup orb)
    {
        if (IsPlaying || player == null || orb == null || !Application.isPlaying)
            return false;
        var vis = player.GetComponentInChildren<SpellEaterVisual>(true);
        if (vis == null || !vis.IsActive || !vis.useNewAcquireCinematic || vis.HandBone == null)
            return false;
        var clip = vis.AcquireClip;
        if (clip == null)
            return false;
        var c = player.GetComponentOrNull<SpellEaterAcquireCinematic>() ?? player.gameObject.AddComponent<SpellEaterAcquireCinematic>();
        c.StartCoroutine(c.Co(orb, vis, clip));
        return true;
    }

    IEnumerator Co(DrainHoleOrbPickup orb, SpellEaterVisual vis, AnimationClip clip)
    {
        IsPlaying = true;
        // 同じプレイヤーで 2 回目を流しても前回の状態を引きずらない（前回の最後でクリップの重みが 0 のまま残り、主人公が動かなかった）
        _mixerFade = 1f;
        _spinAtBurst = float.NaN;
        _wall = 0f; _wallAtBurst = 0f;
        _shot4Picked = false;
        _propsScanned = false;
        _props.Clear();
        _pull.Clear();
        _bitten = false;
        _fairy = null;
        _orb = orb;
        _vis = vis;
        PlayerInputModeState.SetCinematicBlock(true);
        DrainFairy.SuppressPopups = true;
        foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true)) { _offscreen.Add((smr, smr.updateWhenOffscreen)); smr.updateWhenOffscreen = true; }

        // ── 立ち位置: つぼみに対していつも同じ（左手を伸ばして届く所） ──
        Vector3 flat = orb.transform.position - transform.position; flat.y = 0f;
        _F = flat.sqrMagnitude > 1e-4f ? flat.normalized : transform.forward;
        _R = Vector3.Cross(Vector3.up, _F).normalized;
        Vector3 orbXZ = orb.transform.position; orbXZ.y = transform.position.y;
        _P = orbXZ - _F * 0.62f + _R * 0.06f;
        var cc = GetComponent<CharacterController>();
        bool ccOn = cc != null && cc.enabled;
        if (ccOn) cc.enabled = false;
        transform.SetPositionAndRotation(_P, Quaternion.LookRotation(_F, Vector3.up));
        if (ccOn) cc.enabled = true;
        Physics.SyncTransforms();
        _budPos = _P + _F * 0.62f - _R * 0.06f + Vector3.up * 1.0f;

        orb.RitualBegin();
        orb.RitualSetHidden(true);
        vis.ExternalDrive = true;
        vis.PrepareForExternal();

        // 剣は背中へ
        foreach (Transform t in GetComponentsInChildren<Transform>(true)) if (t.name == "WeaponPosition") { _weaponRoot = t.gameObject; break; }
        _weaponWasActive = _weaponRoot != null && _weaponRoot.activeSelf;
        if (_weaponWasActive)
        {
            _swap = GetComponentInChildren<PlayerWeaponSwapInput>(true);
            if (_swap != null) _swap.StartCoroutine(_swap.CoCinematicStow(_weaponRoot, true));
            else _weaponRoot.SetActive(false);
        }
        GameplayUiHideToggle.SetHidden(true);
        _hudHidden = true;

        // 眠っているつぼみ（Tripo のモデル）
        if (vis.BudPrefab != null)
        {
            _bud = Instantiate(vis.BudPrefab).transform;
            _bud.name = "SpellEaterBud_Acquire";
            foreach (var col in _bud.GetComponentsInChildren<Collider>(true)) Destroy(col);
            _budDeform = _bud.gameObject.AddComponent<SpellEaterBudDeformer>();   // 花びらが震える・開く
        }
        var lg = new GameObject("SpellEaterAcquireFlash");
        _flash = lg.AddComponent<Light>();
        _flash.type = LightType.Point; _flash.color = Purple; _flash.range = 2.2f; _flash.intensity = 0f; _flash.shadows = LightShadows.None;

        // 食べる妖精（回復の妖精のうち一番近いもの）
        float best = float.MaxValue;
        foreach (var f in DrainFairy.All)
        {
            if (f == null || f.FairyKind != DrainFairy.Kind.Health) continue;
            float dd = (f.transform.position - _P).sqrMagnitude;
            if (dd < best) { best = dd; _fairy = f; }
        }
        _fairyPos = _P + _F * 1.5f - _R * 0.95f + Vector3.up * 1.5f;
        if (_fairy != null) _fairyFrom = _fairy.transform.position;

        StartClip(clip);
        BeginCamera();

        _t = 0f;
        _realStart = Time.unscaledTime;
        bool beat = false, burst = false, named = false, touched = false;
        while (_t < TClipEnd)
        {
            float dt = StepDt(0.1f);
            _wall += dt;   // 止めの影響を受けない時計（閃光の長さに使う）
            if (_t < TBurst) _wallAtBurst = _wall;
            // 弾けた瞬間だけ止める（0.12 秒）
            // 0.08 倍で 0.12 秒だと実時間 1.5 秒止まって間延びした → 実時間 約 0.33 秒止めて、0.18 秒で戻す
            if (_t >= TBurst && _t < TBurst + 0.04f) dt *= 0.12f;
            else if (_t >= TBurst + 0.04f && _t < TBurst + 0.12f) dt *= 0.45f;
            _t += dt;
            TickClip(_t);

            if (!touched && _t >= TTouch) { touched = true; SkillCastSfx.PlayAbsorbArrival(_budPos, 0.28f, 0.62f); }
            if (!beat && _t >= THeart) { beat = true; if (orb != null) orb.RitualHeartbeat(1.25f); }
            if (!burst && _t >= TBurst)
            {
                burst = true;
                _acquire = orb != null ? orb.RitualGrant(true) : null;
                GameplayCameraShake.Impulse(0.5f, 0.35f, 24f, 1.1f);
            }
            if (!named && _t >= TName)
            {
                named = true;
                bool pad = ActionGlyph.IsPad;
                string keyText = InputGlyphVisuals.ResolveDisplayText(ActionGlyph.ResolveGlyphKey("Player/Decoy", pad, pad ? "RT" : "R"), pad);
                var plate = BossNamePlate.Show("新しい力", "スペルイーター", GameStrings.Latin("NEW ABILITY", "NOVO PODER"), "SPELL EATER", 2.2f,
                    new Vector2(0f, -250f), "<b>" + keyText + "</b>   " + GameStrings.T("食べる", "Eat", "Devorar"));
                // HUD を消している間も出す（GameplayUiHideToggle は名前に FirstSpell_ を含む画面を残す）
                if (plate != null) plate.gameObject.name = "FirstSpell_SpellEaterNamePlate";
            }
            yield return null;
        }

        // ── 操作カメラへ戻す ──
        if (_weaponWasActive && _weaponRoot != null && !_weaponRoot.activeSelf)
        {
            if (_swap != null) _swap.StartCoroutine(_swap.CoCinematicStow(_weaponRoot, false));
            else _weaponRoot.SetActive(true);
        }
        Vector3 fromPos = _camGo.transform.position; Quaternion fromRot = _camGo.transform.rotation; float fromFov = _cam.fieldOfView;
        for (float r = 0f; r < CamOut; r += StepDt(1f / 20f))
        {
            float e = Smooth(r / CamOut);
            if (_hiddenMain != null)
            {
                // まっすぐ結ぶと主人公の頭を突き抜けることがある → 主人公から 0.9m 以内に入らないよう外へ押し出す（弧を描いて回り込む）
                // まっすぐ結ぶと主人公の頭のそばを通る → 主人公を中心に回り込む（向き・距離・高さを別々に補間。最後は操作カメラにぴったり）
                Vector3 c = transform.position + Vector3.up * 1.3f;
                Vector3 a = fromPos - c, b = _hiddenMain.transform.position - c;
                Vector3 ah = new Vector3(a.x, 0f, a.z), bh = new Vector3(b.x, 0f, b.z);
                Vector3 dirH = (ah.sqrMagnitude > 1e-4f && bh.sqrMagnitude > 1e-4f) ? Vector3.Slerp(ah.normalized, bh.normalized, e) : Vector3.Lerp(ah, bh, e).normalized;
                Vector3 p = c + dirH * Mathf.Lerp(ah.magnitude, bh.magnitude, e) + Vector3.up * Mathf.Lerp(a.y, b.y, e);
                _camGo.transform.SetPositionAndRotation(p, Quaternion.Slerp(fromRot, _hiddenMain.transform.rotation, e));
                _cam.fieldOfView = Mathf.Lerp(fromFov, _hiddenMain.fieldOfView, e);
            }
            SetBars(1f - e);
            _mixerFade = 1f - e;
            yield return null;
        }
        Cleanup();
        _acquire?.Invoke();
        _acquire = null;
    }

    // 動画に撮るとき（Time.captureDeltaTime を立てたとき）は 1 コマ＝その秒数で進める。撮影が重くても演出の速さが変わらない
    static float StepDt(float max) => Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Mathf.Min(Time.unscaledDeltaTime, max);

    float _mixerFade = 1f;
    float _realStart;

    void LateUpdate()
    {
        if (!IsPlaying || _vis == null)
            return;
        float t = _t;
        // 古い球の見た目（取得したときの光の玉・破裂）は出さない
        if (_orb != null)
        {
            foreach (var r in _orb.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = true;
            foreach (var l in _orb.GetComponentsInChildren<Light>(true)) l.enabled = false;
        }
        Transform hand = _vis.HandBone;
        Vector3 wrist = hand.position;
        Vector3 elbow = _vis.ElbowBone != null ? _vis.ElbowBone.position : wrist;
        Vector3 shoulder = _vis.ShoulderBone != null ? _vis.ShoulderBone.position : wrist;

        // ── つぼみ（触れる前） ──
        if (_bud != null)
        {
            bool show = true;   // 弾けた後も、そのまま手の甲のつぼみになる（ゲーム中の手の甲のつぼみと同じ大きさ・場所）
            _bud.gameObject.SetActive(show);
            TickBudPetals(t);
            if (show && t >= TBurst)
            {
                // 弾けたら、つぼみそのものが手の甲へ飛びついて縮みながら収まる（形が途中で別物に替わらない）
                if (float.IsNaN(_spinAtBurst)) _spinAtBurst = Time.unscaledTime * 6f;
                float u = EOut(Mathf.Clamp01((t - TBurst) / (TLand - TBurst)));
                Vector3 hb = HandBack(hand, wrist, elbow);
                float look = Pulse(t - TLook - 0.35f, 0.7f);
                float h = Mathf.Lerp(_budH * 1.1f, 0.06f, u) * (1f + 0.25f * look);
                Vector3 up = Vector3.Slerp(Vector3.up, HandBackUp(hand), u);
                Quaternion q = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, _spinAtBurst + u * 160f, 0f);
                Vector3 c = Vector3.Lerp(_budPos, hb, u);
                _bud.SetPositionAndRotation(c - up * h * 0.5f, q);
                _bud.localScale = Vector3.one * h;
            }
            else if (show)
            {
                float breathe = 1f + 0.035f * Mathf.Sin(Time.unscaledTime * 1.7f);
                float beat = Pulse(t - THeart, 0.22f) * 0.16f + Pulse(t - THeart - 0.2f, 0.18f) * 0.08f;
                float tense = Mathf.Clamp01((t - (TBurst - 0.18f)) / 0.18f);   // 弾ける直前に縮こまる
                float h = _budH * (breathe + beat - 0.12f * tense);
                // 触れる直前、手の方へわずかに傾く
                Vector3 toHand = wrist - _budPos;
                float lean = Mathf.Clamp01((t - 1.4f) / 0.8f) * 7f;
                Quaternion q = Quaternion.LookRotation(Vector3.ProjectOnPlane(-_F, Vector3.up).normalized, Vector3.up);
                q = Quaternion.AngleAxis(lean, Vector3.Cross(Vector3.up, toHand.normalized)) * q * Quaternion.Euler(0f, Time.unscaledTime * 6f, 0f);
                _bud.SetPositionAndRotation(_budPos + Vector3.down * h * 0.5f + Vector3.up * 0.02f * Mathf.Sin(Time.unscaledTime * 1.1f), q);
                _bud.localScale = Vector3.one * h;
            }
        }

        // ── 紫の光 ──
        float fl = Pulse(t - THeart, 0.3f) * 1.2f + Pulse(t - TBurst, 0.5f) * 3f + Pulse(t - TBite, 0.35f) * 1.5f;
        if (_flash != null)
        {
            _flash.transform.position = t < TBurst ? _budPos : wrist + Vector3.up * 0.1f;
            _flash.intensity = fl + (t < TBurst ? 0.35f : 0f);
            _flash.color = t > TBite && t < TBite + 1.4f ? Color.Lerp(Purple, FairyColor, 0.6f) : Purple;
        }

        var root = new GameObject("SpellEaterAcquireFX").transform;

        // ── 眠ったつぼみの周りを漂う光の粒（鼓動で吸い寄せられ、弾ける直前に消える） ──
        if (t < TBurst)
        {
            float pull = Mathf.Clamp01((t - THeart) / (TBurst - THeart));
            float fade = 1f - Mathf.Clamp01((t - (TBurst - 0.08f)) / 0.08f);
            for (int i = 0; i < 7; i++)
            {
                float ph = i * 0.898f;
                float a = Time.unscaledTime * (0.45f + 0.07f * i) + ph * 2.3f;
                float rad = (0.30f + 0.06f * Mathf.Sin(Time.unscaledTime * 0.9f + ph * 3f)) * Mathf.Lerp(1f, 0.25f, pull * pull);
                float y = 0.12f * Mathf.Sin(Time.unscaledTime * 0.7f + ph * 5f) - 0.05f;
                Vector3 p = _budPos + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * rad + Vector3.up * y;
                float tw = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 3.1f + ph * 7f);
                DrainMawConcept.Halo(root, p, 0.045f + 0.02f * pull, new Color(1.3f, 0.55f, 2.4f, 0.75f * tw * fade));
            }
            // 触れた所から広がる波紋（触れた瞬間と鼓動）
            foreach (float t0 in new[] { TTouch, THeart })
            {
                float x = (t - t0) / 0.4f;
                if (x <= 0f || x >= 1f) continue;
                // 触れた所がふっと灯る（輪は線が太く見えてうるさかったのでやめた）
                Vector3 cp = Vector3.Lerp(_budPos, wrist, 0.75f);
                DrainMawConcept.Halo(root, t0 == THeart ? _budPos : cp, Mathf.Lerp(0.12f, t0 == THeart ? 0.5f : 0.28f, EOut(x)), new Color(1.5f, 0.6f, 2.8f, 0.55f * (1f - x)));
            }
        }

        // ── 弾けて飛びつく → 手の甲のつぼみ ──
        if (t >= TBurst && t < TRise)
        {
            float u = Mathf.Clamp01((t - TBurst) / (TLand - TBurst));
            Vector3 handBack = HandBack(hand, wrist, elbow);
            Vector3 c = Vector3.Lerp(_budPos, handBack, EOut(u));
            float L = Mathf.Lerp(0.22f, 0.06f, EOut(u));
            // 開く（0.07 秒で一気に）→ 閉じる
            float open = t - TBurst < 0.07f ? (t - TBurst) / 0.07f : 1f - Mathf.Clamp01((t - TBurst - 0.07f) / 0.28f);
            float curl = Mathf.Lerp(-1.95f, 2.3f, EOut(open));
            Vector3 up = Vector3.Lerp((wrist - _budPos).normalized, (handBack - wrist).normalized, u);
            // 触手が手首から肩へ巻き上がる
            float grow = Mathf.Clamp01((t - TBurst) / 0.38f);
            DrawWrap(root, c, wrist, elbow, shoulder, grow, t, Mathf.Lerp(0.012f, 0.0085f, Mathf.Clamp01((t - TLand) / 1.2f)));
            float xw = _wall - _wallAtBurst;
            if (xw < 0.12f)
                DrainMawConcept.Halo(root, c, 0.4f * (1f - xw / 0.12f) + 0.12f, new Color(1.6f, 0.6f, 3.0f, 0.8f));
            // 開いている間、花びらの奥から漏れる光（中の空洞を光で埋める）
            if (_budDeform != null && _budDeform.Open > 0.05f)
                DrainMawConcept.Halo(root, c + Vector3.up * 0.04f, 0.22f * Mathf.Clamp01(_budDeform.Open / 0.7f) * Mathf.Max(0.3f, _bud != null ? _bud.localScale.x / _budH : 1f), new Color(1.8f, 0.8f, 3.2f, 0.9f));
            // 弾けた衝撃の輪（つぼみのあった所から水平に広がる）
            // （水平の輪は線がうねって安っぽく見えたので外した。弾けは白い閃光・光・揺れ・止めで見せる）
        }
        // ── 最初のひと口 ──
        else if (t >= TRise)
        {
            Vector3 target = _fairy != null ? _fairy.transform.position : _fairyPos;
            float dist = Mathf.Max(0.8f, Vector3.Distance(wrist, target));
            float mt;
            if (t < TBite - 0.08f) mt = Mathf.Lerp(0f, 0.27f, Mathf.Clamp01((t - TRise) / (TBite - 0.08f - TRise)));
            else if (t < TBite) mt = Mathf.Lerp(0.27f, 0.35f, (t - (TBite - 0.08f)) / 0.08f);
            else mt = 0.35f + (t - TBite);
            if (!_bitten && t >= TBite)
            {
                _bitten = true;
                Vector3 f = (target - wrist).normalized;
                Vector3 r = Vector3.Cross(Vector3.up, f).normalized;
                _biteFrame = new DrainMawConcept.Frame { o = wrist, f = f, r = r, u = Vector3.Cross(f, r) };
                _biteLen = dist - 0.1f;
                _bitePoint = wrist + f * _biteLen;
                SkillCastSfx.PlayAbsorbSnap(_bitePoint, 0.6f);
                SkillCastSfx.PlayAbsorb(_bitePoint, 0.9f);
                if (_fairy != null)
                {
                    DrainFairy fr = _fairy;
                    fr.BeginSuckInto(() => DrainMawAnim.LastMouth, 0.12f, null, HealPerFairy);
                }
            }
            if (mt < DrainMawAnim.tRetract1)
            {
                float rest = _bitten ? _biteLen : Mathf.Lerp(0.3f, dist * 0.45f, Mathf.Clamp01(mt / 0.27f));
                DrainMawAnim.HeadScale = FirstBiteHeadScale;   // 妖精ひと口ぶんの小さな口
                _vis.BuildMawExternal(mt, wrist, _bitten ? _bitePoint : target, rest, _bitten ? _biteLen : dist - 0.1f, FairyColor, _biteFrame, _bitePoint, true);
                DrainMawAnim.HeadScale = 1f;
            }
            else
            {
                // しまった後: 手の甲のつぼみと腕の巻きつき。手を見つめると一度だけ開いて閉じる
                Vector3 handBack = HandBack(hand, wrist, elbow);
                float o = Pulse(t - TLook - 0.35f, 0.7f);
                if (o > 0.05f) DrainMawConcept.Halo(root, handBack, 0.12f * o, new Color(1.4f, 0.5f, 2.6f, 0.7f));
                DrawWrap(root, handBack, wrist, elbow, shoulder, 1f, t, 0.0085f);
            }
        }
        _vis.RegisterExternal(root.gameObject);

        // 妖精を口の前へ連れてくる（膝をついている間に漂ってくる）
        if (_fairy != null && !_bitten)
        {
            float k = Smooth(Mathf.Clamp01((t - TKneel) / 1.6f));
            Vector3 bob = new Vector3(Mathf.Sin(Time.unscaledTime * 2.1f), Mathf.Sin(Time.unscaledTime * 2.9f) * 0.6f, 0f) * 0.06f;
            _fairy.transform.position = Vector3.Lerp(_fairy.transform.position, _fairyPos + bob, k);
        }

        TickCamera(t);
    }

    // ─────────────────────────────── 形

    // 手の甲（左手）: 骨の up が指先の向き、right が手のひらの向き（2026-11-05 Play で確かめた）。SpellEaterVisual の手の甲のつぼみと同じ所
    public static Vector3 HandBack(Transform hand, Vector3 wrist, Vector3 elbow) => hand.position + hand.up * 0.035f - hand.right * 0.028f;
    public static Vector3 HandBackUp(Transform hand) => -hand.right;

    static void DrawBud(Transform root, Vector3 c, Vector3 up, float L, float curl)
    {
        if (up.sqrMagnitude < 1e-4f) up = Vector3.up;
        up.Normalize();
        Vector3 a1 = Vector3.Cross(up, Vector3.forward); if (a1.sqrMagnitude < 1e-4f) a1 = Vector3.right; a1.Normalize();
        Vector3 a2 = Vector3.Cross(up, a1);
        float[] sz = { 0.95f, 1.15f, 0.88f, 1.05f, 0.92f };
        for (int k = 0; k < 5; k++)
        {
            float a = (k + 0.15f) * Mathf.PI * 2f / 5f;
            Vector3 radial = a1 * Mathf.Cos(a) + a2 * Mathf.Sin(a);
            Vector3 basePos = c + radial * L * 0.22f - up * L * 0.25f;
            DrainMawConcept.Petal(root, basePos, up, radial, L * sz[k], L * 0.85f * sz[k], curl + 0.1f * Mathf.Sin(k * 1.7f), 0.75f, 6, curl > 0 ? 0.45f : -0.55f);
        }
    }

    /// <summary>触手 4 本: 花の中心 → 手首 → 肘 → 肩へ、らせんに巻き上がる。grow は伸びた割合。</summary>
    static void DrawWrap(Transform root, Vector3 from, Vector3 wrist, Vector3 elbow, Vector3 shoulder, float grow, float t, float thick)
    {
        const int N = 64;
        var path = new Vector3[N + 1];
        for (int k = 0; k <= N; k++)
        {
            float s = k / (float)N;
            if (s < 0.18f) path[k] = Vector3.Lerp(from, wrist, s / 0.18f);
            else if (s < 0.6f) path[k] = Vector3.Lerp(wrist, elbow, (s - 0.18f) / 0.42f);
            else path[k] = Vector3.Lerp(elbow, shoulder, (s - 0.6f) / 0.4f);
        }
        int last = Mathf.Clamp(Mathf.CeilToInt(grow * N), 1, N);
        for (int i = 0; i < 4; i++)
        {
            var pts = new List<Vector3>();
            float ph = i * Mathf.PI * 0.5f + i * 0.31f;
            float turns = 2.6f + 0.35f * i;
            float lag = i * 0.04f;
            int li = Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(grow - lag) * N), 1, N);
            for (int k = 0; k <= li; k++)
            {
                float s = k / (float)N;
                Vector3 c = path[k];
                Vector3 ax = (path[Mathf.Min(N, k + 1)] - path[Mathf.Max(0, k - 1)]).normalized;
                Vector3 b1 = Vector3.Cross(ax, Vector3.up); if (b1.sqrMagnitude < 1e-4f) b1 = Vector3.right; b1.Normalize();
                Vector3 b2 = Vector3.Cross(ax, b1);
                float wrapK = Mathf.Clamp01((s - 0.12f) / 0.1f);   // 花から手首までは束、手首から先は巻きつく
                float a = ph + turns * Mathf.PI * 2f * s;
                float rr = Mathf.Lerp(0.02f, Mathf.Lerp(0.046f, 0.078f, Mathf.Clamp01((s - 0.18f) / 0.82f)), wrapK) * (1f + 0.1f * Mathf.Sin(s * 11f + i * 1.7f + t * 6f));
                pts.Add(c + (b1 * Mathf.Cos(a) + b2 * Mathf.Sin(a)) * rr);
            }
            if (pts.Count < 2) continue;
            float th = thick * (i % 2 == 0 ? 1.15f : 0.85f);
            int n = pts.Count;
            DrainMawConcept.MeshObj(root, "wrap", DrainMawConcept.Tube(pts, s => th * (s * n > n - 4 ? 1.6f : 1f), 6), DrainMawConcept.Body);
        }
    }

    // ─────────────────────────────── 主人公のクリップ

    void StartClip(AnimationClip clip)
    {
        _animator = GetComponentInChildren<Animator>(true);
        if (_animator == null) return;
        _graph = PlayableGraph.Create("SpellEaterAcquire");
        _graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);
        var output = AnimationPlayableOutput.Create(_graph, "Body", _animator);
        _mixer = AnimationMixerPlayable.Create(_graph, 2);
        var ctrl = AnimatorControllerPlayable.Create(_graph, _animator.runtimeAnimatorController);
        _clip = AnimationClipPlayable.Create(_graph, clip);
        _clip.SetApplyFootIK(false);
        _clip.SetSpeed(0d);
        _graph.Connect(ctrl, 0, _mixer, 0);
        _graph.Connect(_clip, 0, _mixer, 1);
        _mixer.SetInputWeight(0, 1f);
        _mixer.SetInputWeight(1, 0f);
        output.SetSourcePlayable(_mixer);
        _graph.Play();
        _graphOk = true;
    }

    void TickClip(float t)
    {
        if (!_graphOk || !_graph.IsValid()) return;
        float w = Smooth(t / 0.25f) * _mixerFade;
        _mixer.SetInputWeight(0, 1f - w);
        _mixer.SetInputWeight(1, w);
        _clip.SetTime(Mathf.Min(t, TClipEnd));
    }

    void Update()
    {
        // 戻す間もクリップの重みを抜いていく
        if (IsPlaying && _t >= TClipEnd) TickClip(TClipEnd);
    }

    // ─────────────────────────────── カメラ

    void BeginCamera()
    {
        Camera main = Camera.main;
        _camGo = new GameObject("SpellEaterAcquireCamera");
        _cam = _camGo.AddComponent<Camera>();
        if (main != null)
        {
            _cam.depth = main.depth + 50f;
            _cam.cullingMask = main.cullingMask;
            _cam.clearFlags = main.clearFlags;
            _cam.backgroundColor = main.backgroundColor;
            _cam.farClipPlane = Mathf.Max(300f, main.farClipPlane);
            var src = main.GetComponent<UniversalAdditionalCameraData>();
            var dst = _cam.GetUniversalAdditionalCameraData();
            if (src != null && dst != null)
            {
                dst.renderPostProcessing = src.renderPostProcessing;
                dst.antialiasing = src.antialiasing;
                dst.volumeLayerMask = src.volumeLayerMask;
                dst.stopNaN = src.stopNaN;
                dst.dithering = src.dithering;
            }
            _camGo.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);
            main.enabled = false;
            _hiddenMain = main;
        }
        _cam.nearClipPlane = 0.08f;
        _camGo.tag = "MainCamera";
        BuildBars();
    }

    Vector3 _shake;

    void TickCamera(float t)
    {
        if (_cam == null || t >= TClipEnd) return;
        Vector3 U = Vector3.up;
        Vector3 head = _P + U * 1.45f;
        Vector3 pos, look; float fov;
        if (t < TBurst)
        {
            // 1. 横から寄り: 手とつぼみと顔
            float k = Smooth(t / TBurst);
            // 斜め前（左）から: 顔・伸ばす手・つぼみが一画面に入る
            look = Vector3.Lerp(_budPos, head, 0.42f) - _R * 0.05f;
            pos = _P - _R * 1.35f + _F * 1.3f + U * 1.38f;
            pos = Unblock(1, look, Vector3.Lerp(pos, look, 0.14f * k));
            fov = 40f;
        }
        else if (t < TBurst + 0.7f)
        {
            // 2. 弾ける: さらに寄って揺れる
            look = Vector3.Lerp(_budPos, head, 0.35f);
            pos = Unblock(2, look, _P - _R * 1.05f + _F * 1.05f + U * 1.3f);
            fov = 48f;
        }
        else if (t < TRise - 0.15f)
        {
            // 3. 引き: 片膝をつく
            float k = Smooth((t - TBurst - 0.7f) / 2.4f);
            // 低めの斜め前から: 片膝をついて腕を押さえる。ゆっくり寄る
            look = _P + U * Mathf.Lerp(0.95f, 0.85f, k) + _F * 0.15f - _R * 0.08f;
            pos = Unblock(3, look, _P - _R * Mathf.Lerp(0.95f, 0.72f, k) + _F * Mathf.Lerp(1.3f, 1.05f, k) + U * Mathf.Lerp(0.75f, 0.68f, k));
            fov = Mathf.Lerp(44f, 40f, k);
        }
        else if (t < TLook - 0.6f)
        {
            // 4. 口が伸びる向きに直角な所から（口がカメラへ向かってこない）: ひざをついた主人公・伸びる口・妖精
            Vector3 hand = _P + _F * 0.55f - _R * 0.16f + U * 0.8f;
            Vector3 mid = Vector3.Lerp(hand, _fairyPos, 0.45f);
            Vector3 d = _fairyPos - hand; d.y = 0f;
            Vector3 perp = Vector3.Cross(U, d.normalized);
            if (Vector3.Dot(perp, _F) < 0f) perp = -perp;
            look = mid + U * 0.1f;
            if (!_shot4Picked)
            {
                // 口の通り道（手→妖精、少し先まで）から離れた候補だけを使う。真横から、主人公も妖精も入る距離
                Vector3 dn = d.normalized;
                var cands = new List<Vector3>();
                // 真横を第一候補に、少しずつ回した所・近い所を順に試す（部屋の小物の配置は毎回違う）
                foreach (float dist in new[] { 3.6f, 2.8f })   // 近いと口が画面からはみ出るので、まず遠い所で角度を変えて探す
                    foreach (float ang in new[] { 0f, 20f, -20f, 40f, -40f, 180f, 160f, -160f })
                    {
                        Vector3 dir = Quaternion.AngleAxis(ang, U) * perp;
                        Vector3 c = mid + dir * dist + U * (dist > 3f ? 0.45f : 0.6f) - dn * 0.3f;
                        if (DistToSeg(c, hand, _fairyPos + dn * 0.8f) > 1.8f) cands.Add(c);
                    }
                if (cands.Count == 0) cands.Add(mid + perp * 3.6f + U * 0.45f);
                _shot4Pos = PickUnblocked(look, cands.ToArray());
                _shot4Picked = true;
            }
            // ゆっくり寄る
            float k4 = Smooth((t - (TRise - 0.15f)) / (TLook - 0.6f - TRise + 0.15f));
            pos = Vector3.Lerp(_shot4Pos, look, 0.12f * k4);
            fov = 46f;
        }
        else
        {
            // 5. 左肩越し: 立ち上がって左手を見る（手の甲のつぼみが開いて閉じる）
            // 本物の手の位置を見て、手の甲へゆっくり寄る
            Vector3 handP = _vis.HandBone != null ? _vis.HandBone.position : _P - _R * 0.12f + _F * 0.35f + U * 1.2f;
            float k5 = Smooth((t - (TLook - 0.6f)) / 1.6f);
            // 手の前・斜め左から: 手の甲のつぼみが手前、見つめる顔が奥に入る
            look = Vector3.Lerp(handP, head, 0.45f);
            Vector3 toHead = head - handP; toHead.y = 0f;
            Vector3 side = Vector3.Cross(Vector3.up, toHead.normalized);
            if (Vector3.Dot(side, -_R) < 0f) side = -side;
            Vector3 far = handP - toHead.normalized * 1.25f + side * 0.9f + U * 0.25f;
            Vector3 near = handP - toHead.normalized * 1.1f + side * 0.8f + U * 0.22f;
            pos = Unblock(5, look, Vector3.Lerp(far, near, k5));
            fov = Mathf.Lerp(40f, 37f, k5);
        }
        pos = SafeCam(look, pos);
        // 揺れ
        float sh = Pulse(t - TBurst, 0.45f) * 0.06f + Pulse(t - TBite, 0.3f) * 0.025f;
        _shake = new Vector3(Mathf.PerlinNoise(Time.unscaledTime * 31f, 0.1f) - 0.5f, Mathf.PerlinNoise(0.3f, Time.unscaledTime * 29f) - 0.5f, 0f) * 2f * sh;
        _camGo.transform.position = pos;
        _camGo.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
        _camGo.transform.position += _camGo.transform.right * _shake.x + _camGo.transform.up * _shake.y;
        _cam.fieldOfView = fov;
        SetBars(Mathf.Clamp01(t / 0.4f));
        if (_impact != null)
        {
            float x = t - TBurst;
            if (x < 0f)
            {
                // 弾ける前の溜め: 鼓動から画面を少し暗くして、つぼみの光だけを目立たせる
                float d = Smooth(Mathf.Clamp01((t - (THeart - 0.25f)) / 0.6f)) * 0.38f;
                _impact.color = new Color(0.03f, 0.0f, 0.06f, d);
            }
            else
            {
                // 白い閃光は止め（スロー）の影響を受けない時計で短く: 0.04 秒 → 0.12 秒で引く。開いたつぼみを止めの間に見せる
                float xw = _wall - _wallAtBurst;
                float a = xw < 0.04f ? 0.6f : Mathf.Max(0f, 0.6f - (xw - 0.04f) / 0.12f * 0.6f);
                _impact.color = new Color(Mathf.Lerp(0.75f, 1f, a), Mathf.Lerp(0.55f, 0.95f, a), 1f, a);
            }
        }
    }

    // 当たり判定の無い小物（燭台・飾り）がカメラの前を塞がないように、候補から塞がれていない所を選ぶ
    readonly List<Renderer> _props = new List<Renderer>();
    bool _propsScanned;

    Vector3 PickUnblocked(Vector3 look, Vector3[] candidates)
    {
        if (!_propsScanned)
        {
            _propsScanned = true;
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled || r.transform.IsChildOf(transform)) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                string rn = r.transform.root.name;
                if (rn.StartsWith("SpellEater") || rn.StartsWith("DrainMaw") || rn.Contains("Fairy") || rn.Contains("DrainHole")) continue;
                Vector3 sz = r.bounds.size;
                if (Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)) > 3.5f) continue;   // 床・壁は SafeCam が見る
                if ((r.bounds.center - _P).sqrMagnitude > 12f * 12f) continue;
                _props.Add(r);
            }
        }
        Vector3 bestP = SafeCam(look, candidates[0]);
        int bestN = int.MaxValue;
        foreach (var c in candidates)
        {
            Vector3 p = SafeCam(look, c);
            int n = BlockCount(p, look);
            if (n == 0) return p;
            if (n < bestN) { bestN = n; bestP = p; }
        }
        return bestP;   // どれも塞がれていたら、塞ぐ物が一番少ない所
    }

    // 決まった構図のカット用: 小物に塞がれていたら、見る先へ寄せて塞ぐ物の手前に出る。寄せ具合はカットの最初に 1 度だけ決める（途中で跳ねない）
    readonly Dictionary<int, float> _pull = new Dictionary<int, float>();
    Vector3 Unblock(int shot, Vector3 look, Vector3 pos)
    {
        if (!_pull.TryGetValue(shot, out float k))
        {
            PickUnblocked(look, new[] { pos });   // 小物の一覧を作る
            k = 0f;
            foreach (float c in new[] { 0f, 0.3f, 0.5f, 0.65f })
            {
                k = c;
                if (BlockCount(SafeCam(look, Vector3.Lerp(pos, look, c)), look) == 0) break;
            }
            _pull[shot] = k;
        }
        return Vector3.Lerp(pos, look, k);
    }

    int BlockCount(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        float len = d.magnitude;
        var ray = new Ray(from, d / Mathf.Max(1e-4f, len));
        int n = 0;
        foreach (var r in _props)
        {
            if (r == null) continue;
            Bounds b = r.bounds; b.Expand(0.25f);
            if (b.Contains(from) || (b.IntersectRay(ray, out float dist) && dist < len - 0.8f)) n++;
        }
        return n;
    }

    bool _shot4Picked;
    Vector3 _shot4Pos;

    static float DistToSeg(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float k = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
        return Vector3.Distance(p, a + ab * k);
    }

    bool Blocked(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        float len = d.magnitude;
        var ray = new Ray(from, d / Mathf.Max(1e-4f, len));
        foreach (var r in _props)
        {
            if (r == null) continue;
            Bounds b = r.bounds; b.Expand(0.25f);
            if (b.IntersectRay(ray, out float dist) && dist < len - 0.8f) return true;
        }
        return false;
    }

    Vector3 SafeCam(Vector3 look, Vector3 want)
    {
        Vector3 d = want - look;
        float len = d.magnitude;
        if (len < 1e-3f) return want;
        foreach (var h in Physics.SphereCastAll(look, 0.18f, d / len, len, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            if (h.distance <= 0.0001f) continue;
            len = Mathf.Min(len, h.distance - 0.05f);
        }
        return look + d.normalized * Mathf.Max(0.6f, len);
    }

    void BuildBars()
    {
        _ui = new GameObject("SpellEaterAcquire_CinematicBars");   // 名前に CinematicBars: HUD を隠しても消されない（前は黒帯・白い閃光・暗くする幕まで消えていた）
        var canvas = _ui.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = _cam;
        canvas.planeDistance = 0.3f;
        canvas.sortingOrder = 460;
        var scaler = _ui.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        // 弾けた瞬間の 1〜2 コマの白（インパクトフレーム）
        var ig = new GameObject("Impact", typeof(RectTransform));
        var irt = (RectTransform)ig.transform;
        irt.SetParent(_ui.transform, false);
        irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one; irt.offsetMin = irt.offsetMax = Vector2.zero;
        _impact = ig.AddComponent<Image>();
        _impact.color = Color.clear;
        _impact.raycastTarget = false;
        _barTop = Bar(true);
        _barBottom = Bar(false);
    }

    RectTransform Bar(bool top)
    {
        var go = new GameObject(top ? "Top" : "Bottom", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(_ui.transform, false);
        rt.anchorMin = new Vector2(0f, top ? 1f : 0f);
        rt.anchorMax = new Vector2(1f, top ? 1f : 0f);
        rt.pivot = new Vector2(0.5f, top ? 1f : 0f);
        rt.sizeDelta = Vector2.zero;
        var img = go.AddComponent<Image>();
        img.color = Color.black;
        img.raycastTarget = false;
        return rt;
    }

    void SetBars(float k)
    {
        if (_barTop == null) return;
        float h = 120f * Mathf.Clamp01(k);
        _barTop.sizeDelta = new Vector2(0f, h);
        _barBottom.sizeDelta = new Vector2(0f, h);
    }

    // ─────────────────────────────── 片付け

    void Cleanup()
    {
        if (_graph.IsValid()) _graph.Destroy();
        _graphOk = false;
        if (_hiddenMain != null) _hiddenMain.enabled = true;
        _hiddenMain = null;
        if (_camGo != null) Destroy(_camGo);
        if (_ui != null) Destroy(_ui);
        if (_bud != null) Destroy(_bud.gameObject);
        if (_flash != null) Destroy(_flash.gameObject);
        if (_hudHidden) { GameplayUiHideToggle.SetHidden(false); _hudHidden = false; }
        foreach (var (smr, was) in _offscreen) if (smr != null) smr.updateWhenOffscreen = was;
        _offscreen.Clear();
        if (_vis != null) _vis.ExternalDrive = false;
        DrainFairy.SuppressPopups = false;
        PlayerInputModeState.SetCinematicBlock(false);
        IsPlaying = false;
    }

    void OnDisable()
    {
        if (IsPlaying) { Cleanup(); _acquire?.Invoke(); _acquire = null; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => IsPlaying = false;

    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    static float EOut(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x) * (1f - x); }
    /// <summary>0 で立ち上がって life 秒で消える山（x&lt;0 は 0）。</summary>
    /// <summary>
    /// つぼみの花びら: 触れると震えはじめ、鼓動で少し開き、弾ける直前にすぼまり、弾けた瞬間に一気に開いて閉じながら手へ飛ぶ。
    /// 手の甲に収まった後は、手を見つめたときに一度だけ開く。
    /// </summary>
    void TickBudPetals(float t)
    {
        if (_budDeform == null) return;
        float open = 0f, shiver = 0f;
        if (t < TBurst)
        {
            float touched = Smooth(Mathf.Clamp01((t - TTouch) / 0.25f));
            shiver = 0.22f * touched + 0.5f * Smooth(Mathf.Clamp01((t - THeart) / (TBurst - THeart)));
            open = 0.12f * Pulse(t - TTouch, 0.3f) + 0.32f * Pulse(t - THeart, 0.22f) + 0.16f * Pulse(t - THeart - 0.2f, 0.18f);
            float tense = Mathf.Clamp01((t - (TBurst - 0.18f)) / 0.18f);
            open = Mathf.Lerp(open, -0.18f, tense);   // 弾ける直前にぎゅっとすぼまる
            shiver = Mathf.Lerp(shiver, 1f, tense);
        }
        else
        {
            float x = t - TBurst;
            // 0.05 秒で 0.7 まで一気に開き、0.3 秒で閉じる（白い閃光と光の玉の中）
            open = x < 0.05f ? Mathf.Lerp(-0.18f, 0.7f, EOut(x / 0.05f)) : 0.7f * (1f - Smooth(Mathf.Clamp01((x - 0.05f) / 0.3f)));
            shiver = 0.5f * Mathf.Clamp01(1f - x / 0.6f);
            float look = Pulse(t - TLook - 0.35f, 0.7f);
            open += 0.65f * look;
            shiver += 0.25f * look;
        }
        _budDeform.Open = open;
        _budDeform.Shiver = shiver;
    }

    static float Pulse(float x, float life) => x < 0f || x > life ? 0f : Mathf.Sin(Mathf.PI * Mathf.Sqrt(x / life)) * (1f - x / life * 0.3f);
}
