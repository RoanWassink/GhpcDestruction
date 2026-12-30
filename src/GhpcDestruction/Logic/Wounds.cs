using System;
using System.Collections.Generic;

namespace GhpcDestruction.Logic
{
    /// <summary>
    /// One hit on a plate: a channel of removed metal along the shot, inside a wider zone of cracked or loosened armour.
    /// All lengths in metres, in one frame that is fixed to the plate.
    /// </summary>
    public readonly struct Wound
    {
        public readonly V3 Entry, Axis;
        /// <summary>Radius of the removed channel, and how far it goes in along the axis.</summary>
        public readonly double Radius, Depth;
        /// <summary>Radius of the weakened zone and the share of strength lost there (0..1).</summary>
        public readonly double WeakRadius, WeakLoss;
        public Wound(V3 entry, V3 axis, double radius, double depth, double weakRadius, double weakLoss)
        {
            Entry = entry; Axis = axis.Unit; Radius = Math.Max(0, radius); Depth = Math.Max(0, depth);
            WeakRadius = Math.Max(Radius, weakRadius); WeakLoss = Math.Min(0.95, Math.Max(0, weakLoss));
        }
        public double Volume => Radius * Radius * Depth + (WeakRadius * WeakRadius - Radius * Radius) * Depth * WeakLoss;
    }

    /// <summary>All hits on one armour piece.</summary>
    public sealed class PlateWounds
    {
        public const int Max = 96;
        /// <summary>The impact point may lie this far in front of the recorded entry (curved plates, collider offsets).</summary>
        const double Slack = 0.03;
        readonly List<Wound> _w = new List<Wound>();
        public int Count => _w.Count;
        public Wound this[int i] => _w[i];

        public void Add(Wound w)
        {
            if (w.Depth <= 0 || w.WeakRadius <= 0) return;
            if (_w.Count >= Max)
            {
                int least = 0;
                for (int i = 1; i < _w.Count; i++) if (_w[i].Volume < _w[least].Volume) least = i;
                if (_w[least].Volume >= w.Volume) return;
                _w.RemoveAt(least);
            }
            _w.Add(w);
        }

        /// <summary>
        /// Share (0..1) of the armour that is still in the way of a projectile of this radius. Averages five parallel lines through its
        /// cross-section, so a hit that only clips an older hole is helped only partly, and a hit at another angle leaves the channel early.
        /// </summary>
        public double Remaining(V3 point, V3 direction, double projectileRadius, double losMetres)
        {
            if (_w.Count == 0 || losMetres <= 0) return 1;
            var d = direction.Unit; var u = d.AnyPerpendicular; var v = V3.Cross(d, u);
            double r = Math.Max(0, projectileRadius) * 0.7;
            return (Line(point, d, losMetres) + Line(point + u * r, d, losMetres) + Line(point - u * r, d, losMetres) + Line(point + v * r, d, losMetres) + Line(point - v * r, d, losMetres)) / 5;
        }

        double Line(V3 p, V3 d, double los)
        {
            double left = 1;
            foreach (var w in _w)
            {
                double core = Chord(w, w.Radius, p, d, los) / los;
                double weak = w.WeakLoss > 0 ? Math.Max(0, Chord(w, w.WeakRadius, p, d, los) / los - core) * w.WeakLoss : 0;
                left *= Math.Max(0, 1 - core - weak);
            }
            return left;
        }

        /// <summary>Length of the path [0, los] that runs inside the cylinder of this wound.</summary>
        static double Chord(Wound w, double radius, V3 p, V3 d, double los)
        {
            if (radius <= 0) return 0;
            var rel = p - w.Entry;
            double axP = V3.Dot(rel, w.Axis), axD = V3.Dot(d, w.Axis);
            var q = rel - w.Axis * axP; var e = d - w.Axis * axD;
            double t0 = 0, t1 = los;
            double a = V3.Dot(e, e), b = V3.Dot(q, e), c = V3.Dot(q, q) - radius * radius;
            if (a < 1e-9) { if (c > 0) return 0; }
            else
            {
                double disc = b * b - a * c;
                if (disc <= 0) return 0;
                double s = Math.Sqrt(disc);
                t0 = Math.Max(t0, (-b - s) / a); t1 = Math.Min(t1, (-b + s) / a);
            }
            // Between just in front of the entry and the bottom of the channel.
            double lo = -Slack, hi = w.Depth + Slack;
            if (Math.Abs(axD) < 1e-9) { if (axP < lo || axP > hi) return 0; }
            else
            {
                double ta = (lo - axP) / axD, tb = (hi - axP) / axD;
                if (ta > tb) { double x = ta; ta = tb; tb = x; }
                t0 = Math.Max(t0, ta); t1 = Math.Min(t1, tb);
            }
            double len = Math.Max(0, t1 - t0);
            // The slack exists to find the channel, it does not add removed metal. An oblique path through a wide hole is longer than the hole is deep.
            return Math.Min(len, w.Depth / Math.Max(0.1, Math.Abs(axD)));
        }
    }
}
