using System;

namespace Bitwave.Audio
{
    /// <summary>A chord of a key and the notes that fit over it, in semitones.</summary>
    public sealed class Chord
    {
        private static readonly Int32[] MinorTriad = { 0, 3, 7, 12 };
        private static readonly Int32[] MajorTriad = { 0, 4, 7, 12 };
        private static readonly Int32[] MinorScale = { 0, 3, 5, 7, 10 };
        private static readonly Int32[] MajorScale = { 0, 2, 4, 7, 9 };

        /// <summary>
        /// The chords of a minor key. The riff steps are chosen so that every power chord on them stays in the key.
        /// </summary>
        public static readonly Chord One = new Chord(0, MinorTriad, MinorScale, new Int32[] { 0, 3, 5 });
        public static readonly Chord Three = new Chord(3, MajorTriad, MajorScale, new Int32[] { 0, 2, 4 });
        public static readonly Chord Four = new Chord(5, MinorTriad, MinorScale, new Int32[] { 0, 3, 5 });
        public static readonly Chord Five = new Chord(7, MinorTriad, MinorScale, new Int32[] { 0, 3, 5 });
        public static readonly Chord Six = new Chord(8, MajorTriad, MajorScale, new Int32[] { 0, 2, 4 });
        public static readonly Chord Seven = new Chord(10, MajorTriad, MajorScale, new Int32[] { 0, 2, 7 });

        /// <summary>The chords of a major key: those above with their steps mirrored, from 1, 3, 4, 5, 6 and 7 to 1, 6, 5, 4, 3 and 2.</summary>
        public static readonly Chord MajorOne = new Chord(0, MajorTriad, MajorScale, new Int32[] { 0, 2, 4 });
        public static readonly Chord MajorSix = new Chord(9, MinorTriad, MinorScale, new Int32[] { 0, 3, 5 });
        public static readonly Chord MajorFive = new Chord(7, MajorTriad, MajorScale, new Int32[] { 0, 2, 7 });
        public static readonly Chord MajorFour = new Chord(5, MajorTriad, MajorScale, new Int32[] { 0, 2, 4 });
        public static readonly Chord MajorThree = new Chord(4, MinorTriad, MinorScale, new Int32[] { 0, 3, 5 });
        public static readonly Chord MajorTwo = new Chord(2, MinorTriad, MinorScale, new Int32[] { 0, 3, 5 });

        private Chord(Int32 root, Int32[] triad, Int32[] scale, Int32[] riff)
        {
            Root = root;
            Triad = triad;
            Scale = scale;
            Riff = riff;
        }

        /// <summary>How many semitones the chord lies above the first note of the key.</summary>
        public Int32 Root { get; }

        public Int32[] Triad { get; }

        public Int32[] Scale { get; }

        public Int32[] Riff { get; }
    }
}
