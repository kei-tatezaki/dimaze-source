using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 実際に再生して、1 層で起きることを確かめる通しテスト（1 本あたり 30〜60 秒）。
///
/// ・始める前にセーブを退避し、終わったら戻す（遊んでいるセーブは壊さない）。
/// ・DungeonRunController の開始層を一時的に 1 層（0）にして、終わったら -1 に戻す。シーンは保存しない。
/// ・エディタで開いているシーン（PersistentBootstrap + DungeonScene）のまま再生する。
/// </summary>
[Category("Play")]
public class PlaySceneTests
{
    const string BootstrapScene = "Assets/_Project/RogueAI/Scenes/Boot/PersistentBootstrap.unity";
    const string DungeonScenePath = "Assets/_Project/RogueAI/Scenes/Gameplay/DungeonScene.unity";

    static string SaveDir => Path.Combine(Application.persistentDataPath, "saves_demo_editor");
    static string BackupDir => Path.Combine(Application.temporaryCachePath, "dimaze_test_saves");

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        if (Directory.Exists(BackupDir))
            Directory.Delete(BackupDir, true);
        Directory.CreateDirectory(BackupDir);
        if (Directory.Exists(SaveDir))
            foreach (string f in Directory.GetFiles(SaveDir))
                File.Copy(f, Path.Combine(BackupDir, Path.GetFileName(f)), true);
        // テストの実行中は空のシーンに切り替わっているので、ゲームのシーンを開き直してから再生する。
        // （テストが終わると、テストランナーが元のシーン構成に戻す）
        EditorSceneManager.OpenScene(BootstrapScene, OpenSceneMode.Single);
        EditorSceneManager.OpenScene(DungeonScenePath, OpenSceneMode.Additive);
        SetStartDepth(0);
        yield return new EnterPlayMode();
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (Application.isPlaying)
            yield return new ExitPlayMode();
        if (Directory.Exists(BackupDir))
        {
            Directory.CreateDirectory(SaveDir);
            foreach (string f in Directory.GetFiles(SaveDir))
                File.Delete(f);
            foreach (string f in Directory.GetFiles(BackupDir))
                File.Copy(f, Path.Combine(SaveDir, Path.GetFileName(f)), true);
        }
        SetStartDepth(-1);
        // 開始層を戻したので、シーンに変更は残っていない。保存を求められないよう汚れ印を外す。
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            if (scene.path != DungeonScenePath || !scene.isDirty)
                continue;
            MethodInfo clear = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (clear != null)
                clear.Invoke(null, new object[] { scene });
        }
    }

    static void SetStartDepth(int depth)
    {
        foreach (var c in Resources.FindObjectsOfTypeAll<DungeonRunController>())
        {
            if (EditorUtility.IsPersistent(c))
                continue;
            var so = new SerializedObject(c);
            so.FindProperty("debugStartDepthOverride").intValue = depth;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    // ------------------------------------------------------------ 共通

    /// <summary>層に入って、到着演出が終わり、操作できるまで待つ。</summary>
    static IEnumerator WaitForFloorReady(float timeout = 60f)
    {
        float end = Time.realtimeSinceStartup + timeout;
        while (Time.realtimeSinceStartup < end)
        {
            if (GameObject.FindGameObjectWithTag("Player") != null && PlayerSkillRegistry.FindPlayerInstance() != null)
            {
                DrainHoleGrantState.RestoreFromSave();
                if (!FloorTitleCard.IsIntroPending && !KeyRevealShot.IsPlaying && !PlayerInputModeState.IsCinematicBlockActive)
                    yield break;
            }
            yield return null;
        }
        Assert.Fail("層に入れなかった（" + timeout + " 秒）"
            + $" player={GameObject.FindGameObjectWithTag("Player") != null}"
            + $" reg={PlayerSkillRegistry.FindPlayerInstance() != null}"
            + $" intro={FloorTitleCard.IsIntroPending} key={KeyRevealShot.IsPlaying}"
            + $" cine={PlayerInputModeState.IsCinematicBlockActive}"
            + $" scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}");
    }

    static IEnumerator WaitSeconds(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end)
            yield return null;
    }

    static PlayerSkillDefinition LoadSkill(string assetName)
    {
        foreach (string guid in AssetDatabase.FindAssets(assetName + " t:PlayerSkillDefinition"))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(p) == assetName)
                return AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(p);
        }
        Assert.Fail(assetName + " が見つからない");
        return null;
    }

    static int ReactionMarks(Transform enemy)
    {
        int n = 0;
        foreach (Transform t in enemy.GetComponentsInChildren<Transform>(true))
            if (t.name.Contains("Confused") || t.name.Contains("Glitch"))
                n++;
        return n;
    }

    // ------------------------------------------------------------ テスト

    [UnityTest]
    public IEnumerator ゴロツキの魔法陣を吸うと_覚えてすぐ撃てる_隣の敵は反応しない()
    {
        yield return WaitForFloorReady();
        PlayerSkillRegistry reg = PlayerSkillRegistry.FindPlayerInstance();
        reg.ResetAllSkills();
        PlayerMana.ResetToZero();

        var spins = Object.FindObjectsByType<EnemyTelegraphedSpinCharge>(FindObjectsSortMode.None);
        Assert.GreaterOrEqual(spins.Length, 2, "1 層にゴロツキが 2 体以上いる前提");
        Transform target = spins[0].transform;
        Transform other = spins[1].transform;

        // 魔法陣を吸ったのと同じ通知（EnemyTelegraphedSpinCharge.TryAbsorbWindCircle と同じ呼び方）
        PlayerAbsorbState.NotifyAbsorbSuccess(target, "SpinCharge", spins[0], AbsorbKind.Circle);
        yield return null;

        PlayerSkillDefinition wind = LoadSkill("Skill_WindRush");
        Assert.GreaterOrEqual(reg.FindSlotIndexBySkillId(wind.skillId), 0, "突風突進を覚えている");
        Assert.GreaterOrEqual(PlayerMana.Current + 0.001f, wind.ManaUnit, "1 発ぶんの魔力が入っている");
        Assert.IsTrue(reg.CheckCanCastSkill(wind).CanUse, "すぐ撃てる: " + reg.CheckCanCastSkill(wind).Reason);
        Assert.Greater(ReactionMarks(target), 0, "吸われた敵は反応する");
        Assert.AreEqual(0, ReactionMarks(other), "隣の敵は反応しない");
    }

    [UnityTest]
    public IEnumerator あふれるとHPが減り_1で止まる()
    {
        yield return WaitForFloorReady();
        bool savedRules = PlayerMana.NoHoardRules;
        PlayerMana.NoHoardRules = false;   // あふれの決まりを確かめるので、溜め込ませない決まりは切る
        var hp = GameObject.FindGameObjectWithTag("Player").GetComponent<Health>();
        hp.ResetHealthToMax();
        float full = hp.CurrentHealth;

        PlayerMana.Set(PlayerMana.MaxStorable, PlayerMana.Reason.Debug);
        yield return WaitSeconds(1.5f);
        Assert.Less(hp.CurrentHealth, full, "あふれている間は HP が減る");

        hp.TakeDamageIgnoringDefense(hp.CurrentHealth - 3f);
        PlayerMana.Set(PlayerMana.MaxStorable, PlayerMana.Reason.Debug);
        yield return WaitSeconds(3f);
        Assert.IsFalse(hp.IsDead, "あふれだけでは死なない");
        Assert.GreaterOrEqual(hp.CurrentHealth, 1f, "HP は 1 で止まる");
        Assert.Less(PlayerMana.Current, PlayerMana.MaxStorable, "あふれた分は漏れて減る");
        PlayerMana.ResetToZero();
        PlayerMana.NoHoardRules = savedRules;
    }

    [UnityTest]
    public IEnumerator 死んで起き上がると_スキルは残り_魔力は0()
    {
        yield return WaitForFloorReady();
        PlayerSkillRegistry reg = PlayerSkillRegistry.FindPlayerInstance();
        PlayerSkillDefinition wind = LoadSkill("Skill_WindRush");
        reg.ForceLearnSkill(wind);
        PlayerMana.Set(60f, PlayerMana.Reason.Debug);

        var hp = GameObject.FindGameObjectWithTag("Player").GetComponent<Health>();
        hp.TakeDamageIgnoringDefense(999999f);

        // 死亡画面が出るまで待って「起き上がる」を押す
        float end = Time.realtimeSinceStartup + 20f;
        while (Time.realtimeSinceStartup < end && GameOverSequenceController.Instance == null)
            yield return null;
        Assert.IsNotNull(GameOverSequenceController.Instance, "死亡画面が出ない");
        yield return WaitSeconds(7f);
        typeof(GameOverSequenceController)
            .GetMethod("OnRetryPressed", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(GameOverSequenceController.Instance, null);

        yield return WaitSeconds(3f);
        yield return WaitForFloorReady(90f);
        reg = PlayerSkillRegistry.FindPlayerInstance();
        Assert.GreaterOrEqual(reg.FindSlotIndexBySkillId(wind.skillId), 0, "覚えたスキルは残る");
        Assert.AreEqual(0f, PlayerMana.Current, 0.001f, "魔力は 0 に戻る");
    }
}
