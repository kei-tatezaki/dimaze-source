using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Dimaze.Look.EditorTools
{
    /// <summary>
    /// Characters 配下のキャラ用マテリアルを DIMAZE/Character へ一括差し替え / 元に戻す。
    ///
    /// - 対象: Characters フォルダ内にある .mat のうち、Characters のプレハブが使っていて URP/Lit か PolyArtMaskTintURP のもの。
    ///   GhostWraith / SpiritRim / スプライトシート等の特殊シェーダーは触らない。パッケージ内マテリアルも除外。
    /// - シェーダーを変えても旧プロパティ値はマテリアル内に残るので、Revert で元の見た目に戻る。
    /// - 差し替え前のシェーダー名とキーワードを JSON に保存する。
    /// </summary>
    public static class DimazeCharacterShaderSwap
    {
        const string CharacterShaderName = "DIMAZE/Character";
        const string SearchRoot = "Assets/_Project/RogueAI/Characters";
        const string BackupPath = "Assets/_Project/RogueAI/Art/Look/Editor/CharacterShaderSwapBackup.json";

        static readonly HashSet<string> SourceShaders = new HashSet<string>
        {
            "Universal Render Pipeline/Lit",
            "RogueAI/Characters/PolyArtMaskTintURP",
        };

        [Serializable] class Entry { public string guid; public string path; public string shader; public string[] keywords; }
        [Serializable] class Backup { public List<Entry> entries = new List<Entry>(); }

        [MenuItem("DIMAZE/Character Look/Apply Character Shader")]
        public static void Apply()
        {
            Shader target = Shader.Find(CharacterShaderName);
            if (target == null) { Debug.LogError("[DIMAZE] DIMAZE/Character shader not found."); return; }

            Backup backup = LoadBackup();
            var known = new HashSet<string>();
            foreach (var e in backup.entries) known.Add(e.guid);

            int changed = 0;
            foreach (Material m in CollectMaterials())
            {
                if (m.shader == target) continue;
                if (!SourceShaders.Contains(m.shader.name)) continue;
                if (m.HasProperty("_Surface") && m.GetFloat("_Surface") > 0.5f) continue; // 半透明は対象外

                string path = AssetDatabase.GetAssetPath(m);
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (!known.Contains(guid))
                {
                    backup.entries.Add(new Entry { guid = guid, path = path, shader = m.shader.name, keywords = m.shaderKeywords });
                    known.Add(guid);
                }

                bool wasPolyArt = m.shader.name.Contains("PolyArtMaskTint");
                bool hadEmission = m.IsKeywordEnabled("_EMISSION");
                bool hadNormal = m.HasProperty("_BumpMap") && m.GetTexture("_BumpMap") != null;
                bool hadClip = m.IsKeywordEnabled("_ALPHATEST_ON");
                if (wasPolyArt)
                {
                    hadEmission = m.HasProperty("_EmissionColor") && m.GetColor("_EmissionColor").maxColorComponent > 0.001f;
                    hadNormal = m.IsKeywordEnabled("_NORMALMAP");
                }

                Undo.RecordObject(m, "Apply DIMAZE Character Shader");
                m.shader = target;
                SetToggle(m, "_UseMaskTint", "_MASKTINT_ON", wasPolyArt);
                SetToggle(m, "_UseEmission", "_EMISSION", hadEmission);
                SetToggle(m, "_UseNormalMap", "_NORMALMAP", hadNormal);
                SetToggle(m, "_AlphaClip", "_ALPHATEST_ON", hadClip);
                // プレイヤーはテクスチャが明るいので地色の持ち上げを切る（敵は暗いテクスチャを持ち上げる）
                bool isPlayer = path.Contains("/Player/");
                m.SetFloat("_AlbedoGamma", isPlayer ? 1f : 0.5f);
                m.SetFloat("_AlbedoFloor", isPlayer ? 0f : 0.12f);
                EditorUtility.SetDirty(m);
                changed++;
                Debug.Log("[DIMAZE] -> Character shader: " + path);
            }

            SaveBackup(backup);
            AssetDatabase.SaveAssets();
            Debug.Log("[DIMAZE] Applied DIMAZE/Character to " + changed + " materials. Backup: " + BackupPath);
        }

        [MenuItem("DIMAZE/Character Look/Revert Character Shader")]
        public static void Revert()
        {
            Backup backup = LoadBackup();
            int reverted = 0;
            foreach (var e in backup.entries)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(e.guid));
                var s = Shader.Find(e.shader);
                if (m == null || s == null) continue;
                Undo.RecordObject(m, "Revert DIMAZE Character Shader");
                m.shader = s;
                m.shaderKeywords = e.keywords;
                EditorUtility.SetDirty(m);
                reverted++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[DIMAZE] Reverted " + reverted + " materials to their original shaders.");
        }

        static void SetToggle(Material m, string prop, string keyword, bool on)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, on ? 1f : 0f);
            if (on) m.EnableKeyword(keyword); else m.DisableKeyword(keyword);
        }

        static IEnumerable<Material> CollectMaterials()
        {
            var seen = new HashSet<Material>();
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { SearchRoot }))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (go == null) continue;
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || !seen.Add(m)) continue;
                        // キャラ専用の .mat だけ。環境・武器(Items)・FBX 埋め込みマテリアルは触らない。
                        string mp = AssetDatabase.GetAssetPath(m);
                        if (!mp.StartsWith(SearchRoot + "/") || !mp.EndsWith(".mat")) continue;
                        // 弾・発光体はキャラではないので除外
                        if (m.name.Contains("Orb") || m.name.Contains("FireBall") || m.name.Contains("Projectile")) continue;
                        yield return m;
                    }
                }
            }
        }

        static Backup LoadBackup()
        {
            if (!File.Exists(BackupPath)) return new Backup();
            return JsonUtility.FromJson<Backup>(File.ReadAllText(BackupPath)) ?? new Backup();
        }

        static void SaveBackup(Backup b)
        {
            File.WriteAllText(BackupPath, JsonUtility.ToJson(b, true));
            AssetDatabase.ImportAsset(BackupPath);
        }
    }
}
