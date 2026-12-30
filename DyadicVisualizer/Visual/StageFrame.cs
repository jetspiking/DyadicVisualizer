using System;
using System.Numerics;
using Bitwave.Audio;

namespace Bitwave.Visual
{
    /// <summary>One picture's worth of data, copied out of the timeline so drawing never touches audio state.</summary>
    public sealed class StageFrame
    {
        public const Int32 HistoryRows = 1 << 8;

        private static readonly Single[][] GelColors =
        {
            new Single[] { 1.00f, 0.20f, 0.10f },
            new Single[] { 1.00f, 0.52f, 0.14f },
            new Single[] { 1.00f, 0.86f, 0.66f },
            new Single[] { 0.24f, 0.50f, 1.00f },
            new Single[] { 0.95f, 0.30f, 0.52f }
        };

        public readonly Byte[] Texture = new Byte[Bits.Count * HistoryRows * 4];
        public readonly UInt16[] Words = new UInt16[Bits.VoiceRows];
        public readonly Single[] Levels = new Single[Bits.VoiceRows];
        public VoiceInfo[] Voices = Array.Empty<VoiceInfo>();
        public Single Width;
        public Single Height;
        public Single Flow;
        public Single Pulse;
        public UInt16 Mask;
        public Int32 HoverColumn = -1;
        public String Note = "";

        /// <summary>Where each voice is on the curve, in turns, and how far outside the Julia set it runs.</summary>
        public readonly Double[] Phases = new Double[Bits.VoiceRows];
        public readonly Single[] Potentials = new Single[Bits.VoiceRows];
        public readonly NoteTone[] Tones = new NoteTone[Bits.VoiceRows];
        public readonly Double[] Behind = new Double[Bits.VoiceRows];

        /// <summary>The place in the Mandelbrot set that belongs to the sound.</summary>
        public Complex Place;
        public OrbitState Orbit;

        /// <summary>Columns every row still has to slide to the left after a shift.</summary>
        public readonly Single[] Slides = new Single[Bits.VoiceRows];
        public readonly Single[] Rolls = new Single[Bits.VoiceRows * Bits.Count];
        public readonly Single[] Heat = new Single[Bits.VoiceRows * Bits.Count];
        public readonly String[] Operations = new String[Bits.VoiceRows];
        public readonly Single[] OperationGlow = new Single[Bits.VoiceRows];
        public readonly BitRelation[] Relations = new BitRelation[BitMotion.MaxRelations];
        public Int32 RelationCount;

        public void Read(Rotors rotors, BitMotion motion, Double heardRow)
        {
            motion.CopyTo(this, heardRow);
            rotors.CopyTo(Phases);
        }

        public static Single[] Color(Gel gel)
        {
            return GelColors[(Int32)gel];
        }

        public void Fill(Timeline timeline, Double heardRow, VoiceInfo[] voices)
        {
            Int64 whole = (Int64)Math.Floor(heardRow);
            Flow = (Single)(1.0 - (heardRow - whole));
            Voices = voices;
            Span<Single> light = stackalloc Single[Bits.Count * 3];
            for (Int32 line = 0; line < HistoryRows; line++)
            {
                StageRow row = timeline.At(whole + 1 - line);
                light.Clear();
                for (Int32 v = 0; v < Bits.VoiceRows; v++)
                {
                    Single level = row.Levels[v] * voices[v].Weight;
                    if (level < 0.004f)
                    {
                        continue;
                    }

                    Single[] gel = GelColors[(Int32)voices[v].Gel];
                    UInt16 word = row.Words[v];
                    for (Int32 c = 0; c < Bits.Count; c++)
                    {
                        if ((word & Bits.ColumnBit(c)) != 0)
                        {
                            light[c * 3] += gel[0] * level;
                            light[c * 3 + 1] += gel[1] * level;
                            light[c * 3 + 2] += gel[2] * level;
                        }
                    }
                }

                Int32 at = line * Bits.Count * 4;
                for (Int32 c = 0; c < Bits.Count; c++)
                {
                    Texture[at++] = Encode(light[c * 3]);
                    Texture[at++] = Encode(light[c * 3 + 1]);
                    Texture[at++] = Encode(light[c * 3 + 2]);
                    Texture[at++] = 255;
                }
            }

            StageRow now = timeline.At(whole);
            Array.Copy(now.Words, Words, Words.Length);
            Array.Copy(now.Levels, Levels, Levels.Length);
            Array.Copy(now.Potentials, Potentials, Potentials.Length);
            Array.Copy(now.Tones, Tones, Tones.Length);
            Array.Copy(now.Behind, Behind, Behind.Length);
            Pulse = now.Pulse;
            Place = now.Place;
        }

        private static Byte Encode(Single value)
        {
            return (Byte)(Math.Sqrt(Math.Clamp(value * 0.25f, 0.0f, 1.0f)) * 255.0 + 0.5);
        }
    }
}
