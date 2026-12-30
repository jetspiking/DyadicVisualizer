using System;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// The tone a song is built on, and whether it is minor or major. The set gives both. Above the x-axis a song is minor.
    /// The lower half of the set is the mirror image of the upper half, and the notes of a minor key with all their steps
    /// mirrored are those of a major key, so there it is major. The tone is where the point on the rim has come after one
    /// round of the tune: once around is an octave, in twelve parts.
    /// </summary>
    public sealed class SongKey
    {
        private const Int32 Tones = 12;

        /// <summary>
        /// The chords in thirds around the circle, so that neighbours share two notes. The home chord is around 0.
        /// Doubling a point then gives the progression: 1 goes to 1, 3, 6 or 7, 3 and 4 go to 5 or 7, 5 and 6 go to 7 or 4,
        /// and 7 goes to 1, 3 or 6.
        /// </summary>
        private static readonly Chord[] Minor = { Chord.One, Chord.Three, Chord.Five, Chord.Seven, Chord.Seven, Chord.Four, Chord.Six, Chord.One };

        /// <summary>The mirror image: the circle runs the other way, and every chord is the one above with its steps mirrored.</summary>
        private static readonly Chord[] Major = { Chord.MajorOne, Chord.MajorThree, Chord.MajorFive, Chord.MajorTwo, Chord.MajorTwo, Chord.MajorFour, Chord.MajorSix, Chord.MajorOne };

        private readonly Chord[] _circle;

        public SongKey(Int32 tonic, Boolean isMajor)
        {
            Tonic = tonic;
            IsMajor = isMajor;
            _circle = isMajor ? Major : Minor;
        }

        /// <summary>How many semitones the key lies above C.</summary>
        public Int32 Tonic { get; }

        public Boolean IsMajor { get; }

        /// <summary>The key of a song with this home, for a number that points at it.</summary>
        public static SongKey At(DyadicNumber number, OrbitPoint home)
        {
            Complex c = home.C;
            Boolean below = Math.Abs(c.Imaginary) > 1e-9 ? c.Imaginary < 0.0 : number.Turn > 0.5;
            DyadicNumber later = number.Copy();
            later.Next(home.Period);
            return new SongKey((Int32)Math.Round(later.Turn * Tones) % Tones, below);
        }

        /// <summary>A note some semitones above the root of a chord, tuned against that root.</summary>
        public UInt16 Above(Chord chord, Int32 semitones, Int32 octave)
        {
            return Tuning.Above(Tonic, chord.Root, semitones, octave);
        }

        public Chord ChordAt(Double turn)
        {
            return _circle[(Int32)(turn * _circle.Length) & (_circle.Length - 1)];
        }

        /// <summary>
        /// The chords the number passes through while it is doubled, one for each doubling. It starts to count when the
        /// number is at the given home chord, or else at the first chord of the key or the one that shares its scale (3 in
        /// minor, 6 in major), and goes through at least three different chords from there.
        /// </summary>
        public Chord[] Walk(DyadicNumber number, Int32 length, Chord? home)
        {
            Chord first = IsMajor ? Chord.MajorOne : Chord.One;
            Chord relative = IsMajor ? Chord.MajorSix : Chord.Three;
            Chord[] chords = new Chord[length];
            while (true)
            {
                DyadicNumber ahead = number.Copy();
                Int32 kinds = 0;
                for (Int32 k = 0; k < length; k++)
                {
                    chords[k] = ChordAt(ahead.Turn);
                    kinds += Array.IndexOf(chords, chords[k], 0, k) < 0 ? 1 : 0;
                    ahead.Next(1);
                }

                number.Next(1);
                if ((home == null ? chords[0] == first || chords[0] == relative : chords[0] == home) && chords[^1] != chords[0] && kinds >= 3)
                {
                    number.Next(length - 1);
                    return chords;
                }
            }
        }
    }
}
