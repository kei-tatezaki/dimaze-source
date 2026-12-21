using UnityEngine;

/// <summary>
/// スイッチ魔法を選んでいる間、クロスヘアが狙っている陣を白く点滅させる（2026-10-18・3 層）。
/// 撃つときと同じ判定（<see cref="SwitchSigilSkillEffect.FindTarget"/>）なので「光っている陣＝撃てば起きる陣」。
/// 場面に陣が無いときは何もしない。自動で 1 つ作られる（<see cref="enabledGlobally"/> で止められる）。
/// </summary>
public sealed class SwitchSigilAimHighlighter : MonoBehaviour
{
    public const string SwitchSkillId = "switch_sigil";

    /// <summary>止めたいとき false（デバッグ用）。</summary>
    public static bool enabledGlobally = true;

    PlayerSkillRegistry _registry;
    float _nextFind;
    PlayerSkillDefinition _cachedDef;
    SwitchSigilSkillEffect _cachedFx;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        var go = new GameObject("[SwitchSigilAimHighlighter]");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideInHierarchy;
        go.AddComponent<SwitchSigilAimHighlighter>();
    }

    void LateUpdate()
    {
        if (!enabledGlobally || SigilRegistry.All.Count == 0 || Time.timeScale <= 0f)
            return;
        if (_registry == null)
        {
            if (Time.unscaledTime < _nextFind) return;
            _nextFind = Time.unscaledTime + 1f;
            _registry = PlayerSkillRegistry.FindPlayerInstance();
            if (_registry == null) return;
        }
        PlayerSkillDefinition def = _registry.GetSelectedWheelSkill();
        if (def == null || def.skillId != SwitchSkillId)
            return;
        if (def != _cachedDef)
        {
            _cachedDef = def;
            _cachedFx = null;
            if (def.effects != null)
                for (int i = 0; i < def.effects.Length; i++)
                    if (def.effects[i] is SwitchSigilSkillEffect fx) { _cachedFx = fx; break; }
        }
        Camera cam = Camera.main;
        if (cam == null) return;

        Transform owner = _registry.transform.root;
        Vector3 muzzle = _registry.transform.position + Vector3.up * 1.4f;
        float range = _cachedFx != null ? _cachedFx.MaxRange : 32f;
        float forgive = _cachedFx != null ? _cachedFx.AimForgiveness : 0.7f;
        ISwitchableSigil target = SwitchSigilSkillEffect.FindTarget(cam.transform.position, cam.transform.forward, muzzle, owner, range, forgive);
        if (target == null || (target as Object) == null || !target.CanBeSwitched)
            return;
        SigilFeedback fb = target.transform.GetComponent<SigilFeedback>();
        if (fb != null) fb.MarkAimed();
    }
}
