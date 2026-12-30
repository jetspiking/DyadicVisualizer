using System;
using System.Numerics;
using Bitwave.Audio;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>
    /// The curve z(2t) = z(t)^2 + c that the sound is made of. Every voice is a point running around it, 2^8 times
    /// slower than it sounds, and its height is the wave that runs off to the right. An instrument with a tone of its
    /// own adds the next steps z(2t), z(4t) and z(8t) to that wave. A ray leads outwards from the point: the tiles it
    /// crosses are the binary digits of t. Inside, the orbit of 0 hops from note to note.
    /// </summary>
    public sealed class CurvePainter
    {
        /// <summary>The wave shows 2^-7 seconds of sound.</summary>
        private const Double WaveSeconds = 1.0 / 128.0;
        private const Double RayEnd = 1.2;
        private const Int32 RaySteps = 26;
        private const Double TailTurns = 0.20;
        private const Int32 TailSteps = 30;
        private const Single Audible = 0.03f;

        /// <summary>Deep in the set an orbit has hundreds of points. Only the last few steps show, or it would be a tangle.</summary>
        private const Int32 MostHops = 24;

        /// <summary>From 1536 Hz up a curve can grow wider than the page. Those tones only show in the bits.</summary>
        private const UInt16 HighestWord = 3 << 11;

        private readonly PlaneShader _shader;
        private readonly MathText _math;
        private readonly GlowBatch _glow;
        private readonly JuliaWave _wave;
        private readonly Fft _fft;
        private readonly Single[] _sideways;
        private readonly Single[] _up;
        private readonly Single[] _lights;
        private readonly Int32[] _order;
        private readonly SKPoint[] _heads;
        private readonly SKPaint _line;
        private readonly WaveBand _band;
        private readonly NoteTone[] _shaped;
        private readonly Single[][] _shapes;
        private Complex[] _orbit;
        private Single _scale;
        private Single _swept = Single.MaxValue;
        private Int32 _firstHop;

        public CurvePainter(PlaneShader shader, MathText math, GlowBatch glow)
        {
            _shader = shader;
            _math = math;
            _glow = glow;
            _wave = new JuliaWave();
            _fft = new Fft(JuliaWave.TableBits);
            _sideways = new Single[JuliaWave.TableSize];
            _up = new Single[JuliaWave.TableSize];
            _lights = new Single[PlaneShader.Voices * 4];
            _order = new Int32[PlaneShader.Voices];
            _heads = new SKPoint[Bits.VoiceRows];
            _shaped = new NoteTone[Bits.VoiceRows];
            _shapes = new Single[Bits.VoiceRows][];
            for (Int32 v = 0; v < _shapes.Length; v++)
            {
                _shapes[v] = new Single[JuliaWave.TableSize / 2];
            }

            _orbit = Array.Empty<Complex>();
            _band = new WaveBand();
            _line = new SKPaint();
            _line.IsAntialias = true;
            _line.IsStroke = true;
            _line.BlendMode = SKBlendMode.Plus;
        }

        public void Draw(SKCanvas canvas, StageFrame frame, StageLayout layout)
        {
            Single s = layout.Scale;
            Complex c = frame.Orbit.C;
            _wave.Take(frame.Orbit.Set ?? FormulaSet.Plain);
            _wave.MoveTo(c);

            PlaneWindow window = new PlaneWindow(layout.CurveX, layout.CurveY, _wave.Middle, Reach() * 1.22 / layout.CurveRadius, _wave.Turn);
            Int32 count = ChooseVoices(frame);
            Single radius = layout.CurveRadius * 1.12f;
            SKRect area = new SKRect(layout.CurveX - radius, layout.CurveY - radius, layout.CurveX + radius, layout.CurveY + radius);
            (Single ring, Single shown) = Ring(frame.Orbit.Sweep, window.Unit * layout.CurveRadius);
            _shader.DrawJulia(canvas, area, window, _wave.Set, c, frame.Pulse, layout, _lights, ring, shown);

            _line.StrokeWidth = 1.0f * s;
            _line.Color = Palette.Fade(Palette.Ink, 0.13);
            canvas.DrawCircle(layout.CurveX, layout.CurveY, layout.CurveRadius, _line);
            canvas.DrawLine(layout.WaveLeft, layout.CurveY, frame.Width, layout.CurveY, _line);
            DrawLink(canvas, frame, layout);
            DrawOrbit(canvas, frame, window, s);
            for (Int32 i = count - 1; i >= 0; i--)
            {
                Int32 v = _order[i];
                _scale = (Single)(_wave.Scale(frame.Potentials[v]) / window.Unit);
                _wave.Fill(_fft, _sideways, _up, frame.Potentials[v], Bits.ToHz(frame.Words[v]));
                DrawHead(canvas, frame, window, layout, v);
                AddTone(frame, v);
                DrawWave(canvas, frame, layout, v);
            }

            DrawOctaves(canvas, frame, s);
            _glow.Flush(canvas);
            Single size = 19.0f * s;
            Single room = layout.Upright ? frame.Width * 0.6f : (frame.Width - layout.CurveX) * 1.6f;
            size *= MathF.Min(1.0f, room / MathF.Max(1.0f, _math.Measure(_wave.Set.Caption, size)));
            _math.Draw(canvas, _wave.Set.Caption, layout.Upright ? frame.Width - 14.0f * s : layout.CurveX, layout.CaptionY, size, Palette.Ink, layout.Upright ? SKTextAlign.Right : SKTextAlign.Center);
        }

        /// <summary>
        /// The circle closes in on the set by one hop of the equation on every other sixteenth: after n hops the spots
        /// outside the ring have flown off. The tiles of the shader lie between the same potentials. The second hop is the
        /// first one that fits in the circle, and that stays the same until the circle closes in again.
        /// </summary>
        private (Single Potential, Single Shown) Ring(Single sweep, Double radius)
        {
            if (sweep < 0.0f || sweep > 16.0f)
            {
                return (1.0f, 0.0f);
            }

            Boolean starts = sweep < _swept;
            _swept = sweep;
            Double edge = _wave.Set.EdgeBits * Math.Log(2.0);
            Double degree = Math.Log(_wave.Degree);
            if (starts || _firstHop == 0)
            {
                _firstHop = 1;
                while (_firstHop < 12 && Furthest(edge * Math.Exp(-degree * _firstHop)) > radius * 1.05)
                {
                    _firstHop++;
                }
            }

            Double part = Math.Min(1.0, (sweep * 0.5 - Math.Floor(sweep * 0.5)) * 1.8);
            Double hops = Math.Floor(sweep * 0.5) + part * part * (3.0 - 2.0 * part);
            Double shown = Math.Clamp(sweep, 0.0, 1.0) * Math.Clamp((16.0 - sweep) / 5.0, 0.0, 1.0);
            return ((Single)(edge * Math.Exp(-degree * (_firstHop - 2 + hops))), (Single)shown);
        }

        /// <summary>
        /// From c in the lens to the circle. A bead brings c there, and the circle lights up from where it lands. Then it
        /// closes in.
        /// </summary>
        private void DrawLink(SKCanvas canvas, StageFrame frame, StageLayout layout)
        {
            Single s = layout.Scale;
            Single sweep = frame.Orbit.Sweep;
            SKPoint from = MapPainter.Close(frame.Orbit, layout).At(frame.Orbit.C);
            Single angle = MathF.Atan2(from.Y - layout.CurveY, from.X - layout.CurveX);
            SKPoint to = OnCircle(layout, angle);
            SKColor soft = Palette.Fade(Palette.Place, 0.75);
            _glow.Line(canvas, from, to, 1.7f * s, 1.7f * s, soft, soft);
            if (sweep < 0.0f)
            {
                Single part = 1.0f + sweep / OrbitTracker.SweepAhead;
                part *= part;
                SKPoint bead = new SKPoint(from.X + (to.X - from.X) * part, from.Y + (to.Y - from.Y) * part);
                _glow.Dot(canvas, bead, 18.0f * s, Palette.Fade(Palette.Place, 0.7));
                _glow.Dot(canvas, bead, 7.0f * s, Palette.Ink);
            }
            else if (sweep < 6.0f)
            {
                const Int32 Pieces = 48;
                Single reach = MathF.Min(1.0f, sweep * 0.5f + 0.02f);
                Double light = 0.9 * Math.Min(1.0, (6.0 - sweep) / 4.0);
                _glow.Dot(canvas, to, 18.0f * s, Palette.Fade(Palette.Place, 0.7 * Math.Max(0.0, 1.0 - sweep * 0.4)));
                for (Int32 side = -1; side <= 1; side += 2)
                {
                    SKPoint last = to;
                    for (Int32 i = 1; i <= Pieces; i++)
                    {
                        SKPoint next = OnCircle(layout, angle + side * MathF.PI * reach * i / Pieces);
                        SKColor color = Palette.Fade(Palette.Place, light);
                        _glow.Line(canvas, last, next, 2.0f * s, 2.0f * s, color, color);
                        last = next;
                    }
                }
            }

            _glow.Flush(canvas);
        }

        private static SKPoint OnCircle(StageLayout layout, Single angle)
        {
            (Single sin, Single cos) = MathF.SinCos(angle);
            return new SKPoint(layout.CurveX + layout.CurveRadius * cos, layout.CurveY + layout.CurveRadius * sin);
        }

        /// <summary>
        /// Goes from the bare curve to the wave of an instrument with a tone of its own, the same way the sound does it:
        /// the next steps of the equation sound along. The wave stays as large as the curve, because how loud it is shows
        /// in the light.
        /// </summary>
        private void AddTone(StageFrame frame, Int32 voice)
        {
            NoteTone note = frame.Tones[voice];
            if (note.Tone == null || _wave.Own <= 0.0)
            {
                return;
            }

            if (_shaped[voice] != note)
            {
                _shaped[voice] = note;
                note.Tone.Shape(_shapes[voice], note.Hz, note.Level);
            }

            Single bare = Largest();
            _wave.Fill(_fft, _sideways, _up, frame.Potentials[voice], Bits.ToHz(frame.Words[voice]), note.Tone, _shapes[voice]);
            if (note.Tone.Second > 0.0)
            {
                _wave.Join(_sideways, _up, note.Tone.Second, frame.Behind[voice]);
            }

            _scale *= bare / MathF.Max(1e-6f, Largest());
        }

        /// <summary>How far the curve that was filled in last gets from the middle.</summary>
        private Single Largest()
        {
            Single most = 0.0f;
            for (Int32 i = 0; i < _up.Length; i++)
            {
                most = MathF.Max(most, _sideways[i] * _sideways[i] + _up[i] * _up[i]);
            }

            return MathF.Sqrt(most);
        }

        /// <summary>How far the Julia set stretches from its middle.</summary>
        private Double Reach()
        {
            return Furthest(0.04);
        }

        /// <summary>How far the curve of a potential stretches from the middle of the set.</summary>
        private Double Furthest(Double potential)
        {
            Double most = 0.0;
            for (Int32 i = 0; i < 48; i++)
            {
                most = Math.Max(most, _wave.At(i / 96.0, potential).Magnitude);
            }

            return most;
        }

        /// <summary>One point of the curve that was filled in last, relative to the middle of the window.</summary>
        private SKPoint OnCurve(StageLayout layout, Double turns)
        {
            Double at = (turns - Math.Floor(turns)) * JuliaWave.TableSize;
            Int32 whole = (Int32)at & (JuliaWave.TableSize - 1);
            Int32 next = (whole + 1) & (JuliaWave.TableSize - 1);
            Single rest = (Single)(at - Math.Floor(at));
            Single x = _sideways[whole] + (_sideways[next] - _sideways[whole]) * rest;
            Single y = _up[whole] + (_up[next] - _up[whole]) * rest;
            return new SKPoint(layout.CurveX + x * _scale, layout.CurveY - y * _scale);
        }

        /// <summary>Everything with a pitch, loudest first.</summary>
        private Int32 ChooseVoices(StageFrame frame)
        {
            Array.Clear(_lights);
            Int32 count = 0;
            for (Int32 v = 0; v < frame.Voices.Length; v++)
            {
                if (frame.Voices[v].Gel == Gel.Pink || frame.Words[v] == 0 || frame.Words[v] >= HighestWord || frame.Levels[v] < Audible)
                {
                    continue;
                }

                Int32 at = count++;
                while (at > 0 && Strength(frame, _order[at - 1]) < Strength(frame, v))
                {
                    _order[at] = _order[at - 1];
                    at--;
                }

                _order[at] = v;
            }

            for (Int32 i = 0; i < count; i++)
            {
                Int32 v = _order[i];
                Single[] gel = StageFrame.Color(frame.Voices[v].Gel);
                Single strength = MathF.Min(1.0f, Strength(frame, v) * 1.3f);
                _lights[i * 4] = gel[0] * strength;
                _lights[i * 4 + 1] = gel[1] * strength;
                _lights[i * 4 + 2] = gel[2] * strength;
                _lights[i * 4 + 3] = frame.Potentials[v];
            }

            return count;
        }

        /// <summary>
        /// Where one word is the other shifted one bit to the left, the high point is the low one squared plus c. With z^4
        /// it is two bits. That pair is joined here, just as its bits are joined in the matrix.
        /// </summary>
        private void DrawOctaves(SKCanvas canvas, StageFrame frame, Single s)
        {
            for (Int32 i = 0; i < frame.RelationCount; i++)
            {
                BitRelation relation = frame.Relations[i];
                Single low = frame.Potentials[relation.Source];
                Single high = frame.Potentials[relation.Result];
                if (1 << Math.Abs(relation.Shift) != _wave.Degree || relation.Shift < 0 || frame.Words[relation.Result] >= HighestWord || Math.Abs(high - _wave.Degree * low) > 0.04f * high
                    || frame.Levels[relation.Source] < Audible || frame.Levels[relation.Result] < Audible)
                {
                    continue;
                }

                SKColor from = Palette.Fade(Palette.Of(frame.Voices[relation.Source].Gel), 0.55);
                SKColor to = Palette.Fade(Palette.Ink, 0.55);
                _glow.Line(canvas, _heads[relation.Source], _heads[relation.Result], 1.6f * s, 1.6f * s, from, to);
            }
        }

        private static Single Strength(StageFrame frame, Int32 voice)
        {
            return frame.Levels[voice] * frame.Voices[voice].Weight;
        }

        /// <summary>The running point and its ray.</summary>
        private void DrawHead(SKCanvas canvas, StageFrame frame, PlaneWindow window, StageLayout layout, Int32 voice)
        {
            Single s = layout.Scale;
            Single strength = MathF.Min(1.0f, 0.25f + Strength(frame, voice));
            SKColor gel = Palette.Of(frame.Voices[voice].Gel);
            Double potential = frame.Potentials[voice];
            Double turns = frame.Phases[voice];
            SKPoint head = OnCurve(layout, turns);
            _heads[voice] = head;
            SKPoint last = head;
            for (Int32 i = 1; i <= TailSteps; i++)
            {
                Single left = 1.0f - (Single)i / TailSteps;
                SKPoint next = OnCurve(layout, turns - TailTurns * i / TailSteps);
                SKColor near = Palette.Fade(gel, strength * (left + 1.0f / TailSteps) * 0.85f);
                _glow.Line(canvas, last, next, (1.5f + 3.5f * left) * s, (1.4f + 3.5f * left) * s, near, Palette.Fade(gel, strength * left * 0.85f));
                last = next;
            }

            last = head;
            for (Int32 i = 1; i <= RaySteps; i++)
            {
                Double part = (Double)i / RaySteps;
                SKPoint next = window.AtTurned(_wave.At(turns, potential * Math.Pow(RayEnd / potential, part)));
                Double away = Math.Sqrt((next.X - layout.CurveX) * (next.X - layout.CurveX) + (next.Y - layout.CurveY) * (next.Y - layout.CurveY)) / layout.CurveRadius;
                SKColor color = Palette.Fade(gel, 0.75 * strength * Math.Clamp((1.12 - away) * 4.0, 0.0, 1.0));
                _glow.Line(canvas, last, next, 2.0f * s, 2.0f * s, color, color);
                last = next;
                if (away > 1.12)
                {
                    break;
                }
            }

            _glow.Dot(canvas, head, 17.0f * s, Palette.Fade(gel, 0.75 * strength));
            _glow.Dot(canvas, head, 5.5f * s, Palette.Fade(Palette.Ink, strength));
        }

        /// <summary>The wave of one voice. The left end is now, and a line joins it to the running point it comes from.</summary>
        private void DrawWave(SKCanvas canvas, StageFrame frame, StageLayout layout, Int32 voice)
        {
            Single s = layout.Scale;
            Double hz = Bits.ToHz(frame.Words[voice]);
            Span<Single> heights = _band.Begin((Int32)(hz * WaveSeconds * 160.0));
            for (Int32 n = 0; n < heights.Length; n++)
            {
                heights[n] = OnCurve(layout, frame.Phases[voice] - hz * WaveSeconds * n / (heights.Length - 1)).Y;
            }

            Single strength = MathF.Min(1.0f, 0.10f + Strength(frame, voice));
            SKColor gel = Palette.Of(frame.Voices[voice].Gel);
            Single pixel = 1.0f / MathF.Max(0.1f, canvas.TotalMatrix.ScaleX);
            _band.Draw(canvas, layout.WaveLeft, frame.Width, pixel, 7.0f * s, Palette.Fade(gel, 0.13 * strength), 1.8f * s, Palette.Fade(gel, 0.95 * strength));
            SKColor join = Palette.Fade(gel, 0.34 * MathF.Min(1.0f, 0.25f + Strength(frame, voice)));
            _glow.Line(canvas, _heads[voice], new SKPoint(layout.WaveLeft, OnCurve(layout, frame.Phases[voice]).Y), 1.2f * s, 1.2f * s, join, join);
        }

        /// <summary>The orbit of the critical point, for z -> z^2 + c from 0 on. The order in which it visits its points is the tune. The latest hop is brightest.</summary>
        private void DrawOrbit(SKCanvas canvas, StageFrame frame, PlaneWindow window, Single s)
        {
            OrbitPoint? point = frame.Orbit.Point;
            if (point == null)
            {
                return;
            }

            // On the way between two copies c is outside the set, and there no orbit comes back.
            Int32 length = point.Cycle.Length;
            if (frame.Orbit.Presence <= 0.0f || (point.Period > 0 && _wave.RunsAway))
            {
                return;
            }

            if (_orbit.Length < length)
            {
                _orbit = new Complex[length];
            }

            point.Settle(frame.Orbit.C, _orbit);
            Boolean closed = point.Period > 0;
            Int32 step = (frame.Orbit.Step % length + length) % length;
            Int32 hops = closed ? Math.Min(length, MostHops) : Math.Min(length - 1, 14);
            SKColor quiet = Palette.Of(Gel.White);
            for (Int32 back = hops - 1; back >= 0 && length > 1; back--)
            {
                Int32 to = ((step - back) % length + length) % length;
                Int32 from = (to + length - 1) % length;
                if (!closed && to == 0)
                {
                    continue;
                }

                SKColor color = Palette.Fade(quiet, (0.10 + 0.55 * Math.Exp(-back * 0.8)) * frame.Orbit.Presence);
                _glow.Line(canvas, window.At(_orbit[from]), window.At(_orbit[to]), 2.0f * s, 2.0f * s, color, color);
            }

            for (Int32 back = 0; back < hops && closed; back++)
            {
                _glow.Dot(canvas, window.At(_orbit[((step - back) % length + length) % length]), 4.5f * s, Palette.Fade(quiet, 0.65 * frame.Orbit.Presence));
            }

            SKPoint now = window.At(_orbit[step]);
            _glow.Dot(canvas, now, 15.0f * s, Palette.Fade(quiet, 0.55 * frame.Orbit.Presence));
            _glow.Dot(canvas, now, 6.0f * s, Palette.Fade(Palette.Ink, frame.Orbit.Presence));
            _glow.Flush(canvas);
        }
    }
}
