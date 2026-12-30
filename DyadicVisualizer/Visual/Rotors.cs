using System;
using Bitwave.Audio;

namespace Bitwave.Visual
{
    /// <summary>
    /// Where every voice is on the curve, turning 2^8 times slower than the sound so the eye can follow. A new note
    /// starts at its frequency times the time since the start, so a word shifted one bit to the left always stands at
    /// twice the angle. After that the angle is carried along, so a sliding note bends instead of jumping.
    /// </summary>
    public sealed class Rotors
    {
        public const Double Slowdown = 256.0;

        /// <summary>A change of more than a semitone is a new note.</summary>
        private const Double NewNote = 1.05;
        private const Single Silent = 0.02f;

        private readonly Double[] _phases = new Double[Bits.VoiceRows];
        private readonly UInt16[] _words = new UInt16[Bits.VoiceRows];
        private Double _lastRow = Double.NaN;

        public void Advance(Timeline timeline, Double row)
        {
            Double rows = row - _lastRow;
            _lastRow = row;
            StageRow now = timeline.At((Int64)Math.Floor(row));
            Double slow = Bits.RowSize / (Bits.SampleRate * Slowdown);
            for (Int32 v = 0; v < _phases.Length; v++)
            {
                UInt16 word = now.Words[v];
                Double ratio = _words[v] == 0 || word == 0 ? Double.MaxValue : (Double)Math.Max(word, _words[v]) / Math.Min(word, _words[v]);
                Boolean carries = rows >= 0.0 && rows < 64.0 && ratio < NewNote;
                _phases[v] = (carries ? _phases[v] + Bits.ToHz(word) * rows * slow : Bits.ToHz(word) * row * slow) % 1.0;
                _words[v] = now.Levels[v] < Silent ? (UInt16)0 : word;
            }
        }

        public void CopyTo(Double[] phases)
        {
            Array.Copy(_phases, phases, _phases.Length);
        }
    }
}
