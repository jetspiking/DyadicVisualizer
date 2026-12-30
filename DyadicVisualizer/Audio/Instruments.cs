using System;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>How hard an amplifier is driven, and what it lets through.</summary>
    public readonly record struct AmpTone(Double Gain, Double MidHz, Double MidDecibels, Double TopHz);

    /// <summary>The drums of a song. The usual ones are all 1.</summary>
    public sealed class DrumTone
    {
        public Double Pitch = 1.0;
        public Double KickFall = 1.0;
        public Double KickSweep = 1.0;
        public Double SnarePitch = 1.0;
        public Double SnareFall = 1.0;
        public Double SnareNoise = 1.0;
        public Double SnareColour = 1.0;
        public Double HatColour = 1.0;
        public Double HatFall = 1.0;
        public Double MetalPitch = 1.0;

        /// <summary>How much of a cymbal is metal. The rest is noise.</summary>
        public Double Metal = 0.55;
    }

    /// <summary>
    /// The instruments of one song. Every property is read from the point on the rim of the set that the song comes from,
    /// by doubling it eight times for each. How many overtones an instrument has follows from the orbit: it does not only
    /// sound z(t), but its next steps z(2t), z(4t) and z(8t) as well, as strongly as those steps are far from the middle.
    /// Those are octaves, so every instrument is in tune by itself.
    /// </summary>
    public sealed class Instruments
    {
        private const Int32 Steps = 3;

        private readonly DyadicNumber _number;
        private readonly OrbitPoint _home;
        private readonly Double _widest;
        private readonly Ahead<Double[]> _levels;

        public Instruments(DyadicNumber number, OrbitPoint home, Int32 stepSamples, UInt16 beats)
        {
            _number = number;
            _home = home;
            foreach (Complex z in home.Cycle)
            {
                _widest = Math.Max(_widest, (z - home.Cycle[0]).Magnitude);
            }

            Double eighth = Bits.SampleRate / (2.0 * stepSamples);
            Double held = Next();
            Bell = Tone(SetSound.Keys, 450.0, 6000.0, 1.5, 14.0, 5.0);
            Bell.AttackSeconds = Between(0.001, 0.02, held);
            Bell.Fall = Between(11.0, 0.5, held);
            Bell.ReleaseSeconds = Between(0.03, 0.25, held);
            Bell.Dimming = Between(14.0, 2.0, held);
            Bell.Tremble = 0.6 * held * Next();
            Bell.TrembleHz = eighth;

            LeadString = Tone(SetSound.Lead, 1500.0, 9000.0, 0.4, 4.0, 3.0);
            LeadString.AttackSeconds = Between(0.002, 0.09, Next());
            LeadString.Fall = Between(1.6, 0.15, Next());
            LeadString.Dimming = Between(1.0, 6.0, Next());
            LeadString.Vibrato = Between(0.004, 0.015, Next());
            LeadAmp = new AmpTone(Between(0.7, 28.0, Next()), Between(500.0, 2200.0, Next()), 9.0 * Next(), Between(2600.0, 8000.0, Next()));

            Voice = Tone(SetSound.Melody, 1500.0, 11000.0, 0.5, 4.0, 7.0);
            Voice.AttackSeconds = Between(0.003, 0.07, Next());
            Voice.Fall = Between(2.5, 0.1, Next());
            Voice.ReleaseSeconds = Between(0.02, 0.12, Next());
            Voice.Dimming = Between(1.0, 8.0, Next());
            Voice.Vibrato = Between(0.002, 0.013, Next());

            Choir = Tone(SetSound.Pad, 900.0, 7000.0, 0.3, 3.0, 4.0);
            Choir.AttackSeconds = Between(0.06, 0.5, Next());
            Choir.Fall = 0.0;
            Choir.ReleaseSeconds = Between(0.15, 0.7, Next());
            Choir.Dimming = Between(0.4, 2.5, Next());
            Choir.Tremble = Math.Max(0.0, 1.4 * Next() - 0.6);
            Choir.TrembleHz = Next() < 0.5 ? eighth : eighth * 2.0 / 3.0;

            OpenString = Tone(SetSound.Guitars, 1200.0, 6000.0, 2.0, 5.0, 3.0);
            OpenString.Fall = Between(3.5, 0.5, Next());
            OpenString.Dimming = Between(1.5, 7.0, Next());
            MutedString = new CurveTone
            {
                Fall = Between(20.0, 7.0, Next()),
                DullHz = Between(400.0, 1500.0, Next()),
                BrightHz = Between(2500.0, 8000.0, Next()),
                Dimming = 14.0,
                Steps = OpenString.Steps,
                Tilt = OpenString.Tilt,
                VowelHz = OpenString.VowelHz,
                Vowel = OpenString.Vowel
            };
            GuitarAmp = new AmpTone(Between(2.4, 16.0, Next()), Between(450.0, 1800.0, Next()), 8.0 * Next(), Between(3000.0, 7500.0, Next()));

            BassString = Tone(SetSound.Bass, 500.0, 3000.0, 2.0, 6.0, 3.0);
            BassString.VowelHz *= 0.45;
            BassString.Fall = Between(4.0, 0.5, Next());
            BassString.Dimming = Between(2.0, 12.0, Next());
            BassDrive = Between(0.6, 6.0, Next());
            BassTopHz = Between(700.0, 5000.0, Next());

            Drums = new DrumTone
            {
                Pitch = Between(0.82, 1.3, Next()),
                KickFall = Between(0.65, 1.7, Next()),
                KickSweep = Between(0.4, 1.7, Next()),
                SnarePitch = Between(0.72, 1.5, Next()),
                SnareFall = Between(0.55, 1.7, Next()),
                SnareNoise = Between(0.55, 1.5, Next()),
                SnareColour = Between(0.6, 1.7, Next()),
                HatColour = Between(0.65, 1.3, Next()),
                HatFall = Between(0.5, 1.9, Next()),
                MetalPitch = Between(0.7, 1.35, Next()),
                Metal = 0.1 + 0.8 * Next()
            };
            ReverbSeconds = Between(1.0, 3.2, Next());
            EchoFeedback = 0.22 + 0.33 * Next();
            Twist(Bell, 1.0);
            Twist(LeadString, 0.8);
            Twist(Voice, 1.0);
            Twist(Choir, 0.7);
            Twist(OpenString, 0.6);
            Twist(BassString, 0.9);
            BassString.Second = 0.0;
            MutedString.Twist = OpenString.Twist;
            MutedString.TwistBy = OpenString.TwistBy;
            if (Next() < 0.4)
            {
                Choir.Gate = beats;
                Choir.GateHz = eighth * 2.0;
                Choir.GateDepth = Between(0.5, 0.95, Next());
                Choir.Tremble = 0.0;
            }

            _levels = new Ahead<Double[]>(CurveBand.Level(this, home));
        }

        public CurveTone Bell { get; }

        public CurveTone LeadString { get; }

        public CurveTone Voice { get; }

        public CurveTone Choir { get; }

        public CurveTone OpenString { get; }

        public CurveTone MutedString { get; }

        public CurveTone BassString { get; }

        public AmpTone LeadAmp { get; }

        public AmpTone GuitarAmp { get; }

        public Double BassDrive { get; }

        public Double BassTopHz { get; }

        public DrumTone Drums { get; }

        public Double ReverbSeconds { get; }

        public Double EchoFeedback { get; }

        /// <summary>What makes every instrument as loud to the ear as the usual one. Measured, because there is no formula for it.</summary>
        public Double[] Levels
        {
            get { return _levels.Value; }
        }

        /// <summary>Whether that has been measured already.</summary>
        public Boolean Ready
        {
            get { return _levels.Ready; }
        }

        private Double Next()
        {
            return _number.NextPart();
        }

        /// <summary>In two songs out of three the point runs unevenly, and in about half a second point runs along.</summary>
        private void Twist(CurveTone tone, Double most)
        {
            Double twist = Math.Max(0.0, (Next() - 0.33) / 0.67);
            tone.TwistBy = 1 + (Int32)Math.Min(3.0, Next() * 4.0);
            tone.Twist = Math.Min(1.5 * most * twist, 2.2 / tone.TwistBy);
            tone.Second = Math.Clamp((Next() - 0.45) * 3.0, 0.0, 1.0);
            tone.SecondHz = Between(0.25, 1.9, Next());
        }

        /// <summary>From one value to another in equal ratios, which is how pitch, time and loudness are heard.</summary>
        private static Double Between(Double from, Double to, Double part)
        {
            return from * Math.Pow(to / from, part);
        }

        private CurveTone Tone(Int32 player, Double darkest, Double lightest, Double leastStart, Double mostStart, Double mostVowel)
        {
            Double full = Next();
            Double[] steps = new Double[Steps];
            Complex[] cycle = _home.Cycle;
            for (Int32 k = 0; k < Steps; k++)
            {
                Double far = (cycle[(player + k) % cycle.Length] - cycle[0]).Magnitude / _widest;
                steps[k] = (0.2 + 0.8 * far) * Math.Pow(full, 0.7 * (k + 1));
            }

            Double dull = Between(darkest, lightest, Next());
            Double vowel = Next();
            return new CurveTone
            {
                Steps = steps,
                DullHz = dull,
                BrightHz = Math.Min(17000.0, dull * Between(leastStart, mostStart, Next())),
                Tilt = Next() - 0.55,
                VowelHz = Between(350.0, 3000.0, Next()),
                Vowel = mostVowel * vowel * Math.Sqrt(vowel)
            };
        }
    }
}
