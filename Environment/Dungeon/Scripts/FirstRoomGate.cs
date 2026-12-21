using System.Collections;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// 出入口に落ちる鉄の格子（<see cref="FirstRoomLockdown"/> 用・2026-11-13）。
    /// ふだんは出入口の上に上げてあり、棒の先だけ鴨居から少し出ている（落ちてくると分かる）。落ちると人も敵も通さない（当たり＋NavMesh の穴あけ）。
    /// 見た目は実行時に組む（縦の棒＋横の帯）。
    /// </summary>
    public sealed class FirstRoomGate : MonoBehaviour
    {
        Transform _bars;
        Renderer[] _renderers;
        BoxCollider _collider;
        NavMeshObstacle _obstacle;
        float _height;
        float _raisedY;
        Coroutine _anim;

        public bool IsSealed { get; private set; }
        public float Width { get; private set; }

        static Material s_iron;

        public static FirstRoomGate Create(Transform parent, Transform doorway)
        {
            Vector3 fwd = doorway.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 floor = doorway.position;

            // 開口を測る（左右の壁・天井まで）。測れなければ 8m × 5m（折れ曲がりトンネルの出入口）
            Vector3 probe = floor + Vector3.up * 1.2f;
            float l = Cast(probe, -right, 7f), r = Cast(probe, right, 7f);
            float width = (l > 0f && r > 0f) ? l + r : 8f;
            Vector3 center = floor + right * ((r > 0f && l > 0f) ? (r - l) * 0.5f : 0f);
            float up = Cast(floor + Vector3.up * 0.3f, Vector3.up, 8f);
            float height = up > 0f ? Mathf.Clamp(up + 0.3f, 2.4f, 7f) : 5f;

            var go = new GameObject("FirstRoomGate");
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(center, Quaternion.LookRotation(fwd, Vector3.up));
            var gate = go.AddComponent<FirstRoomGate>();
            gate.Build(width + 0.3f, height);
            return gate;
        }

        void Build(float width, float height)
        {
            Width = width;
            _height = height;
            // 上げている間も、棒の先（とがった所）を鴨居から 0.4m 出しておく ―― 「ここに格子が落ちてくる」と入る前に分かる（本人 10:42）
            _raisedY = height - 0.48f;
            _bars = new GameObject("Bars").transform;
            _bars.SetParent(transform, false);

            Material mat = Iron();
            int count = Mathf.Max(3, Mathf.RoundToInt(width / 0.42f));
            float step = width / count;
            for (int i = 0; i < count; i++)
            {
                float x = -width * 0.5f + step * (i + 0.5f);
                var bar = Part(PrimitiveType.Cylinder, mat);
                bar.localPosition = new Vector3(x, height * 0.5f + 0.15f, 0f);
                bar.localScale = new Vector3(0.12f, height * 0.5f - 0.05f, 0.12f);
                // 先を尖らせる（下に落ちてくる物だと分かる）
                var tip = Part(PrimitiveType.Cube, mat);
                tip.localPosition = new Vector3(x, 0.15f, 0f);
                tip.localRotation = Quaternion.Euler(0f, 0f, 45f);
                tip.localScale = new Vector3(0.13f, 0.13f, 0.1f);
            }
            foreach (float y in new[] { 0.7f, height * 0.5f, height - 0.35f })
            {
                var band = Part(PrimitiveType.Cube, mat);
                band.localPosition = new Vector3(0f, y, 0f);
                band.localScale = new Vector3(width, 0.14f, 0.2f);
            }
            _renderers = _bars.GetComponentsInChildren<Renderer>(true);

            _collider = gameObject.AddComponent<BoxCollider>();
            _collider.center = new Vector3(0f, height * 0.5f, 0f);
            _collider.size = new Vector3(width, height, 0.5f);
            _obstacle = gameObject.AddComponent<NavMeshObstacle>();
            _obstacle.shape = NavMeshObstacleShape.Box;
            _obstacle.center = _collider.center;
            _obstacle.size = new Vector3(width, height, 0.7f);
            _obstacle.carveOnlyStationary = false;

            SetSealed(false);
            _bars.localPosition = new Vector3(0f, _raisedY, 0f);
            SetVisible(true);
        }

        Transform Part(PrimitiveType type, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(_bars, false);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return go.transform;
        }

        /// <summary>delay 秒おいてから落とす。落ちきったら slam を鳴らして画面を少し揺らす。</summary>
        public void Drop(float delay, AudioClip slam)
        {
            SetSealed(true);   // 当たりは先に入れる（落ちる途中で抜けられないように）
            if (_anim != null) StopCoroutine(_anim);
            _anim = StartCoroutine(CoDrop(delay, slam));
        }

        public void Raise()
        {
            if (_anim != null) StopCoroutine(_anim);
            _anim = StartCoroutine(CoRaise());
        }

        IEnumerator CoDrop(float delay, AudioClip slam)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            SetVisible(true);
            float t = 0f, dur = 0.32f;
            while (t < dur)
            {
                t += Time.deltaTime;
                float e = Mathf.Clamp01(t / dur);
                _bars.localPosition = new Vector3(0f, Mathf.Lerp(_raisedY, 0f, e * e), 0f);   // 重さで加速して落ちる
                yield return null;
            }
            _bars.localPosition = Vector3.zero;
            if (slam != null) AudioSource.PlayClipAtPoint(slam, transform.position + Vector3.up, 1f);
            DungeonVibration.Emit(transform.position, 0f, 6f, DungeonVibration.Kind.Generic, transform, 0.1f);
            // 小さく跳ね返る
            t = 0f;
            while (t < 0.18f)
            {
                t += Time.deltaTime;
                _bars.localPosition = new Vector3(0f, Mathf.Sin(Mathf.Clamp01(t / 0.18f) * Mathf.PI) * 0.06f, 0f);
                yield return null;
            }
            _bars.localPosition = Vector3.zero;
            _anim = null;
        }

        IEnumerator CoRaise()
        {
            float t = 0f, dur = 1.1f;
            float from = _bars.localPosition.y;
            while (t < dur)
            {
                t += Time.deltaTime;
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
                _bars.localPosition = new Vector3(0f, Mathf.Lerp(from, _raisedY, e), 0f);
                if (e > 0.55f && IsSealed) SetSealed(false);   // 半分より上がったら通れる
                yield return null;
            }
            SetSealed(false);
            _anim = null;
        }

        void SetSealed(bool sealedNow)
        {
            IsSealed = sealedNow;
            if (_collider != null) _collider.enabled = sealedNow;
            if (_obstacle != null)
            {
                _obstacle.enabled = sealedNow;
                _obstacle.carving = sealedNow;
            }
        }

        void SetVisible(bool v)
        {
            if (_renderers == null) return;
            foreach (var r in _renderers) if (r != null) r.enabled = v;
        }

        static Material Iron()
        {
            if (s_iron != null) return s_iron;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            s_iron = new Material(sh) { name = "M_FirstRoomGate_Iron (Runtime)" };
            Color c = new Color(0.16f, 0.15f, 0.14f, 1f);
            if (s_iron.HasProperty("_BaseColor")) s_iron.SetColor("_BaseColor", c);
            if (s_iron.HasProperty("_Color")) s_iron.SetColor("_Color", c);
            if (s_iron.HasProperty("_Metallic")) s_iron.SetFloat("_Metallic", 0.75f);
            if (s_iron.HasProperty("_Smoothness")) s_iron.SetFloat("_Smoothness", 0.38f);
            return s_iron;
        }

        static float Cast(Vector3 from, Vector3 dir, float max)
        {
            var hits = Physics.RaycastAll(from, dir, max, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = -1f;
            foreach (var h in hits)
            {
                Collider c = h.collider;
                if (c == null || c.attachedRigidbody != null || c.GetComponentInParent<Health>() != null || c.GetComponentInParent<FirstRoomGate>() != null) continue;
                Bounds b = c.bounds;
                if (b.size.y < 1.8f && Mathf.Max(b.size.x, b.size.z) < 2.5f) continue;   // 壺・飾りは数えない
                if (best < 0f || h.distance < best) best = h.distance;
            }
            return best;
        }
    }
}
