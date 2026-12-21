using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 構図の静止画を撮る（2026-11-04・エディタ専用。再生しない）。
/// 使い捨ての別シーン（保存しない）に、スクリプトを外した主人公の複製を置き、左腕を正面へ向け、
/// DrainMawConcept で形を組み立てて、横と肩越し（ゲームのカメラ位置）から撮る。TestScene には何も足さない。
/// </summary>
public static class DrainMawConceptShoot
{
    const string TmpSceneName = "DrainMawConcept_tmp";
    public static string OutDir = "D:/DIMAZE_clean/Claude outputs/venom/concept";
    public static Vector3 HeroPos = new Vector3(0f, 0f, -12f);
    public static Vector3 ArmDir = new Vector3(-0.12f, 0.02f, 1f);   // (right, up, forward)。少し左へ開く（肩越しで頭に隠れないように）
    public static float MagicDistance = 2.0f;
    /// <summary>撮る方向を足す（名前 → 位置・注視点・(画角,0,0)。主人公から見た右・上・前）。カメラの位置の比較用。</summary>
    public static readonly System.Collections.Generic.Dictionary<string, Vector3[]> CustomViews = new System.Collections.Generic.Dictionary<string, Vector3[]>();
    public static Vector3[] SwingTo = { new Vector3(1.72f, 1.85f, -0.80f), new Vector3(-0.3f, 1.45f, 1.5f), new Vector3(55f, 0, 0) };
    public static float SwingIn0 = 0.22f, SwingIn1 = 0.36f, SwingOut0 = 1.22f, SwingOut1 = 1.55f;
    static float SwingK(float t)
    {
        float Sm(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        if (t < SwingOut0) return Sm((t - SwingIn0) / (SwingIn1 - SwingIn0));
        return 1f - Sm((t - SwingOut0) / (SwingOut1 - SwingOut0));
    }
    public static float Yaw = 180f;   // 何もない奥の壁の方を向く
    public static float MagicRadius = 0.32f;

    static Scene _tmp;
    static GameObject _hero, _shape, _magic, _magicVis;
    static DrainMawMagic.Kind _magicKind;
    /// <summary>吸わせる魔法（11/04）。</summary>
    public static DrainMawMagic.Kind MagicKind = DrainMawMagic.Kind.Fire;

    static Scene EnsureScene()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (s.name == TmpSceneName) { _tmp = s; return s; }
        }
        _tmp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        _tmp.name = TmpSceneName;
        return _tmp;
    }

    public static void Cleanup()
    {
        if (_shape) Object.DestroyImmediate(_shape);
        if (_magic) Object.DestroyImmediate(_magic);
        if (_magicVis) Object.DestroyImmediate(_magicVis);
        if (_hero) Object.DestroyImmediate(_hero);
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (s.name == TmpSceneName) { EditorSceneManager.CloseScene(s, true); break; }
        }
    }

    static Transform Find(Transform root, string name, string under = null)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != name) continue;
            if (under == null) return t;
            for (var p = t.parent; p != null; p = p.parent) if (p.name == under) return t;
        }
        return null;
    }

    static void AimBone(Transform bone, Vector3 childPos, Vector3 dir)
    {
        Vector3 cur = childPos - bone.position;
        if (cur.sqrMagnitude < 1e-8f) return;
        bone.rotation = Quaternion.FromToRotation(cur.normalized, dir) * bone.rotation;
    }

    static void EnsureHero()
    {
        if (_hero) return;
        // コンパイルし直すと _hero を忘れて作り直すので、前の主人公が撮影用のシーンに残って重なって写る（11/04）。先に消す
        var tmpScene = EnsureScene();
        foreach (var r in tmpScene.GetRootGameObjects())
            if (r.name == "ConceptHero" || r.name.StartsWith("DrainMawMagic_") || r.name == "DrainMawAnim" || r.name == "RushMock") Object.DestroyImmediate(r);
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab");
        var prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(EnsureScene());
        _hero = (GameObject)Object.Instantiate(pf);
        SceneManager.SetActiveScene(prevActive);
        _hero.name = "ConceptHero";
        _hero.hideFlags = HideFlags.DontSave;
        for (int pass = 0; pass < 4; pass++)
            foreach (var c in _hero.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform || c is Renderer || c is MeshFilter || c is Animator) continue;
                try { Object.DestroyImmediate(c); } catch { }
            }
        var an = _hero.GetComponentInChildren<Animator>(true);
        if (an) an.enabled = false;
        _hero.transform.SetPositionAndRotation(HeroPos, Quaternion.Euler(0f, Yaw, 0f));
    }

    /// <summary>
    /// 時刻 t の主人公の姿勢（体が動く版）。待機の呼吸を t に合わせて進め、体の傾き・左右・肩を足してから腕を向ける。
    /// 腕は世界の向きで狙うので、体が傾いても手は獲物の方を向いたまま（体だけが引っ張られる・踏ん張る）。
    /// </summary>
    static DrainMawConcept.Frame PoseAt(float t, out Vector3 elbow, out Vector3 wrist)
    {
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/hero_idle.anim");
        var an = _hero.GetComponentInChildren<Animator>(true);
        if (idle) idle.SampleAnimation(an ? an.gameObject : _hero, DrainMawAnim.Loose ? 0.3f + t : 0.3f);
        _hero.transform.SetPositionAndRotation(HeroPos, Quaternion.Euler(0f, Yaw, 0f));
        Quaternion yr = Quaternion.Euler(0f, Yaw, 0f); Vector3 fwd = yr * Vector3.forward, right = yr * Vector3.right;
        DrainMawAnim.BodyAt(t, out float lean, out float side, out float shF, out float shU);
        var spine = Find(_hero.transform, "spine"); var chest = Find(_hero.transform, "chest");
        var neck = Find(_hero.transform, "neck"); var head = Find(_hero.transform, "head");
        var shL = Find(_hero.transform, "shoulder.L");
        // 背骨と胸で傾きを分け合う（腰は動かさない）。+ lean で前へ、+ side で左（腕の側）へ
        if (spine) spine.rotation = Quaternion.AngleAxis(lean * 0.8f, right) * Quaternion.AngleAxis(side * 0.8f, fwd) * spine.rotation;
        if (chest) chest.rotation = Quaternion.AngleAxis(lean * 0.75f, right) * Quaternion.AngleAxis(side * 0.6f, fwd) * Quaternion.AngleAxis(-side * 1.0f, Vector3.up) * chest.rotation;
        // 頭は体の傾きの半分を打ち消して、獲物を見続ける
        if (neck) neck.rotation = Quaternion.AngleAxis(-lean * 0.45f, right) * Quaternion.AngleAxis(-side * 0.6f, fwd) * neck.rotation;
        if (head) head.rotation = Quaternion.AngleAxis(-lean * 0.15f, right) * head.rotation;
        // 左肩: 突き出すと前へ、光が上るとすくむ
        if (shL) shL.rotation = Quaternion.AngleAxis(shF * 14f, Vector3.up) * Quaternion.AngleAxis(-shU * 12f, fwd) * shL.rotation;

        // 右腕: 体と逆へ振れて釣り合いを取る（前へ乗り出すと後ろへ、引っこ抜くと前へ）
        var upR = Find(_hero.transform, "upper_arm.R");
        if (upR) upR.rotation = Quaternion.AngleAxis(-lean * 1.3f, right) * Quaternion.AngleAxis(side * 0.8f, fwd) * upR.rotation;
        var upper = Find(_hero.transform, "upper_arm.L");
        var fore = Find(_hero.transform, "forearm.L");
        var hand = Find(_hero.transform, "hand.L");
        var anchor = Find(_hero.transform, "VfxAnchor", "hand.L") ?? hand;
        Vector3 aim = (right * ArmDir.x + Vector3.up * ArmDir.y + fwd * ArmDir.z).normalized;
        // 腕は獲物に引かれて少し振られる（体の左右と同じ向きへ、根元の首と一緒に）
        aim = (Quaternion.AngleAxis(-side * 0.35f, Vector3.up) * Quaternion.AngleAxis(-lean * 0.15f, right) * aim).normalized;
        AimBone(upper, fore.position, aim);
        // 肘はわずかに曲げる（伸ばし切った棒にしない）。引っ張られる間は伸び、踏ん張ると曲がる
        float bend = Mathf.Clamp(6f - lean * 0.4f, 0f, 14f);
        Vector3 foreAim = (Quaternion.AngleAxis(bend, Vector3.Cross(aim, Vector3.up).normalized) * aim).normalized;
        AimBone(fore, hand.position, Vector3.Lerp(foreAim, aim, 0.5f).normalized);
        if (hand.childCount > 0)
        {
            Vector3 fingers = hand.GetChild(0).position - hand.position;
            hand.rotation = Quaternion.FromToRotation(fingers.normalized, (aim + Vector3.up * 0.35f).normalized) * hand.rotation;
        }
        elbow = fore.position; wrist = hand.position;
        var fr = new DrainMawConcept.Frame { o = anchor.position, f = (anchor.position - upper.position).sqrMagnitude > 1e-4f ? aim : aim };
        fr.r = Vector3.Cross(Vector3.up, fr.f).normalized;
        fr.u = Vector3.Cross(fr.f, fr.r);
        return fr;
    }

    /// <summary>主人公を構えの姿勢にし、手の座標系を返す。</summary>
    static DrainMawConcept.Frame Pose(out Vector3 elbow, out Vector3 wrist)
    {
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/hero_idle.anim");
        var an = _hero.GetComponentInChildren<Animator>(true);
        if (idle) idle.SampleAnimation(an ? an.gameObject : _hero, 0.3f);
        _hero.transform.SetPositionAndRotation(HeroPos, Quaternion.Euler(0f, Yaw, 0f));
        var upper = Find(_hero.transform, "upper_arm.L");
        var fore = Find(_hero.transform, "forearm.L");
        var hand = Find(_hero.transform, "hand.L");
        var anchor = Find(_hero.transform, "VfxAnchor", "hand.L") ?? hand;
        Quaternion yr = Quaternion.Euler(0f, Yaw, 0f); Vector3 fwd = yr * Vector3.forward, right = yr * Vector3.right;
        Vector3 aim = (right * ArmDir.x + Vector3.up * ArmDir.y + fwd * ArmDir.z).normalized;
        AimBone(upper, fore.position, aim);
        AimBone(fore, hand.position, aim);
        // 手のひらを前へ（指先を少し上へ）
        if (hand.childCount > 0)
        {
            Vector3 fingers = hand.GetChild(0).position - hand.position;
            hand.rotation = Quaternion.FromToRotation(fingers.normalized, (aim + Vector3.up * 0.35f).normalized) * hand.rotation;
        }
        elbow = fore.position; wrist = hand.position;
        var fr = new DrainMawConcept.Frame { o = anchor.position, f = aim };
        fr.r = Vector3.Cross(Vector3.up, aim).normalized;
        fr.u = Vector3.Cross(aim, fr.r);
        return fr;
    }

    public static string Shoot(int state, string tag, bool side = true, bool shoulder = true, bool front = false)
    {
        EnsureHero();
        if (_shape) Object.DestroyImmediate(_shape);
        if (_magic) Object.DestroyImmediate(_magic);
        var fr = Pose(out var elbow, out var wrist);
        var smr = _hero.GetComponentInChildren<SkinnedMeshRenderer>(true);
        DrainMawConcept.templateCharacterMat = smr.sharedMaterial;
        DrainMawConcept.renderingLayerMask = smr.renderingLayerMask;
        DrainMawConcept.throatMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Combat/VFX/DrainMouth/M_DrainMouth_Throat.mat");
        DrainMawConcept.InitMaterials();
        Vector3 magicPos = fr.o + fr.f * (state == 3 ? 0.98f : MagicDistance);
        var prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(EnsureScene());
        _shape = DrainMawConcept.Build(state, fr, elbow, wrist, magicPos, MagicRadius);
        if (state == 1 || state == 2)
        {
            var fb = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Skills/Prefabs/FX_CFXR_FireBall.prefab");
            _magic = (GameObject)Object.Instantiate(fb);
            _magic.hideFlags = HideFlags.DontSave;
            foreach (var mb in _magic.GetComponentsInChildren<MonoBehaviour>(true)) if (mb) mb.enabled = false;
            _magic.transform.position = state == 1 ? fr.o + fr.f * 4.5f : magicPos;
            _magic.transform.localScale = Vector3.one * (state == 2 ? 1.7f : 3.75f);
            foreach (var ps in _magic.GetComponentsInChildren<ParticleSystem>(true)) ps.Simulate(0.35f, false, true);
        }
        SceneManager.SetActiveScene(prevActive);

        string res = "";
        Quaternion q = Quaternion.Euler(0f, Yaw, 0f);
        if (side) res += Render(state, tag + "_side", HeroPos + q * new Vector3(3.3f, 1.65f, 0.9f), HeroPos + q * new Vector3(-0.15f, 1.3f, 1.3f), 42f) + "\n";
        if (shoulder) res += Render(state, tag + "_shoulder", HeroPos + q * new Vector3(0.6f, 2.5f, -2.7f), HeroPos + q * new Vector3(0.6f, 0.85f, 2.05f), 50f) + "\n";
        if (front) res += Render(state, tag + "_front", HeroPos + q * new Vector3(-1.7f, 0.8f, 3.6f), HeroPos + q * new Vector3(-0.1f, 1.4f, 0.8f), 40f) + "\n";
        return res;
    }

    /// <summary>吸う瞬間のコマ（A〜D）を撮る。</summary>
    public static string ShootAbsorb(string tag, float length, float bulgeAt, float bulgeAmp, float glowFrom, float glowTo,
        int petals, float armGlow, float leak, float ring, bool ringAtMouth, float puff, bool front)
    {
        DrainMawConcept.AbsorbOpt = new DrainMawConcept.Absorb
        {
            length = length, bulgeAt = bulgeAt, bulgeAmp = bulgeAmp, glowFrom = glowFrom, glowTo = glowTo,
            petals = petals, armGlow = armGlow, leak = leak, ringRadius = ring, ringAtMouth = ringAtMouth, puff = puff
        };
        return Shoot(4, tag, true, true, front);
    }

    /// <summary>
    /// 時間の仮組みを 1 コマずつ撮る（再生しない）。views は "side,front,shoulder" の組み合わせ。
    /// コマ i の時刻は i / fps 秒。出力は OutDir/anim/&lt;view&gt;/f_####.jpg。
    /// </summary>
    /// <summary>
    /// 11/04 ビームをよじ登る間、スペルイーターの時間を止め気味にする秒数（0 で止めない）。
    /// 実時間 0.40〜0.45+StretchH の間、DrainMawAnim の時間は 0.40〜0.45 をゆっくり進む。その後は StretchH 遅れて進む。
    /// </summary>
    public static float StretchH = 0f;
    public static float AnimT(float T)
    {
        const float a = 0.40f, b = 0.45f;
        if (StretchH <= 0f || T < a) return T;
        if (T < b + StretchH) return a + (T - a) * (b - a) / (b - a + StretchH);
        return T - StretchH;
    }

    public static string ShootAnim(int from, int to, float fps, string views, int w = 1280, int hgt = 720)
    {
        EnsureHero();
        var fr = Pose(out var elbow, out var wrist);
        DrainMawAnim.Shoulder = Find(_hero.transform, "upper_arm.L").position;
        DrainMawAnim.Rest = fr; DrainMawAnim.HasRest = true;
        var smr = _hero.GetComponentInChildren<SkinnedMeshRenderer>(true);
        DrainMawConcept.templateCharacterMat = smr.sharedMaterial;
        DrainMawConcept.renderingLayerMask = smr.renderingLayerMask;
        DrainMawConcept.throatMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Combat/VFX/DrainMouth/M_DrainMouth_Throat.mat");
        DrainMawConcept.InitMaterials();
        var prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(EnsureScene());
        // 吸わせる魔法の種類（11/04）。火球・氷槍は弾の演出プレハブ、それ以外は DrainMawMagic が組み立てる
        DrainMawAnim.AbsorbColor = DrainMawMagic.ColorOf(MagicKind);
        if (_magic != null && _magicKind != MagicKind) { Object.DestroyImmediate(_magic); _magic = null; }
        if (_magic == null && MagicKind == DrainMawMagic.Kind.Fire)   // 氷槍は DrainMawMagic が結晶を描く
        {
            var fb = AssetDatabase.LoadAssetAtPath<GameObject>(MagicKind == DrainMawMagic.Kind.Ice
                ? "Assets/_Project/RogueAI/Skills/Prefabs/FX_IceSpearBolt.prefab"
                : "Assets/_Project/RogueAI/Skills/Prefabs/FX_CFXR_FireBall.prefab");
            _magic = (GameObject)Object.Instantiate(fb);
            _magic.hideFlags = HideFlags.DontSave;
            foreach (var mb in _magic.GetComponentsInChildren<MonoBehaviour>(true)) if (mb) mb.enabled = false;
        }
        _magicKind = MagicKind;
        Quaternion q = Quaternion.Euler(0f, Yaw, 0f);
        var vlist = views.Split(',');
        int n = 0;
        for (int i = from; i <= to; i++)
        {
            float T = i / fps;
            float t = AnimT(T);
            DrainMawMagic.RealT = T;
            if (_shape) Object.DestroyImmediate(_shape);
            if (_magicVis) Object.DestroyImmediate(_magicVis);
            DrainMawConcept.PurgeTemp();   // 前のコマの使い捨てメッシュ・マテリアルを消す（消し忘れで Unity が固まった）
            fr = PoseAt(t, out elbow, out wrist);
            DrainMawAnim.Shoulder = Find(_hero.transform, "upper_arm.L").position;
            _shape = DrainMawAnim.Build(t, fr, elbow, wrist, out var firePos, out var fireScale);
            if (_magic != null)
            {
                // 触れた瞬間に炎の動きごと止まり（時間を噛んだ時刻で止める）、粒が抜けた分だけ小さく薄くなる
                float remain = DrainMawMagic.BodyRemain(MagicKind, t);
                _magic.SetActive(remain > 0.01f);
                if (remain > 0.01f)
                {
                    _magic.transform.position = firePos;
                    _magic.transform.rotation = Quaternion.LookRotation(-DrainMawAnim.Rest.f, Vector3.up);
                    _magic.transform.localScale = Vector3.one * 2.4f * Mathf.Lerp(0.15f, 1f, remain * remain);
                    foreach (var ps in _magic.GetComponentsInChildren<ParticleSystem>(true)) ps.Simulate(0.3f + Mathf.Min(t, DrainMawAnim.tBite), false, true);
                }
            }
            if (_magicVis) Object.DestroyImmediate(_magicVis);
            _magicVis = DrainMawMagic.Build(MagicKind, t, DrainMawAnim.Rest, DrainMawAnim.Rest.o + DrainMawAnim.Rest.f * (DrainMawAnim.LungeL + 0.15f));
            foreach (var v in vlist)
            {
                Vector3 pos, look; float fov;
                switch (v.Trim())
                {
                    case "side": pos = HeroPos + q * new Vector3(3.6f, 1.6f, 1.1f); look = HeroPos + q * new Vector3(-0.15f, 1.3f, 1.5f); fov = 44f; break;
                    case "front": pos = HeroPos + q * new Vector3(-3.3f, 1.0f, 3.1f); look = HeroPos + q * new Vector3(0.1f, 1.4f, 1.1f); fov = 42f; break;
                    default:
                        Vector3[] cv;
                        if (v.Trim() == "swing")
                        {
                            // いつものカメラ → 噛む直前に右へ回り込む → 飲んだ後に戻る（主人公の腰を中心に回す）
                            float k = SwingK(t);
                            Vector3 piv = new Vector3(0f, 1.4f, 0f);
                            Vector3 p0 = new Vector3(0.6f, 2.5f, -2.7f) - piv, p1 = SwingTo[0] - piv;
                            Vector3 pk = Vector3.Slerp(p0, p1, k);
                            pos = HeroPos + q * (piv + pk);
                            look = HeroPos + q * Vector3.Lerp(new Vector3(0.6f, 0.85f, 2.05f), SwingTo[1], k);
                            fov = Mathf.Lerp(50f, SwingTo[2].x, k);
                            break;
                        }
                        if (CustomViews.TryGetValue(v.Trim(), out cv)) { pos = HeroPos + q * cv[0]; look = HeroPos + q * cv[1]; fov = cv[2].x; break; }
                        pos = HeroPos + q * new Vector3(0.6f, 2.5f, -2.7f); look = HeroPos + q * new Vector3(0.6f, 0.85f, 2.05f); fov = 50f; break;
                }
                RenderTo(Path.Combine(OutDir, "anim", v.Trim(), $"f_{i:0000}.jpg"), pos, look, fov, w, hgt);
            }
            n++;
        }
        SceneManager.SetActiveScene(prevActive);
        return "frames=" + n;
    }

    /// <summary>
    /// 主人公のアニメのクリップを時刻ごとに姿勢へ当てて撮る（再生しない。アニメの点検用）。
    /// view は CustomViews の名前（主人公から見た位置）。出力は OutDir/clips/&lt;tag&gt;/t_####.jpg（#### はミリ秒）。
    /// </summary>
    public static string ShootClip(string clipPath, float[] times, string view, string tag, int w = 960, int hgt = 540)
    {
        AnimationClip clip = null;
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(clipPath)) { var cc = o as AnimationClip; if (cc != null && !cc.name.StartsWith("__preview")) { clip = cc; break; } }
        if (clip == null) return "no clip " + clipPath;
        // 部品を外した複製だとクリップが当たらないことがあったので、プレハブをそのまま複製して当てる（撮ったら消す）
        var prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(EnsureScene());
        if (_hero) _hero.SetActive(false);
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab");
        var full = (GameObject)Object.Instantiate(pf);
        full.hideFlags = HideFlags.DontSave;
        full.name = "ConceptHeroClip";
        var an = full.GetComponentInChildren<Animator>(true);
        if (_shape) Object.DestroyImmediate(_shape);
        if (_magic) _magic.SetActive(false);
        Quaternion q = Quaternion.Euler(0f, Yaw, 0f);
        Vector3[] cv;
        if (!CustomViews.TryGetValue(view, out cv)) cv = new[] { new Vector3(3.2f, 1.4f, 0.6f), new Vector3(0f, 0.9f, 0.3f), new Vector3(45f, 0, 0) };
        foreach (var t in times)
        {
            full.transform.SetPositionAndRotation(HeroPos, q);
            clip.SampleAnimation(an ? an.gameObject : full, t);
            full.transform.SetPositionAndRotation(HeroPos, q);
            var baked = BakeSkinned(full);
            RenderTo(Path.Combine(OutDir, "clips", tag, $"t_{Mathf.RoundToInt(t * 1000f):0000}.jpg"), HeroPos + q * cv[0], HeroPos + q * cv[1], cv[2].x, w, hgt);
            foreach (var b in baked) if (b) Object.DestroyImmediate(b);
            foreach (var smr in full.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.forceRenderingOff = false;
        }
        Object.DestroyImmediate(full);
        if (_hero) _hero.SetActive(true);
        SceneManager.SetActiveScene(prevActive);
        return clip.name + " len=" + clip.length.ToString("F2") + " n=" + times.Length;
    }

    /// <summary>編集中は SkinnedMesh の変形が撮影に反映されないことがあるので、今の姿勢を焼いた普通のメッシュに置き換えて撮る。</summary>
    public static System.Collections.Generic.List<GameObject> BakeSkinned(GameObject root)
    {
        var list = new System.Collections.Generic.List<GameObject>();
        foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
        {
            if (!smr.enabled || smr.sharedMesh == null) continue;
            var m = new Mesh { hideFlags = HideFlags.DontSave };
            smr.BakeMesh(m, false);   // この体は scale 100 なので、true だと点に潰れる
            var go = new GameObject("baked_" + smr.name) { hideFlags = HideFlags.DontSave };
            go.transform.SetPositionAndRotation(smr.transform.position, smr.transform.rotation);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = smr.sharedMaterials;
            mr.renderingLayerMask = smr.renderingLayerMask;
            mr.shadowCastingMode = smr.shadowCastingMode;
            smr.forceRenderingOff = true;
            list.Add(go);
        }
        return list;
    }

    /// <summary>
    /// 11/04 突進魔法の構え・突きの見本（RushPoseBuilder の姿勢）。k: 0=構え 1=突き（間は混ぜる）。
    /// 構えでは左手の前に風の魔法陣、突きでは剣の前に風の筋。views は CustomViews の名前（カンマ区切り）。
    /// </summary>
    public static Vector3 RushPos = new Vector3(400f, 0f, 400f);   // 何も無い所（看板が写らない）。床は撮るときに敷く

    public static string ShootRushPose(float[] ks, string views, string tag, int w = 1280, int hgt = 720)
    {
        var prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(EnsureScene());
        if (_hero) _hero.SetActive(false);
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab");
        var full = (GameObject)Object.Instantiate(pf);
        full.hideFlags = HideFlags.DontSave;
        full.name = "ConceptHeroRush";
        var an = full.GetComponentInChildren<Animator>(true);
        Transform root = an ? an.transform : full.transform;
        RushPoseBuilder.AttachMockSword(root);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.hideFlags = HideFlags.DontSave; floor.name = "RushFloor";
        floor.transform.position = RushPos; floor.transform.localScale = Vector3.one * 4f;
        var fm = new Material(Shader.Find("Universal Render Pipeline/Lit")) { hideFlags = HideFlags.DontSave };
        fm.SetColor("_BaseColor", new Color(0.32f, 0.36f, 0.44f)); floor.GetComponent<Renderer>().sharedMaterial = fm;
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/hero_idle.anim");
        var style = AssetDatabase.LoadAssetAtPath<MagicCircleStyle>("Assets/_Project/RogueAI/Combat/VFX/MagicCircle/Styles/MagicCircle_Wind.asset");
        Quaternion q = Quaternion.Euler(0f, Yaw, 0f);
        Vector3 fwd = q * Vector3.forward;
        Transform handR = null, handL = null, hip2 = null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) { if (t.name == "hand.R") handR = t; if (t.name == "hand.L") handL = t; if (t.name == "hips.002") hip2 = t; }
        System.Action reset = () => { full.transform.SetPositionAndRotation(RushPos, q); idle.SampleAnimation(root.gameObject, 0f); full.transform.SetPositionAndRotation(RushPos, q); };
        reset();
        Vector3 blade = RushPoseBuilder.BladeLocalAxis(handR);
        var all = root.GetComponentsInChildren<Transform>(true);
        int n = 0;
        foreach (float k in ks)
        {
            reset();
            RushPoseBuilder.Apply(root, RushPoseBuilder.Stance, blade);
            var a = new Quaternion[all.Length];
            for (int i = 0; i < all.Length; i++) a[i] = all[i].localRotation;
            Vector3 hipA = hip2 ? hip2.localPosition : Vector3.zero;
            if (k > 0.001f)
            {
                reset();
                RushPoseBuilder.Apply(root, RushPoseBuilder.Thrust, blade);
                Vector3 hipB = hip2 ? hip2.localPosition : Vector3.zero;
                for (int i = 0; i < all.Length; i++) all[i].localRotation = Quaternion.SlerpUnclamped(a[i], all[i].localRotation, k);
                if (hip2) hip2.localPosition = Vector3.LerpUnclamped(hipA, hipB, k);
            }
            if (_magicVis) Object.DestroyImmediate(_magicVis);
            DrainMawConcept.PurgeTemp();
            _magicVis = new GameObject("RushMock") { hideFlags = HideFlags.DontSave };
            float circ = 1f - Mathf.Clamp01(k * 2f);
            if (style != null && circ > 0.01f && handL != null)
                DrainMawMagic.DrawCircle(_magicVis.transform, style, handL.position + fwd * 0.16f, -fwd, Vector3.up, 0.3f, 0.32f, 1f, circ);
            var baked = BakeSkinned(full);
            foreach (var v in views.Split(','))
            {
                Vector3[] cv;
                if (!CustomViews.TryGetValue(v.Trim(), out cv)) continue;
                RenderTo(Path.Combine(OutDir, "rushpose", tag, v.Trim() + $"_{n:00}.jpg"), RushPos + q * cv[0], RushPos + q * cv[1], cv[2].x, w, hgt);
            }
            foreach (var b in baked) if (b) { var mf = b.GetComponent<MeshFilter>(); if (mf) Object.DestroyImmediate(mf.sharedMesh); Object.DestroyImmediate(b); }
            foreach (var smr in full.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.forceRenderingOff = false;
            n++;
        }
        if (_magicVis) Object.DestroyImmediate(_magicVis);
        Object.DestroyImmediate(full); Object.DestroyImmediate(floor); Object.DestroyImmediate(fm);
        if (_hero) _hero.SetActive(true);
        SceneManager.SetActiveScene(prevActive);
        return "poses=" + n + " blade=" + blade;
    }

    static void RenderTo(string path, Vector3 pos, Vector3 look, float fov, int w, int hgt)
    {
        var main = Camera.main;
        var go = new GameObject("ConceptCam") { hideFlags = HideFlags.DontSave };
        var cam = go.AddComponent<Camera>();
        if (main) cam.CopyFrom(main);
        cam.fieldOfView = fov; cam.nearClipPlane = 0.05f;
        go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        if (main) { var md = main.GetUniversalAdditionalCameraData(); data.volumeLayerMask = md.volumeLayerMask; data.antialiasing = md.antialiasing; }
        if (_shape)
            foreach (var tr in _shape.GetComponentsInChildren<Transform>(true))
                if (tr.name == "halo") tr.rotation = Quaternion.LookRotation(tr.position - pos, Vector3.up);
        if (_magicVis)
            foreach (var tr in _magicVis.GetComponentsInChildren<Transform>(true))
                if (tr.name == "halo") tr.rotation = Quaternion.LookRotation(tr.position - pos, Vector3.up);
        var rt = RenderTexture.GetTemporary(w, hgt, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
        cam.targetTexture = rt;
        cam.Render();
        var prev = RenderTexture.active; RenderTexture.active = rt;
        var tex = new Texture2D(w, hgt, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, hgt), 0, 0); tex.Apply();
        RenderTexture.active = prev;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, tex.EncodeToJPG(90));
        cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt);
        Object.DestroyImmediate(go); Object.DestroyImmediate(tex);
    }

    static string Render(int state, string name, Vector3 pos, Vector3 look, float fov)
    {
        var main = Camera.main;
        var go = new GameObject("ConceptCam") { hideFlags = HideFlags.DontSave };
        var cam = go.AddComponent<Camera>();
        if (main) cam.CopyFrom(main);
        cam.fieldOfView = fov; cam.nearClipPlane = 0.05f;
        go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        if (main) { var md = main.GetUniversalAdditionalCameraData(); data.volumeLayerMask = md.volumeLayerMask; data.antialiasing = md.antialiasing; }
        // 光のにじみの板をこのカメラへ向ける
        if (_shape)
            foreach (var tr in _shape.GetComponentsInChildren<Transform>(true))
                if (tr.name == "halo") tr.rotation = Quaternion.LookRotation(tr.position - pos, Vector3.up);
        if (_magicVis)
            foreach (var tr in _magicVis.GetComponentsInChildren<Transform>(true))
                if (tr.name == "halo") tr.rotation = Quaternion.LookRotation(tr.position - pos, Vector3.up);
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
        cam.targetTexture = rt;
        cam.Render();
        var prev = RenderTexture.active; RenderTexture.active = rt;
        var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
        RenderTexture.active = prev;
        Directory.CreateDirectory(OutDir);
        string path = Path.Combine(OutDir, name + ".png");
        File.WriteAllBytes(path, tex.EncodeToPNG());
        cam.targetTexture = null; rt.Release();
        Object.DestroyImmediate(go); Object.DestroyImmediate(tex);
        return path;
    }
}
