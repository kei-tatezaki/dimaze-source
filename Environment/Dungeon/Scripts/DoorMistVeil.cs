using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の入口の霧の幕（2026-11-09 本人「奥まで見えすぎてネタバラシされる」）。
    /// 遠くからは部屋の中を薄い霧でぼかし、近づくと消える。色は層の霧の色に合わせる。
    /// 当たり判定なし。両面から見える透明の板。
    /// </summary>
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class DoorMistVeil : MonoBehaviour
    {
        [SerializeField] float maxAlpha = 0.82f;
        [SerializeField] float clearDistance = 3f;
        [SerializeField] float fullDistance = 12f;
        [SerializeField] float fogLift = 0.04f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        MeshRenderer _r;
        MaterialPropertyBlock _mpb;
        Color _col;

        void Awake()
        {
            _r = GetComponent<MeshRenderer>();
            _mpb = new MaterialPropertyBlock();
            Color f = RenderSettings.fog ? RenderSettings.fogColor : new Color(0.03f, 0.035f, 0.05f);
            _col = new Color(f.r + fogLift, f.g + fogLift, f.b + fogLift * 1.3f, 1f);
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null) return;
            float d = Vector3.Distance(cam.transform.position, transform.position);
            float a = maxAlpha * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(clearDistance, fullDistance, d));
            _r.enabled = a > 0.01f;
            if (!_r.enabled) return;
            _col.a = a;
            _r.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, _col);
            _r.SetPropertyBlock(_mpb);
        }
    }
}
