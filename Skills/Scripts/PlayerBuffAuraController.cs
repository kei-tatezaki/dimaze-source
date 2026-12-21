using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// バフがかかっている間だけ出しっぱなしにする追従 VFX。
///
/// <para>
/// <b>なぜ Effect 側で Instantiate + Destroy(duration) しないのか。</b>
/// 効果の期限は<b>飲み足しで伸びる</b>（<see cref="PlayerMoveSpeedBuffController.Apply"/> は
/// 遅いほうの期限を採る）。生成時に寿命を焼き込むと、2 本目を飲んだ瞬間に
/// 1 本目の VFX が残り、先に消える。<b>まだ速いのに光が消えている</b>状態になり、
/// 「効果はいつ切れたのか」が絵から読めなくなる。
/// </para>
///
/// <para>
/// ここでは key ごとに 1 つだけ持ち、期限は呼ばれるたび上書きする。
/// 同じ key で呼び直しても VFX は作り直さない ―― 作り直すとパーティクルが頭から
/// 再生され、飲み足しのたびに一瞬光が途切れる。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerBuffAuraController : MonoBehaviour
{
    /// <summary>移動速度アップの key。効果側と HUD 側で同じ文字列を使う。</summary>
    public const string MoveSpeedKey = "move_speed";

    sealed class Aura
    {
        public GameObject Instance;
        public float ExpiresAtUnscaled;
    }

    readonly Dictionary<string, Aura> _auras = new();
    readonly List<string> _expired = new();

    /// <summary>プレイヤーに付いているものを探す。無ければ付ける。</summary>
    public static PlayerBuffAuraController ResolveFor(Transform user)
    {
        GameObject host = user != null
            ? user.gameObject
            : GameObject.FindGameObjectWithTag("Player");

        if (host == null)
            return null;

        var c = host.GetComponent<PlayerBuffAuraController>();
        if (c == null)
            c = host.AddComponent<PlayerBuffAuraController>();
        return c;
    }

    /// <summary>
    /// バフ中の VFX を出す。同じ key で呼び直すと<b>期限だけ</b>伸びる。
    /// prefab が空なら何もしない（音だけのバフを許すため、警告も出さない）。
    /// </summary>
    public void Show(string key, GameObject prefab, Vector3 localOffset, float durationSeconds)
    {
        if (string.IsNullOrEmpty(key) || prefab == null || durationSeconds <= 0f)
            return;

        float until = Time.unscaledTime + durationSeconds;

        if (_auras.TryGetValue(key, out Aura existing) && existing.Instance != null)
        {
            // 縮めない。強い薬を飲んだ後に弱い薬を飲んで光が早く消えるのは事故。
            existing.ExpiresAtUnscaled = Mathf.Max(existing.ExpiresAtUnscaled, until);
            return;
        }

        GameObject instance = VfxPrefabUtility.Instantiate(prefab, transform);
        if (instance == null)
            return;

        instance.transform.localPosition = localOffset;
        instance.transform.localRotation = Quaternion.identity;

        _auras[key] = new Aura
        {
            Instance = instance,
            ExpiresAtUnscaled = until,
        };
    }

    /// <summary>その key の VFX を今すぐ消す。</summary>
    public void Hide(string key)
    {
        if (string.IsNullOrEmpty(key) || !_auras.TryGetValue(key, out Aura aura))
            return;

        DestroyAura(aura);
        _auras.Remove(key);
    }

    public bool IsShowing(string key) =>
        _auras.TryGetValue(key, out Aura aura) && aura.Instance != null;

    void Update()
    {
        if (_auras.Count == 0)
            return;

        // スロー中も実時間で数える。バフの残りは Time.timeScale に引きずられない。
        float now = Time.unscaledTime;

        _expired.Clear();
        foreach (KeyValuePair<string, Aura> pair in _auras)
        {
            if (pair.Value.Instance == null || pair.Value.ExpiresAtUnscaled <= now)
                _expired.Add(pair.Key);
        }

        for (int i = 0; i < _expired.Count; i++)
        {
            if (_auras.TryGetValue(_expired[i], out Aura aura))
                DestroyAura(aura);

            _auras.Remove(_expired[i]);
        }
    }

    void OnDisable() => ClearAll();

    void OnDestroy() => ClearAll();

    void ClearAll()
    {
        foreach (KeyValuePair<string, Aura> pair in _auras)
            DestroyAura(pair.Value, false);

        _auras.Clear();
    }

    static void DestroyAura(Aura aura, bool fadeOut = true)
    {
        if (aura?.Instance == null)
            return;

        // 2026-10-18: 走った跡（ワールド空間の粒）が切れた瞬間にぶつっと消えないよう、
        // 出すのを止めて親から外し、残りが消えてから捨てる。
        GameObject go = aura.Instance;
        aura.Instance = null;
        var systems = go.GetComponentsInChildren<ParticleSystem>(true);
        if (fadeOut && systems.Length > 0 && go.activeInHierarchy)
        {
            foreach (ParticleSystem ps in systems)
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            go.transform.SetParent(null, true);
            Destroy(go, 1.2f);
            return;
        }
        Destroy(go);
    }
}
