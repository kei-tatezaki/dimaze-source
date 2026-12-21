using UnityEngine;

/// <summary>
/// 3次ベジェ曲線に沿って<b>等速</b>で飛ぶ弾の経路。氷槍の弧の軌道（プレイヤーの槍・ウィザードの槍）が共有する。
///
/// <b>弾クラスごとに式を持たない。</b>
/// プレイヤーの弾（<see cref="PlayerSwordQiProjectile"/>）と敵の弾（<see cref="EnemyRangedProjectile"/>）は
/// 別クラスだが、「曲線の式」と「弧の決め方」は1つにしておく ――
/// 片方だけ式や上限を変えると、敵の槍とプレイヤーの槍で弧の意味が変わる。
///
/// 経路の終点を過ぎたあとは、<b>終点での接線の向きへそのまま直進</b>する。
/// 曲線を出た瞬間に向きが折れると、槍が角を曲がったように見える ――
/// 終点側の制御点を「終点の手前、直進したい向きの延長線上」に置けば、曲線から直線へ滑らかにつながる。
/// </summary>
public struct BezierFlightPath
{
    Vector3 _p0, _p1, _p2, _p3;
    float _t;
    float _speed;
    Vector3 _exitDirection;

    /// <summary>この経路で飛んでいるか。default（未設定）は false で、弾は従来どおりの直進になる。</summary>
    public bool IsActive { get; private set; }

    /// <summary>撃ち出す瞬間の向き（始点での接線）。</summary>
    public Vector3 InitialHeading { get; private set; }

    /// <summary>経路を作る。始点・制御点・終点・速さのどれかが退化していれば false（弾は直進のまま）。</summary>
    public static bool TryCreate(
        Vector3 start,
        Vector3 control1,
        Vector3 control2,
        Vector3 end,
        float speed,
        out BezierFlightPath path)
    {
        path = default;

        Vector3 initial = control1 - start;
        Vector3 exit = end - control2;
        if (speed <= 1e-3f || initial.sqrMagnitude < 1e-6f || exit.sqrMagnitude < 1e-6f)
            return false;

        path = new BezierFlightPath
        {
            _p0 = start,
            _p1 = control1,
            _p2 = control2,
            _p3 = end,
            _t = 0f,
            _speed = speed,
            _exitDirection = exit.normalized,
            InitialHeading = initial.normalized,
            IsActive = true,
        };
        return true;
    }

    /// <summary>
    /// 1 フレーム進めた移動量を返す。<paramref name="from"/> は弾の<b>いまの位置</b>
    /// （Rigidbody で動かす弾は body.position を渡すこと）。
    ///
    /// ベジェは媒介変数 t を一定刻みで進めると、曲がりの強い所で速さが変わる。
    /// t の刻みを「そこでの接線の長さ」で割って決め、さらに区間の中点で測り直す ――
    /// 氷槍は速い弾なので、速さが揺れると『加速して見える』。
    /// </summary>
    /// <param name="heading">このフレームの進行方向（正規化済み）。</param>
    public Vector3 Advance(Vector3 from, float dt, out Vector3 heading)
    {
        float travel = _speed * dt;

        if (_t >= 1f)
        {
            heading = _exitDirection;
            return _exitDirection * travel;
        }

        float dT = travel / Mathf.Max(1e-3f, Derivative(_t).magnitude);
        float midT = Mathf.Min(1f, _t + dT * 0.5f);
        dT = travel / Mathf.Max(1e-3f, Derivative(midT).magnitude);

        _t = Mathf.Min(1f, _t + dT);

        Vector3 step = Point(_t) - from;
        heading = step.sqrMagnitude > 1e-8f ? step.normalized : Derivative(_t).normalized;
        return step;
    }

    Vector3 Point(float t)
    {
        float u = 1f - t;
        return u * u * u * _p0
             + 3f * u * u * t * _p1
             + 3f * u * t * t * _p2
             + t * t * t * _p3;
    }

    Vector3 Derivative(float t)
    {
        float u = 1f - t;
        return 3f * u * u * (_p1 - _p0)
             + 6f * u * t * (_p2 - _p1)
             + 3f * t * t * (_p3 - _p2);
    }

    /// <summary>
    /// 狙点で元の照準線へ戻る、ランダムな弧の制御点を作る。
    ///
    /// <b>弧は必ず狙点で照準線へ戻る。</b>終点側の制御点を照準線の上に置くので、
    /// 横へ膨らむのは撃ち出しから狙点までの間だけ。狙点とその先は直線のときと同じ ――
    /// 着弾の予兆（輪）は嘘にならない。
    ///
    /// 1 本ごとに左右・大きさ・縦の振れを引き直す。
    /// </summary>
    /// <param name="tipOffset">
    /// 弾の原点から判定（穂先）までの距離。判定が穂先にある弾（氷槍）は、
    /// 原点ではなく<b>穂先が狙点に着く</b>ように終点を手前へ寄せる。判定が原点の弾は 0。
    /// </param>
    /// <param name="bulgeRatioRange">膨らみの大きさ（狙点までの距離に対する比）。1 本ごとにこの範囲から選ぶ。</param>
    /// <param name="maxBulgeMeters">膨らみの上限（m）。</param>
    /// <param name="verticalRatio">膨らむ向きの縦成分。0 なら真横（左右）だけ。</param>
    /// <param name="minDistanceMeters">狙点がこれより近いと弧を作らない（至近は直線のほうが当たる）。</param>
    public static bool TryBuildRandomArc(
        Vector3 start,
        Vector3 target,
        float tipOffset,
        Vector2 bulgeRatioRange,
        float maxBulgeMeters,
        float verticalRatio,
        float minDistanceMeters,
        out Vector3 control1,
        out Vector3 control2,
        out Vector3 end)
    {
        control1 = control2 = end = default;

        Vector3 chord = target - start;
        float distance = chord.magnitude;
        if (distance < Mathf.Max(1f, minDistanceMeters))
            return false;

        Vector3 axis = chord / distance;

        float pathDistance = distance - Mathf.Max(0f, tipOffset);
        if (pathDistance < 1f)
            return false;

        end = start + axis * pathDistance;

        float ratioMin = Mathf.Min(bulgeRatioRange.x, bulgeRatioRange.y);
        float ratioMax = Mathf.Max(bulgeRatioRange.x, bulgeRatioRange.y);
        float bulge = Mathf.Min(pathDistance * Random.Range(ratioMin, ratioMax), maxBulgeMeters);
        if (bulge < 0.05f)
            return false;

        // 軸に直交する「横」と「縦」。真上・真下を撃っても横が潰れないよう、基準を切り替える。
        Vector3 right = Vector3.Cross(Vector3.up, axis);
        if (right.sqrMagnitude < 1e-4f)
            right = Vector3.Cross(Vector3.forward, axis);
        right.Normalize();
        Vector3 up = Vector3.Cross(axis, right);

        float horizontal = Random.value < 0.5f ? -1f : 1f;
        float vertical = Random.Range(-verticalRatio, verticalRatio);
        Vector3 side = (right * horizontal + up * vertical).normalized;

        // 3次ベジェの横ずれは 3(1-t)^2 t * c で、最大値は 4c/9。
        // 実際の膨らみを bulge にしたいので c = bulge * 2.25 を始点側の制御点に与える。
        const float controlScale = 2.25f;
        float handle = pathDistance * 0.35f;

        control1 = start + axis * handle + side * (bulge * controlScale);
        // 終点側は照準線の上。ここから終点への向きが、そのまま狙点以降の直進の向きになる。
        control2 = end - axis * handle;
        return true;
    }
}
