using System;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// What a place in the set does to the sound of the band and to the way it is mixed. Without a place everything is
    /// neutral. The instruments themselves belong to the song, see <see cref="Instruments"/>.
    /// </summary>
    public sealed class SetSound
    {
        public const Int32 Guitars = 0;
        public const Int32 Bass = 1;
        public const Int32 Lead = 2;
        public const Int32 Keys = 3;
        public const Int32 Pad = 4;
        public const Int32 Melody = 5;
        public const Int32 Drums = 6;
        public const Int32 Players = 7;

        private const Double MostPan = 0.45;

        /// <summary>The point of the orbit where each player stands. The bass and the drums stay in the middle.</summary>
        private static readonly Int32[] Points = { 5, 0, 1, 2, 4, 3, 0 };

        /// <summary>How much faster than usual a note fades.</summary>
        public Double Fall { get; private set; } = 1.0;

        /// <summary>How much brighter than usual all notes are right now.</summary>
        public Double Bright { get; private set; } = 1.0;

        public Double Room { get; private set; } = 1.0;

        /// <summary>From -1 for left to 1 for right.</summary>
        public Double[] Pans { get; } = new Double[Players];

        public Double[] Levels { get; } = new Double[Players];

        /// <summary>Where the orbits of the drums start, and which place gives their noise.</summary>
        public Double DrumPush { get; private set; }

        public Double NoisePlace { get; private set; }

        private OrbitPoint? _point;

        public SetSound()
        {
            Array.Fill(Levels, 1.0);
        }

        /// <summary>
        /// Everything follows from how the orbit comes to rest. The settling number has a size and an angle. The closer its
        /// size is to 1, the longer a push goes on, so the longer the notes ring and the larger the room. Its angle turns
        /// the push round and round, and the brightness goes along.
        /// </summary>
        public void Follow(OrbitPath path, Double calm, Double noisePlace, Double seconds)
        {
            OrbitPoint point = path.StopAt(seconds).Point;
            Complex settling = path.SettlingAt(seconds);
            Fall = Math.Pow(2.0, (0.3 - calm) * 1.2);
            Bright = Math.Pow(2.0, 0.5 * settling.Real);
            Room = 0.9 + 0.45 * calm + 0.15 * point.Depth;
            DrumPush = 0.12 + 0.22 * (1.0 - calm);
            NoisePlace = noisePlace;
            if (point != _point)
            {
                _point = point;
                Seat(point);
            }
        }

        /// <summary>
        /// The orbit seen from above, the way the curve is on the page: up is the left speaker, sideways the right one.
        /// Players stand on its points. The further out, the louder, by at most two decibels.
        /// </summary>
        private void Seat(OrbitPoint point)
        {
            Complex[] cycle = point.Cycle;
            Complex turn = Complex.FromPolarCoordinates(1.0, point.Set.TurnOf(point.C) + Math.PI / 4.0);
            Double widest = 0.0;
            foreach (Complex z in cycle)
            {
                widest = Math.Max(widest, (z - cycle[0]).Magnitude);
            }

            for (Int32 i = 0; i < Players; i++)
            {
                Pans[i] = 0.0;
                Levels[i] = 1.0;
                if (cycle.Length < 2 || Points[i] == 0)
                {
                    continue;
                }

                Complex at = cycle[Points[i] % cycle.Length] - cycle[0];
                Double decibels = Math.Clamp(3.0 * (at.Magnitude / widest - 0.6), -2.0, 2.0);
                Pans[i] = i == Guitars ? 0.0 : Math.Clamp((at * turn).Real * 0.6 / point.Set.OrbitSize, -MostPan, MostPan);
                Levels[i] = Math.Pow(10.0, decibels / 20.0);
            }
        }

        /// <summary>
        /// The echo repeats after as many steps as the orbit has points, or half or twice as many when that would be too
        /// soon or too late to hear as an echo.
        /// </summary>
        public static Int32 EchoStepsFor(OrbitPoint home, Int32 stepSamples)
        {
            const Double Soonest = 0.26;
            const Double Latest = 0.80;
            Double step = (Double)stepSamples / Bits.SampleRate;
            Int32 steps = Math.Max(1, home.Period);
            while (steps * step < Soonest)
            {
                steps *= 2;
            }

            while (steps * step > Latest && steps % 2 == 0)
            {
                steps /= 2;
            }

            return steps * step > Latest ? 3 : steps;
        }
    }
}
