using System;
using System.Collections.Generic;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// The instruments. Every note, from bass to lead, is a point running around the curve z(2t) = z(t)^2 + c of the
    /// place where the music is. The guitars and the lead go through an amplifier after that. The drums are the only
    /// sounds that are made another way. What gets played is up to the score.
    /// </summary>
    public sealed class CurveBand
    {
        private const Int32 LeadRow = 0;
        private const Int32 KeysRow = 1;
        private const Int32 GuitarOctaveRow = 2;
        private const Int32 GuitarFifthRow = 3;
        private const Int32 GuitarRootRow = 4;
        private const Int32 BassRow = 5;
        private const Int32 DrumRow = 6;
        private const Int32 NoiseRow = 7;

        /// <summary>How long a player takes to move to another place between the speakers.</summary>
        private const Double MoveSeconds = 0.4;

        public static readonly VoiceInfo[] Voices =
        {
            new VoiceInfo("Lead", Gel.White, 1.0f),
            new VoiceInfo("Keys", Gel.Blue, 0.9f),
            new VoiceInfo("", Gel.Amber, 0.55f),
            new VoiceInfo("Guitar", Gel.Amber, 0.75f),
            new VoiceInfo("", Gel.Amber, 1.0f),
            new VoiceInfo("Bass", Gel.Red, 0.9f),
            new VoiceInfo("Drums", Gel.Pink, 0.8f),
            new VoiceInfo("", Gel.Pink, 0.22f)
        };

        public static readonly String[] Stems = { "guitars", "bass", "lead", "keys and pads", "melody", "drums" };

        private static readonly CurveTone OpenString = new CurveTone { Fall = 1.0, BrightHz = 14000.0, DullHz = 3500.0, Dimming = 2.5 };
        private static readonly CurveTone MutedString = new CurveTone { Fall = 12.0, BrightHz = 5000.0, DullHz = 700.0, Dimming = 14.0 };
        private static readonly CurveTone BassString = new CurveTone { Fall = 1.1, BrightHz = 6000.0, DullHz = 1100.0, Dimming = 5.0 };
        private static readonly CurveTone LeadString = new CurveTone { Fall = 0.5, BrightHz = 14000.0, DullHz = 6000.0, Dimming = 1.5, Vibrato = 0.011 };
        private static readonly CurveTone Bell = new CurveTone { AttackSeconds = 0.0015, Fall = 3.6, ReleaseSeconds = 0.06, BrightHz = 16000.0, DullHz = 900.0, Dimming = 6.0 };
        private static readonly CurveTone Choir = new CurveTone { AttackSeconds = 0.22, Fall = 0.0, ReleaseSeconds = 0.35, BrightHz = 1500.0, DullHz = 4200.0, Dimming = 0.7 };
        private static readonly CurveTone Voice = new CurveTone { AttackSeconds = 0.012, Fall = 0.3, ReleaseSeconds = 0.03, BrightHz = 16000.0, DullHz = 9000.0, Dimming = 3.0, Vibrato = 0.006 };

        private readonly JuliaWave _wave;
        private readonly Fft _fft;
        private readonly CurvePair[] _guitar;
        private readonly CurvePair _bass;
        private readonly CurvePair _lead;
        private readonly CurvePair _melody;
        private readonly CurveVoice[] _keys;
        private readonly Double[] _keyPans;
        private readonly CurvePair[] _pad;
        private DrumKit _drums;
        private readonly GuitarAmp _ampLeft;
        private readonly GuitarAmp _ampRight;
        private readonly GuitarAmp _leadLeft;
        private readonly GuitarAmp _leadRight;
        private readonly SoftClipper _bassDrive;
        private readonly Biquad _bassTone;
        private readonly Master _master;
        private readonly Single[] _busA;
        private readonly Single[] _busB;
        private readonly Double[] _stemEnergy;
        private readonly Double[] _pans;
        private readonly Double[] _levels;
        private readonly Single[] _ownBus;
        private SetSound? _sound;
        private Instruments? _own;
        private GuitarAmp? _ownAmpLeft;
        private GuitarAmp? _ownAmpRight;
        private GuitarAmp? _ownLeadLeft;
        private GuitarAmp? _ownLeadRight;
        private Biquad? _ownBassTone;
        private Int64 _energySamples;
        private Int32 _nextKey;

        public CurveBand()
        {
            _wave = new JuliaWave();
            _fft = new Fft(JuliaWave.TableBits);
            _guitar = new CurvePair[] { new CurvePair(), new CurvePair(), new CurvePair() };
            _bass = new CurvePair();
            _lead = new CurvePair();
            _melody = new CurvePair();
            _keys = new CurveVoice[8];
            _keyPans = new Double[_keys.Length];
            for (Int32 i = 0; i < _keys.Length; i++)
            {
                _keys[i] = new CurveVoice();
            }

            _pad = new CurvePair[] { new CurvePair(), new CurvePair(), new CurvePair() };
            _drums = new DrumKit(new DrumTone());
            _ampLeft = new GuitarAmp(9.0, 780.0, 5.0, 5600.0);
            _ampRight = new GuitarAmp(8.0, 920.0, 5.0, 5900.0);
            _leadLeft = new GuitarAmp(20.0, 1100.0, 6.0, 4600.0);
            _leadRight = new GuitarAmp(20.0, 1100.0, 6.0, 4600.0);
            _bassDrive = new SoftClipper();
            _bassTone = Biquad.LowPass(2600.0, 0.7);
            _master = new Master();
            _busA = new Single[Bits.BlockSize];
            _busB = new Single[Bits.BlockSize];
            _ownBus = new Single[Bits.BlockSize];
            _stemEnergy = new Double[Stems.Length];
            _pans = new Double[SetSound.Players];
            _levels = new Double[SetSound.Players];
            Array.Fill(_levels, 1.0);
        }

        public Double StemLevel(Int32 stem)
        {
            return Math.Sqrt(_stemEnergy[stem] / Math.Max(1, _energySamples * 2));
        }

        /// <summary>From here on all notes run around curves of this formula.</summary>
        public void Take(FormulaSet set)
        {
            _wave.Take(set);
        }

        /// <summary>From here on the band plays the instruments of a song, and the echo repeats after this many samples.</summary>
        public void Take(Instruments own, Int32 echoSamples)
        {
            _own = own;
            _ownAmpLeft = new GuitarAmp(own.GuitarAmp.Gain, own.GuitarAmp.MidHz * 0.92, own.GuitarAmp.MidDecibels, own.GuitarAmp.TopHz);
            _ownAmpRight = new GuitarAmp(own.GuitarAmp.Gain * 0.9, own.GuitarAmp.MidHz * 1.08, own.GuitarAmp.MidDecibels, own.GuitarAmp.TopHz * 1.05);
            _ownLeadLeft = new GuitarAmp(own.LeadAmp.Gain, own.LeadAmp.MidHz, own.LeadAmp.MidDecibels, own.LeadAmp.TopHz);
            _ownLeadRight = new GuitarAmp(own.LeadAmp.Gain, own.LeadAmp.MidHz, own.LeadAmp.MidDecibels, own.LeadAmp.TopHz);
            _ownBassTone = Biquad.LowPass(own.BassTopHz, 0.7);
            _drums = new DrumKit(own.Drums);
            _master.SetReverb(own.ReverbSeconds);
            _master.SetEcho(echoSamples, own.EchoFeedback);
        }

        /// <summary>
        /// How much louder or softer every player has to be to sound as loud as with the usual instruments. Everybody
        /// plays a few notes on both, and what comes out is weighed the way the ear does. One player on one of them is a step.
        /// </summary>
        public static IEnumerable<Double[]> Level(Instruments own, OrbitPoint home)
        {
            CurveBand usualBand = new CurveBand();
            CurveBand ownBand = new CurveBand();
            usualBand.Take(home.Set);
            ownBand.Take(home.Set);
            usualBand.MoveTo(home.C);
            ownBand.MoveTo(home.C);
            ownBand.Take(own, Score.StepSamples * 3);
            Double[] levels = new Double[SetSound.Players];
            for (Int32 player = 0; player < levels.Length; player++)
            {
                Double usual = usualBand.Weigh(player);
                yield return levels;
                Double ratio = usual / Math.Max(1e-12, ownBand.Weigh(player));
                levels[player] = Math.Clamp(Math.Sqrt(ratio), 0.2, 5.0);
                yield return levels;
            }
        }

        /// <summary>The energy of a few notes of one player, with the pitches the ear is good at counting more.</summary>
        private Double Weigh(Int32 player)
        {
            // The keys are played fastest, so there what is left of one note sounds through the next ones. The pads need
            // time to come up.
            Int32 turns = player == SetSound.Keys ? 6 : player == SetSound.Pad ? 1 : 3;
            Int32 length = player == SetSound.Pad ? Bits.SampleRate * 3 / 2 : Bits.SampleRate / 4 * 3 / turns;

            // What counts for a bass is the bottom, for a guitar the body too, and for all others what the ear is good at.
            Double lowest = player == SetSound.Bass ? 30.0 : player == SetSound.Guitars ? 60.0 : 90.0;
            Double sharp = player == SetSound.Bass ? 0.0 : player == SetSound.Guitars ? 2.5 : 5.0;
            Biquad[] low = new Biquad[] { Biquad.HighPass(lowest, 0.5), Biquad.HighPass(lowest, 0.5) };
            Biquad[] high = new Biquad[] { Biquad.Peak(2800.0, 0.5, sharp), Biquad.Peak(2800.0, 0.5, sharp) };
            Double energy = 0.0;
            Int64 sample = 0;
            for (Int32 turn = 0; turn < turns; turn++)
            {
                Trigger(Test(player, turn, length));
                for (Int32 until = length; until > 0; until -= Bits.BlockSize)
                {
                    Clear();
                    Play(player, Bits.AllBits, sample);
                    sample += Bits.BlockSize;
                    for (Int32 i = 0; i < Bits.BlockSize; i++)
                    {
                        Double a = high[0].Process(low[0].Process(_busA[i]));
                        Double b = high[1].Process(low[1].Process(_busB[i]));
                        energy += a * a + b * b;
                    }
                }
            }

            return energy;
        }

        private static ScoreEvent Test(Int32 player, Int32 turn, Int32 length)
        {
            Part part = player switch
            {
                SetSound.Guitars => Part.Rhythm,
                SetSound.Bass => Part.Bass,
                SetSound.Lead => Part.Lead,
                SetSound.Keys => Part.Key,
                SetSound.Pad => Part.Pad,
                SetSound.Melody => Part.Melody,
                _ => Part.Drum
            };
            Double hz = player switch
            {
                SetSound.Guitars => 96.0,
                SetSound.Bass => 64.0,
                SetSound.Lead => 512.0,
                SetSound.Keys => 256.0,
                SetSound.Pad => 192.0,
                _ => 384.0
            };
            UInt16 word = Bits.FromHz(hz * (1.0 + turn * 0.5));
            return new ScoreEvent
            {
                Part = part,
                Length = length,
                Velocity = 0.85f,
                Word = word,
                Third = Bits.FromHz(hz * (1.0 + turn * 0.5) * 1.2),
                Fifth = Bits.Fifth(word),
                Muted = player == SetSound.Guitars && turn == 1,
                Drum = turn == 0 ? Drum.Kick : turn == 1 ? Drum.Snare : Drum.ClosedHat
            };
        }

        /// <summary>
        /// What the place does to the sound from here on. Everything that would click goes there in a moment, not at once.
        /// </summary>
        public void Follow(SetSound sound)
        {
            _sound = sound;
            _wave.Fall = sound.Fall;
            _drums.Follow(sound);
        }

        private void Move(SetSound sound)
        {
            const Double Near = Bits.BlockSize / (MoveSeconds * Bits.SampleRate);
            for (Int32 i = 0; i < SetSound.Players; i++)
            {
                _pans[i] += (sound.Pans[i] - _pans[i]) * Near;
                Double level = sound.Levels[i];
                if (_own != null && _wave.Own > 0.0)
                {
                    level *= Math.Pow(_own.Levels[i], _wave.Own);
                }

                _levels[i] += (level - _levels[i]) * Near;
            }

            _wave.Bright += (sound.Bright - _wave.Bright) * Near * 4.0;
            _master.Room += (Single)((sound.Room - _master.Room) * Near);
        }

        /// <summary>The place whose curve all notes run around from here on.</summary>
        public void MoveTo(Complex place)
        {
            _wave.MoveTo(place);
        }

        public void Silence()
        {
            for (Int32 i = 0; i < 3; i++)
            {
                _guitar[i].Silence();
                _pad[i].Silence();
            }

            _bass.Silence();
            _lead.Silence();
            _melody.Silence();
            _drums.Silence();
            foreach (CurveVoice key in _keys)
            {
                key.Silence();
            }

            _ampLeft.Reset();
            _ampRight.Reset();
            _leadLeft.Reset();
            _leadRight.Reset();
            _bassDrive.Reset();
            _bassTone.Reset();
            _ownAmpLeft?.Reset();
            _ownAmpRight?.Reset();
            _ownLeadLeft?.Reset();
            _ownLeadRight?.Reset();
            _ownBassTone?.Reset();
            _master.Reset();
            Array.Clear(_stemEnergy);
            _energySamples = 0;
        }

        public void Render(Single[] left, Single[] right, UInt16 mask, Int64 sample)
        {
            _master.Begin(left, right);
            if (_sound != null)
            {
                Move(_sound);
            }

            Play(SetSound.Guitars, mask, sample);
            Mix(left, right, SetSound.Guitars, 0, 0.31f, 0.12f, 0.0f, 0.05f);
            Play(SetSound.Bass, mask, sample);
            Mix(left, right, SetSound.Bass, 1, 0.34f, 0.0f, 0.0f, 0.0f);
            Play(SetSound.Lead, mask, sample);
            Mix(left, right, SetSound.Lead, 2, 0.32f, 0.25f, 0.21f, 0.08f);
            Play(SetSound.Keys, mask, sample);
            Mix(left, right, SetSound.Keys, 3, 0.76f, 0.0f, 0.30f, 0.22f);
            Play(SetSound.Pad, mask, sample);
            Mix(left, right, SetSound.Pad, 3, 0.40f, 0.0f, 0.0f, 0.075f);
            Play(SetSound.Melody, mask, sample);
            Mix(left, right, SetSound.Melody, 4, 0.64f, 0.0f, 0.17f, 0.09f);
            Play(SetSound.Drums, mask, sample);
            Mix(left, right, SetSound.Drums, 5, 0.62f, 0.0f, 0.0f, 0.0f);
            _master.Finish(left, right);
            _energySamples += Bits.BlockSize;
        }

        /// <summary>Puts the next bit of one player on the two buses.</summary>
        private void Play(Int32 player, UInt16 mask, Int64 sample)
        {
            Clear();
            switch (player)
            {
                case SetSound.Guitars:
                    foreach (CurvePair guitar in _guitar)
                    {
                        guitar.Render(_busA, _busB, mask, _wave, _fft, sample);
                    }

                    Amplify(_ampLeft, _ownAmpLeft, _busA);
                    Amplify(_ampRight, _ownAmpRight, _busB);
                    break;
                case SetSound.Bass:
                    _bass.Render(_busA, _busB, mask, _wave, _fft, sample);
                    Drive();
                    break;
                case SetSound.Lead:
                    _lead.Render(_busA, _busB, mask, _wave, _fft, sample);
                    Amplify(_leadLeft, _ownLeadLeft, _busA);
                    Amplify(_leadRight, _ownLeadRight, _busB);
                    break;
                case SetSound.Keys:
                    for (Int32 k = 0; k < _keys.Length; k++)
                    {
                        if (_keys[k].Level > 0.0f)
                        {
                            RenderKey(k, mask, sample);
                        }
                    }

                    break;
                case SetSound.Pad:
                    foreach (CurvePair pad in _pad)
                    {
                        pad.Render(_busA, _busB, mask, _wave, _fft, sample);
                    }

                    break;
                case SetSound.Melody:
                    _melody.Render(_busA, _busB, mask, _wave, _fft, sample);
                    break;
                case SetSound.Drums:
                    _drums.Render(_busA, _busB, _master.ReverbSend, mask);
                    break;
            }
        }

        /// <summary>From the usual amplifier to the one of this song, as far as c is away from 0.</summary>
        private void Amplify(GuitarAmp usual, GuitarAmp? own, Single[] bus)
        {
            Single part = own == null ? 0.0f : (Single)_wave.Own;
            if (own == null || part <= 0.0f)
            {
                usual.Process(bus);
                return;
            }

            if (part < 1.0f)
            {
                bus.CopyTo(_ownBus, 0);
                usual.Process(bus);
                own.Process(_ownBus);
                for (Int32 i = 0; i < bus.Length; i++)
                {
                    bus[i] += (_ownBus[i] - bus[i]) * part;
                }

                return;
            }

            own.Process(bus);
        }

        private void Drive()
        {
            Double part = _own == null ? 0.0 : _wave.Own;
            Double drive = _own == null ? 2.0 : 2.0 * Math.Pow(_own.BassDrive / 2.0, part);
            for (Int32 i = 0; i < _busA.Length; i++)
            {
                Single both = (_busA[i] + _busB[i]) * 0.70710678f;
                Double driven = _bassDrive.Process(both * drive);
                Single value = (Single)_bassTone.Process(driven);
                if (_ownBassTone != null)
                {
                    value += (Single)((_ownBassTone.Process(driven) - value) * part);
                }

                _busA[i] = value;
                _busB[i] = value;
            }
        }

        private void Clear()
        {
            Array.Clear(_busA);
            Array.Clear(_busB);
        }

        private void RenderKey(Int32 key, UInt16 mask, Int64 sample)
        {
            Span<Single> beforeLeft = stackalloc Single[Bits.BlockSize];
            Span<Single> beforeRight = stackalloc Single[Bits.BlockSize];
            _busA.CopyTo(beforeLeft);
            _busB.CopyTo(beforeRight);
            Clear();
            _keys[key].Render(_busA, _busB, mask, _wave, _fft, sample);
            Single gainLeft = (Single)Math.Sqrt(0.5 * (1.0 - _keyPans[key]));
            Single gainRight = (Single)Math.Sqrt(0.5 * (1.0 + _keyPans[key]));
            for (Int32 i = 0; i < _busA.Length; i++)
            {
                _busA[i] = beforeLeft[i] + _busA[i] * gainLeft;
                _busB[i] = beforeRight[i] + _busB[i] * gainRight;
            }
        }

        private void Mix(Single[] left, Single[] right, Int32 player, Int32 stem, Single gain, Single cross, Single echo, Single reverb)
        {
            gain *= (Single)_levels[player];
            Single towardsLeft = (Single)Math.Sqrt(1.0 - _pans[player]);
            Single towardsRight = (Single)Math.Sqrt(1.0 + _pans[player]);
            for (Int32 i = 0; i < left.Length; i++)
            {
                Single a = _busA[i] * gain;
                Single b = _busB[i] * gain;
                left[i] += (a + b * cross) * towardsLeft;
                right[i] += (b + a * cross) * towardsRight;
                _master.EchoSend[i] += (a + b) * echo;
                _master.ReverbSend[i] += (a + b) * reverb;
                _stemEnergy[stem] += a * a + b * b;
            }
        }

        public void Capture(StageRow row, UInt16 mask)
        {
            row.Place = _wave.C;
            Set(row, LeadRow, _lead.Current.Level >= _melody.Current.Level * 0.8f ? _lead.Current : _melody.Current, 1.0f);
            CurveVoice loudest = _pad[0].Current;
            Single most = loudest.Level * 0.5f;
            Single gain = 0.5f;
            foreach (CurveVoice key in _keys)
            {
                if (key.Level * 1.7f > most)
                {
                    most = key.Level * 1.7f;
                    gain = 1.7f;
                    loudest = key;
                }
            }

            Set(row, KeysRow, loudest, gain);
            Set(row, GuitarRootRow, _guitar[0].Current, 1.7f);
            Set(row, GuitarFifthRow, _guitar[1].Current, 1.7f);
            Set(row, GuitarOctaveRow, _guitar[2].Current, 1.7f);
            Set(row, BassRow, _bass.Current, 1.0f);
            row.Set(DrumRow, _drums.ToneWord, _drums.ToneLevel);
            row.Set(NoiseRow, (UInt16)(_drums.NoiseWord & mask), _drums.NoiseLevel);
            row.Pulse = _drums.KickLevel;
        }

        private static void Set(StageRow row, Int32 at, CurveVoice voice, Single gain)
        {
            row.Set(at, voice.Word, voice.Level * gain, voice.Potential);
            row.Tones[at] = voice.Tone;
            row.Behind[at] = voice.Behind;
        }

        private CurveTone Tone(ScoreEvent note, CurveTone usual, CurveTone? own)
        {
            return own == null ? usual : CurveTone.Between(usual, own, _wave.Own).Coloured(note.Bright * _wave.Own, note.Vowel * _wave.Own);
        }

        public void Trigger(ScoreEvent note)
        {
            switch (note.Part)
            {
                case Part.Rhythm:
                    CurveTone tone = note.Muted ? Tone(note, MutedString, _own?.MutedString) : Tone(note, OpenString, _own?.OpenString);
                    Int32 length = note.Length - (note.Muted ? 1024 : 768);
                    _guitar[0].Next().Strike(note.Word, length, note.Velocity * 0.55, tone, false, false, 0);
                    _guitar[1].Next().Strike(Bits.Fifth(note.Word), length, note.Velocity * 0.45, tone, false, false, 0);
                    _guitar[2].Next().Strike(Bits.OctaveUp(note.Word), length, note.Velocity * 0.34, tone, false, false, 0);
                    break;
                case Part.Bass:
                    _bass.Next().Strike(note.Word, note.Length - 512, note.Velocity, Tone(note, BassString, _own?.BassString), false, false, 0);
                    break;
                case Part.Lead:
                    _lead.Next().Strike(note.Word, note.Length, note.Velocity, Tone(note, LeadString, _own?.LeadString), note.Bend, note.Vibrato, 0);
                    break;
                case Part.Key:
                    _keys[_nextKey].Strike(note.Word, note.Length, note.Velocity, Tone(note, Bell, _own?.Bell), false, false, 0);
                    _keyPans[_nextKey] = note.Pan;
                    _nextKey = (_nextKey + 1) % _keys.Length;
                    break;
                case Part.Melody:
                    _melody.Next().Strike(note.Word, note.Length - 1024, note.Velocity, Tone(note, Voice, _own?.Voice), false, true, 0);
                    break;
                case Part.Pad:
                    CurveTone choir = Tone(note, Choir, _own?.Choir);
                    _pad[0].Next().Strike(note.Word, note.Length, note.Velocity * 0.4, choir, false, false, 0);
                    _pad[1].Next().Strike(note.Third, note.Length, note.Velocity * 0.4, choir, false, false, 0);
                    _pad[2].Next().Strike(note.Fifth, note.Length, note.Velocity * 0.4, choir, false, false, 0);
                    break;
                case Part.Drum:
                    _drums.Hit(note.Drum, note.Velocity);
                    break;
            }
        }
    }
}
