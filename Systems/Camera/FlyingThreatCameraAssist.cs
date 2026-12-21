using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 飛ぶ敵（見張り）が近いあいだだけ、カメラを少し引いて見上げさせる。（2026-10-18）
///
/// 背後カメラは下を向いているので、近くで浮いている敵は画面の上にはみ出して消える。
/// 全体の角度を変えると今度は足元が見えなくなるので、「飛ぶ敵が近いときだけ」補正する。
/// プレイヤーが自分で動かした角度に足すだけなので、離れればゆっくり元に戻る。
///
/// プレイヤーに付けるだけで動く。enabled を切れば元の挙動。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(60)]   // ThirdPersonFollowCamera(75) より前に要求を出す
public class FlyingThreatCameraAssist : MonoBehaviour
{
    [Tooltip("この距離（m・水平）より近い飛ぶ敵がいると効き始める。")]
    [SerializeField, Min(1f)] float radius = 10f;

    [Tooltip("一番近いときに見上げる量（度）。")]
    [SerializeField, Range(0f, 15f)] float maxLookUpDegrees = 14f;

    [Tooltip("一番近いときに引く距離（m）。")]
    [SerializeField, Range(0f, 2f)] float maxExtraDistance = 1.0f;

    [Tooltip("効き始めのカーブ。1 で線形、大きいほど近いときだけ強く効く。")]
    [SerializeField, Range(0.5f, 3f)] float curvePower = 1f;

    [Tooltip("敵を探し直す間隔（秒）。")]
    [SerializeField, Min(0.1f)] float rescanInterval = 0.5f;

    [SerializeField] ThirdPersonFollowCamera followCamera;

    readonly List<BeholderWatcherAI> _flyers = new List<BeholderWatcherAI>();
    float _nextScan;
    float _searchStamp;

    void Update()
    {
        if (followCamera == null)
        {
            if (Time.unscaledTime - _searchStamp < 0.5f) return;
            _searchStamp = Time.unscaledTime;
            followCamera = FindFirstObjectByType<ThirdPersonFollowCamera>();
            if (followCamera == null) return;
        }

        if (Time.time >= _nextScan)
        {
            _nextScan = Time.time + rescanInterval;
            _flyers.Clear();
            _flyers.AddRange(FindObjectsByType<BeholderWatcherAI>(FindObjectsSortMode.None));
        }

        Vector3 me = transform.position;
        float best = float.MaxValue;
        for (int i = 0; i < _flyers.Count; i++)
        {
            BeholderWatcherAI w = _flyers[i];
            if (w == null || !w.isActiveAndEnabled) continue;
            Health h = w.GetComponent<Health>();
            if (h != null && h.IsDead) continue;
            Vector3 d = w.transform.position - me;
            d.y = 0f;
            float dist = d.magnitude;
            if (dist < best) best = dist;
        }

        if (best >= radius) return;

        float t = Mathf.Pow(1f - best / radius, curvePower);
        followCamera.RequestLookUp(maxLookUpDegrees * t);
        followCamera.RequestExtraDistance(maxExtraDistance * t);
    }
}
