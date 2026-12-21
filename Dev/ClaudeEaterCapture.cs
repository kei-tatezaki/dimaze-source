#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// スペルイーターの吸収を、画面と横からのカメラの両方で撮る（2026-11-19、確認用。エディタの Play 中だけ）。
/// 吸収は実時間（unscaled）で動くので、コマ送り（captureFramerate）にはしない。
/// 毎コマの絵をメモリにためて、撮り終わってから書き出す（書きながら撮るとコマが落ちて、0.5 秒の動きが数コマになる）。
/// kind: fairy／soul_fire／soul_ice／none（何も置かない）／custom（CustomSpawn を呼ぶ）。終わると dir/done.txt。
/// kind: projectile（敵の火のウィザードが撃つ火の玉を食べる）／circle（詠唱中の魔法陣を食べる）。押す時刻は「条件が立った時」（pressAt 以降）。
/// 押す条件・ウィザードの出し方・距離は Co の中のコメントを参照。結果の 1 行は LastNote。
/// </summary>
public sealed class ClaudeEaterCapture : MonoBehaviour
{
    public static bool Busy { get; private set; }
    public static Vector3 Home = new Vector3(-2.86f, 0.02f, -0.73f);
    /// <summary>kind = custom のとき、物を置く（引数: プレイヤー、前の向き）。</summary>
    public static System.Action<Transform, Vector3> CustomSpawn;
    /// <summary>物を置く位置（前へ m・右へ m・上へ m）。</summary>
    public static Vector3 SpawnOffset = new Vector3(0.4f, 1.15f, 2.6f);
    /// <summary>押す回数（2 以上なら PressGap 秒おきに押す）。</summary>
    public static int Presses = 1;
    public static float PressGap = 1.2f;
    /// <summary>projectile／circle で、ウィザードを置く距離（Home から前へ m）。ウィザードの適正距離は 4.5〜9m。</summary>
    public static float WizardDist = 7f;
    /// <summary>直近の結果の 1 行（done.txt のあとに読む）。</summary>
    public static string LastNote;
    const string WizardPrefabPath = "Assets/_Project/RogueAI/Characters/Enemies/Wizard/Prefabs/Wizard_Trash_Red.prefab";

    // 吸収成功の記録（PlayerAbsorbState.OnAbsorbSuccess）
    float _pressUnscaled = -1f, _succAt = -1f;
    void OnAbsorbSuccessHandler() { if (_pressUnscaled >= 0f && _succAt < 0f) _succAt = Time.unscaledTime; }

    static void AimSideCam(Transform cam, Vector3 mid, Vector3 right, float dist)
    {
        cam.position = mid + right * dist + Vector3.up * 0.25f;
        cam.LookAt(mid);
    }

    static void PlaceWizard(Transform t, Vector3 pos, Quaternion rot)
    {
        var ag = t.GetComponent<NavMeshAgent>();
        t.rotation = rot;
        if (ag != null && ag.enabled && ag.isOnNavMesh) ag.Warp(pos); else t.position = pos;
    }

    public static string Run(string kind, string dir, float seconds = 2.4f, float pressAt = 1.6f)
    {
        if (!Application.isPlaying) return "not playing";
        if (Busy) return "busy";
        LastNote = "running " + kind;
        GameObject pl = GameObject.FindGameObjectWithTag("Player");
        if (pl == null) return "no player";
        var hole = pl.GetComponentInChildren<PlayerDrainHoleSkill>(true);
        if (hole == null) return "no skill";
        var go = new GameObject("ClaudeEaterCapture");
        var c = go.AddComponent<ClaudeEaterCapture>();
        Busy = true;
        c.StartCoroutine(c.Co(pl, hole, kind, dir, seconds, pressAt));
        return "armed " + kind;
    }

    IEnumerator Co(GameObject pl, PlayerDrainHoleSkill hole, string kind, string dir, float seconds, float pressAt)
    {
        foreach (var o in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)) if (o.GetType().Name == "SystemMenuOverlay") o.enabled = false;
        PlayerInputModeState.ForceClearAllBlocks();
        GameplayGuideDirector.DebugSuppressAll = true;
        if (!DrainHoleGrantState.IsGranted) DrainHoleGrantState.Grant();
        bool pred = kind == "projectile" || kind == "circle";
        // 火のウィザードを探す（シーンに居れば借りる。居なければ後で出す）。借りるものは、下の「遠ざける」から外す
        WizardCombatAI wiz = null;
        bool wizMine = false;
        if (pred)
        {
            foreach (var w in FindObjectsByType<WizardCombatAI>(FindObjectsSortMode.None))
            {
                if (!w.isActiveAndEnabled) continue;
                var wh = w.GetComponent<Health>();
                if (wh != null && wh.IsDead) continue;
                var fb0 = w.GetComponentInChildren<WizardFireBoltAttack>(true);
                if (fb0 == null || !fb0.name.Contains("Fire")) continue;
                wiz = w; break;
            }
        }
        foreach (var v in FindObjectsByType<EnemyCombatVitality>(FindObjectsSortMode.None))
        {
            if (wiz != null && (v.gameObject == wiz.gameObject || v.transform.IsChildOf(wiz.transform))) continue;
            var ag = v.GetComponent<NavMeshAgent>();
            if (ag != null && ag.enabled && (v.transform.position - Home).sqrMagnitude < 30f * 30f) ag.Warp(Home + new Vector3(40f, 0f, 50f));
        }
        foreach (var f in new List<DungeonGen.DrainFairy>(DungeonGen.DrainFairy.All))
            if (f != null && (f.transform.position - Home).sqrMagnitude < 30f * 30f) f.transform.position += new Vector3(60f, 0f, 60f);
        var ph = pl.GetComponent<Health>();
        if (ph != null && !ph.IsDead) ph.ResetHealthToMax();
        var cc = pl.GetComponent<CharacterController>();
        cc.enabled = false; pl.transform.SetPositionAndRotation(Home, Quaternion.identity); cc.enabled = true;

        Directory.CreateDirectory(dir + "/side");
        Directory.CreateDirectory(dir + "/game");
        if (File.Exists(dir + "/done.txt")) File.Delete(dir + "/done.txt");

        // 自前の時計（1 コマの進みを 0.05 秒までに抑える）。カメラを足した直後などの引っかかりで、押す時刻を飛び越えないように
        float clock = 0f;
        while (clock < 1.2f) { clock += Mathf.Min(Time.unscaledDeltaTime, 0.05f); yield return null; }   // カメラが主人公の後ろへ回りきるのを待つ

        Vector3 fwd = pl.transform.forward;   // 体の前（カメラの向きは移した直後だと回っている途中のことがある）
        fwd.y = 0f; fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 at = pl.transform.position + right * SpawnOffset.x + Vector3.up * SpawnOffset.y + fwd * SpawnOffset.z;
        if (kind == "fairy") DungeonGen.DrainFairy.Spawn(at, null, hole, 0.3f);
        else if (kind == "soul_fire") ElementSoulPickup.Spawn(at, ElementKind.Fire);
        else if (kind == "soul_ice") ElementSoulPickup.Spawn(at, ElementKind.Ice);
        else if (kind == "custom" && CustomSpawn != null) CustomSpawn(pl.transform, fwd);

        // ウィザード: Home の真っ直ぐ前（扇の中）に、主人公の方を向けて置く。置いたら敵対にして、自分で詠唱させる（詠唱の強制はしない）
        var log = new System.Text.StringBuilder();
        string earlyFail = null, wizDesc = "none";
        EnemyStance wizStance = null;
        if (pred)
        {
            Vector3 wpos = Home + fwd * WizardDist;
            if (NavMesh.SamplePosition(wpos, out NavMeshHit nh, 4f, NavMesh.AllAreas)) wpos = nh.position;
            else log.Append("warn: wizard pos not on navmesh\n");
            Quaternion wrot = Quaternion.LookRotation(-fwd);
            if (wiz == null)
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(WizardPrefabPath);
                if (prefab == null) earlyFail = "wizard prefab not found: " + WizardPrefabPath;
                else
                {
                    var wgo = Instantiate(prefab, wpos, wrot);
                    wiz = wgo.GetComponent<WizardCombatAI>() ?? wgo.GetComponentInChildren<WizardCombatAI>(true);
                    wizMine = true;
                    if (wiz == null) earlyFail = "no WizardCombatAI on instantiated prefab";
                }
            }
            else PlaceWizard(wiz.transform, wpos, wrot);
            if (wiz != null)
            {
                var fb = wiz.GetComponentInChildren<WizardFireBoltAttack>(true);
                wizDesc = (wizMine ? "instantiated " : "found ") + wiz.gameObject.name + " attack=" + (fb != null ? fb.name : "NONE");
                if (fb == null && earlyFail == null) earlyFail = "wizard has no WizardFireBoltAttack (" + wiz.gameObject.name + ")";
                wizStance = EnemyStance.ResolveIn(wiz);
                if (wizStance != null) { wizStance.MakeHostile(pl.transform, false); wizStance.KeepAggroFor(5f); }
            }
            log.Append("wizard " + wizDesc + " pos=" + (wiz != null ? wiz.transform.position.ToString("F2") : "-") + " stance=" + (wizStance != null) + "\n");
        }

        // 横のカメラ: 主人公と物の間を右から見る
        var camGo = new GameObject("ClaudeEaterSideCam");
        var cam = camGo.AddComponent<Camera>();
        var sideRt = new RenderTexture(960, 540, 24);
        cam.targetTexture = sideRt; cam.fieldOfView = 30f; cam.depth = -50; cam.nearClipPlane = 0.1f;
        Vector3 mid = pl.transform.position + fwd * 1.2f + Vector3.up * 1.15f;   // projectile もここ（口の前の最後の 3m だけを撮る）
        AimSideCam(camGo.transform, mid, right, 4.2f);

        // 画面の絵: 本物のカメラの写し（子に付ける。HUD は写らない。WaitForEndOfFrame はゲーム画面が前に出ていないと回らないので使わない）
        int gw = 800, gh = 450;
        var smallRt = new RenderTexture(gw, gh, 24);
        Camera main = Camera.main;
        GameObject gameCamGo = null;
        if (main != null)
        {
            gameCamGo = new GameObject("ClaudeEaterGameCam");
            gameCamGo.transform.SetParent(main.transform, false);
            var gc = gameCamGo.AddComponent<Camera>();
            gc.CopyFrom(main);
            gc.targetTexture = smallRt; gc.depth = -51;
        }
        var sideTex = new Texture2D(960, 540, TextureFormat.RGB24, false);
        var gameTex = new Texture2D(gw, gh, TextureFormat.RGB24, false);
        var sideFrames = new List<byte[]>();
        var gameFrames = new List<byte[]>();
        var times = new List<float>();

        int pressed = 0;
        float start = pressAt - 0.3f;
        // 条件で押す kind（projectile／circle）の状態
        bool recording = false, teleported = false, sawProj = false, sawCircle = false;
        float pressT = -1f, nextAggro = 0f, minProjDist = float.PositiveInfinity, minCircleDist = float.PositiveInfinity;
        int pressFrame = -1, rejects = 0;
        string via = "", endReason = "", pressInfo = "";
        var projBuf = new List<EnemyRangedProjectile>();
        float hp0 = ph != null ? ph.CurrentHealth : -1f;
        _pressUnscaled = -1f; _succAt = -1f;
        PlayerAbsorbState.OnAbsorbSuccess += OnAbsorbSuccessHandler;
        while (true)
        {
            yield return null;
            clock += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float t = clock;
            if (pred)
            {
                if (earlyFail != null) { endReason = earlyFail; break; }
                if (wiz == null) { endReason = "wizard destroyed"; break; }
                if (wizStance != null && t >= nextAggro) { nextAggro = t + 0.4f; wizStance.MakeHostile(pl.transform, false); wizStance.KeepAggroFor(5f); }
                MagicCircleController circ = MagicCircleController.TryGet(wiz.transform);
                bool circVis = circ != null && circ.IsVisible;
                Vector3 hand = hole.HandWorldPosition;
                float biteR = hole.AutoAimBiteRadius;
                float dProj = float.PositiveInfinity;
                EnemyRangedProjectile.CopyActiveThreats(projBuf);
                foreach (var pr in projBuf) dProj = Mathf.Min(dProj, (pr.transform.position - hand).magnitude);
                if (projBuf.Count > 0) sawProj = true;
                minProjDist = Mathf.Min(minProjDist, dProj);
                if (circVis) { sawCircle = true; minCircleDist = Mathf.Min(minCircleDist, (circ.CenterWorld - hand).magnitude); }

                // 魔法陣が出たら、主人公を陣の手前 約 1.0m（口の届く範囲の内）へ移して陣の方を向ける。陣は体の前に出るので、体ではなく陣から測る
                if (kind == "circle" && !teleported && circVis)
                {
                    teleported = true;
                    Vector3 cpos = circ.CenterWorld;
                    float handUp = hand.y - pl.transform.position.y;
                    float d3 = Mathf.Clamp(biteR - 0.5f, 0.8f, 2.6f);   // 口の届く範囲の内で、できるだけ離れて立つ（陣の真下に立つと魔法使いにめり込む）
                    float dy = cpos.y - (pl.transform.position.y + handUp);
                    float hz = Mathf.Sqrt(Mathf.Max(0.04f, d3 * d3 - dy * dy));
                    Vector3 stand = cpos - fwd * hz; stand.y = pl.transform.position.y;
                    cc.enabled = false; pl.transform.SetPositionAndRotation(stand, Quaternion.LookRotation(fwd)); cc.enabled = true;
                    Physics.SyncTransforms();
                    Vector3 hand2 = stand + Vector3.up * handUp;
                    float sep = (cpos - hand2).magnitude;
                    AimSideCam(camGo.transform, Vector3.Lerp(hand2, cpos, 0.5f), right, Mathf.Max(4.2f, sep * 1.1f));
                    log.Append("teleport t=" + t.ToString("0.000") + " circle=" + cpos.ToString("F2") + " stand=" + stand.ToString("F2") + " d3=" + d3.ToString("0.00") + " horiz=" + hz.ToString("0.00") + " biteR=" + biteR.ToString("0.00") + "\n");
                }
                if (!recording)
                {
                    if (kind == "projectile") recording = dProj < 6f;
                    else recording = teleported;
                }

                if (pressed == 0 && t >= pressAt && (kind == "projectile" || teleported))
                {
                    bool go = false;
                    var src = hole.AutoAimSource;
                    if (kind == "projectile")
                    {
                        if (hole.HasAutoAimTarget && src is EnemyRangedProjectile) { go = true; via = "autoaim"; }
                        else if (dProj <= biteR + 0.4f) { go = true; via = "dist"; }
                    }
                    else
                    {
                        if (hole.HasAutoAimTarget && src is EnemySkillRewardOnDeath) { go = true; via = "autoaim"; }
                        else if (circVis && (circ.CenterWorld - hand).magnitude <= biteR + 0.3f) { go = true; via = "dist"; }
                    }
                    if (go)
                    {
                        bool has = hole.HasAutoAimTarget;
                        bool began = hole.TryBeginCharge();
                        if (began)
                        {
                            pressed = 1; pressT = t; _pressUnscaled = Time.unscaledTime; pressFrame = times.Count;
                            pressInfo = "via=" + via + " has=" + has + " src=" + (src != null ? src.GetType().Name : "null")
                                + " dProj=" + (float.IsInfinity(dProj) ? "-" : dProj.ToString("0.00"))
                                + " dCircle=" + (circVis ? (circ.CenterWorld - hand).magnitude.ToString("0.00") : "-")
                                + " dWizard=" + (wiz.transform.position - hand).magnitude.ToString("0.00") + " biteR=" + biteR.ToString("0.00");
                            log.Append("press1 t=" + t.ToString("0.000") + " frame=" + pressFrame + " " + pressInfo + " begin=True\n");
                        }
                        else if (rejects++ < 3) log.Append("press rejected t=" + t.ToString("0.000") + " via=" + via + " (TryBeginCharge=false, retry)\n");
                    }
                }
            }
            else if (pressed < Presses && t >= pressAt + pressed * PressGap)
            {
                pressed++;
                log.Append("press" + pressed + " t=" + t.ToString("0.000") + " frame=" + times.Count + " has=" + hole.HasAutoAimTarget
                    + " src=" + (hole.AutoAimSource != null ? hole.AutoAimSource.name + " d=" + (hole.AutoAimPoint - hole.HandWorldPosition).magnitude.ToString("0.00") : "-")
                    + " bite=" + hole.AutoAimBiteRadius.ToString("0.0") + " suck=" + hole.AutoAimSuctionRadius.ToString("0.0")
                    + " souls=" + ElementSoulPickup.Active.Count
                    + " begin=" + hole.TryBeginCharge() + "\n");
            }
            bool rec = pred ? (recording && (pressT < 0f || t <= pressT + seconds)) : t >= start;
            if (rec && sideFrames.Count < 600)
            {
                // 読み戻しは非同期（その場で読むと 1 コマ 60ms かかって、0.5 秒の動きが数コマになった）
                int idx = times.Count;
                times.Add(t);   // 書き出すときに、押した時刻からの差にする
                sideFrames.Add(null);
                gameFrames.Add(null);
                UnityEngine.Rendering.AsyncGPUReadback.Request(sideRt, 0, TextureFormat.RGB24, r => { if (!r.hasError) sideFrames[idx] = r.GetData<byte>().ToArray(); });
                UnityEngine.Rendering.AsyncGPUReadback.Request(smallRt, 0, TextureFormat.RGB24, r => { if (!r.hasError) gameFrames[idx] = r.GetData<byte>().ToArray(); });
            }
            if (pred)
            {
                if (pressT < 0f)
                {
                    if (t >= pressAt + 8f)
                    {
                        endReason = "timeout 8s: no press. sawProj=" + sawProj + " sawCircle=" + sawCircle + " teleported=" + teleported
                            + " minProjDist=" + (float.IsInfinity(minProjDist) ? "-" : minProjDist.ToString("0.00"))
                            + " minCircleDist=" + (float.IsInfinity(minCircleDist) ? "-" : minCircleDist.ToString("0.00"))
                            + " hasAim=" + hole.HasAutoAimTarget + " aimSrc=" + (hole.AutoAimSource != null ? hole.AutoAimSource.GetType().Name : "null")
                            + " wizDist=" + (wiz != null ? (wiz.transform.position - hole.HandWorldPosition).magnitude.ToString("0.00") : "-");
                        break;
                    }
                }
                else if (t >= pressT + Mathf.Max(seconds, 1.6f)) break;   // 成功の判定（1.5 秒）まで見る
            }
            else if (t >= pressAt + (Presses - 1) * PressGap + seconds) break;
        }
        PlayerAbsorbState.OnAbsorbSuccess -= OnAbsorbSuccessHandler;

        float waitEnd = Time.unscaledTime + 0.5f;
        while (Time.unscaledTime < waitEnd) yield return null;   // 読み戻しが終わるのを待つ
        for (int i = 0; i < sideFrames.Count; i++)
        {
            if (sideFrames[i] != null && sideFrames[i].Length == 960 * 540 * 3)
            {
                sideTex.LoadRawTextureData(sideFrames[i]); sideTex.Apply();
                File.WriteAllBytes(dir + "/side/f" + i.ToString("000") + ".jpg", sideTex.EncodeToJPG(88));
            }
            if (gameFrames[i] != null && gameFrames[i].Length == gw * gh * 3)
            {
                gameTex.LoadRawTextureData(gameFrames[i]); gameTex.Apply();
                File.WriteAllBytes(dir + "/game/f" + i.ToString("000") + ".jpg", gameTex.EncodeToJPG(88));
            }
            log.Append(i.ToString("000") + " " + (times[i] - (pred && pressT >= 0f ? pressT : pressAt)).ToString("0.000") + "\n");
        }
        string note = kind;
        if (pred)
        {
            bool ok = _succAt >= 0f && _pressUnscaled >= 0f && _succAt - _pressUnscaled <= 1.5f;
            float hp1 = ph != null ? ph.CurrentHealth : -1f;
            string head = "wizard=" + wizDesc + "\n" + (pressT >= 0f ? "pressed frame=" + pressFrame + " " + pressInfo : "NOT pressed: " + endReason)
                + "\nabsorbSuccess=" + ok + (_succAt >= 0f && _pressUnscaled >= 0f ? " dt=" + (_succAt - _pressUnscaled).ToString("0.00") : "")
                + " playerHP " + hp0.ToString("0") + "->" + hp1.ToString("0") + "\n";
            log.Insert(0, head);
            note += ": " + (pressT >= 0f ? "pressed(" + via + ") frame=" + pressFrame : "NO PRESS (" + endReason + ")") + " success=" + ok + " " + wizDesc;
        }
        LastNote = note;
        File.WriteAllText(dir + "/times.txt", log.ToString());
        if (wizMine && wiz != null) Destroy(wiz.gameObject);   // 自分で出したウィザードだけ片付ける
        Destroy(camGo);
        if (gameCamGo != null) Destroy(gameCamGo);
        sideRt.Release(); smallRt.Release();
        Destroy(sideRt); Destroy(smallRt); Destroy(sideTex); Destroy(gameTex);
        File.WriteAllText(dir + "/done.txt", "frames=" + sideFrames.Count);
        Busy = false;
        Destroy(gameObject);
    }
}
#endif
