using System;
using System.Globalization;
using Bitwave.Audio;

namespace Bitwave.Visual
{
    /// <summary>One voice being a simple bit operation away from another one.</summary>
    public struct BitRelation
    {
        public Int32 Result;
        public Int32 Source;

        /// <summary>Places shifted left to get from the source to the result, or 0 when a shifted copy was added.</summary>
        public Int32 Shift;

        /// <summary>Places the added copy was shifted right, or 0 for a plain shift.</summary>
        public Int32 AddedShift;
    }

    /// <summary>
    /// Follows every voice's word from slice to slice and says what happened to it: a shift, or a number of Hz up or down.
    /// </summary>
    public sealed class BitMotion
    {
        public const Int32 MaxRelations = 6;

        private const Double SlideRows = 8.0;
        private const Double RollRows = 5.0;
        private const Double HeatRows = 9.0;
        private const Double LabelRows = 40.0;
        private const Int64 SameCountRows = 12;
        private const Int32 LargestCount = 96;
        private const Single Sounding = 0.02f;

        private readonly UInt16[] _words;
        private readonly Int32[] _slides;
        private readonly Int32[] _counts;
        private readonly Int64[] _changed;
        private readonly String[] _labels;
        private readonly Double[] _flipped;
        private readonly Int32[] _directions;
        private Int64 _last;

        public BitMotion()
        {
            _words = new UInt16[Bits.VoiceRows];
            _slides = new Int32[Bits.VoiceRows];
            _counts = new Int32[Bits.VoiceRows];
            _changed = new Int64[Bits.VoiceRows];
            _labels = new String[Bits.VoiceRows];
            _flipped = new Double[Bits.VoiceRows * Bits.Count];
            _directions = new Int32[Bits.VoiceRows * Bits.Count];
            Array.Fill(_labels, "");
            Array.Fill(_changed, -10000);
            Array.Fill(_flipped, -10000.0);
            _last = -1;
        }

        public void Update(Timeline timeline, Int64 row)
        {
            if (_last < 0 || row < _last || row - _last > 64)
            {
                _last = row - 1;
            }

            for (Int64 r = _last + 1; r <= row; r++)
            {
                StageRow now = timeline.At(r);
                for (Int32 v = 0; v < Bits.VoiceRows; v++)
                {
                    if (now.Levels[v] > Sounding && now.Words[v] != 0 && now.Words[v] != _words[v])
                    {
                        Change(v, _words[v], now.Words[v], r);
                    }
                }
            }

            _last = row;
        }

        private void Change(Int32 voice, UInt16 before, UInt16 after, Int64 row)
        {
            Int32 difference = after - before;
            Int32 shift = before == 0 ? 0 : ShiftBetween(before, after);
            _slides[voice] = shift;
            Int32 count = 0;
            if (before == 0)
            {
                _labels[voice] = "";
            }
            else if (shift != 0)
            {
                _labels[voice] = (shift > 0 ? "<< " : ">> ") + Math.Abs(shift).ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                // A leap to a different note is no count, so it gets no number.
                Boolean counts = Math.Abs(difference) <= LargestCount;
                Boolean continues = counts && Math.Sign(_counts[voice]) == Math.Sign(difference) && row - _changed[voice] < SameCountRows;
                count = continues ? _counts[voice] + difference : counts ? difference : 0;
                _labels[voice] = count == 0 ? "" : (count > 0 ? "+ " : "\u2212 ") + (Math.Abs(count) * Bits.ToHz(1)).ToString("0.##", CultureInfo.InvariantCulture);
            }

            _counts[voice] = count;
            _changed[voice] = row;
            Int32 flips = before ^ after;
            for (Int32 c = 0; c < Bits.Count; c++)
            {
                if ((flips & Bits.ColumnBit(c)) != 0)
                {
                    Int32 cell = voice * Bits.Count + c;
                    _flipped[cell] = row;
                    _directions[cell] = shift != 0 ? 0 : Math.Sign(difference);
                }
            }

            _words[voice] = after;
        }

        /// <summary>Positive for a left shift (octaves up), negative for a right shift, 0 for anything else.</summary>
        private static Int32 ShiftBetween(UInt16 before, UInt16 after)
        {
            for (Int32 k = 1; k <= 6; k++)
            {
                if (Math.Abs(after - (before << k)) < 1 << k)
                {
                    return k;
                }

                if (Math.Abs(before - (after << k)) < 1 << k)
                {
                    return -k;
                }
            }

            return 0;
        }

        public void CopyTo(StageFrame frame, Double row)
        {
            for (Int32 v = 0; v < Bits.VoiceRows; v++)
            {
                Double age = Math.Max(0.0, row - _changed[v]);
                Double slide = 1.0 - Math.Min(1.0, age / SlideRows);
                frame.Slides[v] = (Single)(_slides[v] * slide * slide * slide);
                frame.Operations[v] = age < LabelRows ? _labels[v] : "";
                frame.OperationGlow[v] = (Single)Math.Clamp(1.4 - 1.4 * age / LabelRows, 0.0, 1.0);
                for (Int32 c = 0; c < Bits.Count; c++)
                {
                    Int32 cell = v * Bits.Count + c;
                    Double carried = row - _flipped[cell] - (Bits.Count - 1 - c) * 0.35;
                    Double roll = 1.0 - Math.Clamp(carried / RollRows, 0.0, 1.0);
                    frame.Rolls[cell] = (Single)(_directions[cell] * roll * roll);
                    frame.Heat[cell] = (Single)Math.Exp(-Math.Max(0.0, row - _flipped[cell]) / HeatRows);
                }
            }

            FindRelations(frame);
        }

        private static void FindRelations(StageFrame frame)
        {
            frame.RelationCount = 0;
            for (Int32 gap = 1; gap < Bits.VoiceRows; gap++)
            {
                for (Int32 v = 0; v + gap < frame.Voices.Length; v++)
                {
                    Int32 u = v + gap;
                    if (frame.RelationCount == MaxRelations || !Pitched(frame, v) || !Pitched(frame, u))
                    {
                        continue;
                    }

                    if (Relate(frame.Words[v], frame.Words[u], out Int32 shift, out Int32 added))
                    {
                        ref BitRelation relation = ref frame.Relations[frame.RelationCount++];
                        relation.Result = v;
                        relation.Source = u;
                        relation.Shift = shift;
                        relation.AddedShift = added;
                    }
                }
            }
        }

        private static Boolean Pitched(StageFrame frame, Int32 voice)
        {
            return frame.Voices[voice].Gel != Gel.Pink && frame.Words[voice] != 0 && frame.Levels[voice] > 0.05f;
        }

        private static Boolean Relate(UInt16 result, UInt16 source, out Int32 shift, out Int32 added)
        {
            for (Int32 k = 0; k <= 5; k++)
            {
                shift = k;
                added = 0;
                if (Near(result, source << k, 1 << k))
                {
                    return true;
                }

                shift = -k;
                if (k > 0 && Near(result << k, source, 1 << k))
                {
                    return true;
                }
            }

            shift = 0;
            for (Int32 k = 1; k <= 3; k++)
            {
                added = k;
                if (Near(result, source + (source >> k), 2))
                {
                    return true;
                }
            }

            added = 0;
            return false;
        }

        private static Boolean Near(Int32 value, Int32 wanted, Int32 rounding)
        {
            Int32 error = Math.Abs(value - wanted);
            return error <= rounding || error < wanted * 0.004;
        }
    }
}
