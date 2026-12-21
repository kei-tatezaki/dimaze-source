using System.IO;
using DungeonGen;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonGen.EditorTools
{
    /// <summary>
    /// 撮影ラン（<see cref="VideoShootRun"/>）の入口（2026-10-31）。
    ///   1. セーブ（saves_demo_editor）を控える
    ///   2. PersistentBootstrap ＋ DungeonScene を開いて再生（新しいランで 1 層から）
    ///   3. 再生を止めたら撮影ランを切り、セーブを元に戻す（遊んだ結果は残らない）
    /// 設定はメニュー「撮影ランの設定を開く」（Resources/VideoShoot/VideoShootRunConfig）。
    /// </summary>
    [InitializeOnLoad]
    public static class VideoShootLauncher
    {
        const string KeyBackup = "DIMAZE.VideoShoot.BackupActive";
        const string SaveFolder = "saves_demo_editor";
        const string BackupFolder = "saves_demo_editor_videoshoot_backup";
        const string BootstrapScene = "Assets/_Project/RogueAI/Scenes/Boot/PersistentBootstrap.unity";
        const string DungeonScenePath = "Assets/_Project/RogueAI/Scenes/Gameplay/DungeonScene.unity";
        public const string ConfigPath = "Assets/_Project/RogueAI/Environment/Dungeon/Resources/VideoShoot/VideoShootRunConfig.asset";

        static VideoShootLauncher()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                SessionState.SetBool(VideoShootRun.SessionKey, false);
                if (SessionState.GetBool(KeyBackup, false))
                    RestoreSaves();
            }
        }

        [MenuItem("DIMAZE/撮影/撮影ランで遊ぶ（1〜4層ランダム・5層マジャーク）", priority = 0)]
        static void Launch()
        {
            if (AssetDatabase.LoadAssetAtPath<VideoShootRunConfig>(ConfigPath) == null)
            {
                Debug.LogError("[撮影ラン] 設定が見つかりません: " + ConfigPath);
                return;
            }

            if (!EnsureScenesOpen())
                return;
            if (!BackupSaves())
                return;

            SessionState.SetBool(VideoShootRun.SessionKey, true);
            Debug.Log("[撮影ラン] 再生します。止めるとセーブは元に戻ります。F1 で UI を消せます。");
            EditorApplication.isPlaying = true;
        }

        [MenuItem("DIMAZE/撮影/撮影ランで遊ぶ（1〜4層ランダム・5層マジャーク）", true)]
        static bool CanLaunch() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("DIMAZE/撮影/撮影ランの設定を開く", priority = 1)]
        static void OpenConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<VideoShootRunConfig>(ConfigPath);
            if (config != null)
            {
                Selection.activeObject = config;
                EditorGUIUtility.PingObject(config);
            }
        }

        static bool EnsureScenesOpen()
        {
            bool hasBoot = false, hasDungeon = false;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded)
                    continue;
                hasBoot |= s.path == BootstrapScene;
                hasDungeon |= s.path == DungeonScenePath;
            }

            if (hasBoot && hasDungeon && SceneManager.sceneCount == 2)
                return true;

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return false;

            EditorSceneManager.OpenScene(BootstrapScene, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(DungeonScenePath, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(SceneManager.GetSceneByPath(BootstrapScene));
            return true;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode)
                return;
            if (SessionState.GetBool(VideoShootRun.SessionKey, false))
                Debug.Log("[撮影ラン] 終了しました。");
            SessionState.SetBool(VideoShootRun.SessionKey, false);
            if (SessionState.GetBool(KeyBackup, false))
                RestoreSaves();
        }

        // ---------------------------------------------------------------- セーブの控え

        static string Root => Application.persistentDataPath;

        static bool BackupSaves()
        {
            string src = Path.Combine(Root, SaveFolder);
            string dst = Path.Combine(Root, BackupFolder);
            if (SessionState.GetBool(KeyBackup, false) && Directory.Exists(dst))
                return true; // 前回の控えが残っている（戻す前に落ちた）: 上書きしない
            try
            {
                if (Directory.Exists(dst))
                    Directory.Delete(dst, true);
                Directory.CreateDirectory(dst);
                if (Directory.Exists(src))
                {
                    foreach (string f in Directory.GetFiles(src))
                        File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                }

                SessionState.SetBool(KeyBackup, true);
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogError("[撮影ラン] セーブを控えられなかったので止めます: " + e.Message);
                return false;
            }
        }

        static void RestoreSaves()
        {
            string src = Path.Combine(Root, BackupFolder);
            string dst = Path.Combine(Root, SaveFolder);
            if (!Directory.Exists(src))
            {
                SessionState.SetBool(KeyBackup, false);
                return;
            }

            try
            {
                Directory.CreateDirectory(dst);
                foreach (string f in Directory.GetFiles(dst))
                {
                    if (!File.Exists(Path.Combine(src, Path.GetFileName(f))))
                        File.Delete(f);
                }

                foreach (string f in Directory.GetFiles(src))
                    File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                SessionState.SetBool(KeyBackup, false);
                Debug.Log("[撮影ラン] セーブを再生前の状態に戻しました。");
            }
            catch (System.Exception e)
            {
                Debug.LogError("[撮影ラン] セーブを戻せませんでした。控えは " + src + " に残っています: " + e.Message);
            }
        }
    }
}
