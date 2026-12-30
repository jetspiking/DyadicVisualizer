using System;

namespace Bitwave.Audio
{
    public enum Part
    {
        Rhythm,
        Bass,
        Lead,
        Key,
        Melody,
        Pad,
        Drum
    }

    public sealed class ScoreEvent
    {
        public Int64 Start;
        public Int32 Length;
        public Part Part;
        public Drum Drum;
        public UInt16 Word;
        public UInt16 Third;
        public UInt16 Fifth;
        public Single Velocity;
        public Boolean Muted;
        public Boolean Bend;
        public Boolean Vibrato;
        public Double Pan;

        /// <summary>How many octaves brighter this note is than the instrument, and how many octaves higher its vowel.</summary>
        public Single Bright;
        public Single Vowel;
    }

    /// <summary>How a bar is divided.</summary>
    public static class Score
    {
        public const Int32 BarSteps = 1 << 4;

        /// <summary>The samples in a sixteenth note at 128 beats per minute, for what does not know the tempo of a song yet.</summary>
        public const Int32 StepSamples = Bits.SampleRate * 60 / 128 / 4;
    }
}
