using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PotCrusher.EditorTools
{
    /// <summary>
    /// 反転ハル アウトライン用に「頂点位置で平均化した法線」を UV3 へ焼いたメッシュを作る。
    ///
    /// ハードエッジのモデルは同じ座標に法線違いの頂点が複数あるため、そのまま押し出すと
    /// 殻が裂けてアウトラインが途切れる。位置ごとに法線を平均して押し出し方向に使うと繋がる。
    /// 元の normals / uv は触らないので、通常の陰影は変わらない。
    ///
    /// 使い方: Project で MeshFilter を持つプレハブ、または Mesh 自体を選んで
    /// [Tools/RogueAI/アウトライン用の平滑法線を焼く]。
    /// </summary>
    public static class OutlineSmoothNormalBaker
    {
        const int SmoothNormalUvChannel = 3;
        const string OutputSuffix = "_SmoothOutline";

        [MenuItem("Tools/RogueAI/アウトライン用の平滑法線を焼く")]
        static void BakeSelection()
        {
            var meshes = new List<Mesh>();
            foreach (Object obj in Selection.objects)
            {
                if (obj is Mesh mesh)
                {
                    meshes.Add(mesh);
                    continue;
                }

                if (obj is GameObject go)
                {
                    foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.sharedMesh != null && !meshes.Contains(mf.sharedMesh))
                            meshes.Add(mf.sharedMesh);
                    }
                }
            }

            if (meshes.Count == 0)
            {
                Debug.LogWarning("[OutlineSmoothNormalBaker] Mesh か MeshFilter を持つ GameObject を選択してください。");
                return;
            }

            foreach (Mesh mesh in meshes)
            {
                Mesh baked = Bake(mesh, out string path);
                if (baked != null)
                    Debug.Log($"[OutlineSmoothNormalBaker] {mesh.name} → {path}");
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// 平滑法線を UV3 に持つメッシュ複製を生成して保存する。既存なら上書き更新。
        /// </summary>
        public static Mesh Bake(Mesh source, out string assetPath)
        {
            assetPath = null;
            if (source == null)
                return null;

            if (!source.isReadable)
            {
                Debug.LogError(
                    $"[OutlineSmoothNormalBaker] {source.name} は Read/Write が無効です。"
                    + " モデルの Import Settings で Read/Write Enabled を ON にしてください。");
                return null;
            }

            string sourcePath = AssetDatabase.GetAssetPath(source);
            string dir = string.IsNullOrEmpty(sourcePath)
                ? "Assets"
                : System.IO.Path.GetDirectoryName(sourcePath).Replace('\\', '/');
            assetPath = $"{dir}/{source.name}{OutputSuffix}.asset";

            var copy = Object.Instantiate(source);
            copy.name = source.name + OutputSuffix;
            copy.SetUVs(SmoothNormalUvChannel, ComputeSmoothNormals(source));

            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                existing.Clear();
                EditorUtility.CopySerialized(copy, existing);
                Object.DestroyImmediate(copy);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            AssetDatabase.CreateAsset(copy, assetPath);
            return copy;
        }

        /// <summary>同一座標の頂点法線を平均して、各頂点の押し出し方向を求める。</summary>
        static List<Vector3> ComputeSmoothNormals(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;

            var accumulated = new Dictionary<Vector3, Vector3>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 key = Quantize(vertices[i]);
                accumulated[key] = accumulated.TryGetValue(key, out Vector3 sum)
                    ? sum + normals[i]
                    : normals[i];
            }

            var result = new List<Vector3>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 averaged = accumulated[Quantize(vertices[i])];
                result.Add(averaged.sqrMagnitude > 1e-8f ? averaged.normalized : normals[i]);
            }

            return result;
        }

        /// <summary>浮動小数の誤差で別頂点扱いにならないよう座標を丸めてキーにする。</summary>
        static Vector3 Quantize(Vector3 v)
        {
            const float Scale = 10000f;
            return new Vector3(
                Mathf.Round(v.x * Scale),
                Mathf.Round(v.y * Scale),
                Mathf.Round(v.z * Scale));
        }
    }
}
