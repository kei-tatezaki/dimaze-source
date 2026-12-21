using System.Collections;
using UnityEngine;

/// <summary>
/// テスト用シーンで、最初からドレインホールを持った状態にする。
///
/// 本編ではスタート部屋の球（DrainHoleOrbPickup）を拾って初めて使えるが、
/// TestScene にはスタート部屋が無いので、吸収・奪う系の確認ができない。
///
/// 2026-10-12: 「Start のコルーチンで 30 秒だけ見る」をやめ、<b>再生中ずっと Update で見る</b>。
/// Bootstrap と一緒に再生すると、コルーチンが一度も付与しないまま止まっていた（テストで使えない不具合）。
/// デバッグラン開始・プレイヤーの作り直し・死亡（RevokeForNewRun）で落ちても、次の確認でまた持たせる。
///
/// 付与は <see cref="DrainHoleGrantState.RestoreFromSave"/>（拾った時刻を残さない）で行う。
/// <see cref="DrainHoleGrantState.Grant"/> だと「操作ガイドを読むまで使えない」ロック（最大 12 秒）が掛かる。
/// </summary>
[DisallowMultipleComponent]
public sealed class TestSceneDrainHoleGrant : MonoBehaviour
{
    [Tooltip("ON: Play 開始時にドレインホールを付与する。")]
    [SerializeField] bool grantOnStart = true;

    [Tooltip("持っているかを確かめる間隔（実時間・秒）。")]
    [SerializeField, Min(0.05f)] float checkIntervalSeconds = 0.25f;

    float _nextCheckUnscaled;

    void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // テスト用の自動付与（製品ビルドでは何もしない）
        if (!grantOnStart || DrainHoleGrantState.IsGranted)
            return;

        if (Time.unscaledTime < _nextCheckUnscaled)
            return;
        _nextCheckUnscaled = Time.unscaledTime + checkIntervalSeconds;

        if (GameObject.FindGameObjectWithTag("Player") == null)
            return;

        DrainHoleGrantState.RestoreFromSave();
        Debug.Log("[TestSceneDrainHoleGrant] ドレインホールを付与しました（テスト用）。", this);
#endif
    }
}
