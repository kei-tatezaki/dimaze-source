using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ウォッチャーを部屋から部屋へ巡回させる（2026-10-18・3 層の「徘徊する敵」）。
/// 未発見の間だけ、<see cref="dwellSeconds"/> ごとに次の部屋を持ち場にする（<see cref="BeholderWatcherAI.SetPatrolHome"/>）。
/// 見つかったら普段どおり追ってくる。見失って落ち着いたら、また巡回に戻る。
/// enabled を切れば、今いる部屋に留まる（元の挙動）。
/// </summary>
[DisallowMultipleComponent]
public sealed class WatcherRoomPatrol : MonoBehaviour
{
    [SerializeField, Min(3f)] float dwellSeconds = 12f;
    [SerializeField] Vector2 dwellJitter = new Vector2(-3f, 4f);

    readonly List<Vector3> _centers = new List<Vector3>();
    readonly List<Bounds> _bounds = new List<Bounds>();
    BeholderWatcherAI _ai;
    int _index = -1;
    float _nextMove;

    public void Setup(List<Vector3> centers, List<Bounds> bounds, int startIndex)
    {
        _centers.Clear();
        _bounds.Clear();
        _centers.AddRange(centers);
        _bounds.AddRange(bounds);
        _index = Mathf.Clamp(startIndex, 0, Mathf.Max(0, _centers.Count - 1));
        _nextMove = Time.time + dwellSeconds + Random.Range(dwellJitter.x, dwellJitter.y);
    }

    void Awake() => _ai = GetComponent<BeholderWatcherAI>();

    void Update()
    {
        if (_ai == null || _centers.Count < 2 || Time.time < _nextMove)
            return;
        if (_ai.Mode != BeholderWatcherAI.WatcherMode.Skim)
        {
            _nextMove = Time.time + 2f;
            return;
        }
        int next = _index;
        for (int i = 0; i < 6 && next == _index; i++)
            next = Random.Range(0, _centers.Count);
        if (next == _index)
            next = (_index + 1) % _centers.Count;
        if (_ai.SetPatrolHome(_centers[next], _bounds[next]))
            _index = next;
        _nextMove = Time.time + dwellSeconds + Random.Range(dwellJitter.x, dwellJitter.y);
    }
}
