using UnityEditor;
using UnityEngine;

/// <summary>
/// スペルイーターの長さを、エディタの中だけで自由に変えるタブ（2026-11-19 本人「ビルド前限定でタブを作って、長さは自由に変えられるように」）。
/// メニュー: DIMAZE/スペルイーター/長さの調整（エディタ専用）。Editor フォルダなのでビルドには入らない。
/// このタブを開いていて「上書きする」が ON の間だけ効く。閉じると枝の値に戻る。
/// </summary>
public class SpellEaterTuningWindow : EditorWindow
{
    const string Key = "DIMAZE.SpellEaterTuning.";
    const float BaseTravelMeters = 3f;   // PlayerDrainHoleSkill.travelDistanceMeters の既定

    bool _on;
    float _reachMeters = 6f;
    float _suctionMeters = 3f;
    float _coneDegrees = 70f;
    // コードの既定と同じ値（閉じた時・「既定に戻す」で戻す先）
    const float DefStop = 0.5f, DefReachMul = 0f, DefChewMul = 0.4f, DefLag = 0.11f, DefBow = 1f, DefSag = 0.035f;
    const float DefIdle = 6f, DefBrake = 0.16f, DefTurn = 45f;
    float _turn = DefTurn;
    const float DefTail = 3f;
    float _tail = DefTail;
    float _idleDeg = DefIdle, _brake = DefBrake;
    bool _keepFacing = true;
    bool _moveLimit = true, _soft = true;
    float _stopSeconds = DefStop, _reachMul = DefReachMul, _chewMul = DefChewMul, _softLag = DefLag, _softBow = DefBow, _softSag = DefSag;

    [MenuItem("DIMAZE/スペルイーター/長さの調整（エディタ専用）")]
    static void Open() => GetWindow<SpellEaterTuningWindow>("スペルイーター調整");

    void OnEnable()
    {
        _on = EditorPrefs.GetBool(Key + "on", false);
        _reachMeters = EditorPrefs.GetFloat(Key + "reach", 6f);
        _suctionMeters = EditorPrefs.GetFloat(Key + "suction", 3f);
        _coneDegrees = EditorPrefs.GetFloat(Key + "cone", 70f);
        _moveLimit = EditorPrefs.GetBool(Key + "moveLimit", true);
        _stopSeconds = EditorPrefs.GetFloat(Key + "stopSeconds", DefStop);
        _reachMul = EditorPrefs.GetFloat(Key + "reachMul", DefReachMul);
        _chewMul = EditorPrefs.GetFloat(Key + "chewMul", DefChewMul);
        _soft = EditorPrefs.GetBool(Key + "soft", true);
        _softLag = EditorPrefs.GetFloat(Key + "softLag", DefLag);
        _softBow = EditorPrefs.GetFloat(Key + "softBow", DefBow);
        _softSag = EditorPrefs.GetFloat(Key + "softSag", DefSag);
        _idleDeg = EditorPrefs.GetFloat(Key + "idleDeg", DefIdle);
        _brake = EditorPrefs.GetFloat(Key + "brake", DefBrake);
        _keepFacing = EditorPrefs.GetBool(Key + "keepFacing", true);
        _turn = EditorPrefs.GetFloat(Key + "turn", DefTurn);
        _tail = EditorPrefs.GetFloat(Key + "tail", DefTail);
        Apply();
        ApplyFeel();
    }

    void OnDisable() => Clear();

    void OnInspectorUpdate() => Repaint();   // 実際の数字を見続けられるように

    void OnGUI()
    {
        EditorGUILayout.HelpBox("エディタの中だけ。ビルドには入らない。\nこのタブを開いていて「上書きする」が ON の間だけ効く（Play 中もすぐ変わる）。閉じると枝の値に戻る。", MessageType.Info);
        EditorGUI.BeginChangeCheck();
        _on = EditorGUILayout.ToggleLeft("上書きする", _on);
        using (new EditorGUI.DisabledScope(!_on))
        {
            _reachMeters = EditorGUILayout.Slider("口が伸びる長さ (m)", _reachMeters, 0f, 40f);
            _suctionMeters = EditorGUILayout.Slider("その先から吸い寄せる (m)", _suctionMeters, 0f, 30f);
            _coneDegrees = EditorGUILayout.Slider("扇の角度 (°)", _coneDegrees, 10f, 360f);
        }
        if (EditorGUI.EndChangeCheck())
        {
            EditorPrefs.SetBool(Key + "on", _on);
            EditorPrefs.SetFloat(Key + "reach", _reachMeters);
            EditorPrefs.SetFloat(Key + "suction", _suctionMeters);
            EditorPrefs.SetFloat(Key + "cone", _coneDegrees);
            Apply();
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("発動中の足（いつでも効く・閉じると既定に戻る）", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        _moveLimit = EditorGUILayout.ToggleLeft("発動中は足を止める／遅くする", _moveLimit);
        _stopSeconds = EditorGUILayout.Slider("止まる長さ (秒)", _stopSeconds, 0f, 1.5f);
        _reachMul = EditorGUILayout.Slider("その間の歩く速さ (0=止まる)", _reachMul, 0f, 1f);
        _chewMul = EditorGUILayout.Slider("食べている間の歩く速さ", _chewMul, 0f, 1f);
        EditorGUILayout.LabelField("首のやわらかさ", EditorStyles.boldLabel);
        _soft = EditorGUILayout.ToggleLeft("首をやわらかくする", _soft);
        _softLag = EditorGUILayout.Slider("口の先の遅れ (秒)", _softLag, 0f, 0.4f);
        _softBow = EditorGUILayout.Slider("真ん中のたわみ", _softBow, 0f, 3f);
        _softSag = EditorGUILayout.Slider("重さで垂れる (m/m)", _softSag, 0f, 0.15f);
        _idleDeg = EditorGUILayout.Slider("待つ間のゆらぎ (°)", _idleDeg, 0f, 20f);
        _brake = EditorGUILayout.Slider("止まるまでの滑り (秒)", _brake, 0.01f, 0.6f);
        _keepFacing = EditorGUILayout.ToggleLeft("食べている間も体は口の方を向く", _keepFacing);
        _turn = EditorGUILayout.Slider("発動中に向きを変えられる速さ (°/秒・0=制限なし)", _turn, 0f, 720f);
        _tail = EditorGUILayout.Slider("食べた後、体の前で止まる間の速さ (1=前のまま)", _tail, 1f, 8f);
        if (EditorGUI.EndChangeCheck())
        {
            EditorPrefs.SetBool(Key + "moveLimit", _moveLimit);
            EditorPrefs.SetFloat(Key + "stopSeconds", _stopSeconds);
            EditorPrefs.SetFloat(Key + "reachMul", _reachMul);
            EditorPrefs.SetFloat(Key + "chewMul", _chewMul);
            EditorPrefs.SetBool(Key + "soft", _soft);
            EditorPrefs.SetFloat(Key + "softLag", _softLag);
            EditorPrefs.SetFloat(Key + "softBow", _softBow);
            EditorPrefs.SetFloat(Key + "softSag", _softSag);
            EditorPrefs.SetFloat(Key + "idleDeg", _idleDeg);
            EditorPrefs.SetFloat(Key + "brake", _brake);
            EditorPrefs.SetBool(Key + "keepFacing", _keepFacing);
            EditorPrefs.SetFloat(Key + "turn", _turn);
            EditorPrefs.SetFloat(Key + "tail", _tail);
            ApplyFeel();
        }
        if (GUILayout.Button("足と首を既定に戻す"))
        {
            _moveLimit = true; _stopSeconds = DefStop; _reachMul = DefReachMul; _chewMul = DefChewMul;
            _soft = true; _softLag = DefLag; _softBow = DefBow; _softSag = DefSag; _idleDeg = DefIdle; _brake = DefBrake; _keepFacing = true; _turn = DefTurn; EditorPrefs.DeleteKey(Key + "turn"); _tail = DefTail; EditorPrefs.DeleteKey(Key + "tail");
            foreach (string k in new[] { "moveLimit", "stopSeconds", "reachMul", "chewMul", "soft", "softLag", "softBow", "softSag", "idleDeg", "brake", "keepFacing" }) EditorPrefs.DeleteKey(Key + k);
            ApplyFeel();
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("枝の値（上書きしない時）", EditorStyles.boldLabel);
        for (int i = 0; i < SpellEaterTree.ReachScaleByLevel.Length; i++)
            EditorGUILayout.LabelField("  段 " + i, "長さ " + (BaseTravelMeters * SpellEaterTree.ReachScaleByLevel[i]).ToString("0.#") + " m ／ 吸い寄せ " + SpellEaterTree.SuctionRadiusByLevel[i].ToString("0.#") + " m");

        if (Application.isPlaying)
        {
            var skill = Object.FindFirstObjectByType<PlayerDrainHoleSkill>();
            if (skill != null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("今の実際の数字（Play 中）", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("  口が伸びる長さ", skill.TravelDistanceMeters.ToString("0.##") + " m");
                EditorGUILayout.LabelField("  吸い寄せ", SpellEaterTree.SuctionRadius.ToString("0.##") + " m");
                EditorGUILayout.LabelField("  扇の角度", skill.AutoAimConeDegrees.ToString("0") + "°");
            }
        }
    }

    void Apply()
    {
        if (!_on) { Clear(); ApplyFeel(); return; }
        SpellEaterTree.DebugReachScale = _reachMeters / BaseTravelMeters;
        SpellEaterTree.DebugSuctionRadius = _suctionMeters;
        PlayerDrainHoleSkill.DebugConeDegrees = _coneDegrees;
    }

    void ApplyFeel()
    {
        PlayerDrainHoleSkill.EatMoveLimit = _moveLimit;
        PlayerDrainHoleSkill.EatStopSeconds = _stopSeconds;
        PlayerDrainHoleSkill.EatReachMoveMul = _reachMul;
        PlayerDrainHoleSkill.EatChewMoveMul = _chewMul;
        SpellEaterVisual.SoftNeck = _soft;
        SpellEaterVisual.SoftNeckLag = _softLag;
        SpellEaterVisual.SoftNeckBow = _softBow;
        SpellEaterVisual.SoftNeckSag = _softSag;
        SpellEaterVisual.SoftIdleDegrees = _idleDeg;
        PlayerDrainHoleSkill.EatBrakeSeconds = _brake;
        PlayerDrainHoleSkill.EatKeepFacing = _keepFacing;
        PlayerDrainHoleSkill.EatTurnDegreesPerSecond = _turn;
        SpellEaterVisual.EatTailSpeed = _tail;
    }

    static void Clear()
    {
        PlayerDrainHoleSkill.EatMoveLimit = true;
        PlayerDrainHoleSkill.EatStopSeconds = DefStop;
        PlayerDrainHoleSkill.EatReachMoveMul = DefReachMul;
        PlayerDrainHoleSkill.EatChewMoveMul = DefChewMul;
        SpellEaterVisual.SoftNeck = true;
        SpellEaterVisual.SoftNeckLag = DefLag;
        SpellEaterVisual.SoftNeckBow = DefBow;
        SpellEaterVisual.SoftNeckSag = DefSag;
        SpellEaterVisual.SoftIdleDegrees = DefIdle;
        PlayerDrainHoleSkill.EatBrakeSeconds = DefBrake;
        PlayerDrainHoleSkill.EatKeepFacing = true;
        PlayerDrainHoleSkill.EatTurnDegreesPerSecond = DefTurn;
        SpellEaterVisual.EatTailSpeed = DefTail;
        SpellEaterTree.DebugReachScale = -1f;
        SpellEaterTree.DebugSuctionRadius = -1f;
        PlayerDrainHoleSkill.DebugConeDegrees = -1f;
    }
}
