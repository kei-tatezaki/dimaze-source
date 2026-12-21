using System.Collections;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>敵出現前の 1.5 秒予兆。当たり判定は持たない。</summary>
    public sealed class DungeonEnemySpawnTelegraph : MonoBehaviour
    {
        static readonly int ColorId = Shader.PropertyToID("_Color");

        GameObject _visualRoot;
        Material _material;

        public static DungeonEnemySpawnTelegraph Play(
            Vector3 worldPosition,
            float durationSeconds,
            float radius,
            Color color)
        {
            var host = new GameObject("EnemySpawnTelegraph");
            host.transform.position = worldPosition;
            var telegraph = host.AddComponent<DungeonEnemySpawnTelegraph>();
            telegraph.BuildVisual(radius, color);
            telegraph.StartCoroutine(telegraph.CoLifetime(durationSeconds));
            return telegraph;
        }

        void BuildVisual(float radius, Color color)
        {
            _visualRoot = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _visualRoot.name = "TelegraphCylinder";
            _visualRoot.transform.SetParent(transform, false);
            _visualRoot.transform.localScale = new Vector3(radius * 2f, 0.05f, radius * 2f);

            Collider col = _visualRoot.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            Renderer renderer = _visualRoot.GetComponent<Renderer>();
            if (renderer != null)
            {
                _material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                if (_material.shader == null || _material.shader.name == "Hidden/InternalErrorShader")
                    _material = new Material(Shader.Find("Standard"));

                _material.SetColor(ColorId, color);
                if (_material.HasProperty("_BaseColor"))
                    _material.SetColor("_BaseColor", color);

                renderer.sharedMaterial = _material;
            }
        }

        IEnumerator CoLifetime(float durationSeconds)
        {
            float elapsed = 0f;
            Vector3 baseScale = _visualRoot != null ? _visualRoot.transform.localScale : Vector3.one;
            while (elapsed < durationSeconds)
            {
                elapsed += Time.deltaTime;
                if (_visualRoot != null)
                {
                    float pulse = 1f + Mathf.Sin(elapsed * 12f) * 0.08f;
                    _visualRoot.transform.localScale = baseScale * pulse;
                }

                yield return null;
            }

            Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (_material != null)
                Destroy(_material);
        }
    }
}
