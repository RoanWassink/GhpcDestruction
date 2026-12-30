using System;

namespace GhpcDestruction.Logic
{
    /// <summary>Plain vector so everything in Logic runs and is tested without Unity.</summary>
    public readonly struct V3
    {
        public readonly double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator -(V3 a) => new V3(-a.X, -a.Y, -a.Z);
        public static V3 operator *(V3 a, double s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double Length => Math.Sqrt(Dot(this, this));
        public V3 Unit { get { double l = Length; return l > 1e-12 ? this * (1 / l) : new V3(0, 0, 1); } }
        /// <summary>Any unit vector perpendicular to this one.</summary>
        public V3 AnyPerpendicular { get { var u = Unit; return Cross(u, Math.Abs(u.Y) < 0.9 ? new V3(0, 1, 0) : new V3(1, 0, 0)).Unit; } }
        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";

        /// <summary>Distance from a point to a triangle.</summary>
        public static double ToTriangle(V3 p, V3 a, V3 b, V3 c)
        {
            V3 ab = b - a, ac = c - a, ap = p - a; double d1 = Dot(ab, ap), d2 = Dot(ac, ap); if (d1 <= 0 && d2 <= 0) return ap.Length;
            var bp = p - b; double d3 = Dot(ab, bp), d4 = Dot(ac, bp); if (d3 >= 0 && d4 <= d3) return bp.Length;
            double vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) return (ap - ab * (d1 - d3 > 0 ? d1 / (d1 - d3) : 0)).Length;
            var cp = p - c; double d5 = Dot(ab, cp), d6 = Dot(ac, cp); if (d6 >= 0 && d5 <= d6) return cp.Length;
            double vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) return (ap - ac * (d2 - d6 > 0 ? d2 / (d2 - d6) : 0)).Length;
            double va = d3 * d6 - d5 * d4; if (va <= 0 && d4 >= d3 && d5 >= d6) { double w = (d4 - d3) + (d5 - d6); return (bp - (c - b) * (w > 0 ? (d4 - d3) / w : 0)).Length; }
            double all = va + vb + vc; return all > 0 ? (ap - ab * (vb / all) - ac * (vc / all)).Length : ap.Length;
        }
    }
}
