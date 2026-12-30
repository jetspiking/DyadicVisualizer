using System;

namespace Bitwave.Audio
{
    /// <summary>
    /// A frequency is one 16-bit word. Bit 15 is worth 2^13 Hz and bit 0 is worth 2^-2 Hz.
    /// The engine runs at 2^16 samples per second with a 2^32 phase circle, so turning a word
    /// into an oscillator step is a single shift.
    /// </summary>
    public static class Bits
    {
        public const Int32 SampleRate = 1 << 16;
        public const Int32 BlockSize = 1 << 6;
        public const Int32 RowSize = 1 << 10;
        public const Int32 Count = 1 << 4;
        public const Int32 VoiceRows = 1 << 3;
        public const Int32 HighestExponent = 13;
        public const UInt16 AllBits = 0xFFFF;

        public static UInt32 Step(UInt16 word)
        {
            return (UInt32)word << 14;
        }

        public static Double ToHz(UInt16 word)
        {
            return word * 0.25;
        }

        public static UInt16 FromHz(Double hz)
        {
            return (UInt16)Math.Clamp(Math.Round(hz * 4.0), 0.0, 65535.0);
        }

        public static UInt16 Fifth(UInt16 word)
        {
            return (UInt16)(word + (word >> 1));
        }

        public static UInt16 MajorThird(UInt16 word)
        {
            return (UInt16)(word + (word >> 2));
        }

        public static UInt16 OctaveUp(UInt16 word)
        {
            return (UInt16)(word << 1);
        }

        public static UInt16 OctaveDown(UInt16 word)
        {
            return (UInt16)(word >> 1);
        }

        /// <summary>Column 0 is the leftmost light bar, the 2^13 Hz bit.</summary>
        public static UInt16 ColumnBit(Int32 column)
        {
            return (UInt16)(1 << (Count - 1 - column));
        }

        public static Double ColumnHz(Int32 column)
        {
            return Math.Pow(2.0, HighestExponent - column);
        }
    }

    /// <summary>
    /// Just intonation around C4 = 2^8 = 256 Hz, so every C is a single bit. Every key starts from one of these notes.
    /// Notes are tuned against the chord they sound over, which keeps chords beat-free.
    /// </summary>
    public static class Tuning
    {
        private static readonly Double[] Ratios =
        {
            1.0, 16.0 / 15.0, 9.0 / 8.0, 6.0 / 5.0, 5.0 / 4.0, 4.0 / 3.0,
            45.0 / 32.0, 3.0 / 2.0, 8.0 / 5.0, 5.0 / 3.0, 16.0 / 9.0, 15.0 / 8.0
        };

        private static readonly Int32[] LetterSemitones = { 9, 11, 0, 2, 4, 5, 7 };

        public static UInt16 Word(String note, Int32 chordRoot)
        {
            Int32 semitone = ParseSemitone(note, out Int32 octave);
            Int32 interval = ((semitone - chordRoot) % 12 + 12) % 12;
            Double ratio = Ratios[chordRoot] * Ratios[interval];
            if (chordRoot + interval >= 12)
            {
                ratio *= 0.5;
            }

            return Bits.FromHz(Math.Pow(2.0, octave + 4) * ratio);
        }

        public static UInt16 Word(String note)
        {
            return Word(note, 0);
        }

        /// <summary>
        /// A note some semitones above a chord root, tuned against that root. The root lies some semitones above the first
        /// note of the key, and that one above C. Octave 4 starts at 256 Hz.
        /// </summary>
        public static UInt16 Above(Int32 tonic, Int32 chordRoot, Int32 semitones, Int32 octave)
        {
            Double root = Ratios[tonic] * Ratios[chordRoot];
            if (root >= 2.0)
            {
                root *= 0.5;
            }

            return Bits.FromHz(Math.Pow(2.0, octave + 4 + semitones / 12) * root * Ratios[semitones % 12]);
        }

        public static Int32 Semitone(String name)
        {
            return ParseSemitone(name + "4", out Int32 _);
        }

        private static Int32 ParseSemitone(String note, out Int32 octave)
        {
            Int32 index = 1;
            Int32 semitone = LetterSemitones[note[0] - 'A'];
            if (note[index] == 'b')
            {
                semitone--;
                index++;
            }
            else if (note[index] == '#')
            {
                semitone++;
                index++;
            }

            octave = note[index] - '0';
            return semitone;
        }
    }
}
