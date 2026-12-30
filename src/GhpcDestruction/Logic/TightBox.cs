using System;

namespace GhpcDestruction.Logic
{
    /// <summary>
    /// The smallest upright box around an item. A box along the axes of the map grows with the direction the vehicle faces: a rolled tarp on a
    /// tank that stands at an angle would then weigh twice as much as on one that faces north, and stay on where the other one flies off.
    /// </summary>
    public sealed class TightBox
    {
        const int Turns = 9;
        static readonly double[] Cos = new double[Turns], Sin = new double[Turns];
        static TightBox() { for (int i = 0; i < Turns; i++) { double a = i * Math.PI / 2 / Turns; Cos[i] = Math.Cos(a); Sin[i] = Math.Sin(a); } }

        readonly double[] _range = new double[Turns * 4]; double _low, _high; V3 _origin; bool _any; int _best = -1;

        public void Clear() { _any = false; _best = -1; }

        public void Add(V3 p)
        {
            if (!_any)
            {
                _any = true; _origin = p; _low = _high = 0;
                for (int i = 0; i < _range.Length; i++) _range[i] = 0;
                return;
            }
            _best = -1; double x = p.X - _origin.X, y = p.Y - _origin.Y, z = p.Z - _origin.Z;
            if (y < _low) _low = y; if (y > _high) _high = y;
            for (int i = 0, k = 0; i < Turns; i++, k += 4)
            {
                double u = x * Cos[i] + z * Sin[i], w = z * Cos[i] - x * Sin[i];
                if (u < _range[k]) _range[k] = u; if (u > _range[k + 1]) _range[k + 1] = u;
                if (w < _range[k + 2]) _range[k + 2] = w; if (w > _range[k + 3]) _range[k + 3] = w;
            }
        }

        double Side(int turn, int side) => _range[turn * 4 + side * 2 + 1] - _range[turn * 4 + side * 2];

        int Best()
        {
            if (_best >= 0) return _best;
            _best = 0; double least = double.MaxValue;
            // A little room, or a flat plate would be as good in every direction.
            for (int i = 0; i < Turns; i++) { double size = (Side(i, 0) + 0.02) * (Side(i, 1) + 0.02); if (size < least - 1e-9) { least = size; _best = i; } }
            return _best;
        }

        /// <summary>One side, the height and the other side, in metres.</summary>
        public V3 Size => _any ? new V3(Side(Best(), 0), _high - _low, Side(Best(), 1)) : default;

        /// <summary>Surface that is seen when looking along <paramref name="way"/> (a unit vector), m2.</summary>
        public double Seen(V3 way)
        {
            if (!_any) return 0;
            int i = Best(); var s = Size; double u = way.X * Cos[i] + way.Z * Sin[i], w = way.Z * Cos[i] - way.X * Sin[i];
            return Math.Abs(u) * s.Y * s.Z + Math.Abs(way.Y) * s.X * s.Z + Math.Abs(w) * s.X * s.Y;
        }
    }
}
