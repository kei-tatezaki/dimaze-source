using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DungeonGen
{
    /// <summary>
    /// 渦の球に F で触れたときの取得演出（2026-10-17・B 案）。プレイヤーに付いて、カメラ・体の仕草・時間割を受け持つ。
    ///
    /// 2026-10-17 03:20 作り直し: 時間割は CoRitual の上のコメント。約 11 秒・4 カット。
    ///   触れる → 間 → ドクン → 一拍おいて驚く → 顔 → 球が手に飛びつき絡み付く → 腕が勝手に上がり、手から真上へ渦が大きくなる → 妖精を 1 匹ずつ吸う → 手に収まって取得
    /// 残りの妖精はそのまま漂う。プレイヤーが自分で吸うと HP が全回復する（<see cref="DrainFairy"/>）。
    ///
    /// 体の仕草は手付けのクリップが無いので、骨（Generic リグ: spine / chest / neck / head / upper_arm / forearm / hand）を
    /// アニメーションの後（LateUpdate・実行順 32000）に上書きして作る。
    /// </summary>
    [DefaultExecutionOrder(32000)]
    [DisallowMultipleComponent]
    public sealed partial class DrainOrbRitualDirector : MonoBehaviour
    {
        public static bool IsPlaying { get; private set; }

        /// <summary>最後に演出が終わった実時間（まだなら -1）。鍵持ちを映す演出との間を空けるのに使う。</summary>
        public static float LastEndUnscaledTime { get; private set; } = -1f;

        const float CamInSeconds = 0.9f;
        const float CamOutSeconds = 0.8f;
        const float ShotFov = 52f;
        const int FairiesToEat = 3;

        float _startle;
        float _raise;
        float _lookUp;

        Transform _spine, _chest, _neck, _head, _uaL, _faL, _hL, _uaR, _faR, _hR;
        Transform _torso, _thL, _snL, _ftL, _thR, _snR, _ftR;
        bool _feetPlanted; Vector3 _footL0, _footR0;
        bool _bonesResolved;

        GameObject _camGo;
        Camera _cam;
        Camera _hiddenMain;
        GameObject _ui;
        RectTransform _barTop, _barBottom;
        bool _blocked;

        public static DrainOrbRitualDirector For(Transform player)
        {
            if (player == null)
                return null;
            var d = player.GetComponent<DrainOrbRitualDirector>();
            if (d == null)
                d = player.gameObject.AddComponent<DrainOrbRitualDirector>();
            return d;
        }

        public void Play(DrainHoleOrbPickup orb)
        {
            if (IsPlaying || orb == null)
                return;
            StartCoroutine(CoRitual(orb));
        }

        void OnDisable() => Cleanup();

        // 実際の秒数で進める（1/30 で打ち切ると、エディタの重い時に演出が 2 倍遅くなり、間がずれる）
        static float Dt() => Mathf.Min(Time.unscaledDeltaTime, 0.1f);

        static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * x * (x * (x * 6f - 15f) + 10f);
        }

        // ------------------------------------------------------------------ 時間割（2026-10-17 03:20 作り直し）
        //
        // 本人「1 個 1 個の動作が人間が理解できるスピードじゃない」「渦はそのまま上に向かって大きくなるように」
        // 調べた原則: 1 度に見せるのは 1 つ／原因 → 一拍 → 反応／大事なポーズは止める／カメラは動きの最中に動かさない
        // （切り替えは動きと動きの間だけ）／主人公と球を結ぶ線の同じ側から撮る。
        //
        //  0.0〜1.2  手を伸ばして触れる（球も指先へ寄ってくる）。触れたら 0.3 秒止める      カメラ① 肩越し
        //  1.2〜1.8  何も起きない「間」                                                    ①
        //  1.8       ドクン（大）。0.15 秒遅れてビクッと手を引き、半歩さがる                ①に揺れ 1 回
        //  2.4〜3.4  驚いた顔を 1 秒。2.7 でもう一度ドクン（光が顔に当たる）                ② 顔（切り替え）
        //  3.4〜5.0  球が手に飛びつき（3.55）、腕にゆっくり絡み付く。振り払おうとする        ③ 真横のシルエット（切り替え）
        //  5.0〜7.0  腕が勝手に妖精の方へ少し上がり（5.1）、手から渦が妖精の方へ大きくなる（5.6〜6.4）  ④ 横からの広い画
        //  7.0〜9.8  妖精を 1 匹ずつ吸う（0.7 秒おき・1 匹で HP 1/4 回復）。残りは引かれかけて逃げる。HUD を戻して回復を見せる                                       ④ をゆっくり寄せる
        //  9.5〜10.8 渦が縮んで手に収まる → 0.5 秒止めて取得                                ④ → 操作カメラへ

        const float TReachEnd = 1.2f;
        const float TBeat1 = 1.8f;
        const float TCut2 = 2.4f;
        const float TBeat2 = 2.7f;
        const float TCut3 = 3.4f;
        const float TLunge = 3.55f;
        const float TLungeEnd = 3.85f;
        const float TWrapEnd = 5.0f;
        const float TCut4 = 5.0f;
        const float TArmUp = 5.1f;
        const float TGrow = 5.6f;
        const float TGrowEnd = 6.4f;
        const float TEat = 7.0f;
        const float TEatEvery = 0.7f;
        const float TShrink = 9.8f;
        const float TShrinkEnd = 10.5f;
        const float TEnd = 11.0f;
        const float HealPerFairy = 0.25f; // 1 匹で最大 HP の 1/4（25% から 3 匹で満タン）

        IEnumerator CoRitual(DrainHoleOrbPickup orb)
        {
            // v3（2026-10-18）: 主人公のクリップ・カメラ A→B・真球・中央の名前。DrainFairySettings.ritualV3 を OFF にすると v2 に戻る
            DrainFairySettings fset3 = DrainFairySettings.Load();
            if (fset3 != null && fset3.ritualV3)
            {
                yield return CoRitualV3(orb, fset3);
                yield break;
            }
            IsPlaying = true;
            _blocked = true;
            _kick = 0f;
            PlayerInputModeState.SetCinematicBlock(true);

            // 演出の間は世界の時間を止める（本人「重くしないために、プレイヤーと妖精以外の動きを止めれば？」）。
            // 主人公のアニメーション・妖精・渦・カメラは実時間で動かす
            FreezeWorld(true);
            Health.AnimateDisplayInRealTime = true;
            _skill = GetComponentInChildren<PlayerDrainHoleSkill>(true);
            bool puppet = false, puppetBegun = false, puppetEnded = false;
            ResolveBones();

            Vector3 orbStart = orb.transform.position;
            Vector3 flat = orbStart - transform.position;
            flat.y = 0f;
            Vector3 fwd = flat.sqrMagnitude > 1e-4f ? flat.normalized : transform.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            Quaternion faceOrb = Quaternion.LookRotation(fwd, Vector3.up);
            Quaternion bodyFrom = transform.rotation;
            CharacterController cc = GetComponent<CharacterController>();

            // v2（2026-10-17 夜）: ワンカット・剣を収める・音・名前。DrainFairySettings.ritualV2 を OFF にすると前の 4 カットの版
            DrainFairySettings fset = DrainFairySettings.Load();
            bool v2 = fset == null || fset.ritualV2;
            if (v2)
                PlayerLowHpHeartbeat.SuppressForCinematic = true;

            BeginCamera(out Vector3 camFrom, out Quaternion camRotFrom, out float fovFrom);
            if (!v2)
                orb.RitualBegin();

            // 主人公と球を結ぶ線の、広い方の側から全部のショットを撮る（線を越えない）
            Vector3 P0 = transform.position;
            Vector3 mid = P0 + Vector3.up * 1.3f;
            float dPlus = (SafeCam(mid, mid + right * 5.5f) - mid).magnitude;
            float dMinus = (SafeCam(mid, mid - right * 5.5f) - mid).magnitude;
            // 渦を出すのは左手。右側から撮ると体の陰に隠れるので、左側を優先する（狭すぎるときだけ右）
            float s = (dMinus >= 3.2f || dMinus >= dPlus) ? -1f : 1f;
            Vector3 side = right * s;

            // 渦が上へ大きくなれる高さ（天井で止める）
            float bigD = 1.9f;
            if (Physics.Raycast(P0 + Vector3.up * 1.8f, Vector3.up, out RaycastHit ceil, 6f, ~0, QueryTriggerInteraction.Ignore))
                bigD = Mathf.Clamp(ceil.distance + 1.8f - 2.0f - 0.3f, 0.9f, 1.9f);

            // 吸われる妖精（球に近い 3 匹）
            var eat = new System.Collections.Generic.List<DrainFairy>();
            var all = new System.Collections.Generic.List<DrainFairy>(DrainFairy.All);
            all.RemoveAll(f => f == null || f.IsFree || !f.IsHovering || (f.Anchor - orbStart).sqrMagnitude > 25f);
            all.Sort((x, y) => (x.transform.position - orbStart).sqrMagnitude.CompareTo((y.transform.position - orbStart).sqrMagnitude));
            // 吸われるのは赤（体力）の妖精。HP が 25% → 満タンに戻る
            for (int i = 0; i < all.Count && eat.Count < FairiesToEat; i++)
                if (all[i].FairyKind == DrainFairy.Kind.Health)
                    eat.Add(all[i]);
            int nextEat = 0;
            // 残り（青＝魔力）は吸われかけて、振り切って逃げる（本人「一部は逃げるみたいな感じ」）。あとで自分の V で吸う
            var flee = new System.Collections.Generic.List<DrainFairy>();
            for (int i = 0; i < all.Count; i++)
                if (!eat.Contains(all[i]))
                    flee.Add(all[i]);
            int nextFlee = 0;

            // 渦を向ける先: 妖精のいる方へ、少しだけ上（2026-10-17 04:09 本人「腕は真上じゃなくて、ちょっと上がる程度で。そうじゃないと妖精を吸えて見えない」）
            Vector3 fairyCenter = orbStart + Vector3.up * 0.8f;
            if (eat.Count > 0)
            {
                fairyCenter = Vector3.zero;
                foreach (DrainFairy f in eat) fairyCenter += f.transform.position;
                fairyCenter /= eat.Count;
            }
            Vector3 aimFlat = fairyCenter - (P0 + Vector3.up * 1.4f);
            aimFlat.y = 0f;
            aimFlat = aimFlat.sqrMagnitude > 0.04f ? aimFlat.normalized : fwd;
            float aimElev = Mathf.Clamp(Mathf.Atan2(fairyCenter.y - (P0.y + 1.4f),
                Mathf.Max(0.5f, Vector3.ProjectOnPlane(fairyCenter - P0, Vector3.up).magnitude)) * Mathf.Rad2Deg, 18f, 38f);
            Vector3 aimUp = (Quaternion.AngleAxis(-aimElev, Vector3.Cross(Vector3.up, aimFlat)) * aimFlat).normalized;
            // いつもの V のように、口が手から妖精の手前まで伸びる
            float reachFull = Mathf.Clamp(Vector3.Distance(P0 + Vector3.up * 1.4f, fairyCenter) * 0.8f, 1.6f, 4.0f);

            if (v2)
            {
                // 0) 球の前で剣を収める（剣を持った手で触れると、剣で刺しているように見えた）
                yield return CoPreludeV2(orbStart, faceOrb, bodyFrom, camFrom, camRotFrom, fovFrom, P0, fwd, side);
                if (_camGo != null)
                {
                    camFrom = _camGo.transform.position;
                    camRotFrom = _camGo.transform.rotation;
                    fovFrom = _cam.fieldOfView;
                }
                bodyFrom = transform.rotation;
                _v2CamInit = false;
                if (orb == null)
                {
                    Cleanup();
                    yield break;
                }
                orb.RitualBegin();
            }

            float d0 = orb.BaseDiameter;
            float t = 0f;
            bool beat1 = false, beat2 = false, wrapBegun = false, sCoil = false, sCharge = false, sRelease = false;
            Vector3 touchPoint = orbStart;
            bool touchFixed = false;
            Vector3 recoilFrom = Vector3.zero;

            while (t < TEnd)
            {
                if (orb == null)
                    break;
                float dt = Dt();
                t += dt;
                Vector3 P = transform.position;

                transform.rotation = Quaternion.Slerp(bodyFrom, faceOrb, Smooth(t / 0.35f));

                // ================= 体
                Vector3 shoulder = _uaL != null ? _uaL.position : P + Vector3.up * 1.4f;
                Vector3 hand = orb.PlayerHandPosition;

                // 1) 手を伸ばす（0.25〜0.95）→ 止める → 2) ビクッと引く（1.95）
                float reach = Smooth((t - 0.25f) / 0.7f);
                if (t >= TBeat1 + 0.15f)
                    reach *= 1f - Smooth((t - (TBeat1 + 0.15f)) / 0.12f);
                _startle = t < TBeat1 + 0.15f ? 0f
                         : t < TLunge ? Smooth((t - (TBeat1 + 0.15f)) / 0.1f)
                         : Mathf.Lerp(1f, 0.35f, Smooth((t - TLunge) / 0.6f));
                if (t >= TArmUp)
                    _startle = Mathf.Lerp(0.35f, 0f, Smooth((t - TArmUp) / 0.4f));

                if (!beat1 && t >= TBeat1)
                {
                    beat1 = true;
                    orb.RitualHeartbeat(1.25f);
                    _kick = 1.2f;
                }
                // 反応は一拍おいてから（原因 → 反応）
                if (beat1 && recoilFrom == Vector3.zero && t >= TBeat1 + 0.15f)
                {
                    recoilFrom = P;
                    var body = GetComponentInChildren<PlayerProceduralBodyMotion>(true);
                    if (body != null)
                        body.ApplyHitRecoil(fwd, 0.6f);
                }
                if (recoilFrom != Vector3.zero && t < TBeat1 + 0.45f && cc != null && cc.enabled)
                    cc.Move(-fwd * 1.5f * dt);

                if (!beat2 && t >= TBeat2)
                {
                    beat2 = true;
                    orb.RitualHeartbeat(0.9f);
                    _kick = Mathf.Max(_kick, 0.5f);
                }

                Vector3 toOrb = (touchFixed ? touchPoint : orbStart) - shoulder;
                Vector3 reachDir = toOrb.sqrMagnitude > 1e-4f ? toOrb.normalized : fwd;

                if (t < TLunge)
                {
                    _armDir = reachDir;
                    _raise = reach * 0.9f;
                }
                else if (t < TArmUp)
                {
                    // 絡み付かれて振り払おうとする（腕が横へぶれる）
                    float shake = Mathf.Sin((t - TLunge) * 13f) * Mathf.Clamp01((t - TLungeEnd) / 0.2f) * (1f - Smooth((t - 4.6f) / 0.4f));
                    Vector3 down = (fwd * 0.6f - Vector3.up * 0.5f + side * 0.15f).normalized;
                    _armDir = (down + right * 0.45f * shake).normalized;
                    _raise = Mathf.Lerp(0.2f, 0.65f, Smooth((t - TLunge) / 0.25f));
                }
                else
                {
                    // 腕が勝手に、妖精の方へ少しだけ持ち上がる（自分の意思ではない）
                    _armDir = aimUp;
                    _raise = t < TShrinkEnd ? Mathf.Lerp(0.65f, 1f, Smooth((t - TArmUp) / 0.45f))
                                            : Mathf.Lerp(1f, 0.55f, Smooth((t - TShrinkEnd) / 0.4f));
                }
                _lookUp = Smooth((t - (TArmUp + 0.25f)) / 0.5f) * 0.25f * (1f - Smooth((t - TShrink) / 0.8f) * 0.5f);
                if (v2 && t >= TShrinkEnd)
                {
                    // 渦が収まったら、掌を胸の前へ引き寄せて見つめる
                    _palm = Smooth((t - TShrinkEnd) / 0.5f);
                    _raise *= 1f - _palm;
                    _lookUp *= 1f - _palm;
                }

                // ================= 渦
                Vector3 pos;
                float diameter;
                float mouthW = 0f;
                Vector3 mouthDir = Vector3.up;
                if (t < TReachEnd)
                {
                    // 指先へ寄ってくる（球は生き物）
                    Vector3 tip = hand + reachDir * (d0 * 0.45f);
                    float e = Smooth((t - 0.2f) / 0.8f);
                    pos = Vector3.Lerp(orbStart, Vector3.Lerp(orbStart, tip, 0.85f), e);
                    diameter = d0;
                    if (t >= 0.95f && !touchFixed)
                    {
                        touchFixed = true;
                        touchPoint = pos;
                    }
                }
                else if (t < TLunge)
                {
                    pos = touchFixed ? touchPoint : orbStart;
                    diameter = d0;
                }
                else if (t < TLungeEnd)
                {
                    float e = Smooth((t - TLunge) / (TLungeEnd - TLunge));
                    pos = Vector3.Lerp(touchFixed ? touchPoint : orbStart, hand, e);
                    diameter = Mathf.Lerp(d0, d0 * 0.4f, e);
                }
                else if (t < TGrow)
                {
                    pos = hand;
                    diameter = d0 * 0.4f;
                }
                else
                {
                    float g = Smooth((t - TGrow) / (TGrowEnd - TGrow));
                    float sh = Smooth((t - TShrink) / (TShrinkEnd - TShrink));

                    // 吸い出す渦は、プレイヤーがいつも使う渦そのもの（同じメッシュ・材質・口・光）。
                    // 本人「吸い込みの渦で使ってるやつ、プレイヤーが使ってるやつじゃなくない？」
                    if (!puppetBegun)
                    {
                        puppetBegun = true;
                        puppet = _skill != null && _skill.BeginPuppetVortex();
                        if (puppet)
                            orb.RitualSetHidden(true);
                    }
                    if (puppet)
                    {
                        if (t < TShrinkEnd)
                        {
                            float size = Mathf.Lerp(Mathf.Lerp(0.12f, 1f, g), 0.06f, sh);
                            float vortexReach = Mathf.Lerp(Mathf.Lerp(0.3f, reachFull, g), 0.15f, sh);
                            _skill.SetPuppetVortex(hand, aimUp, size, Mathf.Min(g, 1f - sh), 1f, vortexReach);
                        }
                        else if (!puppetEnded)
                        {
                            puppetEnded = true;
                            _skill.EndPuppetVortex();
                            orb.RitualSetHidden(false);
                        }
                        orb.RitualPose(hand, d0 * 0.3f, Vector3.up, 0f);
                        goto PoseDone;
                    }

                    float D = Mathf.Lerp(Mathf.Lerp(d0 * 0.4f, bigD, g), d0 * 0.3f, sh);
                    diameter = D;
                    // 手に付いたまま、妖精の方（少し上）へ向かって大きくなる（根元は手）
                    pos = hand + aimUp * (0.12f + D * 0.42f);
                    mouthW = Mathf.Min(g, 1f - sh);
                    // 口は妖精の方。真横から見ると線になるので、カメラ側へ少しだけ傾ける
                    Vector3 toCam = _camGo != null ? _camGo.transform.position - pos : -side;
                    toCam.y = 0f;
                    mouthDir = (aimUp + (toCam.sqrMagnitude > 1e-4f ? toCam.normalized : -side) * 0.4f).normalized;
                }
                orb.RitualPose(pos, diameter, mouthDir, mouthW);
                PoseDone:

                if (!wrapBegun && t >= TLungeEnd)
                {
                    wrapBegun = true;
                    orb.RitualBeginWrap();
                }
                if (wrapBegun)
                    orb.RitualSetWrap(Mathf.Clamp01((t - TLungeEnd) / (TWrapEnd - TLungeEnd)));

                // ================= 音（v2）: 3〜7 秒の無音を埋める。絡み付く筋 → いつもの V の溜め → 発動
                if (v2)
                {
                    if (!sCoil && t >= TLungeEnd)
                    {
                        sCoil = true;
                        if (fset != null && fset.ritualCoilClip != null)
                            GameSfx.PlayAtPoint(fset.ritualCoilClip, hand, fset.ritualCoilVolume);
                    }
                    if (!sCharge && t >= TArmUp)
                    {
                        sCharge = true;
                        if (_skill != null) _skill.PuppetPlayCharge();
                    }
                    if (!sRelease && t >= TGrow)
                    {
                        sRelease = true;
                        if (_skill != null) _skill.PuppetPlayRelease();
                    }
                }

                // ================= 妖精を 1 匹ずつ
                while (nextEat < eat.Count && t >= TEat + nextEat * TEatEvery)
                {
                    DrainFairy f = eat[nextEat];
                    nextEat++;
                    if (f == null)
                        continue;
                    DrainHoleOrbPickup o = orb;
                    PlayerDrainHoleSkill sk = _skill;
                    f.BeginSuckInto(
                        () => puppet && sk != null ? sk.PuppetVortexMouth : (o != null ? o.transform.position : f.transform.position), 0.8f,
                        () =>
                        {
                            if (puppet && sk != null) sk.PuppetVortexGulp();
                            if (o != null) o.RitualPulse();
                        }, HealPerFairy);
                }
                while (nextFlee < flee.Count && t >= TEat + 0.35f + nextFlee * TEatEvery)
                {
                    DrainFairy f = flee[nextFlee];
                    nextFlee++;
                    if (f == null)
                        continue;
                    PlayerDrainHoleSkill sk = _skill;
                    DrainHoleOrbPickup o = orb;
                    f.BeginTugAndFlee(() => puppet && sk != null ? sk.PuppetVortexMouth : (o != null ? o.transform.position : f.transform.position), 0.6f);
                }

                // 吸い始める前に HUD を戻して、HP が戻っていくのを見せる（黒帯は残す）
                if (_hidHud && t >= TEat - 0.5f)
                {
                    GameplayUiHideToggle.SetHidden(false);
                    _hidHud = false;
                }

                // ================= カメラ（切り替えは動きと動きの間だけ。切り替えた後は固定かゆっくり）
                _kick = Mathf.MoveTowards(_kick, 0f, dt * 3.5f);
                Vector3 camPos;
                Quaternion camRot;
                float fov;
                if (v2)
                    CamV2(t, P, P0, fwd, side, aimFlat, fairyCenter, orbStart, hand, out camPos, out camRot, out fov);
                else if (t < TCut2)
                {
                    // ① 肩越し: 手と球が両方入る
                    Vector3 lookA = Vector3.Lerp(P + Vector3.up * 1.35f, orbStart, 0.6f);
                    Vector3 posA = SafeCam(lookA, P0 - fwd * 1.6f + side * 0.75f + Vector3.up * 1.75f);
                    Quaternion rotA = Quaternion.LookRotation(lookA - posA, Vector3.up);
                    float a = Smooth(t / 0.6f);
                    camPos = OrbitLerp(camFrom, posA, P0, a);
                    camRot = Quaternion.Slerp(camRotFrom, rotA, a);
                    fov = Mathf.Lerp(fovFrom, 44f, a);
                }
                else if (t < TCut3)
                {
                    // ② 顔: 斜め前（同じ側）から胸より上
                    Vector3 face = P + Vector3.up * 1.5f;
                    Vector3 posB = SafeCam(face, P + fwd * 1.5f + side * 1.25f + Vector3.up * 1.5f);
                    // ほんの少しだけ寄る（止まった画にしない）
                    posB = Vector3.Lerp(posB, face, 0.08f * Smooth((t - TCut2) / 1.0f));
                    camPos = posB;
                    camRot = Quaternion.LookRotation(face - posB, Vector3.up);
                    fov = 38f;
                }
                else if (t < TCut4)
                {
                    // ③ 真横のシルエット: 腕と球が横から読める
                    Vector3 lookC = P + Vector3.up * 1.2f + fwd * 0.35f;
                    Vector3 posC = SafeCam(lookC, P + side * 2.4f + fwd * 0.45f + Vector3.up * 1.3f);
                    camPos = posC;
                    camRot = Quaternion.LookRotation(lookC - posC, Vector3.up);
                    fov = 42f;
                }
                else
                {
                    // ④ 低い広い画: 主人公の全身と、頭上の渦と、妖精が全部入る
                    // 主人公と妖精の間を見る（吸われていくのが一画面に入る）
                    Vector3 lookD = Vector3.Lerp(P + Vector3.up * 1.4f, fairyCenter, 0.45f);
                    Vector3 posD = SafeCam(lookD, lookD + side * 5.2f - aimFlat * 0.6f - Vector3.up * 0.5f);
                    float push = Smooth((t - TEat) / (TShrink - TEat)) * 0.14f;
                    posD = Vector3.Lerp(posD, lookD, push);
                    camPos = posD;
                    camRot = Quaternion.LookRotation(lookD - posD, Vector3.up);
                    fov = 56f;
                }

                if (_kick > 0.001f)
                {
                    float k = Mathf.Min(1f, _kick * _kick);
                    camRot = camRot * Quaternion.Euler(
                        (Mathf.PerlinNoise(t * 20f, 1.3f) - 0.5f) * 4f * k,
                        (Mathf.PerlinNoise(2.7f, t * 20f) - 0.5f) * 4f * k,
                        (Mathf.PerlinNoise(t * 15f, 5.1f) - 0.5f) * 2f * k);
                }
                SetCamera(camPos, camRot, fov, v2 ? 1f : Mathf.Clamp01(t / 0.5f));

                yield return null;
            }

            for (; nextEat < eat.Count; nextEat++)
            {
                DrainFairy f = eat[nextEat];
                if (f != null)
                    f.BeginSuckInto(() => f.transform.position, 0.1f, null, HealPerFairy);
            }

            // ---- 手に収まって、取得（いつもの衝撃・枠へ飛ぶアイコン）
            // 取得のヒットストップは時間を使うので、先に世界の時間を戻す
            if (_skill != null)
                _skill.EndPuppetVortex();
            if (orb != null)
                orb.RitualSetHidden(false);
            FreezeWorld(false);
            if (orb != null)
                orb.RitualGrant();

            // v2: 何を手に入れたかを名前で見せる（アイテム取得の定番: 止める・寄りで見せる・名前を出す）
            float afterDur = v2 && fset != null ? Mathf.Max(0.6f, fset.ritualNameHoldSeconds) : 0.6f;
            if (v2)
                BossNamePlate.Show("新しい力", SpellEaterVisual.AnyActive ? "スペルイーター" : "ドレインホール", GameStrings.Latin("NEW ABILITY", "NOVO PODER"), SpellEaterVisual.AnyActive ? "SPELL EATER" : "DRAIN HOLE", afterDur + 1.4f);

            if (_hidHud)
            {
                GameplayUiHideToggle.SetHidden(false);
                _hidHud = false;
            }

            // 取得の一撃: 画角を一瞬だけ広げて戻す
            float baseFov = _cam != null ? _cam.fieldOfView : 54f;
            float after = 0f;
            float raise0 = _raise;
            while (after < afterDur)
            {
                after += Dt();
                _raise = v2 ? 0f : Mathf.Lerp(raise0, 0f, Smooth(after / 0.6f));
                if (v2)
                {
                    // 掌を見つめたまま止める（名前が出ている間）。カメラはワンカットのまま、ごくゆっくり寄る
                    _palm = 1f;
                    Vector3 Pn = transform.position;
                    CamV2(TEnd + after, Pn, P0, fwd, side, aimFlat, fairyCenter, orbStart, orb != null ? orb.PlayerHandPosition : Pn,
                        out Vector3 hp, out Quaternion hr, out float hf);
                    Vector3 lookH = Pn + Vector3.up * 1.3f + fwd * 0.25f;
                    hp = Vector3.Lerp(hp, lookH, 0.08f * Smooth(after / afterDur));
                    SetCamera(hp, Quaternion.LookRotation(lookH - hp, Vector3.up), hf, 1f);
                }
                if (_cam != null)
                    _cam.fieldOfView = baseFov + 6f * Mathf.Sin(Mathf.Clamp01(after / 0.4f) * Mathf.PI) * (1f - after / 0.6f);
                yield return null;
            }

            // ---- カメラを戻す（v2: 戻り始めに剣を抜き直す）
            if (v2)
                DrawWeaponBackV2();
            Vector3 fromPos = _camGo != null ? _camGo.transform.position : Vector3.zero;
            Quaternion fromRot = _camGo != null ? _camGo.transform.rotation : Quaternion.identity;
            float fromFov = _cam != null ? _cam.fieldOfView : 60f;
            float r = 0f;
            float look0 = _lookUp;
            while (r < CamOutSeconds)
            {
                r += Dt();
                float e = Smooth(r / CamOutSeconds);
                _raise = 0f;
                _palm = v2 ? 1f - e : 0f;
                _lookUp = look0 * (1f - e);
                if (_hiddenMain != null)
                {
                    SetCamera(OrbitLerp(fromPos, _hiddenMain.transform.position, transform.position, e),
                        Quaternion.Slerp(fromRot, _hiddenMain.transform.rotation, e),
                        Mathf.Lerp(fromFov, _hiddenMain.fieldOfView, e), 1f - e);
                }
                yield return null;
            }

            _raise = 0f;
            _lookUp = 0f;
            _startle = 0f;
            Cleanup();
        }

        Vector3 _armDir = Vector3.up;
        float _kick;

        static readonly RaycastHit[] s_hits = new RaycastHit[24];

        /// <summary>
        /// 見る点から置きたい位置へ球を飛ばして、壁の手前で止める。
        /// <b>主人公の体は無視する</b>（無視しないと、肩越しに置いたカメラが体に当たって前へ押し出される）。
        /// </summary>
        Vector3 SafeCam(Vector3 look, Vector3 desired)
        {
            Vector3 d = desired - look;
            float dist = d.magnitude;
            if (dist < 0.01f)
                return desired;
            Vector3 dir = d / dist;
            int n = Physics.SphereCastNonAlloc(look, 0.25f, dir, s_hits, dist, ~0, QueryTriggerInteraction.Ignore);
            float nearest = dist;
            for (int i = 0; i < n; i++)
            {
                Collider c = s_hits[i].collider;
                if (c == null || c.transform.IsChildOf(transform) || c.attachedRigidbody != null)
                    continue;
                if (s_hits[i].distance <= 0f)
                    continue; // 始点が中にある物（床など）は数えない
                nearest = Mathf.Min(nearest, s_hits[i].distance);
            }
            if (nearest < dist)
                return look + dir * Mathf.Max(0.6f, nearest - 0.25f);
            return desired;
        }

        /// <summary>
        /// 主人公のまわりを回りながら a から b へ動く（まっすぐ結ぶと、後ろから前へ回るときに体を突き抜ける）。
        /// </summary>
        static Vector3 OrbitLerp(Vector3 a, Vector3 b, Vector3 pivot, float t)
        {
            Vector3 fa = a - pivot; fa.y = 0f;
            Vector3 fb = b - pivot; fb.y = 0f;
            float ra = Mathf.Max(0.5f, fa.magnitude), rb = Mathf.Max(0.5f, fb.magnitude);
            float angA = Mathf.Atan2(fa.z, fa.x), angB = Mathf.Atan2(fb.z, fb.x);
            float dAng = Mathf.DeltaAngle(angA * Mathf.Rad2Deg, angB * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            float ang = angA + dAng * t;
            // 回る途中は少し外へふくらませる
            float rad = Mathf.Lerp(ra, rb, t) + Mathf.Sin(t * Mathf.PI) * 0.8f;
            float y = Mathf.Lerp(a.y, b.y, t);
            return pivot + new Vector3(Mathf.Cos(ang) * rad, y - pivot.y, Mathf.Sin(ang) * rad);
        }

        static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t)
        {
            float u = 1f - t;
            return u * u * a + 2f * u * t * b + t * t * c;
        }

        Vector3 ResolveShotPosition(Vector3 look, Vector3 fwd, Vector3 right)
        {
            // 主人公の斜め前・低い位置から見上げる。壁があれば手前へ寄せる。左右どちらか広い方を使う
            Vector3 best = look;
            float bestDist = -1f;
            foreach (float side in new[] { 1f, -1f })
            {
                Vector3 desired = transform.position + fwd * 3.3f + right * (2.6f * side) + Vector3.up * 1.2f;
                Vector3 d = desired - look;
                float dist = d.magnitude;
                if (Physics.SphereCast(look, 0.3f, d.normalized, out RaycastHit hit, dist, ~0, QueryTriggerInteraction.Ignore))
                    dist = Mathf.Max(0f, hit.distance - 0.3f);
                if (dist > bestDist)
                {
                    bestDist = dist;
                    best = look + d.normalized * dist;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ カメラ

        void BeginCamera(out Vector3 pos, out Quaternion rot, out float fov)
        {
            Camera main = Camera.main;
            pos = main != null ? main.transform.position : transform.position + Vector3.up * 2f - transform.forward * 4f;
            rot = main != null ? main.transform.rotation : transform.rotation;
            fov = main != null ? main.fieldOfView : 60f;
            if (main == null)
                return;

            _camGo = new GameObject("DrainOrbRitualCamera");
            _cam = _camGo.AddComponent<Camera>();
            _cam.depth = main.depth + 50f;
            _cam.nearClipPlane = 0.2f;
            _cam.farClipPlane = Mathf.Max(300f, main.farClipPlane);
            _cam.cullingMask = main.cullingMask;
            _cam.clearFlags = main.clearFlags;
            _cam.backgroundColor = main.backgroundColor;
            _cam.fieldOfView = main.fieldOfView;
            _camGo.transform.SetPositionAndRotation(pos, rot);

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

            // 画面に描くカメラは 1 台（KeyRevealShot と同じ理由）
            main.enabled = false;
            _hiddenMain = main;
            _camGo.tag = "MainCamera"; // 渦の口の向き・頭上アイコンなど Camera.main を見る処理は、この間こちらを見る

            BuildBars();

            // 画面の HUD は演出の間しまう（もともと隠していたなら触らない）
            if (!GameplayUiHideToggle.IsHidden)
            {
                GameplayUiHideToggle.SetHidden(true);
                _hidHud = true;
            }
        }

        bool _hidHud;

        void SetCamera(Vector3 pos, Quaternion rot, float fov, float bars)
        {
            if (_camGo == null)
                return;
            _camGo.transform.SetPositionAndRotation(pos, rot);
            _cam.fieldOfView = fov;
            if (_barTop != null)
            {
                float h = 90f * Mathf.Clamp01(bars);
                _barTop.sizeDelta = new Vector2(0f, h);
                _barBottom.sizeDelta = new Vector2(0f, h);
            }
        }

        void HoldCamera(Vector3 look)
        {
            if (_camGo == null)
                return;
            Vector3 p = _camGo.transform.position;
            _camGo.transform.rotation = Quaternion.Slerp(_camGo.transform.rotation,
                Quaternion.LookRotation(look - p, Vector3.up), 1f - Mathf.Exp(-Dt() * 4f));
        }

        void BuildBars()
        {
            _ui = new GameObject("DrainOrbRitual_TransitionBars"); // 名前に Transition: HUD を隠す仕組み（GameplayUiHideToggle）に消されないように
            var canvas = _ui.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // 黒帯は HUD の<b>下</b>に敷く。妖精を吸う所で HUD を戻したとき、上の黒帯で HP ゲージが隠れないように
            GameObject mainCanvas = MainCanvasUtility.Find(includeInactive: true);
            Canvas mc = mainCanvas != null ? mainCanvas.GetComponent<Canvas>() : null;
            canvas.sortingOrder = mc != null ? mc.sortingOrder - 1 : 455;
            var scaler = _ui.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _barTop = Bar(true);
            _barBottom = Bar(false);
        }

        RectTransform Bar(bool top)
        {
            var go = new GameObject(top ? "BarTop" : "BarBottom", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(_ui.transform, false);
            rt.anchorMin = new Vector2(0f, top ? 1f : 0f);
            rt.anchorMax = new Vector2(1f, top ? 1f : 0f);
            rt.pivot = new Vector2(0.5f, top ? 1f : 0f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            var img = go.AddComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;
            return rt;
        }

        // ------------------------------------------------------------------ 世界を止める

        PlayerDrainHoleSkill _skill;
        bool _frozen;
        float _savedTimeScale = 1f;
        readonly System.Collections.Generic.List<Animator> _unscaledAnimators = new System.Collections.Generic.List<Animator>();
        readonly System.Collections.Generic.List<AnimatorUpdateMode> _animatorModes = new System.Collections.Generic.List<AnimatorUpdateMode>();
        readonly System.Collections.Generic.List<ParticleSystem> _unscaledParticles = new System.Collections.Generic.List<ParticleSystem>();

        /// <summary>
        /// 世界の時間（timeScale）を 0 にして、敵・物理・松明などを止める。
        /// 主人公のアニメーションと粒子だけ実時間に切り替える（妖精・渦・この演出は元から実時間）。
        /// </summary>
        void FreezeWorld(bool freeze)
        {
            if (freeze)
            {
                if (_frozen)
                    return;
                _frozen = true;
                _savedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
                Time.timeScale = 0f;
                _unscaledAnimators.Clear();
                _animatorModes.Clear();
                foreach (Animator a in GetComponentsInChildren<Animator>(true))
                {
                    _unscaledAnimators.Add(a);
                    _animatorModes.Add(a.updateMode);
                    a.updateMode = AnimatorUpdateMode.UnscaledTime;
                }
                _unscaledParticles.Clear();
                foreach (ParticleSystem ps in GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    if (!main.useUnscaledTime)
                    {
                        main.useUnscaledTime = true;
                        _unscaledParticles.Add(ps);
                    }
                }
            }
            else
            {
                if (!_frozen)
                    return;
                _frozen = false;
                if (Time.timeScale == 0f)
                    Time.timeScale = _savedTimeScale;
                for (int i = 0; i < _unscaledAnimators.Count; i++)
                    if (_unscaledAnimators[i] != null)
                        _unscaledAnimators[i].updateMode = _animatorModes[i];
                foreach (ParticleSystem ps in _unscaledParticles)
                {
                    if (ps == null) continue;
                    var main = ps.main;
                    main.useUnscaledTime = false;
                }
                _unscaledAnimators.Clear();
                _animatorModes.Clear();
                _unscaledParticles.Clear();
            }
        }

        void Cleanup()
        {
            if (IsPlaying)
                LastEndUnscaledTime = Time.unscaledTime;
            PlayerLowHpHeartbeat.SuppressForCinematic = false;
            if (_weaponRoot != null && _weaponWasActive && !_weaponRoot.activeSelf)
                _weaponRoot.SetActive(true);
            _weaponRoot = null;
            FreezeWorld(false);
            Health.AnimateDisplayInRealTime = false;
            if (_skill != null)
                _skill.EndPuppetVortex();
            if (_hidHud)
                GameplayUiHideToggle.SetHidden(false);
            _hidHud = false;
            if (_hiddenMain != null)
                _hiddenMain.enabled = true;
            _hiddenMain = null;
            if (_camGo != null) Destroy(_camGo);
            if (_ui != null) Destroy(_ui);
            _camGo = null;
            _cam = null;
            _ui = null;
            // 鍵を映す演出が続けて止めているなら、そちらに任せる
            if (_blocked && !KeyRevealShot.IsPlaying)
                PlayerInputModeState.SetCinematicBlock(false);
            _blocked = false;
            _startle = _raise = _lookUp = _palm = 0f;
            IsPlaying = false;
        }

        // ------------------------------------------------------------------ 体の仕草

        void ResolveBones()
        {
            if (_bonesResolved)
                return;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case "spine": _spine = t; break;
                    case "chest": _chest = t; break;
                    case "neck": _neck = t; break;
                    case "head": _head = t; break;
                    case "upper_arm.L": _uaL = t; break;
                    case "forearm.L": _faL = t; break;
                    case "hand.L": _hL = t; break;
                    case "upper_arm.R": _uaR = t; break;
                    case "forearm.R": _faR = t; break;
                    case "hand.R": _hR = t; break;
                    case "torsoControl": _torso = t; break;
                    case "thigh.L": _thL = t; break;
                    case "shin.L": _snL = t; break;
                    case "foot.L": _ftL = t; break;
                    case "thigh.R": _thR = t; break;
                    case "shin.R": _snR = t; break;
                    case "foot.R": _ftR = t; break;
                }
            }
            _bonesResolved = _spine != null || _uaL != null;
        }

        void LateUpdate()
        {
            if (!_bonesResolved || (_startle <= 0.001f && _raise <= 0.001f && _lookUp <= 0.001f && _palm <= 0.001f && _aimW <= 0.001f && _brace <= 0.001f))
                return;

            Vector3 up = Vector3.up;
            Vector3 f = transform.forward;
            Vector3 r = transform.right;

            if (_startle > 0.001f)
            {
                // 驚き: 上体が反り、両手が胸の前へ上がる
                Rot(_spine, Quaternion.AngleAxis(-9f * _startle, r));
                Rot(_head, Quaternion.AngleAxis(-10f * _startle, r));
                float w = _startle * 0.85f;
                // 右手は剣を持っているので控えめに（大きく上げると剣を振りかざしたように見える）
                float wr = _startle * 0.12f;
                AimBone(_uaR, _faR, (f * 0.5f - up * 0.45f + r * 0.5f).normalized, wr);
                AimBone(_faR, _hR, (f * 0.75f + up * 0.65f).normalized, wr);
                float wl = w * (1f - _raise);
                AimBone(_uaL, _faL, (f * 0.5f - up * 0.45f - r * 0.5f).normalized, wl);
                AimBone(_faL, _hL, (f * 0.75f + up * 0.65f).normalized, wl);
            }

            if (_lookUp > 0.001f)
            {
                Rot(_chest, Quaternion.AngleAxis(-5f * _lookUp, r));
                Rot(_neck, Quaternion.AngleAxis(-14f * _lookUp, r));
                Rot(_head, Quaternion.AngleAxis(-20f * _lookUp, r));
            }

            if (_palm > 0.001f)
            {
                // 掌を胸の前へ引き寄せて見つめる（v2 の取得）。上腕は下へ、前腕は体の前を横切って上へ
                AimBone(_uaL, _faL, (f * 0.45f - up * 0.6f - r * 0.3f).normalized, _palm);
                AimBone(_faL, _hL, (f * 0.55f + up * 0.55f + r * 0.6f).normalized, _palm);
                Rot(_neck, Quaternion.AngleAxis(10f * _palm, r));
                Rot(_head, Quaternion.AngleAxis(14f * _palm, r));
            }

            if (_raise > 0.001f)
            {
                // 左手を真上へ掲げる（渦を出す手）
                Vector3 dir = _armDir.sqrMagnitude > 1e-4f ? _armDir : up;
                AimBone(_uaL, _faL, dir, _raise);
                AimBone(_faL, _hL, dir, _raise);
            }

            if (_brace <= 0.001f) _feetPlanted = false;
            if (_brace > 0.001f && _torso != null)
            {
                // v3 吸う間: 体ごと必死に抵抗する（2026-10-18 本人「体でも必死に抵抗してる感を」）。
                // 腰を落として妖精と反対へ体重をかけ、吸い込むたびに前へつんのめる。上体は不規則にねじってもがき、顔を背ける。足は床に踏みしめたまま
                float tt = Time.unscaledTime, b = _brace, k = _aimKick;
                Vector3 toward = _aimTarget - _torso.position; toward.y = 0f;
                toward = toward.sqrMagnitude > 1e-4f ? toward.normalized : f;
                if (!_feetPlanted && _ftL != null && _ftR != null)
                {
                    // 踏ん張る足: 肩幅より広く開き、妖精から遠い方の足を後ろへ引く（内股にしない）
                    Vector3 mid = (_ftL.position + _ftR.position) * 0.5f;
                    Vector3 sideW = Vector3.Cross(up, toward).normalized; // toward の左
                    Vector3 l = mid + sideW * 0.17f, rr = mid - sideW * 0.17f;
                    if (Vector3.Dot(_ftL.position - mid, sideW) < 0f) { Vector3 tmp = l; l = rr; rr = tmp; }
                    l.y = _ftL.position.y; rr.y = _ftR.position.y;
                    // 左足（渦の腕の側）を前、右足を後ろへ
                    _footL0 = l + toward * 0.10f; _footR0 = rr - toward * 0.14f;
                    _feetPlanted = true;
                }
                float n1 = Mathf.PerlinNoise(tt * 1.7f, 3.1f) - 0.5f, n2 = Mathf.PerlinNoise(5.3f, tt * 2.3f) - 0.5f, n3 = Mathf.PerlinNoise(tt * 6f, 8.8f) - 0.5f;
                float back = 0.11f * b * (0.85f + 0.3f * n1) - 0.14f * k * b;   // 引く ↔ つんのめる
                float down = (0.07f + 0.02f * Mathf.Sin(tt * 3.1f)) * b + 0.03f * k * b;
                _torso.position += -toward * back - up * down + r * (0.025f * n2 * b);
                Vector3 side = Vector3.Cross(up, toward);
                Rot(_torso, Quaternion.AngleAxis(-6f * b + 10f * k * b, side));      // 腰ごと後ろへ反る ↔ 前へ持っていかれる
                Rot(_spine, Quaternion.AngleAxis(16f * n1 * b, up));                 // ねじってもがく
                Rot(_chest, Quaternion.AngleAxis(-6f * b + 8f * k * b, side) * Quaternion.AngleAxis(10f * n2 * b, toward));
                if (_neck != null) Rot(_neck, Quaternion.AngleAxis(9f * b, side));    // 顎を引いて踏ん張る
                if (_head != null)
                {
                    float away = Vector3.SignedAngle(f, toward, up) > 0f ? -1f : 1f;
                    Rot(_head, Quaternion.AngleAxis(18f * away * b + 6f * n3 * b, up) * Quaternion.AngleAxis(8f * b, side));
                }
                // 足は踏みしめた場所に残す（膝は前へ）
                if (_feetPlanted)
                {
                    Quaternion fl = _ftL.rotation, fr = _ftR.rotation;
                    // 膝はつま先の向き（前）より少し外へ（ガニ股気味に踏ん張る）
                    if (_thL != null && _snL != null) SolveTwoBoneIK(_thL, _snL, _ftL, Vector3.Lerp(_ftL.position, _footL0, b), _snL.position + f * 0.4f - r * 0.3f + up * 0.1f);
                    if (_thR != null && _snR != null) SolveTwoBoneIK(_thR, _snR, _ftR, Vector3.Lerp(_ftR.position, _footR0, b), _snR.position + f * 0.4f + r * 0.3f + up * 0.1f);
                    _ftL.rotation = fl; _ftR.rotation = fr;
                }
            }

            if (_aimW > 0.001f && _uaL != null && _hL != null)
            {
                // v3 吸う間: 左腕を狙った妖精へ振り向ける（胸も少しそちらへ回す）。吸い込むたびに腕と胸がぐっと引っぱられる
                Vector3 want = (_aimTarget - _uaL.position).normalized;
                if (_chest != null)
                {
                    Vector3 cur = Vector3.ProjectOnPlane(_hL.position - _chest.position, up), tgt = Vector3.ProjectOnPlane(want, up);
                    float yaw = Mathf.Clamp(Vector3.SignedAngle(cur, tgt, up), -30f, 30f);
                    Rot(_chest, Quaternion.AngleAxis(yaw * 0.35f * _aimW, up));
                }
                Rot(_spine, Quaternion.AngleAxis(6f * _aimKick * _aimW, Vector3.Cross(up, want).normalized));
                AimBone(_faL, _hL, (_aimTarget - _faL.position).normalized, _aimW * 0.6f); // 肘を伸ばす
                AimBone(_uaL, _hL, (_aimTarget - _uaL.position).normalized, _aimW);
                // 引かれる: 狙いより少し先まで持っていかれる
                if (_aimKick > 0.001f) AimBone(_uaL, _hL, (_aimTarget - _uaL.position).normalized + Vector3.down * 0.08f * _aimKick, _aimKick * _aimW * 0.5f);
            }

            if (_brace > 0.001f && _uaR != null && _faR != null && _hR != null && _faL != null && _hL != null)
            {
                // v3 吸う間: 右手で左の前腕（手首寄り）をつかみ、体を反らせて必死に引き戻そうとする。右腕は力んで震える
                float tt = Time.unscaledTime;
                // 吸い込みの合間は引き戻す（左腕が少し体の方へ戻る）。吸い込むと _aimKick で持っていかれる
                float pull = (0.5f + 0.5f * Mathf.Sin(tt * 4.3f)) * (1f - _aimKick) * _brace;
                AimBone(_uaL, _hL, Vector3.Lerp((_hL.position - _uaL.position).normalized, (f * 0.7f - r * 0.2f).normalized, 0.25f), pull * 0.5f);
                Rot(_spine, Quaternion.AngleAxis(-7f * _brace + 4f * _aimKick, r));   // 反って踏ん張る（吸われると前へ持っていかれる）
                Rot(_chest, Quaternion.AngleAxis(-12f * _brace, up));                 // 右肩を引く
                // 右手の置き場所: 左の前腕の 70%（手首寄り）、少し上から。力んで震える
                Vector3 grip = Vector3.Lerp(_faL.position, _hL.position, 0.7f) + up * 0.035f - f * 0.01f;
                grip += new Vector3(Mathf.Sin(tt * 37f), Mathf.Sin(tt * 41f + 1.3f), Mathf.Sin(tt * 29f + 2.1f)) * 0.006f * _brace;
                Quaternion ua0 = _uaR.rotation, fa0 = _faR.rotation, h0 = _hR.rotation;
                SolveTwoBoneIK(_uaR, _faR, _hR, grip, _uaR.position + r * 0.35f - up * 0.4f - f * 0.15f);
                // 指は左の前腕に巻きつく向き（前腕を横切る）
                Vector3 across = Vector3.Cross(up, (_hL.position - _faL.position).normalized);
                if (Vector3.Dot(across, -r) < 0f) across = -across;
                AimBone(_hR, _hR.childCount > 0 ? _hR.GetChild(0) : null, (across - up * 0.6f).normalized, 0.8f);
                _uaR.rotation = Quaternion.Slerp(ua0, _uaR.rotation, _brace);
                _faR.rotation = Quaternion.Slerp(fa0, _faR.rotation, _brace);
                _hR.rotation = Quaternion.Slerp(h0, _hR.rotation, _brace);
            }
        }

        /// <summary>2 本の骨の IK（肩→肘→手首）。pole の方へ肘を曲げる。</summary>
        static void SolveTwoBoneIK(Transform a, Transform b, Transform c, Vector3 target, Vector3 pole)
        {
            Vector3 pa = a.position, pb = b.position, pc = c.position;
            float l1 = (pb - pa).magnitude, l2 = (pc - pb).magnitude;
            Vector3 at = target - pa;
            float d = Mathf.Clamp(at.magnitude, Mathf.Abs(l1 - l2) + 1e-3f, l1 + l2 - 1e-3f);
            Vector3 dir = at.normalized;
            Vector3 toPole = Vector3.ProjectOnPlane(pole - pa, dir);
            if (toPole.sqrMagnitude < 1e-6f) toPole = Vector3.ProjectOnPlane(pb - pa, dir);
            float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            Vector3 wantB = pa + dir * (l1 * cosA) + toPole.normalized * (l1 * Mathf.Sqrt(1f - cosA * cosA));
            a.rotation = Quaternion.FromToRotation(pb - pa, wantB - pa) * a.rotation;
            pb = b.position; pc = c.position;
            b.rotation = Quaternion.FromToRotation(pc - pb, pa + dir * d - pb) * b.rotation;
        }

        static void Rot(Transform b, Quaternion q)
        {
            if (b != null)
                b.rotation = q * b.rotation;
        }

        static void AimBone(Transform bone, Transform child, Vector3 dir, float w)
        {
            if (bone == null || child == null || w <= 0.001f)
                return;
            Vector3 cur = child.position - bone.position;
            if (cur.sqrMagnitude < 1e-6f)
                return;
            Quaternion q = Quaternion.FromToRotation(cur.normalized, dir);
            bone.rotation = Quaternion.Slerp(Quaternion.identity, q, Mathf.Clamp01(w)) * bone.rotation;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            IsPlaying = false;
            LastEndUnscaledTime = -1f;
        }

        // ------------------------------------------------------------------ v2（2026-10-17 夜）

        GameObject _weaponRoot;
        bool _weaponWasActive;
        PlayerWeaponSwapInput _swap;
        bool _v2CamInit;
        float _palm;
        Vector3 _v2Pos, _v2Look;
        float _v2Fov;

        /// <summary>0.6 秒: 球の方へ向きながら剣を背中へ収める。カメラは操作カメラから肩越しへ移る。</summary>
        IEnumerator CoPreludeV2(Vector3 orbStart, Quaternion faceOrb, Quaternion bodyFrom,
            Vector3 camFrom, Quaternion camRotFrom, float fovFrom, Vector3 P0, Vector3 fwd, Vector3 side)
        {
            const float Dur = 0.6f;
            _weaponRoot = FindChild(transform, "WeaponPosition");
            _weaponWasActive = _weaponRoot != null && _weaponRoot.activeSelf;
            if (_weaponWasActive)
            {
                _swap = GetComponentInChildren<PlayerWeaponSwapInput>(true) ?? FindFirstObjectByType<PlayerWeaponSwapInput>();
                if (_swap != null)
                    _swap.StartCoroutine(_swap.CoCinematicStow(_weaponRoot, true));
                else
                    _weaponRoot.SetActive(false);
            }
            Vector3 look1 = Vector3.Lerp(P0 + Vector3.up * 1.35f, orbStart, 0.6f);
            Vector3 pos1 = SafeCam(look1, P0 - fwd * 1.6f + side * 0.75f + Vector3.up * 1.75f);
            Quaternion rot1 = Quaternion.LookRotation(look1 - pos1, Vector3.up);
            float e = 0f;
            while (e < Dur)
            {
                e += Dt();
                float a = Smooth(e / Dur);
                transform.rotation = Quaternion.Slerp(bodyFrom, faceOrb, Smooth(e / 0.4f));
                SetCamera(OrbitLerp(camFrom, pos1, P0, a), Quaternion.Slerp(camRotFrom, rot1, a), Mathf.Lerp(fovFrom, 44f, a), a);
                yield return null;
            }
        }

        void DrawWeaponBackV2()
        {
            if (_weaponRoot == null || !_weaponWasActive || _weaponRoot.activeSelf)
                return;
            if (_swap != null)
                _swap.StartCoroutine(_swap.CoCinematicStow(_weaponRoot, false));
            else
                _weaponRoot.SetActive(true);
        }

        static GameObject FindChild(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                    return t.gameObject;
            return null;
        }

        /// <summary>
        /// ワンカットのカメラ。触れる（肩越し）→ 間の間に斜め前へ回る（顔と球）→ 真横（腕に絡み付く）
        /// → 後ろ斜めへ引く（漏斗が開いて妖精へ向かうのが読める角度）→ 拳へ寄る。
        /// 動かすのは主に「間」と、体が大きく動く所の後追い。最後はなめらかに追従させて角を消す。
        /// </summary>
        void CamV2(float t, Vector3 P, Vector3 P0, Vector3 fwd, Vector3 side, Vector3 aimFlat, Vector3 fairyCenter,
            Vector3 orbStart, Vector3 hand, out Vector3 camPos, out Quaternion camRot, out float fov)
        {
            Vector3 up = Vector3.up;
            Vector3 look1 = Vector3.Lerp(P + up * 1.35f, orbStart, 0.6f);
            Vector3 pos1 = SafeCam(look1, P0 - fwd * 1.6f + side * 0.75f + up * 1.75f);
            Vector3 face = P + up * 1.5f;
            Vector3 look2 = Vector3.Lerp(face, orbStart, 0.3f);
            Vector3 pos2 = SafeCam(look2, P + fwd * 0.75f + side * 2.2f + up * 1.45f); // 球より手前に置かない（前は球が画の左を塞いだ）
            pos2 = Vector3.Lerp(pos2, look2, 0.1f * Smooth((t - 1.85f) / 1.5f));
            Vector3 look3 = P + up * 1.25f + fwd * 0.35f;
            Vector3 pos3 = SafeCam(look3, P + side * 2.3f + fwd * 0.5f + up * 1.35f);
            Vector3 look4 = Vector3.Lerp(P0 + up * 1.4f, fairyCenter, 0.65f);
            // 横から見ると漏斗が紫の布に見える。いつもの V と同じく肩の後ろから、少し離れて高めに撮る（漏斗が奥へ開いて妖精へ向かう）
            Vector3 pos4 = SafeCam(look4, P0 - aimFlat * 2.9f + side * 1.3f + up * 2.0f);
            pos4 = Vector3.Lerp(pos4, look4, 0.15f * Smooth((t - TEat) / (TShrink - TEat)));
            // 手に入れた: 掌を胸の前へ引き寄せて見つめる。顔と掌が両方入る斜め前から
            Vector3 look5 = P + up * 1.3f + fwd * 0.25f;
            Vector3 pos5 = SafeCam(look5, P + fwd * 1.7f + side * 1.2f + up * 1.45f);

            Vector3 pos, look;
            if (t < 1.15f) { pos = pos1; look = look1; fov = 44f; }
            else if (t < 1.85f) { float u = Smooth((t - 1.15f) / 0.7f); pos = OrbitLerp(pos1, pos2, P, u); look = Vector3.Lerp(look1, look2, u); fov = Mathf.Lerp(44f, 40f, u); }
            else if (t < 3.35f) { pos = pos2; look = look2; fov = 40f; }
            else if (t < 4.1f) { float u = Smooth((t - 3.35f) / 0.75f); pos = OrbitLerp(pos2, pos3, P, u); look = Vector3.Lerp(look2, look3, u); fov = Mathf.Lerp(40f, 42f, u); }
            else if (t < TCut4) { pos = pos3; look = look3; fov = 42f; }
            else if (t < TGrowEnd) { float u = Smooth((t - TCut4) / (TGrowEnd - TCut4)); pos = OrbitLerp(pos3, pos4, P, u); look = Vector3.Lerp(look3, look4, u); fov = Mathf.Lerp(42f, 50f, u); }
            else if (t < TShrink) { pos = pos4; look = look4; fov = 50f; }
            else { float u = Smooth((t - TShrink) / 0.8f); pos = Vector3.Lerp(pos4, pos5, u); look = Vector3.Lerp(look4, look5, u); fov = Mathf.Lerp(50f, 40f, u); }

            if (!_v2CamInit && _camGo != null)
            {
                _v2CamInit = true;
                _v2Pos = _camGo.transform.position;
                _v2Look = _v2Pos + _camGo.transform.forward * Vector3.Distance(_v2Pos, look);
                _v2Fov = _cam != null ? _cam.fieldOfView : fov;
            }
            float k = 1f - Mathf.Exp(-Dt() * 7f);
            _v2Pos = Vector3.Lerp(_v2Pos, pos, k);
            _v2Look = Vector3.Lerp(_v2Look, look, k);
            _v2Fov = Mathf.Lerp(_v2Fov, fov, k);
            camPos = _v2Pos;
            camRot = Quaternion.LookRotation(_v2Look - _v2Pos, Vector3.up);
            fov = _v2Fov;
        }
    }
}
