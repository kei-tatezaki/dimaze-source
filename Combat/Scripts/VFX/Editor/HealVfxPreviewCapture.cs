using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 回復 VFX のコマ撮り（再生せずに見た目を確認する）。メニュー <c>DIMAZE > VFX > Capture Heal VFX Sheet</c>。
/// プレビューシーンに主人公と床を置き、vfx_Heal_Rise_S / L を数コマずつ撮って 1 枚にまとめる。
/// 体の発光（HealBodyGlow）も同じ式で再現する。出力: Temp/HealVfxSheet.jpg
/// </summary>
public static class HealVfxPreviewCapture
{
    const string PlayerPrefab = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";
    const string PrefabDir = "Assets/_Project/RogueAI/Combat/VFX/Heal/Prefabs/";
    public const string OutputPath = "Temp/HealVfxSheet.jpg";

    [MenuItem("DIMAZE/VFX/Capture Heal VFX Sheet")]
    public static void CaptureMenu()
    {
        Capture(new[] { 0.05f, 0.18f, 0.32f, 0.5f, 0.8f }, new Vector3(1.6f, 2.0f, 3.6f), 320, 360);
        EditorUtility.RevealInFinder(OutputPath);
    }

    public static byte[] Capture(float[] times, Vector3 cameraPos, int w, int h)
    {
        Scene scene = EditorSceneManager.NewPreviewScene();
        var created = new List<GameObject>();
        try
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            SceneManager.MoveGameObjectToScene(floor, scene);
            created.Add(floor);
            floor.transform.localScale = Vector3.one * 2f;
            var floorMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            floorMat.SetColor("_BaseColor", new Color(0.13f, 0.13f, 0.15f));
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;

            var lightGo = new GameObject("Dir");
            SceneManager.MoveGameObjectToScene(lightGo, scene);
            created.Add(lightGo);
            Light dir = lightGo.AddComponent<Light>();
            dir.type = LightType.Directional;
            dir.intensity = 0.4f;
            dir.color = new Color(0.7f, 0.75f, 0.95f);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var player = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab), scene);
            created.Add(player);
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 160f, 0f));
            foreach (ParticleSystem ps in player.GetComponentsInChildren<ParticleSystem>(true))
                ps.gameObject.SetActive(false);
            foreach (TrailRenderer tr in player.GetComponentsInChildren<TrailRenderer>(true))
                tr.enabled = false;

            var renderers = new List<Renderer>();
            foreach (Renderer r in player.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is ParticleSystemRenderer) && !(r is TrailRenderer))
                    renderers.Add(r);
            }

            var camGo = new GameObject("Cam");
            SceneManager.MoveGameObjectToScene(camGo, scene);
            created.Add(camGo);
            Camera cam = camGo.AddComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.045f, 0.07f);
            cam.fieldOfView = 45f;
            cam.nearClipPlane = 0.05f;
            camGo.transform.position = cameraPos;
            camGo.transform.LookAt(new Vector3(0f, 1.05f, 0f));

            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;

            string[] names = { "vfx_Heal_Rise_S", "vfx_Heal_Rise_L" };
            HealBodyGlow.Settings[] glows = { HealBodyGlow.Settings.Small, HealBodyGlow.Settings.Large };
            var sheet = new Texture2D(w * times.Length, h * names.Length, TextureFormat.RGB24, false);
            var block = new MaterialPropertyBlock();

            for (int row = 0; row < names.Length; row++)
            {
                var vfx = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + names[row] + ".prefab"), scene);
                created.Add(vfx);
                vfx.transform.SetParent(player.transform, false);

                Light pointLight = vfx.GetComponentInChildren<Light>();
                var lightSo = new SerializedObject(vfx.GetComponentInChildren<HealVfxLight>());
                float peak = lightSo.FindProperty("peakIntensity").floatValue;
                float attack = lightSo.FindProperty("attackSeconds").floatValue;
                float release = lightSo.FindProperty("releaseSeconds").floatValue;

                for (int c = 0; c < times.Length; c++)
                {
                    float time = times[c];
                    foreach (ParticleSystem ps in vfx.GetComponentsInChildren<ParticleSystem>(true))
                        ps.Simulate(time, false, true, true);

                    float lw = time < attack ? time / attack : Mathf.Pow(1f - Mathf.Clamp01((time - attack) / release), 2f);
                    pointLight.intensity = peak * lw;

                    HealBodyGlow.Settings g = glows[row];
                    float t = Mathf.Clamp01(time / g.seconds);
                    float env = time >= g.seconds ? 0f : (t < 0.08f ? t / 0.08f : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.08f) / 0.92f));
                    float st = Mathf.Clamp01(t / g.sweepPortion);
                    st = 1f - (1f - st) * (1f - st);
                    float bandY = Mathf.Lerp(-0.2f, 1.8f + 0.3f, st);
                    Color col = g.color * (g.intensity * env);
                    foreach (Renderer r in renderers)
                    {
                        r.GetPropertyBlock(block);
                        block.SetVector("_HealGlow", new Vector4(col.r, col.g, col.b, g.fill));
                        block.SetVector("_HealSweep", new Vector4(bandY, 1.8f * 0.18f, (1f - st * 0.6f) * 1.1f, 0f));
                        r.SetPropertyBlock(block);
                    }

                    cam.Render();
                    RenderTexture.active = rt;
                    var tmp = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    tmp.Apply();
                    RenderTexture.active = null;
                    sheet.SetPixels(c * w, (names.Length - 1 - row) * h, w, h, tmp.GetPixels());
                    Object.DestroyImmediate(tmp);
                }
            }

            sheet.Apply();
            byte[] bytes = sheet.EncodeToJPG(85);
            Object.DestroyImmediate(sheet);
            cam.targetTexture = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            System.IO.File.WriteAllBytes(OutputPath, bytes);
            return bytes;
        }
        finally
        {
            foreach (GameObject go in created)
            {
                if (go != null)
                    Object.DestroyImmediate(go);
            }

            EditorSceneManager.ClosePreviewScene(scene);
        }
    }
}
