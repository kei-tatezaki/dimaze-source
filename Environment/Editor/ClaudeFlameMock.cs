// 作業用（2026-10-17 Claude）: マジャークの炎の髪の見た目を、再生せずに並べて確かめる。
// プレビュー用のシーンに Majak を置き、Intro2 のポーズで正面・斜めから撮る。
#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

public static class ClaudeFlameMock
{
    // variants: "old" は今のマテリアル。それ以外は "prop=val;prop=val"（新しいマテリアルのコピーに当てる）
    public static string Render(string outPath, string[] variants, float[] frames, float[] times, int size = 384, float dist = 3.2f)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Characters/Enemies/Boss/Majak.prefab");
        var scene = EditorSceneManager.NewPreviewScene();
        var log = new System.Text.StringBuilder();
        var temps = new List<Object>();
        try
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var lg = new GameObject("L"); SceneManager.MoveGameObjectToScene(lg, scene);
            var L = lg.AddComponent<Light>(); L.type = LightType.Directional; L.intensity = 1.0f; lg.transform.rotation = Quaternion.Euler(40, 160, 0);
            AnimationClip clip = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/RogueAI/Characters/Enemies/Boss/FBX/Boss@Intro2.fbx"))
                if (o is AnimationClip && o.name == "majak_intro2") clip = (AnimationClip)o;
            var anim = inst.GetComponentInChildren<Animator>(true);
            Transform head = null; SkinnedMeshRenderer hair = null;
            foreach (var t in inst.GetComponentsInChildren<Transform>(true)) if (t.name == "head") head = t;
            foreach (var r in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (r.name == "Cube.005") hair = r;
            foreach (var ps in inst.GetComponentsInChildren<ParticleSystem>(true)) ps.gameObject.SetActive(false);
            var camGo = new GameObject("C"); SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>(); cam.scene = scene; cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.03f, 0.07f); cam.fieldOfView = 34; cam.nearClipPlane = 0.05f;
            cam.allowHDR = true;
            var cd = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            cd.renderPostProcessing = true; // ゲームと同じブルームとトーンマップ（開いているシーンのグローバル Volume）
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32); rt.Create(); cam.targetTexture = rt;
            var oldMat = hair.sharedMaterial;
            var baseNew = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Characters/Enemies/Boss/shader/M_Majak_FlameHair.mat");
            var mats = new List<Material>();
            var tongueMats = new List<Material>();
            var baseTongue = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Characters/Enemies/Boss/shader/M_Majak_FlameTongue.mat");
            System.Action<Material, string> apply = (m, props) =>
            {
                foreach (var kv in props.Split(';'))
                {
                    if (string.IsNullOrEmpty(kv)) continue;
                    var p = kv.Split('=');
                    string n = p[0].Trim(); string val = p[1].Trim();
                    if (val.Contains(",")) { var c = val.Split(','); m.SetColor(n, new Color(float.Parse(c[0]), float.Parse(c[1]), float.Parse(c[2]), c.Length > 3 ? float.Parse(c[3]) : 1)); }
                    else m.SetFloat(n, float.Parse(val));
                }
            };
            foreach (var v in variants)
            {
                // "old" / "shell props" / "fx|shell props|tongue props"（shell が "old" なら今の髪のまま舌だけ足す）
                string[] parts = v.Split('|');
                bool fx = parts[0] == "fx";
                string shellProps = fx ? (parts.Length > 1 ? parts[1] : "") : v;
                if (shellProps == "old") mats.Add(oldMat);
                else { var m = new Material(baseNew); temps.Add(m); apply(m, shellProps); mats.Add(m); }
                if (fx && baseTongue != null) { var tm = new Material(baseTongue); temps.Add(tm); apply(tm, parts.Length > 2 ? parts[2] : ""); tongueMats.Add(tm); }
                else tongueMats.Add(null);
            }
            var tsys = new List<ParticleSystem>();
            if (baseTongue != null)
            {
                var fxc = inst.GetComponent<DungeonGen.MajakFlameHairFx>();
                if (fxc == null) fxc = inst.AddComponent<DungeonGen.MajakFlameHairFx>();
                fxc.enabled = false;
                fxc.hair = hair; fxc.tongueMaterial = baseTongue;
                fxc.BuildTongues();
                tsys.AddRange(fxc.Systems);
                foreach (var q in tsys) q.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            int cols = frames.Length * 2 * times.Length, rows = mats.Count;
            var sheet = new Texture2D(size * cols, size * rows, TextureFormat.RGB24, false);
            for (int fi = 0; fi < frames.Length; fi++)
            {
                clip.SampleAnimation(anim.gameObject, frames[fi] / 30f);
                Vector3 hp = head.position, fwd = inst.transform.forward;
                for (int vi = 0; vi < 2; vi++)
                {
                    Vector3 dir = vi == 0 ? fwd : (fwd + inst.transform.right * 1.2f).normalized;
                    camGo.transform.position = hp + dir * dist + Vector3.up * 0.3f;
                    camGo.transform.LookAt(hp + Vector3.up * 0.75f);
                    for (int ti = 0; ti < times.Length; ti++)
                        for (int mi = 0; mi < mats.Count; mi++)
                        {
                            var m = mats[mi];
                            if (m != oldMat) m.SetFloat("_TimeOffset", times[ti]);
                            hair.sharedMaterial = m;
                            foreach (var tps in tsys)
                            {
                                var tm = tongueMats[mi];
                                tps.gameObject.SetActive(tm != null);
                                if (tm != null)
                                {
                                    tps.GetComponent<ParticleSystemRenderer>().sharedMaterial = tm;
                                    tm.SetFloat("_TimeOffset", times[ti]);
                                    tps.Simulate(1.5f + times[ti], true, true, true);
                                }
                            }
                            cam.Render();
                            RenderTexture.active = rt;
                            var tx = new Texture2D(size, size, TextureFormat.RGB24, false);
                            tx.ReadPixels(new Rect(0, 0, size, size), 0, 0); tx.Apply(); RenderTexture.active = null;
                            int cx = (fi * 2 + vi) * times.Length + ti; int cy = rows - 1 - mi;
                            sheet.SetPixels(cx * size, cy * size, size, size, tx.GetPixels());
                            Object.DestroyImmediate(tx);
                        }
                }
            }
            hair.sharedMaterial = oldMat;
            sheet.Apply();
            System.IO.File.WriteAllBytes(outPath, sheet.EncodeToJPG(88));
            Object.DestroyImmediate(sheet);
            rt.Release();
            log.Append("ok " + cols + "x" + rows);
        }
        catch (System.Exception e) { log.Append("ERR " + e); }
        finally
        {
            foreach (var t in temps) Object.DestroyImmediate(t);
            EditorSceneManager.ClosePreviewScene(scene);
        }
        return log.ToString();
    }

    // カード式の見本。variants: "old" か "prop=val;..."（カードのマテリアルに当てる）。
    public static string RenderCards(string outPath, string[] variants, float[] frames, float[] times, int size = 384, float dist = 3.2f, float yaw = 1.2f)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Characters/Enemies/Boss/Majak.prefab");
        var scene = EditorSceneManager.NewPreviewScene();
        var log = new System.Text.StringBuilder();
        try
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var lg = new GameObject("L"); SceneManager.MoveGameObjectToScene(lg, scene);
            var L = lg.AddComponent<Light>(); L.type = LightType.Directional; L.intensity = 1.0f; lg.transform.rotation = Quaternion.Euler(40, 160, 0);
            AnimationClip clip = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/RogueAI/Characters/Enemies/Boss/FBX/Boss@Intro2.fbx"))
                if (o is AnimationClip && o.name == "majak_intro2") clip = (AnimationClip)o;
            var anim = inst.GetComponentInChildren<Animator>(true);
            Transform head = null; SkinnedMeshRenderer hair = null;
            foreach (var t in inst.GetComponentsInChildren<Transform>(true)) if (t.name == "head") head = t;
            foreach (var r in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (r.name == "Cube.005") hair = r;
            foreach (var ps in inst.GetComponentsInChildren<ParticleSystem>(true)) ps.gameObject.SetActive(false);
            var camGo = new GameObject("C"); SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>(); cam.scene = scene; cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.03f, 0.07f); cam.fieldOfView = 34; cam.nearClipPlane = 0.05f; cam.allowHDR = true;
            var cd = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(); cd.renderPostProcessing = true;
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32); rt.Create(); cam.targetTexture = rt;
            var fx = inst.GetComponent<DungeonGen.MajakFlameHairFx>();
            if (fx == null) fx = inst.AddComponent<DungeonGen.MajakFlameHairFx>();
            fx.enabled = false; fx.hair = hair; fx.style = DungeonGen.MajakFlameHairFx.Style.Card;
            if (fx.cardMaterial == null) fx.cardMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Characters/Enemies/Boss/shader/M_Majak_FlameCard.mat");
            if (fx.wispMaterial == null) fx.wispMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Characters/Enemies/Boss/shader/M_Majak_FlameWisp.mat");
            hair.enabled = true;
            fx.MockBuildCards();
            var cms = fx.CardMaterials;
            var baseVals = new List<Material>(); foreach (var m in cms) baseVals.Add(new Material(m));
            var cardGos = new List<GameObject>();
            foreach (Transform c in inst.transform) if (c.name.StartsWith("FlameCard")) cardGos.Add(c.gameObject);
            int cols = frames.Length * 2 * times.Length, rows = variants.Length;
            var sheet = new Texture2D(size * cols, size * rows, TextureFormat.RGB24, false);
            for (int fi = 0; fi < frames.Length; fi++)
            {
                clip.SampleAnimation(anim.gameObject, frames[fi] / 30f);
                Vector3 hp = head.position, fwd = inst.transform.forward;
                for (int vi = 0; vi < 2; vi++)
                {
                    Vector3 dir = vi == 0 ? fwd : (fwd + inst.transform.right * yaw).normalized;
                    camGo.transform.position = hp + dir * dist + Vector3.up * 0.3f;
                    camGo.transform.LookAt(hp + Vector3.up * 0.75f);
                    for (int ti = 0; ti < times.Length; ti++)
                        for (int mi = 0; mi < variants.Length; mi++)
                        {
                            bool old = variants[mi] == "old";
                            hair.forceRenderingOff = !old;
                            foreach (var g in cardGos) g.SetActive(!old);
                            if (fx.WispSystem != null) fx.WispSystem.gameObject.SetActive(!old);
                            if (!old)
                            {
                                for (int k = 0; k < cms.Count; k++)
                                {
                                    cms[k].CopyPropertiesFromMaterial(baseVals[k]);
                                    foreach (var kv in variants[mi].Split(';'))
                                    {
                                        if (string.IsNullOrEmpty(kv)) continue;
                                        var pp = kv.Split('='); string n = pp[0].Trim(); string val = pp[1].Trim();
                                        if (n.StartsWith("fx.")) { var f = typeof(DungeonGen.MajakFlameHairFx).GetField(n.Substring(3)); if (f != null) f.SetValue(fx, float.Parse(val)); continue; }
                                        if (val.Contains(",")) { var c = val.Split(','); cms[k].SetColor(n, new Color(float.Parse(c[0]), float.Parse(c[1]), float.Parse(c[2]), 1)); }
                                        else cms[k].SetFloat(n, float.Parse(val));
                                    }
                                    cms[k].SetFloat("_TimeOffset", times[ti]);
                                }
                                fx.PlaceCards(camGo.transform.position);
                                if (fx.WispSystem != null) fx.WispSystem.Simulate(1.2f + times[ti], true, true, true);
                            }
                            cam.Render();
                            RenderTexture.active = rt;
                            var tx = new Texture2D(size, size, TextureFormat.RGB24, false);
                            tx.ReadPixels(new Rect(0, 0, size, size), 0, 0); tx.Apply(); RenderTexture.active = null;
                            int cx = (fi * 2 + vi) * times.Length + ti; int cy = rows - 1 - mi;
                            sheet.SetPixels(cx * size, cy * size, size, size, tx.GetPixels());
                            Object.DestroyImmediate(tx);
                        }
                }
            }
            sheet.Apply();
            System.IO.File.WriteAllBytes(outPath, sheet.EncodeToJPG(88));
            Object.DestroyImmediate(sheet);
            foreach (var m in baseVals) Object.DestroyImmediate(m);
            rt.Release();
            log.Append("ok " + cols + "x" + rows + " cards=" + cms.Count);
        }
        catch (System.Exception e) { log.Append("ERR " + e); }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
        return log.ToString();
    }
}
#endif
