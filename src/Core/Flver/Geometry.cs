namespace ERConventionChecker.Core.Flver;

/// <summary>A 3D vector in double precision.</summary>
public readonly record struct D3(double X, double Y, double Z)
{
    public static D3 From(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    public static D3 operator +(D3 a, D3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static D3 operator -(D3 a, D3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static D3 operator *(D3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public double Dot(D3 b) => X * b.X + Y * b.Y + Z * b.Z;
    /// <summary>The cross product by the usual formula.</summary>
    public D3 Cross(D3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(Dot(this));

    /// <summary>The vector scaled to unit length, or null when its length is 1e-12 or less.</summary>
    public D3? Unit()
    {
        double length = Length;
        return length > 1e-12 ? this * (1.0 / length) : null;
    }
}

/// <summary>Ports of er_conventions' checks/geometry.py, with the same limits.</summary>
public static class Geometry
{
    /// <summary>
    /// The directions along which U and V increase across one triangle: solves
    /// e1 = du1 dp/du + dv1 dp/dv and e2 = du2 dp/du + dv2 dp/dv.
    /// </summary>
    /// <returns>(d, dp/du, dp/dv) with d = du1 dv2 - du2 dv1, or null when |d| &lt; 1e-12 (no UV area).</returns>
    public static (double D, D3 DpDu, D3 DpDv)? UvDerivatives(D3 p0, D3 p1, D3 p2,
        (double U, double V) uv0, (double U, double V) uv1, (double U, double V) uv2)
    {
        D3 e1 = p1 - p0, e2 = p2 - p0;
        double du1 = uv1.U - uv0.U, dv1 = uv1.V - uv0.V, du2 = uv2.U - uv0.U, dv2 = uv2.V - uv0.V;
        double d = du1 * dv2 - du2 * dv1;
        if (Math.Abs(d) < 1e-12)
            return null;
        D3 dpDu = (e1 * dv2 - e2 * dv1) * (1.0 / d);
        D3 dpDv = (e2 * du1 - e1 * du2) * (1.0 / d);
        return (d, dpDu, dpDv);
    }
}
