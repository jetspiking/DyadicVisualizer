using System;
using Bitwave.Audio;
using SkiaSharp;

namespace Bitwave.Visual
{
    public static class Palette
    {
        public static readonly SKColor Ink = new SKColor(0xEC, 0xE8, 0xE1);
        /// <summary>For c and for what c does. No voice has it.</summary>
        public static readonly SKColor Place = new SKColor(0x8F, 0xE0, 0xC0);
        public static readonly SKColor Quiet = new SKColor(0x8C, 0x86, 0x7D);
        public static readonly SKColor Faint = new SKColor(0x4A, 0x46, 0x41);
        public static readonly SKColor Zero = new SKColor(0x35, 0x32, 0x2F);

        private static readonly SKColor[] Gels = BuildGels();

        public static SKColor Of(Gel gel)
        {
            return Gels[(Int32)gel];
        }

        public static SKColor Mix(SKColor a, SKColor b, Single t)
        {
            t = Math.Clamp(t, 0.0f, 1.0f);
            return new SKColor(
                (Byte)(a.Red + (b.Red - a.Red) * t),
                (Byte)(a.Green + (b.Green - a.Green) * t),
                (Byte)(a.Blue + (b.Blue - a.Blue) * t));
        }

        public static SKColor Fade(SKColor color, Double alpha)
        {
            return color.WithAlpha((Byte)(255.0 * Math.Clamp(alpha, 0.0, 1.0)));
        }

        public static Byte Channel(Single value)
        {
            return (Byte)(255.0 * Math.Pow(Math.Clamp(value, 0.0f, 1.0f), 0.62));
        }

        private static SKColor[] BuildGels()
        {
            SKColor[] colors = new SKColor[Enum.GetValues<Gel>().Length];
            for (Int32 i = 0; i < colors.Length; i++)
            {
                Single[] color = StageFrame.Color((Gel)i);
                colors[i] = new SKColor(Channel(color[0]), Channel(color[1]), Channel(color[2]));
            }

            return colors;
        }
    }

    /// <summary>Plain labels in the interface typeface.</summary>
    public sealed class LabelText
    {
        private readonly SKFont _font;
        private readonly SKPaint _paint;

        public LabelText()
        {
            _font = new SKFont(Typefaces.Label(), 14.0f);
            _font.Edging = SKFontEdging.Antialias;
            _font.Subpixel = true;
            _paint = new SKPaint();
            _paint.IsAntialias = true;
        }

        public void Draw(SKCanvas canvas, String text, Single x, Single y, Single size, SKColor color, SKTextAlign align)
        {
            if (text.Length == 0)
            {
                return;
            }

            _font.Size = size;
            _paint.Color = color;
            canvas.DrawText(text, x, y, align, _font, _paint);
        }
    }

    /// <summary>
    /// Collects soft-edged glowing lines and dots as triangles, so thousands of them cost a few draw calls.
    /// </summary>
    public sealed class GlowBatch
    {
        private const Int32 Capacity = 6144;

        private readonly SKPoint[] _points;
        private readonly SKColor[] _colors;
        private readonly SKPaint _paint;
        private Int32 _count;

        public GlowBatch()
        {
            _points = new SKPoint[Capacity];
            _colors = new SKColor[Capacity];
            _paint = new SKPaint();
            _paint.Color = SKColors.White;
            _paint.BlendMode = SKBlendMode.Plus;
        }

        /// <summary>A line that is brightest in the middle and fades out at the given width on both sides.</summary>
        public void Line(SKCanvas canvas, SKPoint a, SKPoint b, Single widthA, Single widthB, SKColor colorA, SKColor colorB)
        {
            Single dx = b.X - a.X;
            Single dy = b.Y - a.Y;
            Single length = MathF.Sqrt(dx * dx + dy * dy);
            if (length < 0.01f)
            {
                return;
            }

            if (_count + 12 > Capacity)
            {
                Flush(canvas);
            }

            Single nx = -dy / length;
            Single ny = dx / length;
            SKColor edgeA = colorA.WithAlpha(0);
            SKColor edgeB = colorB.WithAlpha(0);
            for (Int32 side = -1; side <= 1; side += 2)
            {
                SKPoint outA = new SKPoint(a.X + nx * widthA * side, a.Y + ny * widthA * side);
                SKPoint outB = new SKPoint(b.X + nx * widthB * side, b.Y + ny * widthB * side);
                Corner(a, colorA);
                Corner(b, colorB);
                Corner(outA, edgeA);
                Corner(outA, edgeA);
                Corner(b, colorB);
                Corner(outB, edgeB);
            }
        }

        /// <summary>A sheet of light between two edges, a to b and c to d.</summary>
        public void Sheet(SKCanvas canvas, SKPoint a, SKPoint b, SKPoint c, SKPoint d, SKColor colorA, SKColor colorB, SKColor colorC, SKColor colorD)
        {
            if (_count + 6 > Capacity)
            {
                Flush(canvas);
            }

            Corner(a, colorA);
            Corner(b, colorB);
            Corner(c, colorC);
            Corner(b, colorB);
            Corner(d, colorD);
            Corner(c, colorC);
        }

        public void Dot(SKCanvas canvas, SKPoint centre, Single radius, SKColor color)
        {
            const Int32 Sides = 12;
            if (_count + Sides * 3 > Capacity)
            {
                Flush(canvas);
            }

            SKColor edge = color.WithAlpha(0);
            SKPoint last = new SKPoint(centre.X + radius, centre.Y);
            for (Int32 i = 1; i <= Sides; i++)
            {
                (Single sin, Single cos) = MathF.SinCos(MathF.Tau * i / Sides);
                SKPoint next = new SKPoint(centre.X + radius * cos, centre.Y + radius * sin);
                Corner(centre, color);
                Corner(last, edge);
                Corner(next, edge);
                last = next;
            }
        }

        private void Corner(SKPoint point, SKColor color)
        {
            _points[_count] = point;
            _colors[_count++] = color;
        }

        public void Flush(SKCanvas canvas)
        {
            if (_count == 0)
            {
                return;
            }

            Array.Clear(_points, _count, Capacity - _count);
            Array.Clear(_colors, _count, Capacity - _count);
            _count = 0;
            using SKVertices vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, _points, _colors);
            canvas.DrawVertices(vertices, SKBlendMode.Modulate, _paint);
        }
    }
}
