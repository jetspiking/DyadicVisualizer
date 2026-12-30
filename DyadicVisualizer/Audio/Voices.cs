using System;

namespace Bitwave.Audio
{
    public enum Drum
    {
        Kick,
        Snare,
        ClosedHat,
        OpenHat,
        Crash,
        HighTom,
        MidTom,
        LowTom
    }

    public sealed class DrumKit
    {
        private const Double KickRate = 11.0;
        private static readonly UInt16[] MetalWords = { 0x3410, 0x4B38, 0x5EC4, 0x7A1C, 0x9128, 0xAF70 };

        private readonly DrumTone _tone;
        private readonly ShiftRegister _register;
        private readonly UInt32[] _metalSteps;
        private readonly UInt32[] _metalPhases;
        private readonly Biquad _snareBand;
        private readonly Biquad _snareTop;
        private readonly Biquad _hatHigh;
        private readonly Biquad _hatHigher;
        private readonly Biquad _crashHigh;
        private readonly Biquad _crashPeak;
        private UInt32 _kickPhase;
        private UInt32 _tomPhase;
        private UInt32 _snarePhase;
        private UInt32 _snareUpperPhase;
        private Double _kickAge;
        private Double _tomAge;
        private Double _snareAge;
        private Double _kickVelocity;
        private Double _tomVelocity;
        private Double _tomHz;
        private Double _snareVelocity;
        private Double _hatLevel;
        private Double _hatFall;
        private Double _crashLevel;
        private FallingOrbit _kickOrbit;
        private FallingOrbit _tomOrbit;
        private FallingOrbit _snareOrbit;
        private FallingOrbit _snareUpperOrbit;
        private WildOrbit _wild;
        private Double _push;
        private Double _kickRate = KickRate;

        /// <summary>
        /// From here on the drums are orbits of z -> z^2 + c themselves, one step for every sample. A kick is a push
        /// against an orbit that then falls back to its resting point. The noise is an orbit that never comes to rest.
        /// </summary>
        public void Follow(SetSound sound)
        {
            _push = sound.DrumPush;
            _kickRate = KickRate * Math.Sqrt(sound.Fall) * _tone.KickFall;
            _wild.MoveTo(sound.NoisePlace);
        }

        public DrumKit(DrumTone tone)
        {
            _tone = tone;
            _register = new ShiftRegister(0xACE1u);
            _metalPhases = new UInt32[MetalWords.Length];
            _metalSteps = new UInt32[MetalWords.Length];
            for (Int32 m = 0; m < MetalWords.Length; m++)
            {
                _metalSteps[m] = Bits.Step((UInt16)(MetalWords[m] * tone.MetalPitch));
            }

            _snareBand = Biquad.BandPass(1900.0 * tone.SnareColour, 0.6);
            _snareTop = Biquad.HighPass(3800.0 * tone.SnareColour, 0.7);
            _hatHigh = Biquad.HighPass(7600.0 * tone.HatColour, 0.8);
            _hatHigher = Biquad.HighPass(7000.0 * tone.HatColour, 0.7);
            _crashHigh = Biquad.HighPass(3200.0 * tone.HatColour, 0.7);
            _crashPeak = Biquad.Peak(6200.0 * tone.HatColour, 1.0, 4.0);
            Silence();
        }

        public UInt16 ToneWord { get; private set; }

        public Single ToneLevel { get; private set; }

        public UInt16 NoiseWord { get; private set; }

        public Single NoiseLevel { get; private set; }

        public Single KickLevel { get; private set; }

        public void Hit(Drum drum, Single velocity)
        {
            switch (drum)
            {
                case Drum.Kick:
                    _kickAge = 0.0;
                    _kickPhase = 0u;
                    _kickVelocity = velocity;
                    _kickOrbit.Push(_push);
                    return;
                case Drum.HighTom:
                    StartTom(192.0, velocity);
                    return;
                case Drum.MidTom:
                    StartTom(128.0, velocity);
                    return;
                case Drum.LowTom:
                    StartTom(96.0, velocity);
                    return;
                case Drum.Snare:
                    _snareAge = 0.0;
                    _snarePhase = 0u;
                    _snareUpperPhase = 0u;
                    _snareVelocity = velocity;
                    _snareOrbit.Push(_push);
                    _snareUpperOrbit.Push(_push);
                    break;
                case Drum.ClosedHat:
                    _hatLevel = velocity;
                    _hatFall = 1.0 - 0.00062 * _tone.HatFall;
                    break;
                case Drum.OpenHat:
                    _hatLevel = velocity;
                    _hatFall = 1.0 - 0.000075 * _tone.HatFall;
                    break;
                case Drum.Crash:
                    _crashLevel = velocity;
                    break;
            }

            NoiseWord = _wild.Runs ? _wild.Word : _register.Word;
        }

        private void StartTom(Double hz, Single velocity)
        {
            _tomOrbit.Push(_push);
            _tomAge = 0.0;
            _tomPhase = 0u;
            _tomHz = hz;
            _tomVelocity = velocity;
        }

        public void Render(Single[] left, Single[] right, Single[] reverb, UInt16 mask)
        {
            Double snareRate = 20.0 * _tone.SnareFall;
            UInt16 kickWord = (UInt16)(Bits.FromHz(46.0 * _tone.Pitch + (150.0 * Math.Exp(-_kickAge * 34.0) + 500.0 * Math.Exp(-_kickAge * 260.0)) * _tone.KickSweep) & mask);
            UInt16 tomWord = (UInt16)(Bits.FromHz(_tomHz * _tone.Pitch * (0.78 + 0.45 * Math.Exp(-_tomAge * 14.0))) & mask);
            UInt16 snareWord = (UInt16)(Bits.FromHz((192.0 + 110.0 * Math.Exp(-_snareAge * 60.0)) * _tone.SnarePitch) & mask);
            UInt16 snareUpper = (UInt16)(Bits.FromHz((320.0 + 120.0 * Math.Exp(-_snareAge * 60.0)) * _tone.SnarePitch) & mask);
            UInt32 kickStep = Bits.Step(kickWord);
            UInt32 tomStep = Bits.Step(tomWord);
            UInt32 snareStep = Bits.Step(snareWord);
            UInt32 snareUpperStep = Bits.Step(snareUpper);
            Double elapsed = (Double)Bits.BlockSize / Bits.SampleRate;
            _kickOrbit.Turn(kickStep, Math.Exp(-Math.Clamp(_kickAge + elapsed - 0.10, 0.0, elapsed) * _kickRate));
            _tomOrbit.Turn(tomStep, Math.Exp(-Math.Clamp(_tomAge + elapsed - 0.02, 0.0, elapsed) * 7.5));
            _snareOrbit.Turn(snareStep, Math.Exp(-elapsed * snareRate));
            _snareUpperOrbit.Turn(snareUpperStep, Math.Exp(-elapsed * snareRate));
            Double kickBody = _kickVelocity * Envelope(_kickAge, 0.10, _kickRate);
            Double tomBody = _tomVelocity * Envelope(_tomAge, 0.02, 7.5);
            Double snareBody = _snareVelocity * Math.Exp(-_snareAge * snareRate);
            Double snareNoise = _snareVelocity * SnareGate(_snareAge * _tone.SnareFall) * _tone.SnareNoise;
            Double kickClick = _kickVelocity * Math.Exp(-_kickAge * 320.0);

            for (Int32 i = 0; i < left.Length; i++)
            {
                Double noise = _wild.Runs ? _wild.Next() : _register.Next();
                UInt32 metalBit = 0u;
                for (Int32 m = 0; m < MetalWords.Length; m++)
                {
                    _metalPhases[m] += _metalSteps[m];
                    metalBit ^= _metalPhases[m] >> 31;
                }

                Double metal = metalBit != 0u ? 1.0 : -1.0;
                Double kickTone = _kickOrbit.Runs ? _kickOrbit.Next() * _kickVelocity : SineTable.At(_kickPhase) * kickBody;
                Double tomTone = _tomOrbit.Runs ? _tomOrbit.Next() * _tomVelocity : SineTable.At(_tomPhase) * tomBody;
                Double snareTone = _snareOrbit.Runs
                    ? (_snareOrbit.Next() * 0.6 + _snareUpperOrbit.Next() * 0.35) * _snareVelocity
                    : (SineTable.At(_snarePhase) * 0.6 + SineTable.At(_snareUpperPhase) * 0.35) * snareBody;
                Double kick = Math.Tanh(kickTone * 1.7) * 0.95 + noise * kickClick * 0.22;
                Double tom = tomTone * 0.85 + noise * tomBody * Math.Exp(-_tomAge * 60.0) * 0.12;
                Double snare = snareTone
                    + (_snareBand.Process(noise) * 0.75 + _snareTop.Process(noise) * 0.42) * snareNoise;
                Double hat = _hatHigher.Process(_hatHigh.Process(noise * (1.0 - _tone.Metal) + metal * _tone.Metal)) * _hatLevel * 0.60;
                Double crash = _crashPeak.Process(_crashHigh.Process(noise * 0.75 + metal * 0.25)) * _crashLevel * 0.38;

                Double centre = kick * 0.95 + snare * 0.80;
                left[i] += (Single)(centre + tom * 0.62 + hat * 0.38 + crash * 0.62);
                right[i] += (Single)(centre + tom * 0.78 + hat * 0.70 + crash * 0.50);
                reverb[i] += (Single)(snare * 0.30 + tom * 0.25 + crash * 0.10 + kick * 0.02);

                _kickPhase += kickStep;
                _tomPhase += tomStep;
                _snarePhase += snareStep;
                _snareUpperPhase += snareUpperStep;
                _hatLevel *= _hatFall;
                _crashLevel *= 0.999968;
            }

            KickLevel = (Single)kickBody;
            ToneWord = kickWord;
            ToneLevel = (Single)kickBody;
            if (tomBody > ToneLevel)
            {
                ToneWord = tomWord;
                ToneLevel = (Single)tomBody;
            }

            if (snareBody > ToneLevel)
            {
                ToneWord = snareWord;
                ToneLevel = (Single)snareBody;
            }

            NoiseLevel = (Single)Math.Max(snareNoise, Math.Max(_hatLevel * 0.45, _crashLevel * 0.6));
            _kickAge += elapsed;
            _tomAge += elapsed;
            _snareAge += elapsed;
        }

        private static Double Envelope(Double age, Double hold, Double rate)
        {
            return age < hold ? 1.0 : Math.Exp(-(age - hold) * rate);
        }

        private static Double SnareGate(Double age)
        {
            Double body = 0.72 * Math.Exp(-age * 16.0) + 0.28;
            return age < 0.17 ? body : body * Math.Exp(-(age - 0.17) * 38.0);
        }

        public void Silence()
        {
            _kickAge = 10.0;
            _tomAge = 10.0;
            _snareAge = 10.0;
            _kickOrbit.Push(0.0);
            _tomOrbit.Push(0.0);
            _snareOrbit.Push(0.0);
            _snareUpperOrbit.Push(0.0);
            _tomHz = 128.0;
            _hatLevel = 0.0;
            _hatFall = 0.999;
            _crashLevel = 0.0;
        }
    }
}
