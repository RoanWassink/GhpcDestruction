using System;
using System.Runtime.InteropServices;

namespace GhpcDestruction.Logic
{
    /// <summary>Where one property of a vertex is stored. Attribute and format use the numbers of Unity's own enums.</summary>
    public readonly struct VertexField
    {
        public readonly int Attribute, Format, Dimension, Stream, Offset;
        public VertexField(int attribute, int format, int dimension, int stream, int offset) { Attribute = attribute; Format = format; Dimension = dimension; Stream = stream; Offset = offset; }
    }

    /// <summary>
    /// Vertices in the exact bytes the graphics card uses. They are read, changed and sent back without converting the whole mesh,
    /// so the main thread only has to copy a block of memory.
    /// </summary>
    public sealed class VertexData
    {
        public const int Position = 0, Normal = 1, Tangent = 2, TexCoord = 4, BlendWeight = 12, BlendIndices = 13;
        public readonly VertexField[] Fields; public readonly int[] Strides; public readonly byte[][] Streams;
        public int Count { get; private set; }
        /// <summary>Vertices the streams have room for. What lies beyond <see cref="Count"/> is zero.</summary>
        public int Room { get { int n = int.MaxValue; for (int s = 0; s < Streams.Length; s++) n = Math.Min(n, Streams[s].Length / Strides[s]); return n; } }

        public VertexData(VertexField[] fields, int[] strides, byte[][] streams, int count)
        {
            Fields = fields; Strides = strides; Streams = streams; Count = count;
            for (int s = 0; s < streams.Length; s++) if (streams[s].Length < count * strides[s]) throw new ArgumentException("vertex stream " + s + " is too short");
        }

        public bool Find(int attribute, out VertexField field)
        {
            foreach (var f in Fields) if (f.Attribute == attribute) { field = f; return true; }
            field = default; return false;
        }

        public double Get(in VertexField f, int v, int c)
        {
            if (c >= f.Dimension) return 0;
            var b = Streams[f.Stream]; int o = v * Strides[f.Stream] + f.Offset;
            switch (f.Format)
            {
                case 0: return new Bits { U = U32(b, o + c * 4) }.F;
                case 1: return FromHalf(U16(b, o + c * 2));
                case 2: return b[o + c] / 255.0;
                case 3: return Math.Max(-1, (sbyte)b[o + c] / 127.0);
                case 4: return U16(b, o + c * 2) / 65535.0;
                case 5: return Math.Max(-1, (short)U16(b, o + c * 2) / 32767.0);
                case 6: return b[o + c];
                case 7: return (sbyte)b[o + c];
                case 8: return U16(b, o + c * 2);
                case 9: return (short)U16(b, o + c * 2);
                case 10: return U32(b, o + c * 4);
                case 11: return (int)U32(b, o + c * 4);
                default: throw new NotSupportedException("vertex format " + f.Format);
            }
        }

        /// <summary>Writes a component of a floating or normalised property; a whole-number property, such as a bone, takes it as it is.</summary>
        public void Set(in VertexField f, int v, int c, double x)
        {
            if (c >= f.Dimension) return;
            var b = Streams[f.Stream]; int o = v * Strides[f.Stream] + f.Offset;
            switch (f.Format)
            {
                case 0: Put32(b, o + c * 4, new Bits { F = (float)x }.U); break;
                case 1: Put16(b, o + c * 2, ToHalf((float)x)); break;
                case 2: b[o + c] = (byte)Math.Round(Clamp(x, 0) * 255); break;
                case 3: b[o + c] = (byte)(sbyte)Math.Round(Clamp(x, -1) * 127); break;
                case 4: Put16(b, o + c * 2, (ushort)Math.Round(Clamp(x, 0) * 65535)); break;
                case 5: Put16(b, o + c * 2, (ushort)(short)Math.Round(Clamp(x, -1) * 32767)); break;
                case 6: case 7: b[o + c] = (byte)(int)x; break;
                case 8: case 9: Put16(b, o + c * 2, (ushort)(int)x); break;
                case 10: case 11: Put32(b, o + c * 4, (uint)(int)x); break;
                default: throw new NotSupportedException("vertex format " + f.Format);
            }
        }

        /// <summary>Appends an exact copy of a vertex and returns its index.</summary>
        public int Copy(int a)
        {
            int v = Count;
            for (int s = 0; s < Streams.Length; s++)
            {
                int n = Strides[s];
                if (Streams[s].Length < (v + 1) * n) Array.Resize(ref Streams[s], (v + v / 4 + 256) * n);
                Buffer.BlockCopy(Streams[s], a * n, Streams[s], v * n, n);
            }
            Count = v + 1;
            return v;
        }

        /// <summary>Appends the vertex halfway between two others.</summary>
        public int Middle(int a, int b) => Between(a, b, 0.5);

        /// <summary>Appends a vertex on the line between two others, at this share of the way. Bones and other whole numbers come from the first one.</summary>
        public int Between(int a, int b, double t)
        {
            int v = Copy(a);
            foreach (var f in Fields)
            {
                if (f.Format > 5 || f.Attribute == BlendWeight) continue;
                bool direction = f.Attribute == Normal || f.Attribute == Tangent;
                int n = direction ? Math.Min(3, f.Dimension) : f.Dimension;
                double x = 0, y = 0, z = 0;
                for (int c = 0; c < n; c++)
                {
                    double m = Get(f, a, c) * (1 - t) + Get(f, b, c) * t;
                    if (!direction) Set(f, v, c, m); else if (c == 0) x = m; else if (c == 1) y = m; else z = m;
                }
                if (direction) SetDirection(f, v, new V3(x, y, z));
            }
            return v;
        }

        public V3 GetV(in VertexField f, int v) => new V3(Get(f, v, 0), Get(f, v, 1), Get(f, v, 2));
        public void SetV(in VertexField f, int v, V3 x) { Set(f, v, 0, x.X); Set(f, v, 1, x.Y); Set(f, v, 2, x.Z); }
        public void SetDirection(in VertexField f, int v, V3 x) => SetV(f, v, x.Unit);

        [StructLayout(LayoutKind.Explicit)] struct Bits { [FieldOffset(0)] public uint U; [FieldOffset(0)] public float F; }
        static double Clamp(double x, double low) => x < low ? low : x > 1 ? 1 : x;
        static ushort U16(byte[] b, int o) => (ushort)(b[o] | b[o + 1] << 8);
        static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
        static void Put16(byte[] b, int o, ushort x) { b[o] = (byte)x; b[o + 1] = (byte)(x >> 8); }
        static void Put32(byte[] b, int o, uint x) { b[o] = (byte)x; b[o + 1] = (byte)(x >> 8); b[o + 2] = (byte)(x >> 16); b[o + 3] = (byte)(x >> 24); }

        static double FromHalf(ushort h)
        {
            int e = h >> 10 & 31, m = h & 1023; double s = (h & 0x8000) != 0 ? -1 : 1;
            return e == 0 ? s * m * Math.Pow(2, -24) : e == 31 ? (m == 0 ? s * double.PositiveInfinity : double.NaN) : s * (1 + m / 1024.0) * Math.Pow(2, e - 15);
        }

        static ushort ToHalf(float f)
        {
            ushort s = (ushort)(f < 0 ? 0x8000 : 0); double x = Math.Abs(f);
            if (x < 6.103515625e-05) return (ushort)(s | (ushort)Math.Round(x * 16777216));
            int e = (int)Math.Floor(Math.Log(x, 2)); int m = (int)Math.Round((x / Math.Pow(2, e) - 1) * 1024);
            if (m < 0) { e--; m = (int)Math.Round((x / Math.Pow(2, e) - 1) * 1024); }
            if (m >= 1024) { e++; m = 0; }
            return e > 15 ? (ushort)(s | 0x7BFF) : (ushort)(s | e + 15 << 10 | m);
        }
    }
}
