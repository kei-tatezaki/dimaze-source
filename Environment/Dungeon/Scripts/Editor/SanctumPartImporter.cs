using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// Blender で整えた部品（design/アセット制作のルール.md §4）を取り込む（2026-11-10）。
    ///   Art/Handmade/Sanctum2/{name}/{name}.fbx ・ Textures/ ・ {name}_Mat.mat（URP Lit）・{name}.prefab
    /// 前の TripoAssetImporter と違い、**原点と寸法は Blender のまま**（作り直さない）。
    /// collider: "box"（箱）/ "mesh"（MeshCollider）/ "none"。
    /// </summary>
    public static class SanctumPartImporter
    {
        public const string Root = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Sanctum2/";

        public static string Import(string blenderOutDir, string texturesDir, string name, string collider, Color? emission = null)
        {
            string dir = Root + name + "/";
            Directory.CreateDirectory(dir + "Textures");
            string fbx = Path.Combine(blenderOutDir, name + ".fbx");
            if (!File.Exists(fbx)) return name + ": fbx が無い";
            string color = null, normal = null;
            foreach (var f in Directory.GetFiles(texturesDir, "*", SearchOption.AllDirectories))
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                if (n.StartsWith("color") || n.Contains("basecolor") || n.Contains("_color")) color = f;
                else if (n.StartsWith("normal") || n.Contains("_normal")) normal = f;
            }
            File.Copy(fbx, dir + name + ".fbx", true);
            if (color != null) File.Copy(color, dir + "Textures/Color" + Path.GetExtension(color), true);
            if (normal != null) File.Copy(normal, dir + "Textures/Normal" + Path.GetExtension(normal), true);
            AssetDatabase.Refresh();

            var mi = (ModelImporter)AssetImporter.GetAtPath(dir + name + ".fbx");
            mi.isReadable = true;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.importAnimation = false;
            mi.bakeAxisConversion = true;
            mi.globalScale = 1f;
            mi.SaveAndReimport();
            string normalPath = normal != null ? dir + "Textures/Normal" + Path.GetExtension(normal) : null;
            if (normalPath != null)
            {
                var ni = (TextureImporter)AssetImporter.GetAtPath(normalPath);
                ni.textureType = TextureImporterType.NormalMap; ni.SaveAndReimport();
            }

            string matPath = dir + name + "_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, matPath); }
            var colTex = color != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "Textures/Color" + Path.GetExtension(color)) : null;
            mat.SetTexture("_BaseMap", colTex);
            mat.SetColor("_BaseColor", Color.white);
            if (normalPath != null) { mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath)); mat.EnableKeyword("_NORMALMAP"); }
            mat.SetFloat("_Smoothness", 0.12f);
            if (emission.HasValue && colTex != null)
            {
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                mat.SetTexture("_EmissionMap", colTex);
                mat.SetColor("_EmissionColor", emission.Value);
            }
            EditorUtility.SetDirty(mat);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + name + ".fbx");
            var root = new GameObject(name);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            inst.name = "Model";
            inst.transform.SetParent(root.transform, false);
            foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true)) r.sharedMaterial = mat;
            Bounds b = new Bounds(); bool first = true;
            foreach (var r in root.GetComponentsInChildren<Renderer>()) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            if (collider == "mesh")
            {
                foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mc = mf.gameObject.GetComponent<MeshCollider>();
                    if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                }
            }
            else if (collider == "box")
            {
                var bc = root.AddComponent<BoxCollider>();
                bc.center = b.center; bc.size = b.size;
            }
            PrefabUtility.SaveAsPrefabAsset(root, dir + name + ".prefab");
            Object.DestroyImmediate(root);
            return name + " size(W,H,D)=" + b.size.ToString("F2") + " min=" + b.min.ToString("F2") + " max=" + b.max.ToString("F2");
        }
    }
}
