using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DungeonGen
{
    /// <summary>
    /// 取得演出 v3（2026-10-18）。本人「違和感しかない」「背筋いい状態で渦を触ってる」「驚いてるアニメもクオリティ低い」。
    ///
    /// 変えたこと（v2 との違い）
    /// - 主人公の体は手付けのクリップ hero_drainRitual（DrainRitualClipBuilder で作る）を流す。骨の上書きはしない
    /// - カメラは A（斜め横・低め。顔・手・球が一画面）→ B（左肩の後ろ。自分で V を撃つときに近い画）の 1 回だけ動く
    /// - 球は真球に見せる（床の輪を消し、黒い芯を大きく、色をいつもの渦と同じにする）
    /// - 回復の数字は出さない（光とゲージで見せる）
    /// - 取得の名前は画面の中央に、使い方（V）と一緒に出す
    ///
    /// 時間割（秒。クリップと同じ。DrainRitualClipBuilder の定数）
    ///  0.0〜1.0  恐る恐る手を伸ばして触れる（球も指先へ寄る）            A
    ///  1.0〜1.8  止める（間）
    ///  1.8       ドクン → 1.95 ビクッ（腰を引き、手を胸へ、半歩下がる） A に揺れ 1 回
    ///  2.65      身構える。2.5 にもう一度ドクン
    ///  2.9       球が手に飛びつく → 腕に絡み付き、右手でつかんで引き剥がそうとする
    ///  4.2〜4.8  腕が勝手に妖精へ持ち上がる。右手で下から支えて耐える       A → B（ここで 1 回だけ回る）
    ///  5.2〜5.8  いつもの V の渦が開く（反動）
    ///  6.0〜     妖精を 0.7 秒おきに吸う（反動）。残りは振り切って逃げる
    ///  8.0〜8.6  渦が縮んで手に収まる → 掌を見つめる
    ///  9.0       取得。中央に名前と使い方
    ///  10.2      拳を握って前を見る（決意）
    ///  11.0〜    操作カメラへ戻す
    /// </summary>
    public sealed partial class DrainOrbRitualDirector
    {
        const float V3TTouch = DrainRitualTimes.TTouch, V3TBeat1 = DrainRitualTimes.TBeat1, V3TBeat2 = DrainRitualTimes.TBeat2,
            V3TLunge = DrainRitualTimes.TLunge, V3TLungeEnd = DrainRitualTimes.TLungeEnd, V3TWrapEnd = DrainRitualTimes.TWrapEnd,
            V3TArmUp = DrainRitualTimes.TArmUp, V3TArmUpEnd = DrainRitualTimes.TArmUpEnd, V3TGrow = DrainRitualTimes.TGrow,
            V3TGrowEnd = DrainRitualTimes.TGrowEnd, V3TEat = DrainRitualTimes.TEat, V3TEatEvery = DrainRitualTimes.TEatEvery,
            V3TShrink = DrainRitualTimes.TShrink, V3TShrinkEnd = DrainRitualTimes.TShrinkEnd, V3TGrant = DrainRitualTimes.TGrant,
            V3TEnd = DrainRitualTimes.TEnd, V3ClipLength = DrainRitualTimes.Length;

        PlayableGraph _v3Graph;
        AnimationClipPlayable _v3Clip;
        AnimationMixerPlayable _v3Mixer;
        bool _v3GraphOk;

        IEnumerator CoRitualV3(DrainHoleOrbPickup orb, DrainFairySettings fset)
        {
            IsPlaying = true;
            _blocked = true;
            _kick = 0f;
            PlayerInputModeState.SetCinematicBlock(true);
            FreezeWorld(true);
            Health.AnimateDisplayInRealTime = true;
            PlayerLowHpHeartbeat.SuppressForCinematic = true;
            DrainFairy.SuppressPopups = true;
            _skill = GetComponentInChildren<PlayerDrainHoleSkill>(true);
            ResolveBones();
            // 演出中は主人公の体を必ず描く。v9 のアニメは体が前へ出てカメラが手に寄るので、
            // 体の判定箱（元の立ち位置のまわり）が画面から外れて、触った瞬間に体ごと消えた（2026-10-18）
            _smrOffscreen.Clear();
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true)) { _smrOffscreen.Add((smr, smr.updateWhenOffscreen)); smr.updateWhenOffscreen = true; }

            // 触れた場所に関係なく、渦に対していつも同じ位置・向きから始める（2026-10-18 本人「やる場所によって位置関係が変わる」）
            if (fset == null || fset.ritualFixedStart)
            {
                Transform frame = orb.transform.parent != null ? orb.transform.parent : orb.transform;
                Vector3 dir = fset != null ? fset.ritualStartDir : new Vector3(-0.107f, 0f, -0.994f);
                dir = frame.TransformDirection(new Vector3(dir.x, 0f, dir.z)); dir.y = 0f;
                if (dir.sqrMagnitude > 1e-4f)
                {
                    dir.Normalize();
                    float dist = fset != null ? fset.ritualStartDist : 1.4f;
                    Vector3 p = orb.transform.position + dir * dist; p.y = transform.position.y;
                    var ccStart = GetComponent<CharacterController>();
                    bool ccOn = ccStart != null && ccStart.enabled;
                    if (ccOn) ccStart.enabled = false;
                    transform.SetPositionAndRotation(p, Quaternion.LookRotation(-dir, Vector3.up));
                    if (ccOn) ccStart.enabled = true;
                    Physics.SyncTransforms();
                }
            }

            Vector3 orbStart = orb.transform.position;
            Vector3 flat = orbStart - transform.position;
            flat.y = 0f;
            Vector3 fwd = flat.sqrMagnitude > 1e-4f ? flat.normalized : transform.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            Quaternion faceOrb = Quaternion.LookRotation(fwd, Vector3.up);
            Quaternion bodyFrom = transform.rotation;

            BeginCamera(out Vector3 camFrom, out Quaternion camRotFrom, out float fovFrom);

            Vector3 P0 = transform.position;
            Vector3 mid = P0 + Vector3.up * 1.3f;
            // 撮る側: 渦を出すのは左手。左側が狭すぎるときだけ右
            float dPlus = (SafeCam(mid, mid + right * 5.5f) - mid).magnitude;
            float dMinus = (SafeCam(mid, mid - right * 5.5f) - mid).magnitude;
            float s = (dMinus >= 3.2f || dMinus >= dPlus) ? -1f : 1f;
            Vector3 side = right * s;

            // 吸われる妖精（球に近い赤 3 匹）と逃げる妖精
            var eat = new List<DrainFairy>();
            var all = new List<DrainFairy>(DrainFairy.All);
            all.RemoveAll(f => f == null || f.IsFree || !f.IsHovering || (f.Anchor - orbStart).sqrMagnitude > 25f);
            all.Sort((x, y) => (x.transform.position - orbStart).sqrMagnitude.CompareTo((y.transform.position - orbStart).sqrMagnitude));
            for (int i = 0; i < all.Count && eat.Count < FairiesToEat; i++)
                if (all[i].FairyKind == DrainFairy.Kind.Health)
                    eat.Add(all[i]);
            var flee = new List<DrainFairy>();
            foreach (DrainFairy f in all)
                if (!eat.Contains(f)) flee.Add(f);
            int nextEat = 0, nextFlee = 0;
            bool aimArm = fset == null || fset.ritualAimArm;
            bool braceArm = fset == null || fset.ritualBraceArm;
            Vector3 aimSm = Vector3.zero; bool aimInit = false; float reachSm = 0.3f;

            Vector3 fairyCenter = orbStart + Vector3.up * 0.8f;
            if (eat.Count > 0)
            {
                fairyCenter = Vector3.zero;
                foreach (DrainFairy f in eat) fairyCenter += f.transform.position;
                fairyCenter /= eat.Count;
            }
            Vector3 aimFlat = fairyCenter - P0;
            aimFlat.y = 0f;
            aimFlat = aimFlat.sqrMagnitude > 0.04f ? aimFlat.normalized : fwd;
            // 腕を上げるとき、体を妖精の方へ向け直す（向き過ぎない）
            float yawToFairies = Mathf.Clamp(Vector3.SignedAngle(fwd, aimFlat, Vector3.up), -35f, 35f);
            Quaternion faceFairies = Quaternion.AngleAxis(yawToFairies, Vector3.up) * faceOrb;
            float reachFull = Mathf.Clamp(Vector3.Distance(P0 + Vector3.up * 1.4f, fairyCenter) * 0.8f, 1.6f, 4.0f);

            orb.RitualSphereStyle(true, _skill != null ? _skill.VortexRimColor : (Color?)null);
            // 0) 球の方へ向きながら剣を収める。カメラは A へ
            _orbForPrelude = orb; _fsetForPrelude = fset;
            yield return CoPreludeV3(orbStart, faceOrb, bodyFrom, camFrom, camRotFrom, fovFrom, P0, fwd, side);
            P0 = transform.position; // 歩いて近づいた後の立ち位置を基準にする
            if (orb == null) { CleanupV3(); yield break; }
            _v2CamInit = false;
            bodyFrom = transform.rotation;

            orb.RitualBegin();
            StartClipV3(fset != null ? fset.ritualPlayerClip : null);

            float d0 = orb.BaseDiameter;
            float t = 0f;
            bool beat1 = false, beat2 = false, wrapBegun = false, sCoil = false, sCharge = false, sRelease = false, sArrive = false;
            bool puppet = false, puppetBegun = false, puppetEnded = false, granted = false;
            Vector3 touchPoint = orbStart;
            bool touchFixed = false;
            float afterDur = fset != null ? Mathf.Max(0.6f, fset.ritualNameHoldSeconds) : 1.6f;

            int nextCue = 0;
            var cues = fset != null && fset.ritualCues != null ? fset.ritualCues : new DrainFairySettings.RitualCue[0];
            bool dyn = fset == null || fset.ritualDynamics;
            _choreo = fset == null || fset.ritualCamChoreo;
            _cuts = fset == null || fset.ritualCamCuts;
            _shot = -1;
            _shot7SideChosen = false;
            if (_cuts) _choreo = false;
            bool caught = false;
            float hitstop = 0f;
            _punch = 0f; _widen = 0f;
            while (t < V3TEnd)
            {
                if (orb == null) break;
                float dtR = Dt();
                float dt = dtR;
                if (dyn)
                {
                    // 躍動感: 飛びかかられる間はスロー（0.4 倍）→ 捕まった瞬間に 0.08 秒止めて、一気に戻す
                    if (t >= V3TLunge + 0.04f && t < V3TLungeEnd) dt = dtR * 0.4f;
                    if (hitstop > 0f) { hitstop -= dtR; dt = dtR * 0.03f; }
                }
                t += dt;
                if (!caught && t >= V3TLungeEnd)
                {
                    caught = true;
                    if (dyn) { hitstop = 0.08f; _punch = Mathf.Max(_punch, 1f); _kick = Mathf.Max(_kick, 1.3f); }
                }
                while (nextCue < cues.Length && t >= cues[nextCue].time)
                {
                    var c = cues[nextCue++];
                    if (c.clip != null && c.volume > 0f) GameSfx.Play2D(c.clip, c.volume);
                }
                if (dyn) TickPunchV3(t, dtR);
                TickClipV3(t, dt);
                Vector3 P = transform.position;

                // 体の向き: 球を向く → 腕が上がるときに妖精の方へ少し向き直る
                // v9 のアニメは渦を向いたまま妖精へ腕を振る（Blender で妖精の位置に合わせて作った）ので、体は回さない
                Quaternion want = (fset != null && !fset.ritualWalkToOrb) ? faceOrb : Quaternion.Slerp(faceOrb, faceFairies, Smooth((t - V3TArmUp) / (V3TArmUpEnd - V3TArmUp)));
                transform.rotation = Quaternion.Slerp(bodyFrom, want, Smooth(t / 0.35f));

                Vector3 hand = orb.PlayerHandPosition;
                Vector3 armDir = _faL != null && _hL != null ? (_hL.position - _faL.position).normalized : fwd;

                // ================= 球
                if (t < V3TTouch + 0.05f)
                {
                    // 球は動かない。主人公が自分から触れに行く（本人「近づいたら勝手に手に寄って来るのはおかしい」）
                    orb.RitualPose(orbStart, d0, Vector3.up, 0f);
                    if (t >= V3TTouch && !touchFixed) { touchFixed = true; touchPoint = orbStart; }
                }
                else if (t < V3TLunge)
                    orb.RitualPose(touchFixed ? touchPoint : orbStart, d0, Vector3.up, 0f);
                else if (t < V3TLungeEnd)
                {
                    float e = Smooth((t - V3TLunge) / (V3TLungeEnd - V3TLunge));
                    orb.RitualPose(Vector3.Lerp(touchFixed ? touchPoint : orbStart, hand, e), Mathf.Lerp(d0, d0 * 0.4f, e), Vector3.up, 0f);
                }
                else if (t < V3TGrow)
                    orb.RitualPose(hand, d0 * 0.4f, Vector3.up, 0f);
                else if (!granted)
                {
                    float g = Smooth((t - V3TGrow) / (V3TGrowEnd - V3TGrow));
                    float sh = Smooth((t - V3TShrink) / (V3TShrinkEnd - V3TShrink));
                    if (!puppetBegun)
                    {
                        puppetBegun = true;
                        puppet = _skill != null && _skill.BeginPuppetVortex();
                        if (puppet) orb.RitualSetHidden(true);
                    }
                    if (!puppet) orb.RitualSetHidden(true);
                    if (puppet && t < V3TShrinkEnd)
                    {
                        float size = Mathf.Lerp(Mathf.Lerp(0.12f, 0.6f, g), 0.06f, sh);
                        if (aimArm)
                        {
                            // 渦の口を、狙っている妖精まで伸ばす（届いた瞬間に吸い込み始める。2026-10-18 本人「当たってないのに吸収できてる」）
                            float eatAt = nextEat < eat.Count ? V3TEat + nextEat * V3TEatEvery : -1f;
                            float distT = Vector3.Distance(hand, aimSm);
                            float reachT = eatAt > 0f ? Mathf.Lerp(Mathf.Min(0.7f, distT), distT + 0.05f, Smooth((t - (eatAt - 0.45f)) / 0.4f)) : 0.7f;
                            reachSm = Mathf.Lerp(reachSm, reachT, 1f - Mathf.Exp(-dt * 10f));
                            float vortexReach = Mathf.Lerp(Mathf.Lerp(0.3f, reachSm, g), 0.15f, sh);
                            Vector3 vdir = (aimSm - hand).sqrMagnitude > 1e-4f ? Vector3.Slerp(armDir, (aimSm - hand).normalized, 0.85f) : armDir;
                            _skill.SetPuppetVortex(hand, vdir, size, Mathf.Min(g, 1f - sh), 1f, vortexReach);
                        }
                        else
                        {
                            float vortexReach = Mathf.Lerp(Mathf.Lerp(0.3f, reachFull * 0.75f, g), 0.15f, sh);
                            _skill.SetPuppetVortex(hand, armDir, size, Mathf.Min(g, 1f - sh), 1f, vortexReach);
                        }
                    }
                    else if (puppet && !puppetEnded)
                    {
                        puppetEnded = true;
                        _skill.EndPuppetVortex();
                    }
                    orb.RitualPose(hand, d0 * 0.3f, Vector3.up, 0f);
                }

                if (!beat1 && t >= V3TBeat1) { beat1 = true; orb.RitualHeartbeat(1.25f); _kick = 1.0f; if (dyn) _punch = Mathf.Max(_punch, 0.65f); }
                if (!beat2 && t >= V3TBeat2) { beat2 = true; orb.RitualHeartbeat(0.9f); _kick = Mathf.Max(_kick, 0.45f); if (dyn) _punch = Mathf.Max(_punch, 0.35f); }
                if (!wrapBegun && t >= V3TLungeEnd)
                {
                    wrapBegun = true;
                    // 球は手に飛びついた瞬間に消す。ここからは腕にまとわりつく触手だけで見せる（本人 2026-10-18）
                    orb.RitualSetHidden(true);
                    orb.RitualBeginWrap();
                    BeginRitualCoilV3();
                    if (fset != null && fset.ritualEngulf) BeginEngulfV3(fset);
                }
                TickEngulfV3(t);
                if (wrapBegun && !granted)
                {
                    // 手首から肩・胸へ這い上がる。はじめ速く食いつき、肩の手前でゆっくり締め上げる
                    float w = Mathf.Clamp01((t - V3TLungeEnd) / (V3TWrapEnd - V3TLungeEnd));
                    float ew = 1f - Mathf.Pow(1f - w, 2.2f);
                    // いつもの細い触手は取得の瞬間まで隠しておく（2 本重なると先端の光が白く飛んだ）
                    orb.RitualSetWrap(0f);
                    // 太い触手は飛びつかれた瞬間に腕へ一気に食いつく（全身へ広がる元）。何重にも締める 2 本目は、体から集まってくる間に巻く
                    if (_ritualCoil != null) _ritualCoil.SetAcquireWrap01(Smooth((t - V3TLungeEnd) / 0.3f));
                    if (_ritualCoil2 != null) _ritualCoil2.SetAcquireWrap01(Smooth((t - DrainRitualTimes.TConverge) / (DrainRitualTimes.TConvergeEnd - DrainRitualTimes.TConverge)));
                }

                // 太い触手 → いつもの触手（取得の瞬間から ritualCoilSettleSeconds かけて）
                if (_coilSettle)
                {
                    float k = Mathf.Clamp01((t - _coilSettleT0) / _coilSettleSec);
                    float grow = Smooth(Mathf.Clamp01(k / 0.75f));          // いつもの触手が手から胸へ巻き上がる
                    float fade = 1f - Smooth(Mathf.Clamp01((k - 0.15f) / 0.85f)); // 太い触手は少し遅れて薄れる
                    if (orb != null) orb.RitualSetWrap(grow); else if (_skill != null) _skill.SetAcquireCoilWrap01(grow);
                    if (_ritualCoil != null) _ritualCoil.SetAlpha01(fade);
                    if (_ritualCoil2 != null) _ritualCoil2.SetAlpha01(fade);
                    if (k >= 1f)
                    {
                        _coilSettle = false;
                        if (_ritualCoil != null) { Destroy(_ritualCoil.gameObject); _ritualCoil = null; }
                        if (_ritualCoil2 != null) { Destroy(_ritualCoil2.gameObject); _ritualCoil2 = null; }
                    }
                }

                // ================= 音
                if (!sCoil && t >= V3TLungeEnd)
                {
                    sCoil = true;
                    if (fset != null && fset.ritualCoilClip != null) GameSfx.PlayAtPoint(fset.ritualCoilClip, hand, fset.ritualCoilVolume);
                }
                if (!sCharge && t >= V3TArmUp) { sCharge = true; if (_skill != null) _skill.PuppetPlayCharge(); }
                if (!sRelease && t >= V3TGrow) { sRelease = true; if (_skill != null) _skill.PuppetPlayRelease(); _kick = Mathf.Max(_kick, 0.9f); if (dyn) _widen = 1f; }

                // ================= 腕を向ける先（次に吸う 1 匹。全部吸ったら妖精の中心）
                {
                    Vector3 aimPt = nextEat < eat.Count && eat[nextEat] != null ? eat[nextEat].transform.position : fairyCenter;
                    if (!aimInit) { aimSm = aimPt; aimInit = true; }
                    aimSm = Vector3.Lerp(aimSm, aimPt, 1f - Mathf.Exp(-dt * 7f)); // 次の 1 匹へ腕を振り向ける
                    _aimTarget = aimSm;
                    _aimW = aimArm ? Smooth((t - (V3TGrow - 0.3f)) / 0.5f) * (1f - Smooth((t - V3TShrink) / 0.45f)) : 0f;
                    _aimKick = Mathf.MoveTowards(_aimKick, 0f, dt * 3f);
                    _brace = braceArm ? Smooth((t - (V3TArmUpEnd - 0.1f)) / 0.35f) * (1f - Smooth((t - V3TShrink) / 0.4f)) : 0f;
                }

                // ================= 妖精
                while (nextEat < eat.Count && t >= V3TEat + nextEat * V3TEatEvery)
                {
                    DrainFairy f = eat[nextEat++];
                    if (f == null) continue;
                    DrainHoleOrbPickup o = orb; PlayerDrainHoleSkill sk = _skill; bool pz = puppet;
                    if (pz && sk != null) sk.PuppetVortexInhale(aimArm ? 0.35f : 0.8f); // 引き込む間、渦の音が強く高くなる
                    // 渦の口はもう妖精に届いているので、短く呑み込む
                    f.BeginSuckInto(() => pz && sk != null ? sk.PuppetVortexMouth : (o != null ? o.transform.position : f.transform.position), aimArm ? 0.35f : 0.8f,
                        () => { if (pz && sk != null) sk.PuppetVortexGulp(); if (o != null) o.RitualPulse(); _kick = Mathf.Max(_kick, 0.3f); _aimKick = 1f; if (_choreo) _punch = Mathf.Max(_punch, 0.22f); }, HealPerFairy);
                }
                while (nextFlee < flee.Count && t >= V3TEat + 0.35f + nextFlee * V3TEatEvery)
                {
                    DrainFairy f = flee[nextFlee++];
                    if (f == null) continue;
                    PlayerDrainHoleSkill sk = _skill; DrainHoleOrbPickup o = orb; bool pz = puppet;
                    f.BeginTugAndFlee(() => pz && sk != null ? sk.PuppetVortexMouth : (o != null ? o.transform.position : f.transform.position), 0.6f);
                }

                // 渦が閉じて手に収まった音（いつもの V の 2 拍目）
                if (!sArrive && t >= DrainRitualTimes.TShrinkEnd) { sArrive = true; if (_skill != null && puppet) _skill.PuppetPlayArrival(); }

                // 吸い始める少し前に HUD を戻して、HP が戻っていくのを見せる
                if (_hidHud && t >= V3TEat - 0.4f)
                {
                    GameplayUiHideToggle.SetHidden(false);
                    _hidHud = false;
                }

                // ================= 取得
                if (!granted && t >= V3TGrant)
                {
                    granted = true;
                    for (; nextEat < eat.Count; nextEat++)
                        if (eat[nextEat] != null) { DrainFairy f = eat[nextEat]; f.BeginSuckInto(() => f.transform.position, 0.1f, null, HealPerFairy); }
                    if (_skill != null) _skill.EndPuppetVortex();
                    FreezeWorld(false); // 取得のヒットストップは時間を使う
                    bool deferAcq = fset == null || fset.ritualAcquireAfterCinematic;
                    float settleSec = fset != null ? fset.ritualCoilSettleSeconds : 1.4f;
                    // 腕を確かめる間に、太い触手が薄れて、いつもの細い触手へ落ち着いていく（前は取得の瞬間に入れ替わって違和感）
                    _coilSettle = deferAcq && settleSec > 0.01f && (_ritualCoil != null || _ritualCoil2 != null);
                    if (_coilSettle) { _coilSettleT0 = t; _coilSettleSec = settleSec; EndEngulfV3(); if (_skill != null) _skill.SetAcquireCoilGlowScale(0.45f); }
                    else EndRitualCoilV3();
                    // 技を覚えるのは演出が終わってから（光・音・体の反応だけここで）
                    _deferredAcquire = orb.RitualGrant(deferAcq);
                    if (dyn) _punch = Mathf.Max(_punch, 0.6f);
                    // 操作キーは実際の割り当てから（前は V と書いていたが、ドレインホールは Player/Decoy = R）
                    bool pad = ActionGlyph.IsPad;
                    string keyText = InputGlyphVisuals.ResolveDisplayText(ActionGlyph.ResolveGlyphKey("Player/Decoy", pad, pad ? "RT" : "R"), pad);
                    BossNamePlate.Show("新しい力", SpellEaterVisual.AnyActive ? "スペルイーター" : "ドレインホール", GameStrings.Latin("NEW ABILITY", "NOVO PODER"), SpellEaterVisual.AnyActive ? "SPELL EATER" : "DRAIN HOLE", (V3TEnd - V3TGrant) + CamOutSeconds * 0.5f,
                        new Vector2(0f, -250f), "<b>" + keyText + "</b>   " + (SpellEaterVisual.AnyActive ? GameStrings.T("食べる", "Eat", "Devorar") : GameStrings.T("吸い込む", "Drain", "Drenar")));
                }

                // ================= カメラ
                _kick = Mathf.MoveTowards(_kick, 0f, dt * 3.5f);
                CamV3(t, P, P0, fwd, side, aimFlat, fairyCenter, orbStart, hand, out Vector3 camPos, out Quaternion camRot, out float fov);
                if (dyn)
                {
                    // 拍ごとの押し込み（寄る＋画角を狭める）と、渦が開いた瞬間の広がり
                    Vector3 lookPt = camPos + camRot * Vector3.forward * 3f;
                    camPos = Vector3.Lerp(camPos, lookPt, 0.1f * _punch);
                    fov += -5f * _punch + 7f * _widen;
                    // 全身を覆われてもがく間は、手持ちのように揺らす
                    float hand01 = Smooth((t - V3TLungeEnd) / 0.2f) * (1f - Smooth((t - DrainRitualTimes.TConvergeEnd) / 0.4f));
                    if (hand01 > 0f)
                        camRot = camRot * Quaternion.Euler((Mathf.PerlinNoise(t * 2.3f, 0.7f) - 0.5f) * 2.4f * hand01, (Mathf.PerlinNoise(4.1f, t * 2.1f) - 0.5f) * 2.4f * hand01, (Mathf.PerlinNoise(t * 1.7f, 9.3f) - 0.5f) * 1.6f * hand01);
                    // 飛びかかられるスローの間、手へ少し寄る
                    float lunge01 = Smooth((t - V3TLunge) / 0.15f) * (1f - Smooth((t - (V3TLungeEnd + 0.25f)) / 0.4f));
                    camPos = Vector3.Lerp(camPos, hand, 0.12f * lunge01);
                    // 腕へ集まる間、ゆっくり腕へ寄る
                    float conv01 = Smooth((t - DrainRitualTimes.TConverge) / (DrainRitualTimes.TConvergeEnd - DrainRitualTimes.TConverge)) * (1f - Smooth((t - V3TArmUp - 0.3f) / 0.5f));
                    camPos = Vector3.Lerp(camPos, hand, 0.1f * conv01);
                }
                if (_kick > 0.001f)
                {
                    float k = Mathf.Min(1f, _kick * _kick);
                    camRot = camRot * Quaternion.Euler(
                        (Mathf.PerlinNoise(t * 20f, 1.3f) - 0.5f) * 3f * k,
                        (Mathf.PerlinNoise(2.7f, t * 20f) - 0.5f) * 3f * k,
                        (Mathf.PerlinNoise(t * 15f, 5.1f) - 0.5f) * 1.5f * k);
                }
                SetCamera(camPos, camRot, fov, 1f);
                yield return null;
            }

            if (!granted && orb != null)
            {
                if (_skill != null) _skill.EndPuppetVortex();
                orb.RitualSetHidden(false);
                FreezeWorld(false);
                _deferredAcquire = orb.RitualGrant(fset == null || fset.ritualAcquireAfterCinematic);
            }
            if (_hidHud) { GameplayUiHideToggle.SetHidden(false); _hidHud = false; }

            // ---- 操作カメラへ戻す（戻り始めに剣を抜き直す）。クリップは最後まで流して待機へ溶かす
            DrawWeaponBackV2();
            Vector3 fromPos = _camGo != null ? _camGo.transform.position : Vector3.zero;
            Quaternion fromRot = _camGo != null ? _camGo.transform.rotation : Quaternion.identity;
            float fromFov = _cam != null ? _cam.fieldOfView : 60f;
            float r = 0f;
            // カット割りのときは回り込まずにカットで戻す（見上げから操作カメラへ回る間に剣と天井が見えて変だった）
            if (_cuts && (_fsetForPrelude == null || _fsetForPrelude.ritualCutBackToGameplay))
                r = CamOutSeconds;
            while (r < CamOutSeconds)
            {
                float dt = Dt();
                r += dt;
                t += dt;
                TickClipV3(t, dt);
                float e = Smooth(r / CamOutSeconds);
                if (_hiddenMain != null)
                    SetCamera(OrbitLerp(fromPos, _hiddenMain.transform.position, transform.position, e),
                        Quaternion.Slerp(fromRot, _hiddenMain.transform.rotation, e),
                        Mathf.Lerp(fromFov, _hiddenMain.fieldOfView, e), 1f - e);
                yield return null;
            }
            CleanupV3();
            // 操作カメラに戻ってから技を覚える（技の枠が生まれ、使えるようになり、次の目標へ進む）
            System.Action acquire = _deferredAcquire;
            _deferredAcquire = null;
            acquire?.Invoke();
        }

        System.Action _deferredAcquire;

        DrainHoleArmCoil _ritualCoil, _ritualCoil2;
        bool _coilSettle; float _coilSettleT0, _coilSettleSec = 1.4f;
        float _punch, _widen;
        bool _choreo, _cuts; int _shot; DrainFairySettings _fsetForPrelude;
        bool _shot7SideChosen; int _shot7Side = 1;
        readonly List<(SkinnedMeshRenderer smr, bool was)> _smrOffscreen = new List<(SkinnedMeshRenderer, bool)>();
        float _aimW, _aimKick; Vector3 _aimTarget; float _brace;

        void TickPunchV3(float t, float dtR)
        {
            // 押し込みは速く入ってすっと抜ける（0.35 秒ほど）
            _punch = Mathf.MoveTowards(_punch, 0f, dtR * 2.6f);
            _widen = Mathf.MoveTowards(_widen, 0f, dtR * 1.8f);
        }
        readonly List<(DrainHoleArmCoil coil, float delay)> _bodyCoils = new List<(DrainHoleArmCoil, float)>();
        DrainRitualInkFx _ink;
        bool _engulfOn;

        /// <summary>飛びつかれた瞬間、触手と墨の煙が左腕から全身（胴・首・右腕・両脚）へ広がる。</summary>
        void BeginEngulfV3(DrainFairySettings fset)
        {
            _engulfOn = true;
            if (_skill != null)
            {
                Transform Find(string n) { foreach (Transform x in GetComponentsInChildren<Transform>(true)) if (x.name == n) return x; return null; }
                void Add(string tip, int depth, string root, int strands, float turns, float r0, float r1, float r2, float stroke, float delay)
                {
                    Transform tb = Find(tip);
                    if (tb == null) return;
                    var s = DrainHoleArmCoil.Settings.Default;
                    s.chainDepth = depth; s.rootBoneName = root; s.strands = strands; s.turns = turns;
                    s.rootWrapRadius = r0; s.midWrapRadius = r1; s.tipWrapRadius = r2; s.strokeWidth = stroke;
                    s.heartOffsetLocal = Vector3.zero;
                    DrainHoleArmCoil c = _skill.SpawnRitualCoil(s, tb);
                    if (c == null) return;
                    c.wrapGlowScale = 0.85f;
                    c.BeginAcquireWrap(1.8f);
                    _bodyCoils.Add((c, delay));
                }
                Add("head", 2, "chest", 5, 2.6f, 0.08f, 0.08f, 0.075f, 0.06f, 0.05f);
                Add("hand.R", 4, "chest", 5, 4.2f, 0.06f, 0.085f, 0.055f, 0.06f, 0.12f);
                Add("forearm.L", 4, "spine", 5, 3.0f, 0.12f, 0.1f, 0.06f, 0.065f, 0.08f); // 胴（左腕の付け根から背骨まで）
                Add("foot.L", 3, "hips", 5, 4.0f, 0.095f, 0.09f, 0.065f, 0.065f, 0.16f);
                Add("foot.R", 3, "hips", 5, 4.0f, 0.095f, 0.09f, 0.065f, 0.065f, 0.2f);
            }
            if (fset != null && fset.ritualSmokeMaterial != null)
                _ink = DrainRitualInkFx.Create(transform, fset.ritualSmokeMaterial, fset.glowMaterial != null ? fset.glowMaterial : fset.ritualSmokeMaterial);
        }

        void TickEngulfV3(float t)
        {
            if (!_engulfOn) return;
            float conv = Smooth((t - DrainRitualTimes.TConverge) / (DrainRitualTimes.TConvergeEnd - DrainRitualTimes.TConverge));
            foreach (var bc in _bodyCoils)
            {
                if (bc.coil == null) continue;
                bc.coil.SetAcquireWrap01(Smooth((t - V3TLungeEnd - bc.delay) / 0.32f));
                // 腕へ集まる間、体側の触手は先に薄れて消える（煙と光が腕へ流れていく）
                bc.coil.SetAlpha01(1f - Smooth((conv - bc.delay * 0.8f) / 0.55f));
            }
            if (_ritualCoil2 == null && t >= DrainRitualTimes.TConverge && _skill != null)
            {
                var s = DrainHoleArmCoil.Settings.Default;
                s.strands = 8; s.turns = 7.5f; s.rootWrapRadius = 0.055f; s.midWrapRadius = 0.07f; s.tipWrapRadius = 0.045f; s.strokeWidth = 0.05f;
                s.samplesPerSegment = 18; s.tubeSides = 8;
                _ritualCoil2 = _skill.SpawnRitualCoil(s);
                if (_ritualCoil2 != null) { _ritualCoil2.wrapGlowScale = 0.5f; _ritualCoil2.BeginAcquireWrap(1.6f); }
            }
            if (_ink != null)
            {
                _ink.shroud = Smooth((t - V3TLungeEnd) / 0.4f);
                _ink.converge = conv;
            }
            if (t >= DrainRitualTimes.TConvergeEnd + 0.3f) EndEngulfV3();
        }

        void EndEngulfV3()
        {
            foreach (var bc in _bodyCoils) if (bc.coil != null) Destroy(bc.coil.gameObject);
            _bodyCoils.Clear();
            if (_ink != null) Destroy(_ink.gameObject);
            _ink = null;
            _engulfOn = false;
        }
        DrainHoleOrbPickup _orbForPrelude;

        void BeginRitualCoilV3()
        {
            if (_skill == null) return;
            var s = DrainHoleArmCoil.Settings.Default;
            s.strands = 6; s.turns = 5.5f; s.rootWrapRadius = 0.05f; s.midWrapRadius = 0.088f; s.tipWrapRadius = 0.052f;
            s.strokeWidth = 0.055f; s.samplesPerSegment = 16; s.tubeSides = 8;
            _ritualCoil = _skill.SpawnRitualCoil(s);
            if (_ritualCoil != null) { _ritualCoil.wrapGlowScale = 0.45f; _ritualCoil.BeginAcquireWrap(1.5f); }
        }

        void EndRitualCoilV3()
        {
            EndEngulfV3();
            if (_ritualCoil2 != null) { _ritualCoil2.FinishAcquireWrap(0.7f); Destroy(_ritualCoil2.gameObject, 0.9f); _ritualCoil2 = null; }
            if (_ritualCoil == null) return;
            // 胸に届いて一度光ってから、いつもの触手に任せて消える
            _ritualCoil.FinishAcquireWrap(0.7f);
            Destroy(_ritualCoil.gameObject, 0.9f);
            _ritualCoil = null;
        }

        void CleanupV3()
        {
            _coilSettle = false;
            _aimW = 0f; _aimKick = 0f; _brace = 0f;
            foreach (var e in _smrOffscreen) if (e.smr != null) e.smr.updateWhenOffscreen = e.was;
            _smrOffscreen.Clear();
            EndRitualCoilV3();
            StopClipV3();
            DrainFairy.SuppressPopups = false;
            Cleanup();
        }

        IEnumerator CoPreludeV3(Vector3 orbStart, Quaternion faceOrb, Quaternion bodyFrom,
            Vector3 camFrom, Quaternion camRotFrom, float fovFrom, Vector3 P0, Vector3 fwd, Vector3 side)
        {
            bool walkTo = _fsetForPrelude == null || _fsetForPrelude.ritualWalkToOrb;
            float Dur = walkTo ? 0.7f : 0.12f;
            _weaponRoot = FindChild(transform, "WeaponPosition");
            _weaponWasActive = _weaponRoot != null && _weaponRoot.activeSelf;
            if (_weaponWasActive)
            {
                _swap = GetComponentInChildren<PlayerWeaponSwapInput>(true) ?? FindFirstObjectByType<PlayerWeaponSwapInput>();
                if (_swap != null) _swap.StartCoroutine(_swap.CoCinematicStow(_weaponRoot, true));
                else _weaponRoot.SetActive(false);
            }
            // 触れられる距離まで歩いて近づく（手を伸ばしたときに指先が球の表面に届く所）。
            // クリップの「触れる」で手首は体の 0.46m 前・指先はさらに 0.08m 先。球の半径を足した所に立つ
            Vector3 orbFlat = new Vector3(orbStart.x, P0.y, orbStart.z);
            float d0 = _orbForPrelude != null ? _orbForPrelude.BaseDiameter : 0.6f;
            float standDist = walkTo ? 0.61f + d0 * 0.47f : 0f; // v9 はアニメの中で歩いて近づく
            Vector3 standAt = orbFlat - fwd * standDist;
            float walk = Vector3.ProjectOnPlane(standAt - P0, Vector3.up).magnitude;
            if (Vector3.Dot(standAt - P0, fwd) < 0f || !walkTo) walk = 0f; // 近すぎる時は下がらない（その場で手を伸ばす）
            float dur = Mathf.Max(Dur, walk / 1.1f + 0.25f);
            CharacterController cc = GetComponent<CharacterController>();
            Animator anim = GetComponentInChildren<Animator>(true);
            Vector3 startPos = transform.position;
            Vector3 endPos = walk > 0.02f ? new Vector3(standAt.x, startPos.y, standAt.z) : startPos;
            V3ShotA(endPos, endPos, fwd, side, orbStart, 0f, out Vector3 posA, out Vector3 lookA);
            Quaternion rotA = Quaternion.LookRotation(lookA - posA, Vector3.up);
            float e = 0f;
            float walkDur = Mathf.Max(0.01f, dur - 0.2f);
            while (e < dur)
            {
                float dt = Dt();
                e += dt;
                float a = Smooth(e / dur);
                transform.rotation = Quaternion.Slerp(bodyFrom, faceOrb, Smooth(e / 0.45f));
                if (walk > 0.02f)
                {
                    float w = Mathf.Clamp01(e / walkDur);
                    float ew = w * w * (3f - 2f * w);
                    Vector3 want = Vector3.Lerp(startPos, endPos, ew);
                    Vector3 delta = want - transform.position; delta.y = 0f;
                    if (cc != null && cc.enabled) cc.Move(delta); else transform.position += delta;
                    // 歩くアニメ（速さは実際に動いている速さ）
                    if (anim != null)
                    {
                        float speed = walk / walkDur * 6f * w * (1f - w) * 1.0f;
                        anim.SetFloat("Speed", w < 1f ? Mathf.Max(0.4f, speed) : 0f);
                        anim.SetFloat("MotionSpeed", 1f);
                    }
                }
                SetCamera(OrbitLerp(camFrom, posA, P0, a), Quaternion.Slerp(camRotFrom, rotA, a), Mathf.Lerp(fovFrom, 38f, a), a);
                yield return null;
            }
            if (anim != null) anim.SetFloat("Speed", 0f);
        }

        /// <summary>A: 斜め横・低め。顔と手と球が一画面に入る。触れる〜絡み付くまで動かさない（ごくゆっくり寄るだけ）。</summary>
        void V3ShotA(Vector3 P, Vector3 P0, Vector3 fwd, Vector3 side, Vector3 orbStart, float t, out Vector3 pos, out Vector3 look)
        {
            Vector3 up = Vector3.up;
            // 球が消えたら（飛びつかれた後）、見る先を主人公へ寄せる（球のぶんの余白を残さない）
            look = Vector3.Lerp(P0 + up * 1.3f, orbStart, Mathf.Lerp(0.42f, 0.1f, Smooth((t - V3TLungeEnd) / 0.7f)));
            pos = SafeCam(look, P0 + fwd * 0.9f + side * 2.5f + up * 1.2f);
            // 4.2 秒までに 7% だけ寄る（止まった画にしない）
            pos = Vector3.Lerp(pos, look, 0.07f * Smooth(t / V3TArmUp));
        }

        /// <summary>
        /// 拍ごとのカメラの振り付け（2026-10-18 本人「カメラの動きも作り込んだ方がいい」）。決めたショットに足すだけ。
        ///  触れて止める間: 手と球へじわっと寄る / ビクッ: カメラも 0.25m 引く / 飛びかかり: 飛ぶ球を目で追う /
        ///  もがく間: 体のまわりを 12° 回る / 腕を上げる: 腕と一緒に持ち上がる / 吸う間: 肩の後ろで -15°→+10° の弧 /
        ///  拳: 0.35m 下がって見上げる
        /// </summary>
        void Choreo(float t, Vector3 P, Vector3 P0, Vector3 up, Vector3 hand, Vector3 orbStart, ref Vector3 pos, ref Vector3 look, ref float fov)
        {
            float TT = DrainRitualTimes.TTouch, TB1 = DrainRitualTimes.TBeat1, TS = DrainRitualTimes.TStartle;
            // 触れて止める間: 手と球の間へ 14% 寄る（ビクッで戻る）
            float touch = Smooth((t - TT) / (TB1 - TT)) * (1f - Smooth((t - TS) / 0.25f));
            Vector3 touchPt = Vector3.Lerp(hand, orbStart, 0.5f);
            pos = Vector3.Lerp(pos, touchPt, 0.14f * touch);
            look = Vector3.Lerp(look, touchPt, 0.25f * touch);
            fov -= 3f * touch;
            // ビクッ: 素早く引いて、ゆっくり戻る
            float rec = Smooth((t - TS) / 0.12f) * (1f - Smooth((t - TS - 0.15f) / 0.8f));
            Vector3 back = (pos - look); back.y = 0f; if (back.sqrMagnitude > 1e-4f) back.Normalize();
            pos += back * 0.25f * rec + up * 0.05f * rec;
            // 飛びかかり: 飛ぶ球（＝手へ）を目で追う
            float lunge = Smooth((t - V3TLunge) / 0.1f) * (1f - Smooth((t - V3TLungeEnd - 0.1f) / 0.5f));
            look = Vector3.Lerp(look, hand, 0.35f * lunge);
            // もがく間: 体のまわりを 12° 回る（手持ちの揺れは別に足す）
            float strug = Smooth((t - V3TLungeEnd) / (DrainRitualTimes.TConvergeEnd - V3TLungeEnd));
            float strugW = 1f - Smooth((t - V3TArmUp) / 0.6f);
            pos = OrbitAround(pos, P, -12f * strug * strugW);
            // 腕を上げる: A→B の回り込みの途中で持ち上がる
            float rise = Mathf.Sin(Mathf.PI * Mathf.Clamp01((t - V3TArmUp) / (V3TGrow + 0.1f - V3TArmUp)));
            pos += up * 0.22f * rise;
            // 吸う間: 肩の後ろで弧を描く
            float sk = Mathf.Clamp01((t - V3TGrow) / (V3TShrink - V3TGrow));
            float skW = Smooth((t - V3TGrow) / 0.4f) * (1f - Smooth((t - V3TShrink) / 0.6f));
            pos = OrbitAround(pos, P, Mathf.Lerp(-15f, 10f, Smooth(sk)) * skW);
            // 拳: 下がって見上げる
            float fist = Smooth((t - DrainRitualTimes.TFist) / 0.7f);
            pos -= up * 0.35f * fist;
            pos.y = Mathf.Max(pos.y, P.y + 0.6f);
            look += up * 0.06f * fist;
            fov += 2f * fist;
        }

        /// <summary>
        /// カット割り（2026-10-18。調べると、1 本の長い回り込みより、ショットの大きさを変えてカットでつなぐ方が感情と動きが読める）。
        /// 1 引き（歩いて触れに行く）→ 2 手と渦のアップ（触れて止める）→ 3 顔のアップ（ドクン・ビクッ）→ 4 引きのアクション（飛びかかられてもがく）
        /// → 5 肩越しの横（腕を妖精へ振り向けて吸う）→ 6 斜め前（渦が閉じる）→ 7 腕のアップ（確かめる）→ 8 下から見上げる（握る）
        /// </summary>
        int CutShot(float t, Vector3 P, Vector3 P0, Vector3 fwd, Vector3 side, Vector3 aimFlat, Vector3 fairyCenter, Vector3 orbStart, Vector3 hand,
            Vector3 posA, Vector3 lookA, Vector3 posC, Vector3 lookC, ref Vector3 pos, ref Vector3 look, ref float fov)
        {
            Vector3 up = Vector3.up;
            Vector3 fwdNow = transform.forward; fwdNow.y = 0f; fwdNow.Normalize();
            Vector3 H = _head != null ? _head.position : P + up * 1.45f;
            Vector3 C = _chest != null ? _chest.position : P + up * 1.25f;
            float TT = DrainRitualTimes.TTouch, TS = DrainRitualTimes.TStartle, TCE = DrainRitualTimes.TConvergeEnd, TF = DrainRitualTimes.TFist;
            // v9 の順: 1 引き（F・渦が変わる）→ 2 顔と上半身（ビクッ）→ 3 横の引き（近づいて、ためらいながら手を伸ばす）→ 4 手と渦（触れる）
            // → 5 引きのアクション（呑まれてもがく）→ 6 横から全身（押さえて踏ん張り、吸う）→ 7 斜め前（息を整える）→ 8 胸から上（腕を確かめる）→ 9 下から（握る）
            if (t < TS) { pos = posA; look = lookA; fov = 40f; return 1; }
            if (t < 1.45f)
            {
                Vector3 lk = Vector3.Lerp(C, H, 0.6f);
                pos = SafeCam(lk, lk + fwd * 1.5f + side * 0.9f - up * 0.05f); look = lk; fov = 36f; return 2;
            }
            if (t < TT - 0.3f)
            {
                Vector3 lk = Vector3.Lerp(P + up * 1.0f, orbStart, 0.4f);
                pos = SafeCam(lk, lk + side * 3.0f - fwd * 0.4f + up * 0.25f);
                pos = Vector3.Lerp(pos, lk, 0.08f * Smooth((t - 1.45f) / (TT - 0.3f - 1.45f))); look = lk; fov = 42f; return 3;
            }
            if (t < V3TLunge)
            {
                Vector3 c = Vector3.Lerp(hand, orbStart, 0.3f);
                pos = SafeCam(c, c + side * 1.55f - fwd * 0.35f + up * 0.18f);
                pos = Vector3.Lerp(pos, c, 0.08f * Smooth((t - (TT - 0.3f)) / 1.2f)); look = c; fov = 32f; return 4;
            }
            if (t < TCE + 0.5f)
            {
                pos = SafeCam(P + up * 1.1f, P0 + fwd * 1.0f + side * 2.9f + up * 0.85f);
                look = Vector3.Lerp(P + up * 1.05f, orbStart, Mathf.Lerp(0.25f, 0f, Smooth((t - V3TLungeEnd) / 0.5f))); fov = 44f; return 5;
            }
            if (t < V3TShrink)
            {
                Vector3 mid = Vector3.Lerp(P + up * 0.95f, Vector3.Lerp(hand, fairyCenter, 0.4f), 0.45f);
                pos = SafeCam(mid, P - aimFlat * 0.35f + side * 3.4f + up * 1.15f);
                pos = OrbitAround(pos, P, Mathf.Lerp(-4f, 6f, Smooth((t - TCE) / (V3TShrink - TCE))));
                look = mid; fov = 50f; return 6;
            }
            if (t < V3TGrant)
            {
                // 膝に手をついて息を整える: 手と膝まで入る全身の斜め前（posC は近すぎて上半身しか映らなかった）
                // 壁に押し戻されて近すぎると頭が切れた → 左右で広い方から撮り、少し広角に
                Vector3 lk = P + up * 0.85f + fwdNow * 0.25f;
                Vector3 c1 = SafeCam(lk, P + fwdNow * 2.2f + side * 1.3f + up * 1.1f);
                Vector3 c2 = SafeCam(lk, P + fwdNow * 2.2f - side * 1.3f + up * 1.1f);
                if (!_shot7SideChosen) { _shot7Side = (c1 - lk).sqrMagnitude >= (c2 - lk).sqrMagnitude ? 1 : -1; _shot7SideChosen = true; }
                pos = _shot7Side > 0 ? c1 : c2; look = lk; fov = 48f; return 7;
            }
            if (t < TF)
            {
                Vector3 lk = Vector3.Lerp(C, H, 0.45f) + fwdNow * 0.15f;
                pos = SafeCam(lk, lk + fwdNow * 1.45f + side * 0.75f + up * 0.05f);
                pos = Vector3.Lerp(pos, lk, 0.07f * Smooth((t - V3TGrant) / (TF - V3TGrant)));
                look = lk; fov = 36f; return 8;
            }
            pos = SafeCam(P + up * 1.3f, P + fwdNow * 1.6f + side * 0.7f + up * 0.62f);
            pos = Vector3.Lerp(pos, P + up * 1.3f, 0.06f * Smooth((t - TF) / 1.2f));
            look = P + up * 1.42f; fov = 38f; return 9;
        }

        static Vector3 OrbitAround(Vector3 pos, Vector3 center, float deg)
        {
            if (Mathf.Abs(deg) < 0.01f) return pos;
            Vector3 c = new Vector3(center.x, pos.y, center.z);
            return c + Quaternion.AngleAxis(deg, Vector3.up) * (pos - c);
        }

        void CamV3(float t, Vector3 P, Vector3 P0, Vector3 fwd, Vector3 side, Vector3 aimFlat, Vector3 fairyCenter,
            Vector3 orbStart, Vector3 hand, out Vector3 camPos, out Quaternion camRot, out float fov)
        {
            Vector3 up = Vector3.up;
            V3ShotA(P, P0, fwd, side, orbStart, t, out Vector3 posA, out Vector3 lookA);
            // B: 左肩の後ろ・少し高め。漏斗が奥へ開いて妖精へ向かうのが読める
            Vector3 lookB = Vector3.Lerp(P0 + up * 1.45f, fairyCenter, 0.6f);
            Vector3 posB = SafeCam(lookB, P0 - aimFlat * 2.5f + side * 1.05f + up * 1.85f);
            posB = Vector3.Lerp(posB, lookB, 0.1f * Smooth((t - V3TEat) / (V3TShrink - V3TEat)));
            // B の終わり: 掌へ寄る（肩越しに掌が見える）→ 拳を握って前を見る
            // C: 渦が収まったら斜め前へ回り、掌を見つめる顔と手を一緒に見せる → 拳を握って前を見る（決意）
            Vector3 fwdNow = transform.forward; fwdNow.y = 0f; fwdNow.Normalize();
            Vector3 lookC = P + up * 1.3f + fwdNow * 0.2f;
            Vector3 posC = SafeCam(lookC, P + fwdNow * 1.55f + side * 1.15f + up * 1.42f);
            posC = Vector3.Lerp(posC, lookC, 0.08f * Smooth((t - V3TGrant) / 2f));

            Vector3 pos, look;
            if (t < V3TArmUp) { pos = posA; look = lookA; fov = 38f; }
            else if (t < V3TGrow + 0.1f)
            {
                // 腕が上がる動きを追いながら、1 回だけ回り込む
                float u = Smooth((t - V3TArmUp) / (V3TGrow + 0.1f - V3TArmUp));
                pos = OrbitLerp(posA, posB, P, u); look = Vector3.Lerp(lookA, lookB, u); fov = Mathf.Lerp(38f, 48f, u);
            }
            else if (t < V3TShrink) { pos = posB; look = lookB; fov = 48f; }
            else
            {
                // 渦が縮み始めたら、主人公のまわりを回って斜め前へ（動きの合間の 2 回目）
                float u = Smooth((t - V3TShrink) / 1.1f);
                pos = OrbitLerp(posB, posC, P, u); look = Vector3.Lerp(lookB, lookC, u); fov = Mathf.Lerp(48f, 36f, u);
            }

            if (_choreo) Choreo(t, P, P0, up, hand, orbStart, ref pos, ref look, ref fov);
            if (_cuts)
            {
                int shot = CutShot(t, P, P0, fwd, side, aimFlat, fairyCenter, orbStart, hand, posA, lookA, posC, lookC, ref pos, ref look, ref fov);
                if (shot != _shot && _camGo != null)
                {
                    // カット: なめらかに寄せず、その場で切り替える
                    _shot = shot; _v2CamInit = true;
                    _v2Pos = pos; _v2Look = look; _v2Fov = fov;
                }
            }

            if (!_v2CamInit && _camGo != null)
            {
                _v2CamInit = true;
                _v2Pos = _camGo.transform.position;
                _v2Look = _v2Pos + _camGo.transform.forward * Vector3.Distance(_v2Pos, look);
                _v2Fov = _cam != null ? _cam.fieldOfView : fov;
            }
            float k = 1f - Mathf.Exp(-Dt() * 6f);
            _v2Pos = Vector3.Lerp(_v2Pos, pos, k);
            _v2Look = Vector3.Lerp(_v2Look, look, k);
            _v2Fov = Mathf.Lerp(_v2Fov, fov, k);
            camPos = _v2Pos;
            camRot = Quaternion.LookRotation(_v2Look - _v2Pos, Vector3.up);
            fov = _v2Fov;
        }

        // ------------------------------------------------------------------ 主人公のクリップ

        void StartClipV3(AnimationClip clip)
        {
            _v3GraphOk = false;
            Animator animator = GetComponentInChildren<Animator>(true);
            if (clip == null || animator == null)
            {
                Debug.LogWarning("[DrainOrbRitualDirector] v3: 主人公のクリップか Animator が無いので、待機のまま進めます。", this);
                return;
            }
            _v3Graph = PlayableGraph.Create("DrainRitualV3");
            _v3Graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime); // 世界を止めている間も動く。時刻は毎フレーム SetTime で決める
            var output = AnimationPlayableOutput.Create(_v3Graph, "Body", animator);
            _v3Mixer = AnimationMixerPlayable.Create(_v3Graph, 2);
            var ctrl = AnimatorControllerPlayable.Create(_v3Graph, animator.runtimeAnimatorController);
            _v3Clip = AnimationClipPlayable.Create(_v3Graph, clip);
            _v3Clip.SetApplyFootIK(false);
            _v3Clip.SetSpeed(0d);
            _v3Graph.Connect(ctrl, 0, _v3Mixer, 0);
            _v3Graph.Connect(_v3Clip, 0, _v3Mixer, 1);
            _v3Mixer.SetInputWeight(0, 1f);
            _v3Mixer.SetInputWeight(1, 0f);
            output.SetSourcePlayable(_v3Mixer);
            _v3Graph.Play();
            _v3GraphOk = true;
        }

        void TickClipV3(float t, float dt)
        {
            if (!_v3GraphOk || !_v3Graph.IsValid())
                return;
            // 頭 0.25 秒で操作中の姿勢から溶かし込み、最後の 0.5 秒で待機へ戻す
            float w = Smooth(t / 0.25f) * (1f - Smooth((t - (V3ClipLength - 0.5f)) / 0.5f));
            _v3Mixer.SetInputWeight(0, 1f - w);
            _v3Mixer.SetInputWeight(1, w);
            _v3Clip.SetTime(Mathf.Min(t, V3ClipLength));
        }

        void StopClipV3()
        {
            if (_v3Graph.IsValid())
                _v3Graph.Destroy();
            _v3GraphOk = false;
        }
    }
}
