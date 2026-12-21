using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// Tripo で作った部品（FBX・Blender 用・2k テクスチャの zip を展開したフォルダ）を取り込む（2026-11-09）。
    ///   Art/Handmade/{name}/{name}.fbx ・ Textures/（Color・Normal・Metallic・Roughness）・{name}_Mat.mat（URP Lit）・{name}.prefab
    /// prefab は「空の根＋中に立ったモデル（Model）」。Tripo のモデルは中の回転（X -90°）で立っているので、
    /// 根を回しても倒れないようにこの形にする。底の中央が原点。MeshCollider 付き。
    /// </summary>
    public static class TripoAssetImporter
    {
        public const string ArtRoot = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/";

        public static string Import(string extractedFolder, string name, Color? emission = null)
        {
            string dir = ArtRoot + name + "/";
            Directory.CreateDirectory(dir + "Textures");
            string fbx = null, color = null, normal = null, metal = null, rough = null;
            foreach (var f in Directory.GetFiles(extractedFolder, "*", SearchOption.AllDirectories))
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                if (n.EndsWith(".fbx")) fbx = f;
                else if (n.StartsWith("color")) color = f;
                else if (n.StartsWith("normal")) normal = f;
                else if (n.Contains("metallic")) metal = f;
                else if (n.Contains("roughness")) rough = f;
            }
            if (fbx == null) return name + ": fbx が無い";
            File.Copy(fbx, dir + name + ".fbx", true);
            if (color != null) File.Copy(color, dir + "Textures/Color" + Path.GetExtension(color), true);
            if (normal != null) File.Copy(normal, dir + "Textures/Normal" + Path.GetExtension(normal), true);
            if (metal != null) File.Copy(metal, dir + "Textures/Metallic.jpg", true);
            if (rough != null) File.Copy(rough, dir + "Textures/Roughness.jpg", true);
            AssetDatabase.Refresh();

            var mi = (ModelImporter)AssetImporter.GetAtPath(dir + name + ".fbx");
            mi.isReadable = true;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.importAnimation = false;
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
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
            {
                var mc = mf.gameObject.GetComponent<MeshCollider>();
                if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
            }
            Bounds b = new Bounds(); bool first = true;
            foreach (var r in root.GetComponentsInChildren<Renderer>()) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            inst.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
            string result = name + " size(W,H,D)=" + b.size.ToString("F2");
            PrefabUtility.SaveAsPrefabAsset(root, dir + name + ".prefab");
            Object.DestroyImmediate(root);
            return result;
        }
    }
}
