using System;
using System.Numerics;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>
    /// Draws a wave as a line with a wider, fainter line around it. A wave has one height at every place, so everything
    /// such a line covers lies between an upper and a lower edge. The room in between is filled with triangles. A graphics
    /// chip does that by itself, while the outline of a long path is worked out by the processor.
    /// </summary>
    public sealed class WaveBand
    {
        /// <summary>From top to bottom: where the line starts to cover a pixel, where it covers all of it, and the same below.</summary>
        private const Int32 Edges = 4;
        private const Int32 Lines = 2;

        /// <summary>Room for the heights next to the ends.</summary>
        private const Int32 Margin = 64;

        private static readonly Int32[] Sizes = { 256, 512, 900 };

        private readonly Mesh?[] _meshes = new Mesh?[Sizes.Length];
        private readonly Single[] _heights = new Single[Sizes[^1] + 2 * Margin];
        private readonly Single[] _highest = new Single[Sizes[^1] + Vector<Single>.Count];
        private readonly Single[] _lowest = new Single[Sizes[^1] + Vector<Single>.Count];
        private readonly SKPaint _paint;
        private Mesh _mesh;

        public WaveBand()
        {
            _mesh = Take(0);
            _paint = new SKPaint();
            _paint.Color = SKColors.White;
            _paint.BlendMode = SKBlendMode.Plus;
        }

        /// <summary>Starts a wave with at least this many points if there is room, and gives the heights to fill in.</summary>
        public Span<Single> Begin(Int32 points)
        {
            Int32 size = 0;
            while (size < Sizes.Length - 1 && Sizes[size] < points)
            {
                size++;
            }

            _mesh = Take(size);
            return _heights.AsSpan(Margin, _mesh.Points);
        }

        /// <summary>Draws the wave that was filled in, from left to right. A pixel is the size of one on the page.</summary>
        public void Draw(SKCanvas canvas, Single left, Single right, Single pixel, Single wide, SKColor faint, Single narrow, SKColor bright)
        {
            Mesh mesh = _mesh;
            Array.Fill(_heights, _heights[Margin], 0, Margin);
            Array.Fill(_heights, _heights[Margin + mesh.Points - 1], Margin + mesh.Points, Margin);
            Single step = (right - left) / (mesh.Points - 1);
            Line(mesh, 0, left, step, pixel, wide * 0.5f, faint);
            Line(mesh, Edges, left, step, pixel, narrow * 0.5f, bright);
            using SKVertices vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, mesh.Places, null, mesh.Colors, mesh.Corners);
            canvas.DrawVertices(vertices, SKBlendMode.Modulate, _paint);
        }

        private Mesh Take(Int32 size)
        {
            return _meshes[size] ??= new Mesh(Sizes[size]);
        }

        private void Line(Mesh mesh, Int32 first, Single left, Single step, Single pixel, Single half, SKColor color)
        {
            Single outer = half + 0.5f * pixel;
            Single inner = half - 0.5f * pixel;
            if (inner < 0.0f)
            {
                // Thinner than a pixel: it covers only a part of each.
                color = color.WithAlpha((Byte)(color.Alpha * 2.0f * half / outer));
                inner = 0.0f;
            }

            Edge(mesh, first, first + 3, left, step, outer, color.WithAlpha(0));
            Edge(mesh, first + 1, first + 2, left, step, inner, color);
        }

        /// <summary>
        /// The edges of everything that lies within a distance of the wave: at every place the highest and the lowest point
        /// of the discs around the points next to it.
        /// </summary>
        private void Edge(Mesh mesh, Int32 above, Int32 below, Single left, Single step, Single distance, SKColor color)
        {
            Int32 points = mesh.Points;
            Array.Fill(_highest, Single.MinValue);
            Array.Fill(_lowest, Single.MaxValue);
            Int32 reach = Math.Min((Int32)(distance / step), Margin - 2);
            for (Int32 k = -reach; k <= reach; k++)
            {
                Widen(points, k, MathF.Sqrt(Math.Max(0.0f, distance * distance - k * step * k * step)));
            }

            // On a steep part the point that counts lies between two of them.
            const Int32 Directions = 8;
            for (Int32 i = 0; i <= Directions && distance > 0.0f; i++)
            {
                (Single sin, Single cos) = MathF.SinCos(MathF.PI * i / Directions);
                Widen(points, Math.Clamp(distance * cos / step, 1.0f - Margin, Margin - 2.0f), distance * sin);
            }

            SKPoint[] places = mesh.Places;
            SKColor[] colors = mesh.Colors;
            for (Int32 i = 0; i < points; i++)
            {
                Int32 at = i * Edges * Lines;
                Single x = left + i * step;
                places[at + above] = new SKPoint(x, _lowest[i]);
                places[at + below] = new SKPoint(x, _highest[i]);
                colors[at + above] = color;
                colors[at + below] = color;
            }
        }

        private void Widen(Int32 points, Single away, Single more)
        {
            Int32 whole = (Int32)MathF.Floor(away);
            Vector<Single> part = new Vector<Single>(away - whole);
            Vector<Single> add = new Vector<Single>(more);
            for (Int32 i = 0; i < points; i += Vector<Single>.Count)
            {
                Vector<Single> here = new Vector<Single>(_heights, Margin + i + whole);
                Vector<Single> next = new Vector<Single>(_heights, Margin + i + whole + 1);
                Vector<Single> height = here + (next - here) * part;
                Vector.Max(new Vector<Single>(_highest, i), height + add).CopyTo(_highest, i);
                Vector.Min(new Vector<Single>(_lowest, i), height - add).CopyTo(_lowest, i);
            }
        }

        /// <summary>The triangles between the edges, for one number of points.</summary>
        private sealed class Mesh
        {
            public readonly Int32 Points;
            public readonly SKPoint[] Places;
            public readonly SKColor[] Colors;
            public readonly UInt16[] Corners;

            public Mesh(Int32 points)
            {
                Points = points;
                Places = new SKPoint[points * Edges * Lines];
                Colors = new SKColor[Places.Length];
                Corners = new UInt16[(points - 1) * (Edges - 1) * Lines * 6];
                Int32 count = 0;
                for (Int32 line = 0; line < Lines; line++)
                {
                    for (Int32 i = 0; i < points - 1; i++)
                    {
                        for (Int32 edge = 0; edge < Edges - 1; edge++)
                        {
                            Int32 here = i * Edges * Lines + line * Edges + edge;
                            Int32 next = here + Edges * Lines;
                            Corners[count++] = (UInt16)here;
                            Corners[count++] = (UInt16)next;
                            Corners[count++] = (UInt16)(here + 1);
                            Corners[count++] = (UInt16)next;
                            Corners[count++] = (UInt16)(next + 1);
                            Corners[count++] = (UInt16)(here + 1);
                        }
                    }
                }
            }
        }
    }
}
