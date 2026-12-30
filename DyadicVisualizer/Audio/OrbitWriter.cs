using System;
using System.Collections.Generic;

namespace Bitwave.Audio
{
    /// <summary>
    /// Turns places in the Mandelbrot set into notes. The orbit gives the order of the notes and the binary outside angle
    /// gives the rhythm. Two points sound as root and fifth, three as a triad, four as a triad with its octave, and five
    /// or more as a pentatonic scale, each tuned against the chord it sounds over.
    /// </summary>
    public abstract class OrbitWriter
    {
        protected const UInt16 Backbeat = 0b0000_1000_0000_1000;
        protected const UInt16 Eighths = 0b1010_1010_1010_1010;
        protected const UInt16 Quarters = 0b1000_1000_1000_1000;
        protected const UInt16 Halves = 0b1000_0000_1000_0000;
        protected const UInt16 First = 0b1000_0000_0000_0000;

        /// <summary>The last note of the lead and of the melody, so that the next one can stay close to it.</summary>
        protected Double LeadHz;
        protected Double MelodyHz;

        protected OrbitWriter(Int32 stepSamples, SongKey harmony, FormulaSet? set = null)
        {
            StepSamples = stepSamples;
            Harmony = harmony;
            Events = new List<ScoreEvent>();
            Path = new OrbitPath { StepSamples = stepSamples, GlideSeconds = stepSamples / 15360.0, Set = set ?? FormulaSet.Plain };
        }

        /// <summary>The key that all notes are in.</summary>
        public SongKey Harmony { get; }

        /// <summary>Length of a sixteenth note.</summary>
        public Int32 StepSamples { get; }

        public List<ScoreEvent> Events { get; }

        public OrbitPath Path { get; protected set; }

        protected static Int32 Compare(ScoreEvent a, ScoreEvent b)
        {
            Int32 order = a.Start.CompareTo(b.Start);
            return order != 0 ? order : a.Part.CompareTo(b.Part);
        }

        protected Int64 At(Int32 bar, Int32 step)
        {
            return (Int64)(bar * Score.BarSteps + step) * StepSamples;
        }

        private Int32 OctaveFrom(Chord chord, Double lowest)
        {
            Int32 octave = 0;
            while (Bits.ToHz(Harmony.Above(chord, 0, octave)) < lowest)
            {
                octave++;
            }

            return octave;
        }

        protected UInt16 Root(Chord chord, Double lowest)
        {
            return Harmony.Above(chord, 0, OctaveFrom(chord, lowest));
        }

        /// <summary>The note for one step of the orbit, with the lowest one in the first octave at or above the given pitch.</summary>
        protected UInt16 Word(OrbitPoint point, Int32 step, Chord chord, Double lowest)
        {
            Int32 rank = point.Rank(step);
            Int32 semitones = point.Notes switch
            {
                1 => 0,
                2 => rank * 7,
                3 or 4 => chord.Triad[rank],
                _ => chord.Scale[rank % 5] + rank / 5 * 12
            };
            return Harmony.Above(chord, semitones, OctaveFrom(chord, lowest));
        }

        /// <summary>The same note in the octave closest to the previous one, so a melody walks instead of leaping.</summary>
        private static UInt16 Closest(UInt16 word, ref Double lastHz, Double lowest, Double highest)
        {
            UInt16 best = word;
            Double bestLeap = Double.MaxValue;
            for (Int32 shift = -7; shift <= 3; shift++)
            {
                Double hz = Bits.ToHz(word) * Math.Pow(2.0, shift);
                Double leap = Math.Abs(Math.Log2(hz / (lastHz > 0.0 ? lastHz : lowest * 1.2)));
                if (hz >= lowest && hz <= highest && leap < bestLeap)
                {
                    bestLeap = leap;
                    best = Bits.FromHz(hz);
                }
            }

            lastHz = Bits.ToHz(best);
            return best;
        }

        /// <summary>
        /// Sixteen digits of the outside angle as a rhythm, from its first beat. Deep in the set the digits take many bars
        /// to come round, so every bar reads on where the one before ended.
        /// </summary>
        protected static UInt16 Rhythm(OrbitPoint point, Int32 turn = 0)
        {
            Int32 pattern = 0;
            Int32 start = point.BeatAt(turn);
            for (Int32 i = 0; i < Score.BarSteps; i++)
            {
                pattern = pattern << 1 | (point.Beat(start + i) ? 1 : 0);
            }

            return (UInt16)pattern;
        }

        protected void Note(Part part, Int32 bar, Int32 step, Int32 length, UInt16 word, Single velocity, Boolean muted = false, Boolean bend = false)
        {
            ScoreEvent note = new ScoreEvent();
            note.Part = part;
            note.Start = At(bar, step);
            note.Length = length;
            note.Word = word;
            note.Velocity = velocity;
            note.Muted = muted;
            note.Bend = bend;
            note.Vibrato = length >= StepSamples * 4;
            Events.Add(note);
        }

        protected void Key(Int32 bar, Int32 step, Int32 steps, UInt16 word, Single velocity, Double pan)
        {
            ScoreEvent note = new ScoreEvent();
            note.Part = Part.Key;
            note.Start = At(bar, step);
            note.Length = steps * StepSamples;
            note.Word = word;
            note.Velocity = velocity;
            note.Pan = pan;
            Events.Add(note);
        }

        protected void Hits(Int32 bar, Drum drum, UInt16 pattern, Single velocity)
        {
            for (Int32 step = 0; step < Score.BarSteps; step++)
            {
                if ((pattern & (0x8000 >> step)) == 0)
                {
                    continue;
                }

                ScoreEvent hit = new ScoreEvent();
                hit.Part = Part.Drum;
                hit.Drum = drum;
                hit.Start = At(bar, step);
                hit.Velocity = velocity * (step % 4 == 0 ? 1.0f : 0.86f);
                Events.Add(hit);
            }
        }

        /// <summary>One bar of the orbit in even steps.</summary>
        protected void Arpeggio(OrbitPoint point, Int32 bar, Int32 every, Chord chord, Double lowest, Single velocity, Boolean mark, Int32 from = 0)
        {
            for (Int32 i = 0; i * every < Score.BarSteps; i++)
            {
                Int32 step = point.First + from + i;
                Int32 at = i * every;
                if (mark)
                {
                    Path.Mark(At(bar, at), step);
                }

                Int32 notes = point.Period == 0 ? 8 : point.Notes;
                Double pan = notes == 1 ? 0.0 : (2.0 * point.Rank(step) / (notes - 1.0) - 1.0) * 0.7;
                Key(bar, at, every, Word(point, step, chord, lowest), velocity * (at % 4 == 0 ? 1.0f : 0.78f), pan);
            }
        }

        /// <summary>One note of the orbit for every 1 in the pattern, held until the next one.</summary>
        protected void Tune(Part part, OrbitPoint point, Int32 bar, Chord chord, UInt16 pattern, ref Int32 step, Double lowest, Double highest, Single velocity, Boolean mark)
        {
            for (Int32 i = 0; i < Score.BarSteps; i++)
            {
                if ((pattern & (0x8000 >> i)) == 0)
                {
                    continue;
                }

                Int32 length = Hold(pattern, i, Score.BarSteps);
                if (mark)
                {
                    Path.Mark(At(bar, i), step);
                }

                ref Double last = ref part == Part.Lead ? ref LeadHz : ref MelodyHz;
                UInt16 word = Closest(Word(point, step, chord, lowest), ref last, lowest, highest);
                Boolean bend = part == Part.Lead && i == 0 && length >= 6;
                Note(part, bar, i, length * StepSamples, word, velocity * (i % 4 == 0 ? 1.0f : 0.9f), false, bend);
                step++;
            }
        }

        /// <summary>
        /// A fast bar: the orbit in eighth notes, each pulled off to the next note down in the scale, ending on the root.
        /// </summary>
        protected void Run(OrbitPoint point, Int32 bar, Chord chord, Double lowest, Double highest, Single velocity, Int32 from = 0)
        {
            const Int32 Last = 14;
            Int32 octave = OctaveFrom(chord, lowest);
            for (Int32 i = 0; i <= Last; i += 2)
            {
                Int32 step = i == Last ? point.First : point.First + from + i / 2;
                Int32 rank = point.Rank(step) + 5;
                UInt16 word = Harmony.Above(chord, chord.Scale[rank % 5] + rank / 5 * 12, octave);
                UInt16 below = Harmony.Above(chord, chord.Scale[(rank - 1) % 5] + (rank - 1) / 5 * 12, octave);
                UInt16 note = Closest(word, ref LeadHz, lowest, highest);
                Path.Mark(At(bar, i), step);
                Note(Part.Lead, bar, i, (i == Last ? 2 : 1) * StepSamples, note, velocity * (i % 4 == 0 ? 1.0f : 0.92f));
                if (i < Last)
                {
                    UInt16 pulled = Bits.FromHz(Bits.ToHz(below) * Math.Pow(2.0, Math.Round(Math.Log2((Double)note / word))));
                    Note(Part.Lead, bar, i + 1, StepSamples, pulled, velocity * 0.78f);
                }
            }
        }

        /// <summary>Every 1 is an open power chord, every 0 a muted one on the root.</summary>
        protected void Guitars(OrbitPoint point, Int32 bar, Chord chord, Boolean moving, Single velocity, Boolean chug, Int32 turn = 0)
        {
            UInt16 pattern = Rhythm(point, turn);
            Int32 octave = OctaveFrom(chord, 90.0);
            UInt16 root = Harmony.Above(chord, 0, octave);
            Int32 step = point.StepAt(turn, Score.BarSteps);
            for (Int32 i = 0; i < Score.BarSteps; i++)
            {
                if ((pattern & (0x8000 >> i)) != 0)
                {
                    Int32 length = Hold(pattern, i, chug ? 2 : 8);
                    UInt16 word = moving ? Harmony.Above(chord, chord.Riff[point.Rank(step) * 3 / Math.Max(3, point.Notes)], octave) : root;
                    Note(Part.Rhythm, bar, i, length * StepSamples, word, velocity);
                    step++;
                    i += length - 1;
                }
                else if (chug)
                {
                    Note(Part.Rhythm, bar, i, StepSamples, root, velocity * 0.72f, true);
                }
            }
        }

        protected static Int32 Hold(UInt16 pattern, Int32 step, Int32 longest)
        {
            Int32 length = 1;
            while (length < longest && step + length < Score.BarSteps && (pattern & (0x8000 >> (step + length))) == 0)
            {
                length++;
            }

            return length;
        }

        protected void Bass(Int32 bar, Chord chord, UInt16 pattern, Single velocity, Int32 longest = 2)
        {
            UInt16 word = Root(chord, 41.0);
            for (Int32 i = 0; i < Score.BarSteps; i++)
            {
                if ((pattern & (0x8000 >> i)) != 0)
                {
                    Note(Part.Bass, bar, i, Hold(pattern, i, longest) * StepSamples - 1024, i == 14 ? Bits.OctaveUp(word) : word, velocity * (i % 4 == 0 ? 1.0f : 0.85f));
                }
            }
        }

        protected void Fill(Int32 bar)
        {
            Hits(bar, Drum.Snare, 0b0000_0000_0000_0110, 0.6f);
            Hits(bar, Drum.HighTom, 0b0000_0000_0011_0000, 0.8f);
            Hits(bar, Drum.MidTom, 0b0000_0000_0000_0100, 0.85f);
            Hits(bar, Drum.LowTom, 0b0000_0000_0000_0011, 0.95f);
        }

        protected void Pad(Int32 bar, Int32 bars, Chord chord, Single velocity)
        {
            Int32 octave = OctaveFrom(chord, 90.0);
            ScoreEvent pad = new ScoreEvent();
            pad.Part = Part.Pad;
            pad.Start = At(bar, 0);
            pad.Length = bars * Score.BarSteps * StepSamples;
            pad.Word = Harmony.Above(chord, 0, octave);
            pad.Third = Harmony.Above(chord, chord.Triad[1], octave + 1);
            pad.Fifth = Harmony.Above(chord, chord.Triad[2], octave);
            pad.Velocity = velocity;
            Events.Add(pad);
        }
    }
}
