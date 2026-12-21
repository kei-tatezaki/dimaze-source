using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部品の見直しの絵（design/アセット制作のルール.md §6）。シーンを触らずに PreviewRenderUtility で撮る。
    /// 1 枚ごとに: 正面寄りの 3/4（カメラは +Z 側＝正面から）・横に身長 1.8m の灰色の人形・床の格子（0.5m）。
    /// </summary>
    public static class SanctumPartReview
    {
        public static string RenderSheet(string[] prefabPaths, string outPng, int tile = 512, int cols = 4)
        {
            int rows = Mathf.CeilToInt(prefabPaths.Length / (float)cols);
            var sheet = new Texture2D(tile * cols, tile * rows, TextureFormat.RGB24, false);
            var fill = new Color[sheet.width * sheet.height];
            for (int i = 0; i < fill.Length; i++) fill[i] = new Color(0.16f, 0.16f, 0.18f);
            sheet.SetPixels(fill);
            var log = new List<string>();
            var grey = new Material(Shader.Find("Universal Render Pipeline/Lit")); grey.SetColor("_BaseColor", new Color(0.55f, 0.58f, 0.62f));
            var floorMat = new Material(Shader.Find("Universal Render Pipeline/Lit")); floorMat.SetColor("_BaseColor", new Color(0.28f, 0.28f, 0.3f));
            var capsule = Resources.GetBuiltinResource<Mesh>("Capsule.fbx");
            var plane = Resources.GetBuiltinResource<Mesh>("Plane.fbx");
            for (int k = 0; k < prefabPaths.Length; k++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPaths[k]);
                if (prefab == null) { log.Add(prefabPaths[k] + " 無い"); continue; }
                var pru = new PreviewRenderUtility();
                pru.camera.fieldOfView = 30f; pru.camera.nearClipPlane = 0.05f; pru.camera.farClipPlane = 200f;
                pru.camera.clearFlags = CameraClearFlags.SolidColor; pru.camera.backgroundColor = new Color(0.2f, 0.21f, 0.24f);
                pru.lights[0].intensity = 1.3f; pru.lights[0].transform.rotation = Quaternion.Euler(40f, 150f, 0f);
                pru.lights[1].intensity = 0.6f;
                pru.ambientColor = new Color(0.35f, 0.35f, 0.38f);
                var go = pru.InstantiatePrefabInScene(prefab);
                Bounds b = new Bounds(go.transform.position, Vector3.zero); bool first = true;
                foreach (var r in go.GetComponentsInChildren<Renderer>()) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
                float h = Mathf.Max(b.size.y, 1.8f);
                float w = b.size.x + 1.2f;
                Vector3 manPos = new Vector3(b.max.x + 0.5f, 0.9f, 0f);
                pru.DrawMesh(capsule, Matrix4x4.TRS(manPos, Quaternion.identity, new Vector3(0.5f, 0.9f, 0.5f)), grey, 0);
                float span = Mathf.Max(w, h) * 1.3f;
                pru.DrawMesh(plane, Matrix4x4.TRS(new Vector3(b.center.x + 0.3f, -0.001f, 0f), Quaternion.identity, Vector3.one * span * 0.2f), floorMat, 0);
                Vector3 target = new Vector3(b.center.x + 0.3f, h * 0.45f, b.center.z);
                float dist = span / (2f * Mathf.Tan(15f * Mathf.Deg2Rad)) * 1.7f;
                Vector3 dir = Quaternion.Euler(14f, -28f, 0f) * Vector3.back * -1f; // 正面（+Z）寄りの斜め上から
                dir = new Vector3(Mathf.Sin(-28f * Mathf.Deg2Rad), Mathf.Sin(14f * Mathf.Deg2Rad), Mathf.Cos(-28f * Mathf.Deg2Rad)).normalized;
                pru.camera.transform.position = target + dir * dist;
                pru.camera.transform.LookAt(target);
                pru.BeginStaticPreview(new Rect(0, 0, tile, tile));
                pru.Render(true);
                var tex = pru.EndStaticPreview();
                var rt = RenderTexture.GetTemporary(tile, tile, 0);
                Graphics.Blit(tex, rt);
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var read = new Texture2D(tile, tile, TextureFormat.RGB24, false);
                read.ReadPixels(new Rect(0, 0, tile, tile), 0, 0); read.Apply();
                RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                int cx = (k % cols) * tile, cy = (rows - 1 - k / cols) * tile;
                sheet.SetPixels(cx, cy, tile, tile, read.GetPixels());
                Object.DestroyImmediate(read);
                pru.Cleanup();
                log.Add(Path.GetFileNameWithoutExtension(prefabPaths[k]) + " " + b.size.ToString("F2"));
            }
            sheet.Apply();
            File.WriteAllBytes(outPng, sheet.EncodeToJPG(88));
            Object.DestroyImmediate(sheet);
            return string.Join("\n", log);
        }
    }
}
