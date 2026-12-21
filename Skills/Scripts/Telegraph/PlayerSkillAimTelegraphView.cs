using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 撃つ技の予兆。<b>銃口から着弾点までの軌道ライン</b>と<b>着弾点の輪</b>。
///
/// 敵の攻撃予兆（<see cref="EnemyExpandingRangeTelegraph"/>）と同じ「輪が満ちたら来る」文法を
/// プレイヤー側にも使う。読み方を新しく覚えさせないためで、
/// 敵の予兆を見て避ける訓練が、そのまま自分の技を当てる訓練になる。
///
/// <b>線と輪を両方出す理由。</b>
/// 輪だけだと、途中の壁や段差で切れていることが分からない
/// ―― 「狙った所に丸が出ているのに当たらない」が起きる。
/// 線だけだと、床のどこへ落ちるのかが遠距離で読めない。片方では足りない。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerSkillAimTelegraphView : MonoBehaviour
{
    const int MaxLinePoints = 24;
    const float GroundProbeUp = 0.4f;
    const float GroundProbeDown = 6f;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    LineRenderer _line;
    Material _lineMat;
    EnemyExpandingRangeTelegraph _impactRing;
    Color _color = new(1f, 0.62f, 0.2f, 1f);
    float _ringRadius = -1f;
    readonly Vector3[] _points = new Vector3[MaxLinePoints];
    readonly RaycastHit[] _groundBuffer = new RaycastHit[8];

    /// <param name="showTrajectoryLine">
    /// 軌道ラインを引くか。OFF なら<b>着弾サークルだけ</b>になる。
    ///
    /// スキルは1発ずつ撃つので線と輪を両方出せるが、<b>杖の通常攻撃は連打される</b>。
    /// 撃つたびに線が走ると画面が線だらけになり、
    /// 一番読ませたい「どこに落ちるか」がかえって埋もれる。
    /// 通常攻撃は輪だけにして、線はスキルの特権として残す ――
    /// そのほうが「今のはスキルだ」も同時に読めるようになる。
    /// </param>
    public static PlayerSkillAimTelegraphView Create(Color color, bool showTrajectoryLine = true)
    {
        var go = new GameObject("PlayerSkillAimTelegraph");
        var view = go.AddComponent<PlayerSkillAimTelegraphView>();
        view._color = color;

        if (showTrajectoryLine)
            view.BuildLine();

        return view;
    }

    /// <param name="fill01">溜めの進行（0〜1）。輪が満ちきった瞬間＝発射。</param>
    public void Apply(in PlayerSkillAimPreview preview, float fill01)
    {
        UpdateLine(in preview);
        UpdateRing(in preview, fill01);
    }

    public void Dispose()
    {
        _impactRing?.Dispose();
        _impactRing = null;

        if (_lineMat != null)
            Destroy(_lineMat);

        if (this != null)
            Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (_impactRing != null)
        {
            _impactRing.Dispose();
            _impactRing = null;
        }

        if (_lineMat != null)
            Destroy(_lineMat);
    }

    void BuildLine()
    {
        _lineMat = CreateLineMaterial(_color);

        _line = gameObject.AddComponent<LineRenderer>();
        _line.sharedMaterial = _lineMat;
        _line.useWorldSpace = true;
        _line.loop = false;
        _line.widthMultiplier = 1f;
        _line.startWidth = 0.055f;
        _line.endWidth = 0.035f;
        _line.numCornerVertices = 2;
        _line.numCapVertices = 2;
        _line.alignment = LineAlignment.View;
        _line.textureMode = LineTextureMode.Stretch;
        _line.shadowCastingMode = ShadowCastingMode.Off;
        _line.receiveShadows = false;
        _line.sortingOrder = 21;
        _line.positionCount = 0;
    }

    void UpdateLine(in PlayerSkillAimPreview preview)
    {
        if (_line == null)
            return;

        if (preview.kind == PlayerSkillAimPreviewKind.Straight)
        {
            _line.positionCount = 2;
            _line.SetPosition(0, preview.muzzle);
            _line.SetPosition(1, preview.impactPoint);
            return;
        }

        // 山なりは刻んで引く。刻み幅を滞空時間で割るので、
        // 近くへ投げても遠くへ投げても線の密度が変わらない。
        int count = MaxLinePoints;
        for (int i = 0; i < count; i++)
        {
            float t = preview.flightSeconds * (i / (float)(count - 1));
            _points[i] = preview.SamplePosition(t);
        }

        // 終点は解いた着弾点そのものに合わせる（サンプリング誤差で輪と線がズレないように）。
        _points[count - 1] = preview.impactPoint;

        _line.positionCount = count;
        _line.SetPositions(_points);
    }

    void UpdateRing(in PlayerSkillAimPreview preview, float fill01)
    {
        Vector3 center = ProjectToGround(preview.impactPoint);

        if (_impactRing == null || !Mathf.Approximately(_ringRadius, preview.impactRadius))
        {
            _impactRing?.Dispose();
            _ringRadius = preview.impactRadius;

            Color fill = _color;
            fill.a = 0.28f;
            _impactRing = EnemyExpandingRangeTelegraph.SpawnCircle(center, _ringRadius, _color, fill);
        }

        _impactRing.SetWorldCenter(center);
        _impactRing.SetFill01(fill01);
    }

    /// <summary>
    /// 着弾点の真下の床へ輪を落とす。壁に当たる弾でも、足元に輪が出ていれば
    /// 「どのあたりで止まるか」が読める。床が見つからなければ着弾点にそのまま置く。
    /// </summary>
    Vector3 ProjectToGround(Vector3 impactPoint)
    {
        int count = Physics.RaycastNonAlloc(
            new Ray(impactPoint + Vector3.up * GroundProbeUp, Vector3.down),
            _groundBuffer,
            GroundProbeDown,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float best = float.MaxValue;
        Vector3 bestPoint = impactPoint;
        for (int i = 0; i < count; i++)
        {
            if (!CombatLineOfSightUtility.IsEnvironmentOccluder(_groundBuffer[i].collider))
                continue;
            if (_groundBuffer[i].distance >= best)
                continue;

            best = _groundBuffer[i].distance;
            bestPoint = _groundBuffer[i].point;
        }

        return bestPoint;
    }

    static Material CreateLineMaterial(Color color)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");

        var mat = new Material(shader) { color = color };
        if (mat.HasProperty(ColorId))
            mat.SetColor(ColorId, color);
        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, color);
        return mat;
    }
}
