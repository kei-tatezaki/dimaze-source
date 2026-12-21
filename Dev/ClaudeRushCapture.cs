#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 突進の動きを、横からのカメラと画面の両方で連番に撮る（2026-11-19、確認用。エディタの Play 中だけ）。
/// 1 コマ = 1/60 秒で進める（Time.captureFramerate）。技の絵の時計も同じ刻みに合わせる（SkillPlayablePlayer.DebugClock）。
/// scenario: kill（倒す）／bounce（倒しきれない）／whiff（空振り）。終わると dir/done.txt を書く。
/// </summary>
public static class ClaudeRushCapture
{
    public static bool Busy { get; private set; }
    public static Vector3 Home = new Vector3(-2.86f, 0.02f, -0.73f);

    /// <summary>true: 撮る前に、右手の武器を見本の鉄の剣に替える（剣の持ち方を見る用。見た目だけ）。</summary>
    public static bool MockSword;

    static void EnsureMockSword(GameObject pl)
    {
        // まず本物の鉄の剣を装備する（見本の剣は持ち方が本物と違い、籠手を拾うと位置もずれた。2026-11-19）
        ItemBox box = ItemBox.ResolveInstance();
        if (box != null)
        {
            if (string.IsNullOrEmpty(box.GetEquippedWeaponItemId()))
                box.TryEquipWeaponDirectIfHandEmpty("iron_Sword", (ItemRarity)0, 0, "");
            if (!string.IsNullOrEmpty(box.GetEquippedWeaponItemId())) return;
        }
        Transform wp = null;
        foreach (var t in pl.GetComponentsInChildren<Transform>(true)) if (t.name == "WeaponPosition") wp = t;
        if (wp == null) return;
        // 途中で拾った武器（最初のゴロツキの籠手など）が手に出てくるので、毎回ほかを隠す
        bool has = false;
        for (int i = 0; i < wp.childCount; i++)
        {
            Transform c = wp.GetChild(i);
            if (c.name == "ClaudeMockSword") { has = true; if (c.GetSiblingIndex() != 0) c.SetAsFirstSibling(); }
            else if (c.gameObject.activeSelf) c.gameObject.SetActive(false);
        }
        if (has) return;
        var sp = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Items/Prefabs/Equippables/iron_Sword.prefab");
        if (sp == null) return;
        GameObject s = WeaponEquipAnchor.SpawnAtWeaponPosition(wp, sp, 0.5f);
        if (s == null) return;
        s.name = "ClaudeMockSword"; s.transform.SetAsFirstSibling();
        foreach (var col in s.GetComponentsInChildren<Collider>(true)) col.enabled = false;
    }

    /// <summary>kill → bounce → whiff を続けて撮る。全部終わると baseDir/alldone.txt。</summary>
    public static string RunAll(string baseDir, int frames = 130, bool gameView = true)
    {
        if (!EditorApplication.isPlaying) return "not playing";
        string[] sc = { "whiff", "bounce", "kill" };   // kill は最後（倒すと籠手を拾って構えと剣の向きが変わり、後の絵が当てにならなくなる）
        int i = 0, idle = 0;
        if (File.Exists(baseDir + "/alldone.txt")) File.Delete(baseDir + "/alldone.txt");
        string first = Run(sc[0], baseDir + "/" + sc[0], frames, "Skill_PlainRush", gameView);
        if (!first.StartsWith("armed")) return first;
        EditorApplication.CallbackFunction cb = null;
        cb = () =>
        {
            if (!EditorApplication.isPlaying) { EditorApplication.update -= cb; return; }
            if (Busy) { idle = 0; return; }
            if (++idle < 90) return;
            i++; idle = 0;
            if (i >= sc.Length) { File.WriteAllText(baseDir + "/alldone.txt", "ok"); EditorApplication.update -= cb; return; }
            Run(sc[i], baseDir + "/" + sc[i], frames, "Skill_PlainRush", gameView);
        };
        EditorApplication.update += cb;
        return first;
    }

    public static string Run(string scenario, string dir, int frames = 150, string skillName = "Skill_PlainRush", bool gameView = true)
    {
        if (!EditorApplication.isPlaying) return "not playing";
        if (Busy) return "busy";
        GameObject pl = GameObject.FindGameObjectWithTag("Player");
        if (pl == null) return "no player";
        foreach (var o in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)) if (o.GetType().Name == "SystemMenuOverlay") o.enabled = false;
        PlayerInputModeState.ForceClearAllBlocks();
        GameplayGuideDirector.DebugSuppressAll = true;
        PlayerSpinChargeSkill spin = pl.GetComponent<PlayerSwordQiSkill>().GetOrCreateSpinChargeDriver();
        string[] guids = AssetDatabase.FindAssets(skillName + " t:PlayerSkillDefinition");
        if (guids.Length == 0) return "no skill " + skillName;
        var skill = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(AssetDatabase.GUIDToAssetPath(guids[0]));
        var list = new List<EnemyCombatVitality>();
        foreach (var v in Object.FindObjectsByType<EnemyCombatVitality>(FindObjectsSortMode.None))
            if (v.name == "ゴロツキ(Clone)" && !v.GetComponent<Health>().IsDead) list.Add(v);
        foreach (var v in list) { var ag = v.GetComponent<NavMeshAgent>(); if (ag != null && ag.enabled) ag.Warp(Home + new Vector3(40f, 0f, 50f)); }
        if (scenario != "whiff")
        {
            if (list.Count == 0) return "no gorotsuki left";
            list[0].GetComponent<NavMeshAgent>().Warp(Home + Vector3.forward * 3.4f);
            if (scenario == "kill") list[0].GetComponent<Health>().SetVitality(20f, 240f);
            else list[0].GetComponent<Health>().SetVitality(9000f, 9000f);   // 跳ね返り: 剣を持つと一撃で倒れてしまうので、必ず生き残らせる
        }
        // 撮っている間に倒されないよう、体力を満タンに（エディタのセーブは体力が減っていることがある）
        var ph = pl.GetComponent<Health>();
        if (ph != null && !ph.IsDead) ph.ResetHealthToMax();
        if (ph != null && ph.IsDead) return "player is dead";
        if (MockSword) EnsureMockSword(pl);
        var cc = pl.GetComponent<CharacterController>();
        cc.enabled = false; pl.transform.SetPositionAndRotation(Home, Quaternion.identity); cc.enabled = true;

        Directory.CreateDirectory(dir + "/side");
        if (gameView) Directory.CreateDirectory(dir + "/game");
        if (File.Exists(dir + "/done.txt")) File.Delete(dir + "/done.txt");
        var camGo = new GameObject("ClaudeSideCam");
        var cam = camGo.AddComponent<Camera>();
        var rt = new RenderTexture(960, 540, 24);
        cam.targetTexture = rt; cam.fieldOfView = 34f; cam.depth = -50; cam.nearClipPlane = 0.1f;
        var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
        int frame = 0;
        Busy = true;
        Time.captureFramerate = 60;
        SkillPlayablePlayer.DebugClock = () => frame / 60f;
        SkillPlayablePlayer.DebugClockDelta = () => 1f / 60f;
        EditorApplication.CallbackFunction cb = null;
        System.Action finish = () =>
        {
            Time.captureFramerate = 0;
            SkillPlayablePlayer.DebugClock = null; SkillPlayablePlayer.DebugClockDelta = null;
            if (camGo != null) Object.Destroy(camGo);
            rt.Release(); Object.Destroy(rt); Object.Destroy(tex);
            Busy = false;
            EditorApplication.update -= cb;
        };
        cb = () =>
        {
            if (!EditorApplication.isPlaying) { finish(); return; }
            frame++;
            if (MockSword) EnsureMockSword(pl);
            camGo.transform.position = pl.transform.position + new Vector3(5.2f, 1.1f, 1.0f);
            camGo.transform.LookAt(pl.transform.position + new Vector3(0f, 0.85f, 0.8f));
            if (frame == 20) spin.TryBeginFreeDash(skill);
            if (frame >= 14 && frame < 14 + frames)
            {
                string n = (frame - 14).ToString("000");
                if (gameView) ScreenCapture.CaptureScreenshot(dir + "/game/f" + n + ".png");
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(dir + "/side/f" + n + ".jpg", tex.EncodeToJPG(90));
            }
            if (frame == 14 + frames - 1) File.WriteAllText(dir + "/log.txt", "hp=" + (ph != null ? ph.CurrentHealth.ToString() : "?") + " dead=" + (ph != null && ph.IsDead) + " pos=" + pl.transform.position);
            if (frame >= 14 + frames) { File.WriteAllText(dir + "/done.txt", "ok"); finish(); }
        };
        EditorApplication.update += cb;
        return "armed " + scenario + " goro=" + list.Count;
    }
}
#endif
