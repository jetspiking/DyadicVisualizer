using System;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// The one equation behind the sound and the picture: z(2t) = z(t)^2 + c.
    /// Its solution is the closed curve around the filled Julia set of c, and t is the part of a turn along it.
    /// A point that runs around f times per second is a tone of f Hz: up and down is the left speaker, sideways
    /// the right one. Shifting f one bit to the left makes it run twice as fast, which is squaring and adding c.
    /// Matching powers on both sides gives every harmonic, and they only stay finite for c in the Mandelbrot set.
    /// </summary>
    public sealed class JuliaWave
    {
        public const Int32 Terms = 1 << 9;
        public const Int32 TableBits = 11;
        public const Int32 TableSize = 1 << TableBits;

        /// <summary>Harmonics above this are left out, so none folds back into the audible range.</summary>
        public const Double HighestHz = 18000.0;

        private readonly Double[] _real;
        private readonly Double[] _imaginary;
        private readonly Single[] _sideways;
        private readonly Single[] _up;
        private FormulaCurve? _curve;
        private Int32 _terms = Terms;
        private Int32 _stride = 2;
        private Int32 _degree = 2;
        private Double _size;

        public JuliaWave()
        {
            _real = new Double[Terms];
            _imaginary = new Double[Terms];
            _sideways = new Single[TableSize];
            _up = new Single[TableSize];
            _real[0] = 1.0;
            _size = 1.0;
            Turn = Math.PI / 4.0;
        }

        public Complex C { get; private set; }

        /// <summary>The set of the formula whose curve this is.</summary>
        public FormulaSet Set { get; private set; } = FormulaSet.Plain;

        /// <summary>How many times as fast the point runs after one step of the equation.</summary>
        public Int32 Degree
        {
            get { return _degree; }
        }

        /// <summary>Where the middle of the curve is. For most formulas that is 0.</summary>
        public Complex Middle
        {
            get { return _stride == 1 ? new Complex(_real[1], _imaginary[1]) : Complex.Zero; }
        }

        /// <summary>Whether c is outside the set, so that the orbit of the critical point runs away.</summary>
        public Boolean RunsAway
        {
            get { return Set.IsPlain ? Floor > 0.0 : Set.Potential(C) > 0.0; }
        }

        /// <summary>From here on this is the curve of another formula.</summary>
        public void Take(FormulaSet set)
        {
            if (set == Set)
            {
                return;
            }

            Set = set;
            Formula? formula = set.Formula;
            _degree = set.Degree;
            _stride = formula?.Stride ?? 2;
            _terms = Math.Min(Terms, MostHarmonics / _stride + 2);
            _curve = formula == null ? null : new FormulaCurve(formula, _terms);
            Array.Clear(_real);
            Array.Clear(_imaginary);
            _real[0] = 1.0;
            _size = 1.0;
            C = new Complex(Double.NaN, 0.0);
        }

        private const Int32 MostHarmonics = 640;

        /// <summary>
        /// The plane is turned by this angle so that the long side of the curve lies halfway between the two
        /// speakers. That keeps left and right equally loud everywhere in the set.
        /// </summary>
        public Double Turn { get; private set; }

        /// <summary>
        /// Outside the Mandelbrot set the Julia set is dust. The curve around all of it is only in one piece from this
        /// potential on, so nothing may run closer. Inside the set this is 0.
        /// </summary>
        public Double Floor { get; private set; }

        /// <summary>How much faster than usual notes fade here, and how much brighter than usual they are.</summary>
        public Double Fall { get; set; } = 1.0;

        public Double Bright { get; set; } = 1.0;

        /// <summary>
        /// How much of its own tone an instrument has here, from 0 to 1. With c = 0 the curve is a circle and everybody
        /// plays the same pure sine. The instruments grow out of that when c moves away.
        /// </summary>
        public Double Own { get; private set; }

        /// <summary>The potential of the point 0, a little enlarged. The curve breaks apart exactly there.</summary>
        private static Double FloorOf(Complex c)
        {
            const Int32 Most = 1 << 11;
            const Double Far = 1e12;
            Double x = 0.0;
            Double y = 0.0;
            for (Int32 i = 1; i <= Most; i++)
            {
                Double next = x * x - y * y + c.Real;
                y = 2.0 * x * y + c.Imaginary;
                x = next;
                Double size = x * x + y * y;
                if (size > Far)
                {
                    return Math.ScaleB(0.5 * Math.Log(size), -i) * 1.1;
                }
            }

            return 0.0;
        }

        /// <summary>
        /// z(t) is a sum of a[n] e^(2 pi i (1 - 2n) t) with a[0] = 1. Comparing the powers in z(2t) = z(t)^2 + c
        /// gives 2 a[n] = a[n/2] (for even n) - c (for n = 1) - the products a[i] a[n - i] in between.
        /// </summary>
        public void MoveTo(Complex c)
        {
            if (c == C)
            {
                return;
            }

            C = c;
            if (_curve != null)
            {
                FollowFormula(_curve, c);
                return;
            }

            for (Int32 n = 1; n < Terms; n++)
            {
                Double real = 0.0;
                Double imaginary = 0.0;
                for (Int32 i = 1; i < n - i; i++)
                {
                    real += _real[i] * _real[n - i] - _imaginary[i] * _imaginary[n - i];
                    imaginary += _real[i] * _imaginary[n - i] + _imaginary[i] * _real[n - i];
                }

                real = -2.0 * real;
                imaginary = -2.0 * imaginary;
                if (n == 1)
                {
                    real -= c.Real;
                    imaginary -= c.Imaginary;
                }
                else if (n % 2 == 0)
                {
                    Double a = _real[n / 2];
                    Double b = _imaginary[n / 2];
                    real += a - (a * a - b * b);
                    imaginary += b - 2.0 * a * b;
                }

                _real[n] = real * 0.5;
                _imaginary[n] = imaginary * 0.5;
            }

            _size = Math.Sqrt(1.0 + c.Magnitude * c.Magnitude * 0.25);
            Turn = TurnOf(c);
            Floor = FloorOf(c);
            Double away = Math.Min(1.0, c.Magnitude / 0.3);
            Own = away * away * (3.0 - 2.0 * away);
        }

        private void FollowFormula(FormulaCurve curve, Complex c)
        {
            curve.MoveTo(c, _terms);
            curve.Series.Real.CopyTo(_real, 0);
            curve.Series.Imaginary.CopyTo(_imaginary, 0);
            Int32 next = _stride == 1 ? 2 : 1;
            _size = Math.Sqrt(curve[0].Magnitude * curve[0].Magnitude + curve[next].Magnitude * curve[next].Magnitude);
            Turn = curve.Turn;
            Floor = Math.Max(Set.Potential(c), curve.Breaks) * 1.1;
            Double away = Math.Min(1.0, (c - Set.Heart.C).Magnitude / (0.6 * Set.Room));
            Own = away * away * (3.0 - 2.0 * away);
        }

        public static Double TurnOf(Complex c)
        {
            return Math.PI / 4.0 - Math.Atan2(-c.Imaginary, -c.Real) * 0.5;
        }

        /// <summary>
        /// One turn of the curve as a table: up is the left speaker, sideways the right one. The potential says how
        /// far outside the Julia set the curve runs. At 0 it is the edge itself, further out the high harmonics
        /// fade first and it becomes a circle, which is a pure sine.
        /// </summary>
        public void Fill(Fft fft, Single[] sideways, Single[] up, Double potential, Double hz)
        {
            Array.Clear(sideways);
            Array.Clear(up);
            (Double sin, Double cos) = Math.SinCos(Turn);
            sideways[1] = (Single)((_real[0] * cos - _imaginary[0] * sin) / _size);
            up[1] = (Single)((_real[0] * sin + _imaginary[0] * cos) / _size);
            Int32 most = Math.Clamp((Int32)(HighestHz / Math.Max(hz, 1.0) / _stride) + 1, 1, _terms);
            Double fade = Math.Exp(-_stride * Math.Max(potential, Floor));
            Double gain = 1.0 / _size;
            for (Int32 n = 1; n < most; n++)
            {
                gain *= fade;
                Int32 place = TableSize - (_stride * n - 1);
                if (place == TableSize)
                {
                    continue;
                }

                sideways[place] = (Single)((_real[n] * cos - _imaginary[n] * sin) * gain);
                up[place] = (Single)((_real[n] * sin + _imaginary[n] * cos) * gain);
            }

            fft.Inverse(sideways, up);
        }

        /// <summary>
        /// The same for an instrument with a tone of its own. z(t) has only odd harmonics, 1, 3, 5 and so on. The next
        /// step of the equation, z(t)^2 + c = z(2t), has twice those, the step after that four times. Together they give
        /// every harmonic there is, each one exactly once.
        /// </summary>
        public void Fill(Fft fft, Single[] sideways, Single[] up, Double potential, Double hz, CurveTone tone, Single[] shape)
        {
            if (tone.Steps.Length == 0 || Own <= 0.0)
            {
                Fill(fft, sideways, up, potential, hz);
                return;
            }

            Array.Clear(sideways);
            Array.Clear(up);
            (Double sin, Double cos) = Math.SinCos(Turn);
            potential = Math.Max(potential, Floor);
            Int32 highest = CurveTone.HighestHarmonic(hz);
            Int32 jump = 1;
            for (Int32 k = 0; k <= tone.Steps.Length; k++, jump *= _degree)
            {
                Double weight = k == 0 ? 1.0 : tone.Steps[k - 1] * Own;
                if (weight < 0.001 || jump > highest)
                {
                    continue;
                }

                Double gain = weight * Math.Exp(-potential * (jump - 1)) / _size;
                Double fade = Math.Exp(-_stride * potential * jump);
                Double first = gain * (1.0 + (shape[jump] - 1.0) * Own);
                sideways[jump] += (Single)((_real[0] * cos - _imaginary[0] * sin) * first);
                up[jump] += (Single)((_real[0] * sin + _imaginary[0] * cos) * first);
                for (Int32 n = 1; n < _terms; n++)
                {
                    Int32 harmonic = jump * (_stride * n - 1);
                    if (harmonic > highest)
                    {
                        break;
                    }

                    gain *= fade;
                    if (harmonic == 0)
                    {
                        continue;
                    }

                    Double loud = gain * (1.0 + (shape[harmonic] - 1.0) * Own);
                    sideways[TableSize - harmonic] += (Single)((_real[n] * cos - _imaginary[n] * sin) * loud);
                    up[TableSize - harmonic] += (Single)((_real[n] * sin + _imaginary[n] * cos) * loud);
                }
            }

            fft.Inverse(sideways, up);
            Double twist = tone.Twist * Own * Math.Exp(-4.0 * potential);
            if (twist > 0.0)
            {
                Hurry(sideways, up, twist, tone.TwistBy);
            }
        }

        /// <summary>The same path at an uneven pace.</summary>
        private void Hurry(Single[] sideways, Single[] up, Double twist, Int32 times)
        {
            sideways.CopyTo(_sideways, 0);
            up.CopyTo(_up, 0);
            for (Int32 i = 0; i < TableSize; i++)
            {
                Double at = i + twist * TableSize / Math.Tau * Math.Sin(Math.Tau * times * i / TableSize);
                Read(at, out sideways[i], out up[i]);
            }
        }

        /// <summary>Adds the second point, which is this part of a turn behind the first.</summary>
        public void Join(Single[] sideways, Single[] up, Double second, Double behind)
        {
            sideways.CopyTo(_sideways, 0);
            up.CopyTo(_up, 0);
            Single share = (Single)(1.0 / Math.Sqrt(1.0 + second * second));
            for (Int32 i = 0; i < TableSize; i++)
            {
                Read(i - behind * TableSize, out Single x, out Single y);
                sideways[i] = (sideways[i] + x * (Single)second) * share;
                up[i] = (up[i] + y * (Single)second) * share;
            }
        }

        private void Read(Double at, out Single sideways, out Single up)
        {
            Double whole = Math.Floor(at);
            Single part = (Single)(at - whole);
            Int32 here = (Int32)whole & (TableSize - 1);
            Int32 next = (here + 1) & (TableSize - 1);
            sideways = _sideways[here] + (_sideways[next] - _sideways[here]) * part;
            up = _up[here] + (_up[next] - _up[here]) * part;
        }

        /// <summary>
        /// How much louder a note has to be to sound as loud with its own tone as the bare curve would. Otherwise the notes
        /// that happen to lie on a vowel would jump out.
        /// </summary>
        public Single Settle(Double potential, Double hz, CurveTone tone, Single[] shape)
        {
            potential = Math.Max(potential, Floor);
            Int32 highest = CurveTone.HighestHarmonic(hz);
            Double bare = 0.0;
            Double own = 0.0;
            Int32 jump = 1;
            for (Int32 k = 0; k <= tone.Steps.Length; k++, jump *= _degree)
            {
                if (jump > highest)
                {
                    break;
                }

                Double gain = (k == 0 ? 1.0 : tone.Steps[k - 1]) * Math.Exp(-potential * (jump - 1));
                Double fade = Math.Exp(-_stride * potential * jump);
                Double first = gain * gain * Heard(hz * jump) * (_real[0] * _real[0] + _imaginary[0] * _imaginary[0]);
                bare += k == 0 ? first : 0.0;
                own += first * shape[jump] * shape[jump];
                for (Int32 n = 1; n < _terms && jump * (_stride * n - 1) <= highest && gain > 1e-4; n++)
                {
                    Int32 harmonic = jump * (_stride * n - 1);
                    gain *= fade;
                    if (harmonic == 0)
                    {
                        continue;
                    }

                    Double energy = (_real[n] * _real[n] + _imaginary[n] * _imaginary[n]) * gain * gain * Heard(hz * harmonic);
                    bare += k == 0 ? energy : 0.0;
                    own += energy * shape[harmonic] * shape[harmonic];
                }
            }

            return (Single)Math.Sqrt(bare / Math.Max(1e-12, own));
        }

        /// <summary>How much energy at this pitch counts for the ear: little far down, most around 3000 Hz.</summary>
        private static Double Heard(Double hz)
        {
            Double octaves = Math.Log2(hz / 2800.0);
            return hz * hz / (hz * hz + 22500.0) * (1.0 + 2.2 / (1.0 + 1.5 * octaves * octaves));
        }

        /// <summary>How much larger the curve really is than the table, which is levelled for the ear.</summary>
        public Double Scale(Double potential)
        {
            return _size * Math.Exp(potential);
        }

        /// <summary>The point of the curve at this part of a turn, from its middle and already turned towards the speakers.</summary>
        public Complex At(Double turns, Double potential)
        {
            potential = Math.Max(potential, Floor);
            Complex out1 = Complex.FromPolarCoordinates(Math.Exp(potential), Math.Tau * (turns - Math.Floor(turns)));
            Complex back = _stride == 2 ? 1.0 / (out1 * out1) : 1.0 / Complex.Pow(out1, _stride);
            Complex power = out1;
            Complex sum = Complex.Zero;
            Double shrink = Math.Exp(-_stride * potential);
            Double size = 1.0;
            for (Int32 n = 0; n < _terms && size > 1e-5; n++)
            {
                sum += _stride * n == 1 ? Complex.Zero : new Complex(_real[n], _imaginary[n]) * power;
                power *= back;
                size *= shrink;
            }

            return sum * Complex.FromPolarCoordinates(1.0, Turn);
        }
    }

    /// <summary>How an instrument uses the curve: how loud over time, and how close to the edge.</summary>
    public sealed class CurveTone
    {
        public Double AttackSeconds = 0.002;

        /// <summary>Loudness lost per second, as a power of e.</summary>
        public Double Fall = 1.0;
        public Double ReleaseSeconds = 0.012;

        /// <summary>
        /// A harmonic at this many Hz is a factor e softer. The potential is the pitch divided by it, so an octave up
        /// doubles the potential and the octave law stays exact while a note fades.
        /// </summary>
        public Double BrightHz = 8000.0;
        public Double DullHz = 2000.0;

        /// <summary>How fast the note moves from bright to dull, per second.</summary>
        public Double Dimming = 3.0;
        public Double Vibrato;

        /// <summary>How strongly the next steps z(2t), z(4t) and z(8t) sound along with z(t). None is the curve by itself.</summary>
        public Double[] Steps = Array.Empty<Double>();

        /// <summary>Harmonic n is n to this power louder: below 0 is rounder, above 0 is sharper.</summary>
        public Double Tilt;

        /// <summary>Harmonics around this pitch stand out, whatever the note is. That is what makes a vowel.</summary>
        public Double VowelHz = 1000.0;
        public Double Vowel;

        /// <summary>How deep and how fast the loudness goes up and down.</summary>
        public Double Tremble;
        public Double TrembleHz;

        /// <summary>
        /// The point does not run evenly but hurries and waits, this many times a turn. It stays the same path, passed at
        /// another pace, so the tone gets sharp or hollow and stays in tune.
        /// </summary>
        public Double Twist;
        public Int32 TwistBy = 1;

        /// <summary>How loud a second point is that runs around with the first, and how many turns a second it falls behind.</summary>
        public Double Second;
        public Double SecondHz;

        /// <summary>A rhythm that lets the note through, one digit for every step.</summary>
        public UInt16 Gate;
        public Double GateHz;
        public Double GateDepth;

        /// <summary>The same tone some octaves brighter, with its vowel some octaves higher.</summary>
        public CurveTone Coloured(Double bright, Double vowel)
        {
            if (bright == 0.0 && vowel == 0.0)
            {
                return this;
            }

            CurveTone tone = (CurveTone)MemberwiseClone();
            Double more = Math.Pow(2.0, bright);
            tone.BrightHz = Math.Min(17000.0, BrightHz * more);
            tone.DullHz = Math.Min(tone.BrightHz, DullHz * more);
            tone.VowelHz = VowelHz * Math.Pow(2.0, vowel);
            return tone;
        }

        public static Int32 HighestHarmonic(Double hz)
        {
            return Math.Clamp((Int32)(JuliaWave.HighestHz / Math.Max(hz, 1.0)), 1, JuliaWave.TableSize / 2 - 1);
        }

        /// <summary>How loud every harmonic of a note at this pitch is made.</summary>
        public void Shape(Single[] shape, Double hz, Single level = 1.0f)
        {
            // A bent note starts lower, and then more harmonics fit in.
            const Double Width = 0.4;
            Int32 highest = HighestHarmonic(hz * 0.85);
            for (Int32 harmonic = 1; harmonic <= highest; harmonic++)
            {
                Double octaves = Math.Log2(harmonic);
                Double away = (octaves + Math.Log2(hz / VowelHz)) / Width;
                Double second = away - 1.5 / Width;
                shape[harmonic] = level * (Single)(Math.Pow(2.0, Tilt * octaves) * (1.0 + Vowel * (Math.Exp(-away * away) + 0.5 * Math.Exp(-second * second))));
            }
        }

        /// <summary>A tone on the way from the usual one to its own.</summary>
        public static CurveTone Between(CurveTone usual, CurveTone own, Double part)
        {
            if (part <= 0.0 || part >= 1.0)
            {
                return part <= 0.0 ? usual : own;
            }

            CurveTone mixed = (CurveTone)own.MemberwiseClone();
            mixed.AttackSeconds = Mix(usual.AttackSeconds, own.AttackSeconds, part);
            mixed.Fall = usual.Fall + (own.Fall - usual.Fall) * part;
            mixed.ReleaseSeconds = Mix(usual.ReleaseSeconds, own.ReleaseSeconds, part);
            mixed.BrightHz = Mix(usual.BrightHz, own.BrightHz, part);
            mixed.DullHz = Mix(usual.DullHz, own.DullHz, part);
            mixed.Dimming = Mix(usual.Dimming, own.Dimming, part);
            mixed.Vibrato = usual.Vibrato + (own.Vibrato - usual.Vibrato) * part;
            mixed.Tremble = own.Tremble * part;
            mixed.Second = own.Second * part;
            mixed.GateDepth = own.GateDepth * part;
            return mixed;
        }

        private static Double Mix(Double from, Double to, Double part)
        {
            return from * Math.Pow(to / from, part);
        }
    }

    /// <summary>
    /// The tone one note was struck with: whose it is, at which pitch, and how much it was levelled. This is all the
    /// picture needs to make the same wave again. Without a tone it is the bare curve.
    /// </summary>
    public readonly record struct NoteTone(CurveTone? Tone, Double Hz, Single Level);

    /// <summary>One point running around the curve.</summary>
    public sealed class CurveVoice
    {
        private const Int32 Refresh = Bits.RowSize;

        private Single[] _sideways;
        private Single[] _up;
        private Single[] _nextSideways;
        private Single[] _nextUp;
        private readonly Single[] _shape;
        private CurveTone _tone;
        private UInt32 _phase;
        private UInt32 _behind;
        private Double _gate;
        private Double _hz;
        private Double _velocity;
        private Double _age;
        private Double _release;
        private Double _fall = 1.0;
        private Double _bright = 1.0;
        private Single _gain;
        private Int64 _samplesLeft;
        private Int32 _delayBlocks;
        private Int32 _tableAge;
        private Boolean _active;
        private Boolean _fresh;
        private Boolean _bend;
        private Boolean _vibrato;

        public CurveVoice()
        {
            _sideways = new Single[JuliaWave.TableSize];
            _up = new Single[JuliaWave.TableSize];
            _nextSideways = new Single[JuliaWave.TableSize];
            _nextUp = new Single[JuliaWave.TableSize];
            _shape = new Single[JuliaWave.TableSize / 2];
            _tone = new CurveTone();
        }

        public UInt16 Word { get; private set; }

        public Single Level { get; private set; }

        public Double Potential { get; private set; }

        public NoteTone Tone { get; private set; }

        /// <summary>How far the second point is behind the first, as a part of a turn.</summary>
        public Double Behind
        {
            get { return _behind / 4294967296.0; }
        }

        public void Strike(UInt16 word, Int32 samples, Double velocity, CurveTone tone, Boolean bend, Boolean vibrato, Int32 delayBlocks)
        {
            _tone = tone;
            _hz = Bits.ToHz(word);
            _velocity = velocity;
            _samplesLeft = samples;
            _bend = bend;
            _vibrato = vibrato;
            _delayBlocks = delayBlocks;
            _age = 0.0;
            _release = 1.0;
            _gain = 0.0f;
            _gate = 1.0;
            _behind = 1u << 30;
            _fresh = true;
            _active = true;
            Word = word;
            Level = delayBlocks > 0 ? 0.0f : (Single)velocity;
            Potential = PotentialAt(0.0);
            Tone = default;
        }

        public void Damp()
        {
            _samplesLeft = 0;
        }

        public void Silence()
        {
            _active = false;
            Level = 0.0f;
        }

        private Double PotentialAt(Double age)
        {
            Double cut = _tone.DullHz + (_tone.BrightHz - _tone.DullHz) * Math.Exp(-_tone.Dimming * age);
            return Math.Clamp(_hz / (cut * _bright), 0.004, 1.2);
        }

        /// <summary>
        /// The phase is the word times the number of samples since the start of the piece, so voices an octave apart
        /// stay exactly z and z^2 + c.
        /// </summary>
        public void Render(Single[] left, Single[] right, UInt16 mask, JuliaWave wave, Fft fft, Int64 sample)
        {
            if (!_active)
            {
                return;
            }

            if (_delayBlocks > 0)
            {
                _delayBlocks--;
                return;
            }

            Double hz = _hz;
            if (_bend)
            {
                Double rise = Math.Clamp(_age / 0.14, 0.0, 1.0);
                hz *= 8.0 / 9.0 + rise * rise * (3.0 - 2.0 * rise) / 9.0;
            }

            if (_vibrato)
            {
                hz *= 1.0 + _tone.Vibrato * Math.Clamp((_age - 0.22) / 0.35, 0.0, 1.0) * Math.Sin(Math.Tau * 5.5 * _age);
            }

            Word = (UInt16)(Bits.FromHz(hz) & mask);
            UInt32 step = Bits.Step(Word);
            _bright = wave.Bright;
            if (_fresh)
            {
                _fresh = false;
                _fall = wave.Fall;
                _phase = step * (UInt32)sample;
                _tableAge = 0;
                if (_tone.Steps.Length > 0)
                {
                    _tone.Shape(_shape, _hz);
                    Tone = new NoteTone(_tone, _hz, wave.Settle(PotentialAt(0.05), _hz, _tone, _shape));
                    _tone.Shape(_shape, _hz, Tone.Level);
                }

                wave.Fill(fft, _sideways, _up, PotentialAt(0.0), hz, _tone, _shape);
                wave.Fill(fft, _nextSideways, _nextUp, PotentialAt((Double)Refresh / Bits.SampleRate), hz, _tone, _shape);
            }
            else if (_tableAge == Refresh)
            {
                (_sideways, _nextSideways) = (_nextSideways, _sideways);
                (_up, _nextUp) = (_nextUp, _up);
                _tableAge = 0;
                wave.Fill(fft, _nextSideways, _nextUp, PotentialAt(_age + (Double)Refresh / Bits.SampleRate), hz, _tone, _shape);
            }

            _age += (Double)Bits.BlockSize / Bits.SampleRate;
            if (_samplesLeft <= 0)
            {
                _release *= Math.Exp(-Bits.BlockSize / (_tone.ReleaseSeconds * Bits.SampleRate));
            }

            Double loud = _velocity * Math.Min(1.0, _age / _tone.AttackSeconds) * Math.Exp(-_tone.Fall * _fall * _age) * _release;
            if (_tone.Tremble > 0.0)
            {
                loud *= 1.0 - _tone.Tremble * (0.5 - 0.5 * Math.Cos(Math.Tau * _tone.TrembleHz * _age));
            }

            if (_tone.GateDepth > 0.0)
            {
                Int32 at = (Int32)(_age * _tone.GateHz) & (Score.BarSteps - 1);
                _gate += (((_tone.Gate & (0x8000 >> at)) != 0 ? 1.0 : 0.0) - _gate) * 0.10;
            }

            Single target = Word == 0 ? 0.0f : (Single)(loud * (1.0 - _tone.GateDepth * (1.0 - _gate)));
            Single slope = (target - _gain) / Bits.BlockSize;
            Single blend = (Single)_tableAge / Refresh;
            const Single BlendStep = 1.0f / Refresh;
            const Int32 Shift = 32 - JuliaWave.TableBits;
            const Single Part = 1.0f / (1u << Shift);
            Single second = (Single)_tone.Second;
            Single share = 1.0f / MathF.Sqrt(1.0f + second * second);
            UInt32 fall = (UInt32)(_tone.SecondHz * 4294967296.0 / Bits.SampleRate);
            for (Int32 i = 0; i < Bits.BlockSize; i++)
            {
                Int32 at = (Int32)(_phase >> Shift);
                Int32 next = (at + 1) & (JuliaWave.TableSize - 1);
                Single part = (_phase & ((1u << Shift) - 1u)) * Part;
                Single up = _up[at] + (_up[next] - _up[at]) * part;
                Single sideways = _sideways[at] + (_sideways[next] - _sideways[at]) * part;
                up += (_nextUp[at] + (_nextUp[next] - _nextUp[at]) * part - up) * blend;
                sideways += (_nextSideways[at] + (_nextSideways[next] - _nextSideways[at]) * part - sideways) * blend;
                if (second > 0.0f)
                {
                    UInt32 phase = _phase - _behind;
                    at = (Int32)(phase >> Shift);
                    next = (at + 1) & (JuliaWave.TableSize - 1);
                    part = (phase & ((1u << Shift) - 1u)) * Part;
                    Single y = _up[at] + (_up[next] - _up[at]) * part;
                    Single x = _sideways[at] + (_sideways[next] - _sideways[at]) * part;
                    up = (up + (y + (_nextUp[at] + (_nextUp[next] - _nextUp[at]) * part - y) * blend) * second) * share;
                    sideways = (sideways + (x + (_nextSideways[at] + (_nextSideways[next] - _nextSideways[at]) * part - x) * blend) * second) * share;
                    _behind += fall;
                }

                _gain += slope;
                left[i] += up * _gain;
                right[i] += sideways * _gain;
                _phase += step;
                blend += BlendStep;
            }

            _gain = target;
            _tableAge += Bits.BlockSize;
            _samplesLeft -= Bits.BlockSize;
            Level = target;
            Potential = Math.Max(PotentialAt(_age), wave.Floor);
            if (loud < 0.0003 * (1.0 - _tone.Tremble) && _age > _tone.AttackSeconds)
            {
                Silence();
            }
        }
    }

    /// <summary>Two alternating voices, so a new note never cuts the old one off with a click.</summary>
    public sealed class CurvePair
    {
        private readonly CurveVoice _first = new CurveVoice();
        private readonly CurveVoice _second = new CurveVoice();
        private Boolean _useSecond;

        public CurveVoice Current
        {
            get { return _useSecond ? _second : _first; }
        }

        public CurveVoice Next()
        {
            Current.Damp();
            _useSecond = !_useSecond;
            return Current;
        }

        public void Render(Single[] left, Single[] right, UInt16 mask, JuliaWave wave, Fft fft, Int64 sample)
        {
            _first.Render(left, right, mask, wave, fft, sample);
            _second.Render(left, right, mask, wave, fft, sample);
        }

        public void Silence()
        {
            _first.Silence();
            _second.Silence();
        }
    }
}
