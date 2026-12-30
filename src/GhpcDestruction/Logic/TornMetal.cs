using System;

namespace GhpcDestruction.Logic
{
    /// <summary>
    /// Pictures of torn metal, worked out instead of loaded: furrows along the path of the round with pits and grains between them. They repeat
    /// without a seam in both directions. Bytes are red, green, blue, alpha.
    /// </summary>
    public sealed class TornMetal
    {
        /// <summary>Width in metres of one repeat on the vehicle.</summary>
        public const double TileM = 0.09;
        public readonly int Size; public readonly byte[] Colour, Normal, Gloss;

        public TornMetal(int size)
        {
            Size = size; Colour = new byte[size * size * 4]; Normal = new byte[size * size * 4]; Gloss = new byte[size * size * 4];
            var h = new double[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    double u = (double)x / size, v = (double)y / size;
                    double bend = 0.05 * Noise(u, v, 3, 3, 1), furrow = Noise(u, v + bend + 1, 4, 22, 2) * 0.6 + Noise(u, v + bend + 1, 9, 48, 3) * 0.4;
                    h[y * size + x] = 0.5 * furrow + 0.33 * Noise(u, v, 9, 11, 4) + 0.2 * Noise(u, v, 26, 30, 5) + 0.1 * Noise(u, v, 60, 64, 6);
                }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x, o = i * 4; double c = h[i];
                    double dx = h[y * size + (x + 1) % size] - h[y * size + (x + size - 1) % size], dy = h[(y + 1) % size * size + x] - h[(y + size - 1) % size * size + x];
                    double k = 0.011 * size; var n = new V3(-dx * k, -dy * k, 1).Unit;
                    Normal[o] = Byte(n.X * 0.5 + 0.5); Normal[o + 1] = Byte(n.Y * 0.5 + 0.5); Normal[o + 2] = Byte(n.Z * 0.5 + 0.5); Normal[o + 3] = 255;
                    // Low spots are burnt, high ones scraped clean.
                    double u = (double)x / size, v = (double)y / size, clean = Ballistics.Clamp(0.5 + c * 0.75 + 0.25 * Noise(u, v, 5, 5, 7), 0, 1), light = 0.34 + 0.66 * clean;
                    Colour[o] = Byte(light); Colour[o + 1] = Byte(light * (0.94 + 0.06 * clean)); Colour[o + 2] = Byte(light * (0.87 + 0.13 * clean)); Colour[o + 3] = 255;
                    byte metal = Byte(0.55 + 0.35 * clean); Gloss[o] = Gloss[o + 1] = Gloss[o + 2] = metal; Gloss[o + 3] = Byte(0.22 + 0.45 * clean);
                }
        }

        static byte Byte(double x) => (byte)Math.Round(Ballistics.Clamp(x, 0, 1) * 255);

        /// <summary>Smooth noise in -1..1 with this many random points per repeat.</summary>
        static double Noise(double u, double v, int nx, int ny, uint seed)
        {
            double x = u * nx, y = v * ny; int i = (int)Math.Floor(x), j = (int)Math.Floor(y); double a = x - i, b = y - j;
            a = a * a * (3 - 2 * a); b = b * b * (3 - 2 * b);
            double At(int p, int q) => Impact.Random(seed * 7919, (uint)((p % nx + nx) % nx + (q % ny + ny) % ny * nx) + 11);
            return ((At(i, j) * (1 - a) + At(i + 1, j) * a) * (1 - b) + (At(i, j + 1) * (1 - a) + At(i + 1, j + 1) * a) * b) * 2 - 1;
        }
    }
}