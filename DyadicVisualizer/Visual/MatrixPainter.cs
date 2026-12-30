using System;
using System.Globalization;
using Bitwave.Audio;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>Where the matrix goes.</summary>
    public sealed class MatrixPlace
    {
        public readonly Single[] Columns = new Single[Bits.Count];
        public Single Scale;
        public Single Top;
        public Single RowHeight;
        public Single DigitSize;
        public Single NamesRight;
        public Single MatrixLeft;
        public Single MatrixRight;
        public Single ResultLeft;
        public Single ResultRight;
        public Single OperationsLeft;
        public Boolean HasOperations;
        public Single UnitY;

        public Single RowY(Int32 voice)
        {
            return Top + (voice + 0.5f) * RowHeight;
        }
    }

    /// <summary>
    /// Bits times powers of two equals frequencies: one matrix row per voice. Shifts slide the row sideways,
    /// counting rolls the digits up or down with the carry running to the left, and lines join voices
    /// that are shifted copies of each other.
    /// </summary>
    public sealed class MatrixPainter
    {
        private readonly MathText _math;
        private readonly LabelText _label;
        private readonly GlowBatch _glow;
        private readonly SKPaint _line;
        private readonly SKPath _path;
        private readonly SKPoint[] _ones = new SKPoint[Bits.Count];
        private readonly SKPoint[] _zeros = new SKPoint[Bits.Count * Bits.VoiceRows];
        private readonly SKPoint[] _offZeros = new SKPoint[Bits.Count * Bits.VoiceRows];

        public MatrixPainter(MathText math, LabelText label, GlowBatch glow)
        {
            _math = math;
            _label = label;
            _glow = glow;
            _path = new SKPath();
            _line = new SKPaint();
            _line.IsAntialias = true;
            _line.IsStroke = true;
        }

        public void Draw(SKCanvas canvas, StageFrame frame, MatrixPlace place)
        {
            Single s = place.Scale;
            Single top = place.Top - 2.0f * s;
            Single bottom = place.Top + place.RowHeight * Bits.VoiceRows + 2.0f * s;
            Single centre = (top + bottom) * 0.5f;
            Bracket(canvas, place.MatrixLeft, top, bottom, 6.0f * s, s);
            Bracket(canvas, place.MatrixRight, top, bottom, -6.0f * s, s);
            Bracket(canvas, place.ResultLeft, top, bottom, 6.0f * s, s);
            Bracket(canvas, place.ResultRight, top, bottom, -6.0f * s, s);
            _math.Draw(canvas, "=", (place.MatrixRight + place.ResultLeft) * 0.5f, centre + 6.0f * s, 17.0f * s, Palette.Quiet, SKTextAlign.Center);
            _math.Draw(canvas, "Hz", place.ResultRight - 8.0f * s, place.UnitY, 14.0f * s, Palette.Quiet, SKTextAlign.Right);
            DrawActivity(canvas, frame, place);
            DrawDigits(canvas, frame, place);
        }

        private void DrawActivity(SKCanvas canvas, StageFrame frame, MatrixPlace place)
        {
            Single s = place.Scale;
            for (Int32 v = 0; v < frame.Voices.Length; v++)
            {
                Single level = frame.Levels[v];
                if (level < 0.02f)
                {
                    continue;
                }

                SKColor gel = Palette.Of(frame.Voices[v].Gel);
                for (Int32 c = 0; c < Bits.Count; c++)
                {
                    Single heat = frame.Heat[v * Bits.Count + c] * MathF.Min(1.0f, 0.35f + level);
                    if (heat > 0.03f)
                    {
                        _glow.Dot(canvas, new SKPoint(place.Columns[c], place.RowY(v)), place.RowHeight * 0.95f, Palette.Fade(gel, heat * 0.62));
                    }
                }
            }

            for (Int32 i = 0; i < frame.RelationCount; i++)
            {
                BitRelation relation = frame.Relations[i];
                if (relation.AddedShift != 0)
                {
                    Join(canvas, frame, place, relation, 0);
                    Join(canvas, frame, place, relation, -relation.AddedShift);
                }
                else
                {
                    Join(canvas, frame, place, relation, relation.Shift);
                }
            }

            _glow.Flush(canvas);
        }

        /// <summary>Links every 1 of the source to the 1 it became in the result.</summary>
        private void Join(SKCanvas canvas, StageFrame frame, MatrixPlace place, BitRelation relation, Int32 shift)
        {
            Single s = place.Scale;
            Single strength = MathF.Min(1.0f, 2.0f * MathF.Min(frame.Levels[relation.Result], frame.Levels[relation.Source]));
            SKColor from = Palette.Fade(Palette.Of(frame.Voices[relation.Source].Gel), 0.50 * strength);
            SKColor to = Palette.Fade(Palette.Of(frame.Voices[relation.Result].Gel), 0.50 * strength);
            Single inset = place.RowHeight * 0.34f;
            for (Int32 c = 0; c < Bits.Count; c++)
            {
                Int32 target = c - shift;
                if (target < 0 || target >= Bits.Count
                    || (frame.Words[relation.Source] & Bits.ColumnBit(c)) == 0
                    || (frame.Words[relation.Result] & Bits.ColumnBit(target)) == 0)
                {
                    continue;
                }

                SKPoint a = new SKPoint(place.Columns[c], place.RowY(relation.Source) - inset);
                SKPoint b = new SKPoint(place.Columns[target], place.RowY(relation.Result) + inset);
                _glow.Line(canvas, a, b, 1.7f * s, 1.7f * s, from, to);
            }
        }

        private void DrawDigits(SKCanvas canvas, StageFrame frame, MatrixPlace place)
        {
            Single s = place.Scale;
            Single step = place.Columns[1] - place.Columns[0];
            Single drop = place.DigitSize * 0.31f;
            Int32 zeros = 0;
            Int32 offZeros = 0;
            for (Int32 v = 0; v < frame.Voices.Length; v++)
            {
                Single y = place.RowY(v) + drop;
                Single level = frame.Levels[v];
                Single glow = level <= 0.01f ? 0.0f : 0.35f + 0.65f * MathF.Sqrt(level);
                UInt16 word = glow > 0.0f ? frame.Words[v] : (UInt16)0;
                SKColor lit = Palette.Of(frame.Voices[v].Gel);
                SKColor text = Palette.Mix(Palette.Faint, Palette.Ink, glow * 0.9f);
                _label.Draw(canvas, frame.Voices[v].Name, place.NamesRight, y - 0.4f * s, 12.0f * s, text, SKTextAlign.Right);
                Int32 ones = 0;
                for (Int32 c = 0; c < Bits.Count; c++)
                {
                    UInt16 bit = Bits.ColumnBit(c);
                    if ((word & bit) != 0)
                    {
                        Single x = place.Columns[c] + frame.Slides[v] * step;
                        Single roll = frame.Rolls[v * Bits.Count + c] * place.RowHeight * 0.55f;
                        _ones[ones++] = new SKPoint(Math.Clamp(x, place.MatrixLeft, place.MatrixRight), y + roll);
                    }
                    else if ((frame.Mask & bit) == 0)
                    {
                        _offZeros[offZeros++] = new SKPoint(place.Columns[c], y);
                    }
                    else
                    {
                        _zeros[zeros++] = new SKPoint(place.Columns[c], y);
                    }
                }

                _math.DrawDigits(canvas, '1', _ones, ones, place.DigitSize, Palette.Mix(Palette.Zero, lit, glow));
                String hz = word == 0 ? "0" : Bits.ToHz(word).ToString("0.00", CultureInfo.InvariantCulture);
                _math.Draw(canvas, hz, place.ResultRight - 8.0f * s, y, place.DigitSize * 0.94f, text, SKTextAlign.Right);
                if (place.HasOperations && word != 0 && frame.Operations[v].Length > 0)
                {
                    SKColor color = Palette.Mix(Palette.Faint, lit, frame.OperationGlow[v] * glow);
                    _math.Draw(canvas, frame.Operations[v], place.OperationsLeft, y, 13.0f * s, color, SKTextAlign.Left);
                }
            }

            _math.DrawDigits(canvas, '0', _zeros, zeros, place.DigitSize, Palette.Zero);
            _math.DrawDigits(canvas, '0', _offZeros, offZeros, place.DigitSize, Palette.Zero.WithAlpha(120));
        }

        private void Bracket(SKCanvas canvas, Single x, Single top, Single bottom, Single foot, Single s)
        {
            _path.Rewind();
            _path.MoveTo(x + foot, top);
            _path.LineTo(x, top);
            _path.LineTo(x, bottom);
            _path.LineTo(x + foot, bottom);
            _line.StrokeWidth = 1.3f * s;
            _line.Color = Palette.Quiet;
            canvas.DrawPath(_path, _line);
        }
    }
}
