using System;
using System.Globalization;
using System.Numerics;
using Bitwave.Audio;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>
    /// The Mandelbrot set: the map of every c whose curve is in one piece. A lens enlarges the place that is playing. The
    /// outside ray that ends there also shows. The tiles the ray crosses are the binary digits of its angle, and those are
    /// the rhythm, so the bead of the digit that is playing lights up.
    /// </summary>
    public sealed class MapPainter
    {
        private readonly PlaneShader _shader;
        private readonly MathText _math;
        private readonly GlowBatch _glow;
        private readonly SKPaint _line;

        public MapPainter(PlaneShader shader, MathText math, GlowBatch glow)
        {
            _shader = shader;
            _math = math;
            _glow = glow;
            _line = new SKPaint();
            _line.IsAntialias = true;
            _line.IsStroke = true;
        }

        public void Draw(SKCanvas canvas, StageFrame frame, StageLayout layout)
        {
            Single s = layout.Scale;
            PlaneWindow window = new PlaneWindow(layout.MapX, layout.MapY, frame.Orbit.Camera, frame.Orbit.Span / layout.MapSize, frame.Orbit.Turn);
            SKRect area = layout.Upright
                ? new SKRect(0.0f, 0.0f, frame.Width, layout.MapFadeEnd)
                : new SKRect(0.0f, 0.0f, layout.MapFadeEnd, layout.BarTop);
            _shader.DrawMap(canvas, area, window, frame.Orbit.Set, frame.Orbit.Frame, frame.Orbit.Anchor, frame.Orbit.Round, frame.Orbit.Own, frame.Orbit.Steps, frame.Pulse, layout);
            if (frame.Orbit.Inner > 0.0f)
            {
                _shader.DrawInner(canvas, area, window, frame.Orbit.InnerSet, frame.Orbit.Bulb!, frame.Orbit.Inner, frame.Pulse, layout);
            }

            canvas.Save();
            canvas.ClipRect(area);
            DrawRay(canvas, frame, window, area, s);
            canvas.Restore();

            DrawLens(canvas, frame, window, layout);
            _math.Draw(canvas, "~c~ = " + Write(frame.Orbit.C, frame.Orbit.Span), layout.Upright ? 14.0f * s : layout.MapX, layout.CaptionY, 19.0f * s, Palette.Ink, layout.Upright ? SKTextAlign.Left : SKTextAlign.Center);
        }

        /// <summary>What the lens shows.</summary>
        public static PlaneWindow Close(OrbitState orbit, StageLayout layout)
        {
            (Single x, Single y) = layout.LensAt(orbit.LensSide);
            return new PlaneWindow(x, y, orbit.Focus, orbit.Span / layout.MapSize * layout.RingRadius / layout.LensRadius, orbit.Turn);
        }

        /// <summary>
        /// The lens shows exactly what the ring on the map holds. In it c moves, with the way it came behind it. The curve
        /// painter takes it from there.
        /// </summary>
        private void DrawLens(SKCanvas canvas, StageFrame frame, PlaneWindow window, StageLayout layout)
        {
            Single s = layout.Scale;
            OrbitState orbit = frame.Orbit;
            Single radius = layout.LensRadius;
            (Single x, Single y) = layout.LensAt(orbit.LensSide);
            SKPoint middle = new SKPoint(x, y);
            SKPoint at = window.At(orbit.Focus);
            PlaneWindow close = Close(orbit, layout);
            Beam(canvas, at, layout.RingRadius, middle, radius, s);
            _glow.Dot(canvas, window.At(orbit.C), 4.5f * s, Palette.Place);
            _glow.Flush(canvas);

            _line.StrokeWidth = 7.0f * s;
            _line.Color = new SKColor(0, 0, 0, 170);
            canvas.DrawCircle(middle, radius + 3.0f * s, _line);
            SKRect area = new SKRect(x - radius, y - radius, x + radius, y + radius);
            _shader.DrawMap(canvas, area, close, orbit.Set, orbit.Frame, orbit.Anchor, orbit.Round, orbit.Own, orbit.Steps + 80, frame.Pulse, layout, radius);
            if (orbit.Inner > 0.0f)
            {
                _shader.DrawInner(canvas, area, close, orbit.InnerSet, orbit.Bulb!, orbit.Inner, frame.Pulse, layout, radius);
            }

            SKPoint now = close.At(orbit.C);
            SKPoint last = now;
            for (Int32 i = 0; i < orbit.Trail.Length; i++)
            {
                SKPoint next = close.At(orbit.Trail[i]);
                Single left = 1.0f - (Single)i / orbit.Trail.Length;
                if (SKPoint.Distance(next, middle) > radius - 2.0f * s)
                {
                    break;
                }

                SKColor color = Palette.Fade(Palette.Place, 0.7 * left);
                _glow.Line(canvas, last, next, 2.2f * s, 2.2f * s, color, color);
                last = next;
            }

            _glow.Dot(canvas, now, 16.0f * s, Palette.Fade(Palette.Place, 0.4));
            _glow.Dot(canvas, now, 5.5f * s, Palette.Place);
            _glow.Flush(canvas);
            _line.StrokeWidth = 1.3f * s;
            _line.Color = Palette.Fade(Palette.Ink, 0.85);
            canvas.DrawCircle(at, layout.RingRadius, _line);
            _line.Color = Palette.Fade(Palette.Ink, 0.45 + 0.4 * Math.Clamp(frame.Pulse, 0.0f, 1.0f));
            canvas.DrawCircle(middle, radius, _line);
        }

        /// <summary>The two lines that touch a small circle and a large one: the large one enlarges the small one.</summary>
        private void Beam(SKCanvas canvas, SKPoint at, Single ring, SKPoint large, Single radius, Single s)
        {
            Single dx = at.X - large.X;
            Single dy = at.Y - large.Y;
            Single distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance <= radius + ring)
            {
                return;
            }

            Single towards = MathF.Atan2(dy, dx);
            Single open = MathF.Acos((radius - ring) / distance);
            SKColor bright = Palette.Fade(Palette.Ink, 0.50);
            SKColor faint = Palette.Fade(Palette.Ink, 0.16);
            for (Int32 side = -1; side <= 1; side += 2)
            {
                (Single sin, Single cos) = MathF.SinCos(towards + side * open);
                SKPoint far = new SKPoint(large.X + radius * cos, large.Y + radius * sin);
                SKPoint near = new SKPoint(at.X + ring * cos, at.Y + ring * sin);
                _glow.Line(canvas, near, far, 1.2f * s, 1.2f * s, bright, faint);
            }
        }

        private void DrawRay(SKCanvas canvas, StageFrame frame, PlaneWindow window, SKRect area, Single s)
        {
            OrbitPoint? point = frame.Orbit.Point;
            if (point == null || point.Ray.Length == 0)
            {
                return;
            }

            Single presence = frame.Orbit.Presence;
            SKColor soft = Palette.Fade(Palette.Ink, 0.45 * presence);
            SKPoint last = window.At(point.Ray[0]);
            for (Int32 i = 1; i < point.Ray.Length; i++)
            {
                SKPoint next = window.At(point.Ray[i]);
                if (area.Contains(last) || area.Contains(next))
                {
                    _glow.Line(canvas, last, next, 1.7f * s, 1.7f * s, soft, soft);
                }

                last = next;
            }

            Int32 playing = frame.Orbit.Digit % Math.Max(1, point.Period);
            SKColor amber = Palette.Of(Gel.Amber);
            for (Int32 digit = 0; digit * OrbitPoint.PointsPerDigit < point.Ray.Length; digit++)
            {
                SKPoint bead = window.At(point.Ray[digit * OrbitPoint.PointsPerDigit]);
                if (!area.Contains(bead))
                {
                    continue;
                }

                Boolean one = point.Beat(point.RayDigit + digit);
                if (one && point.Period > 1 && (point.RayDigit + digit) % point.Period == playing)
                {
                    _glow.Dot(canvas, bead, 17.0f * s, Palette.Fade(amber, 0.9 * presence * RoomFor(point, window, digit, point.Period, 12.0 * s)));
                }

                Single room = (Single)RoomFor(point, window, digit, 1, 6.0 * s);
                _glow.Dot(canvas, bead, (one ? 6.0f : 2.8f) * s * room, Palette.Fade(one ? Palette.Ink : Palette.Quiet, presence * room));
            }

            _glow.Flush(canvas);
        }

        /// <summary>Deep in the set, and with a high power, the digits crowd together at the end of the ray. What has no room there fades into the line.</summary>
        private static Double RoomFor(OrbitPoint point, PlaneWindow window, Int32 digit, Int32 ahead, Double wanted)
        {
            Int32 next = (digit + ahead) * OrbitPoint.PointsPerDigit;
            if (point.Frame.IsHeart && !point.IsNested && point.Set.Degree <= 8)
            {
                return 1.0;
            }

            if (next >= point.Ray.Length)
            {
                next = (digit - ahead) * OrbitPoint.PointsPerDigit;
            }

            if (next < 0)
            {
                return 1.0;
            }

            Double distance = (point.Ray[next] - point.Ray[digit * OrbitPoint.PointsPerDigit]).Magnitude / window.Unit;
            return Math.Clamp(distance / wanted, 0.0, 1.0);
        }

        /// <summary>As many digits as it takes to tell the place from the rest of what the map shows.</summary>
        private static String Write(Complex c, Double span)
        {
            Int32 digits = Math.Clamp((Int32)Math.Ceiling(-Math.Log10(span)) + 2, 3, 12);
            String form = "0." + new String('0', digits);
            Double least = 0.5 * Math.Pow(10.0, -digits);
            String real = (c.Real < -least ? "\u2212" : "") + Math.Abs(c.Real).ToString(form, CultureInfo.InvariantCulture);
            if (Math.Abs(c.Imaginary) < least)
            {
                return real;
            }

            return real + (c.Imaginary < 0.0 ? " \u2212 " : " + ") + Math.Abs(c.Imaginary).ToString(form, CultureInfo.InvariantCulture) + "~i~";
        }
    }
}
