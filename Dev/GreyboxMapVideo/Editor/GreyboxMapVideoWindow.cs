// 動画用の「初期のマップ生成」の窓（メニュー DIMAZE/動画/初期のマップ生成（箱））
using UnityEditor;
using UnityEngine;

namespace DimazeDev.GreyboxMapVideo
{
    public class GreyboxMapVideoWindow : EditorWindow
    {
        [SerializeField] int runSeed = 12345;
        [SerializeField] int depth;
        [SerializeField] bool oblique = true;
        [SerializeField] bool toReal = true;
        string status = "";

        [MenuItem("DIMAZE/動画/初期のマップ生成（箱）")]
        static void Open()
        {
            var w = GetWindow<GreyboxMapVideoWindow>("初期のマップ生成");
            w.minSize = new Vector2(360, 420);
        }

        void OnGUI()
        {
            bool playing = EditorApplication.isPlaying;
            EditorGUILayout.HelpBox(playing
                    ? "Play 中: ゲームの層と完全に同じ間取りで作ります。今プレイ中の層と同じ種なら、その層（本物の敵つき）を使い、敵の位置に Capsule を立てます。"
                    : "止まっている時は、ゲームの層と間取りが少しずれることがあります（部屋のスクリプトが Play 中にだけ動くため）。DungeonScene を Play してから使うのがおすすめです。",
                playing ? MessageType.Info : MessageType.Warning);

            EditorGUILayout.LabelField("種と層", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                runSeed = EditorGUILayout.IntField("種（ランの種）", runSeed);
                if (GUILayout.Button("ランダム", GUILayout.Width(64)))
                    runSeed = Random.Range(1, int.MaxValue);
            }

            using (new EditorGUI.DisabledScope(!playing))
            {
                if (GUILayout.Button("今プレイ中の層の種を入れる"))
                {
                    int s = GreyboxMapVideo.CurrentRunSeed();
                    if (s != 0)
                    {
                        runSeed = s;
                        depth = 0;
                        GUI.FocusControl(null);
                    }
                }
            }

            using (new EditorGUI.DisabledScope(!playing))
            {
                if (GUILayout.Button("この種でゲームの層を作り直す（敵つきで撮れる）"))
                {
                    status = GreyboxMapVideo.RegenerateGameWithSeed(runSeed);
                    depth = 0;
                }
            }

            depth = Mathf.Max(0, EditorGUILayout.IntField("層（0 = 1 階）", depth));

            EditorGUILayout.Space();
            if (GUILayout.Button("作る（箱と今の層）", GUILayout.Height(30)))
            {
                GreyboxMapVideo.BuildResult r = GreyboxMapVideo.Build(runSeed, depth);
                status = r.ok
                    ? $"{r.profile} / 部屋 {r.modules.Count} / 敵 {r.enemies.Count} / 層の種 {r.layerSeed}" +
                      (r.fromGame ? "（今プレイ中の層）" : r.inPlay ? "（Play 中に作った層）" : "（止まっている時に作った層）")
                    : r.message;
                Focus(GreyboxMapVideo.ViewMode.Greybox);
            }

            GreyboxMapVideo.BuildResult last = GreyboxMapVideo.Last;
            using (new EditorGUI.DisabledScope(last == null || !last.ok))
            {
                EditorGUILayout.LabelField("シーンビューで見る", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("箱")) Show(GreyboxMapVideo.ViewMode.Greybox);
                    if (GUILayout.Button("今の層")) Show(GreyboxMapVideo.ViewMode.Real);
                    if (GUILayout.Button("左右に並べる")) Show(GreyboxMapVideo.ViewMode.SideBySide);
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("書き出し（1920x1080・UI なし・背景は無地）", EditorStyles.boldLabel);
                if (GUILayout.Button("写真（真上・斜め・左右比較。今の層は天井なし）"))
                    status = "書き出し: " + GreyboxMapVideo.ExportStills();

                oblique = EditorGUILayout.Toggle("斜めから撮る", oblique);
                toReal = EditorGUILayout.Toggle("最後に今の層へ切り替える", toReal);
                if (GUILayout.Button("部屋が生えていく再生（連番 30fps）"))
                    status = "書き出し: " + GreyboxMapVideo.ExportGrowFrames(oblique, toReal);
                if (GUILayout.Button("道なりに進むカメラ: 入口から階段まで（連番）"))
                    status = "書き出し: " + GreyboxMapVideo.ExportFlythrough(toReal);
                if (GUILayout.Button("寄り: 箱＋Capsule → 今の層＋本物の敵（連番）"))
                    status = "書き出し: " + GreyboxMapVideo.ExportCloseup();
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("書き出し先を開く"))
                {
                    System.IO.Directory.CreateDirectory(GreyboxMapVideo.OutputRoot);
                    EditorUtility.RevealInFinder(GreyboxMapVideo.OutputRoot);
                }

                if (GUILayout.Button(playing ? "作った物を消す" : "シーンを閉じる"))
                {
                    GreyboxMapVideo.CloseScene();
                    status = "閉じました";
                }
            }

            if (!string.IsNullOrEmpty(status))
                EditorGUILayout.HelpBox(status, MessageType.None);
        }

        static void Show(GreyboxMapVideo.ViewMode mode)
        {
            GreyboxMapVideo.SetView(mode);
            Focus(mode);
        }

        static void Focus(GreyboxMapVideo.ViewMode mode)
        {
            GreyboxMapVideo.BuildResult r = GreyboxMapVideo.Last;
            SceneView sv = SceneView.lastActiveSceneView;
            if (r == null || !r.ok || sv == null)
                return;
            Bounds b = GreyboxMapVideo.ViewBounds(mode, r);
            sv.LookAt(b.center, Quaternion.Euler(55f, 28f, 0f), b.extents.magnitude * 1.1f);
        }
    }
}
