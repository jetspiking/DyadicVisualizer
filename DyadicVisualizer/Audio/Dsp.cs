using System;

namespace Bitwave.Audio
{
    public static class SineTable
    {
        private const Int32 SizeBits = 13;
        private const Int32 Shift = 32 - SizeBits;

        private static readonly Single[] Values = Build();

        private static Single[] Build()
        {
            Int32 size = 1 << SizeBits;
            Single[] values = new Single[size];
            for (Int32 i = 0; i < size; i++)
            {
                values[i] = (Single)Math.Sin(2.0 * Math.PI * (i + 0.5) / size);
            }

            return values;
        }

        public static Single At(UInt32 phase)
        {
            return Values[phase >> Shift];
        }
    }

    /// <summary>Linear feedback shift register: all the noise in the track is made of these bits.</summary>
    public sealed class ShiftRegister
    {
        private UInt32 _state;

        public ShiftRegister(UInt32 seed)
        {
            _state = seed;
        }

        public UInt16 Word
        {
            get { return (UInt16)_state; }
        }

        public Single Next()
        {
            UInt32 bit = _state & 1u;
            _state >>= 1;
            if (bit != 0u)
            {
                _state ^= 0x80200003u;
            }

            return bit != 0u ? 1.0f : -1.0f;
        }
    }

    public sealed class Biquad
    {
        private readonly Double _b0;
        private readonly Double _b1;
        private readonly Double _b2;
        private readonly Double _a1;
        private readonly Double _a2;
        private Double _z1;
        private Double _z2;

        private Biquad(Double b0, Double b1, Double b2, Double a0, Double a1, Double a2)
        {
            _b0 = b0 / a0;
            _b1 = b1 / a0;
            _b2 = b2 / a0;
            _a1 = a1 / a0;
            _a2 = a2 / a0;
        }

        public static Biquad LowPass(Double hz, Double q)
        {
            Double w = 2.0 * Math.PI * hz / Bits.SampleRate;
            Double cos = Math.Cos(w);
            Double alpha = Math.Sin(w) / (2.0 * q);
            return new Biquad((1.0 - cos) / 2.0, 1.0 - cos, (1.0 - cos) / 2.0, 1.0 + alpha, -2.0 * cos, 1.0 - alpha);
        }

        public static Biquad HighPass(Double hz, Double q)
        {
            Double w = 2.0 * Math.PI * hz / Bits.SampleRate;
            Double cos = Math.Cos(w);
            Double alpha = Math.Sin(w) / (2.0 * q);
            return new Biquad((1.0 + cos) / 2.0, -(1.0 + cos), (1.0 + cos) / 2.0, 1.0 + alpha, -2.0 * cos, 1.0 - alpha);
        }

        public static Biquad BandPass(Double hz, Double q)
        {
            Double w = 2.0 * Math.PI * hz / Bits.SampleRate;
            Double cos = Math.Cos(w);
            Double alpha = Math.Sin(w) / (2.0 * q);
            return new Biquad(alpha, 0.0, -alpha, 1.0 + alpha, -2.0 * cos, 1.0 - alpha);
        }

        public static Biquad Peak(Double hz, Double q, Double decibels)
        {
            Double a = Math.Pow(10.0, decibels / 40.0);
            Double w = 2.0 * Math.PI * hz / Bits.SampleRate;
            Double cos = Math.Cos(w);
            Double alpha = Math.Sin(w) / (2.0 * q);
            return new Biquad(1.0 + alpha * a, -2.0 * cos, 1.0 - alpha * a, 1.0 + alpha / a, -2.0 * cos, 1.0 - alpha / a);
        }

        public Double Process(Double input)
        {
            Double output = _b0 * input + _z1;
            _z1 = _b1 * input - _a1 * output + _z2;
            _z2 = _b2 * input - _a2 * output;
            return output;
        }

        public void Reset()
        {
            _z1 = 0.0;
            _z2 = 0.0;
        }
    }

    /// <summary>tanh clipping through its antiderivative, which keeps the distortion free of aliasing fizz.</summary>
    public sealed class SoftClipper
    {
        private Double _last;
        private Double _lastIntegral;

        public Double Process(Double input)
        {
            Double magnitude = Math.Abs(input);
            Double integral = magnitude + Math.Log(1.0 + Math.Exp(-2.0 * magnitude)) - 0.69314718055994531;
            Double difference = input - _last;
            Double output = Math.Abs(difference) > 1e-4
                ? (integral - _lastIntegral) / difference
                : Math.Tanh(0.5 * (input + _last));
            _last = input;
            _lastIntegral = integral;
            return output;
        }

        public void Reset()
        {
            _last = 0.0;
            _lastIntegral = 0.0;
        }
    }

    public sealed class GuitarAmp
    {
        private readonly Biquad[] _input;
        private readonly SoftClipper _firstStage;
        private readonly Biquad[] _between;
        private readonly SoftClipper _secondStage;
        private readonly Biquad[] _cabinet;
        private readonly Double _gain;

        public GuitarAmp(Double gain, Double midHz, Double midDecibels, Double topHz)
        {
            _gain = gain;
            _input = new Biquad[] { Biquad.HighPass(130.0, 0.7), Biquad.Peak(midHz, 0.9, midDecibels) };
            _firstStage = new SoftClipper();
            _between = new Biquad[] { Biquad.HighPass(60.0, 0.7), Biquad.LowPass(7500.0, 0.7) };
            _secondStage = new SoftClipper();
            _cabinet = new Biquad[]
            {
                Biquad.HighPass(85.0, 0.8),
                Biquad.Peak(125.0, 1.0, 3.0),
                Biquad.Peak(420.0, 1.0, -4.0),
                Biquad.Peak(2400.0, 0.9, 5.0),
                Biquad.LowPass(topHz, 0.55),
                Biquad.LowPass(topHz, 1.25)
            };
        }

        public void Process(Single[] buffer)
        {
            for (Int32 i = 0; i < buffer.Length; i++)
            {
                Double x = buffer[i];
                for (Int32 f = 0; f < _input.Length; f++)
                {
                    x = _input[f].Process(x);
                }

                x = _firstStage.Process(x * _gain);
                for (Int32 f = 0; f < _between.Length; f++)
                {
                    x = _between[f].Process(x);
                }

                x = _secondStage.Process(x * 1.8 + 0.15) - 0.148885;
                for (Int32 f = 0; f < _cabinet.Length; f++)
                {
                    x = _cabinet[f].Process(x);
                }

                buffer[i] = (Single)x;
            }
        }

        public void Reset()
        {
            _firstStage.Reset();
            _secondStage.Reset();
            foreach (Biquad filter in _input)
            {
                filter.Reset();
            }

            foreach (Biquad filter in _between)
            {
                filter.Reset();
            }

            foreach (Biquad filter in _cabinet)
            {
                filter.Reset();
            }
        }
    }

    /// <summary>Eight delay lines mixed by an 8 x 8 Hadamard matrix, which needs only additions and subtractions.</summary>
    public sealed class Reverb
    {
        private const Int32 Lines = 8;
        private static readonly Int32[] Lengths = { 1439, 1787, 2207, 2593, 3001, 3517, 3989, 4507 };

        private readonly Single[][] _lines;
        private readonly Int32[] _positions;
        private readonly Single[] _damped;
        private readonly Single[] _gains;
        private readonly Single[] _mix;

        public Reverb(Double seconds)
        {
            _lines = new Single[Lines][];
            _positions = new Int32[Lines];
            _damped = new Single[Lines];
            _gains = new Single[Lines];
            _mix = new Single[Lines];
            for (Int32 i = 0; i < Lines; i++)
            {
                _lines[i] = new Single[Lengths[i]];
            }

            Seconds = seconds;
        }

        /// <summary>How long it takes to become a thousand times softer.</summary>
        public Double Seconds
        {
            set
            {
                for (Int32 i = 0; i < Lines; i++)
                {
                    _gains[i] = (Single)Math.Pow(10.0, -3.0 * Lengths[i] / (value * Bits.SampleRate));
                }
            }
        }

        public void Process(Single[] send, Single[] left, Single[] right)
        {
            for (Int32 n = 0; n < send.Length; n++)
            {
                for (Int32 i = 0; i < Lines; i++)
                {
                    Single raw = _lines[i][_positions[i]];
                    _damped[i] += 0.38f * (raw - _damped[i]);
                    _mix[i] = _damped[i] * _gains[i];
                }

                left[n] += _mix[0] - _mix[2] + _mix[4] - _mix[6];
                right[n] += _mix[1] - _mix[3] + _mix[5] - _mix[7];

                for (Int32 half = 1; half < Lines; half <<= 1)
                {
                    for (Int32 i = 0; i < Lines; i += half << 1)
                    {
                        for (Int32 j = i; j < i + half; j++)
                        {
                            Single a = _mix[j];
                            Single b = _mix[j + half];
                            _mix[j] = a + b;
                            _mix[j + half] = a - b;
                        }
                    }
                }

                for (Int32 i = 0; i < Lines; i++)
                {
                    _lines[i][_positions[i]] = send[n] + _mix[i] * 0.35355339f;
                    _positions[i]++;
                    if (_positions[i] == Lengths[i])
                    {
                        _positions[i] = 0;
                    }
                }
            }
        }

        public void Reset()
        {
            for (Int32 i = 0; i < Lines; i++)
            {
                Array.Clear(_lines[i]);
                _damped[i] = 0.0f;
            }
        }
    }

    public sealed class PingPongEcho
    {
        private readonly Single[] _left;
        private readonly Single[] _right;
        private readonly Single _feedback;
        private Int32 _position;
        private Single _toneLeft;
        private Single _toneRight;

        public PingPongEcho(Int32 samples, Single feedback)
        {
            _left = new Single[samples];
            _right = new Single[samples];
            _feedback = feedback;
        }

        public void Process(Single[] send, Single[] left, Single[] right)
        {
            for (Int32 n = 0; n < send.Length; n++)
            {
                _toneLeft += 0.25f * (_left[_position] - _toneLeft);
                _toneRight += 0.25f * (_right[_position] - _toneRight);
                left[n] += _toneLeft;
                right[n] += _toneRight;
                _left[_position] = send[n] + _toneRight * _feedback;
                _right[_position] = _toneLeft * 0.85f;
                _position++;
                if (_position == _left.Length)
                {
                    _position = 0;
                }
            }
        }

        public void Reset()
        {
            Array.Clear(_left);
            Array.Clear(_right);
            _toneLeft = 0.0f;
            _toneRight = 0.0f;
        }
    }

    public sealed class Fft
    {
        private readonly Int32 _size;
        private readonly Int32[] _reversed;
        private readonly Single[] _cos;
        private readonly Single[] _sin;

        public Fft(Int32 sizeBits)
        {
            _size = 1 << sizeBits;
            _reversed = new Int32[_size];
            _cos = new Single[_size / 2];
            _sin = new Single[_size / 2];
            for (Int32 i = 0; i < _size; i++)
            {
                _reversed[i] = (_reversed[i >> 1] >> 1) | ((i & 1) << (sizeBits - 1));
            }

            for (Int32 i = 0; i < _size / 2; i++)
            {
                Double angle = -2.0 * Math.PI * i / _size;
                _cos[i] = (Single)Math.Cos(angle);
                _sin[i] = (Single)Math.Sin(angle);
            }
        }

        public void Forward(Single[] real, Single[] imaginary)
        {
            for (Int32 i = 0; i < _size; i++)
            {
                Int32 j = _reversed[i];
                if (j > i)
                {
                    (real[i], real[j]) = (real[j], real[i]);
                    (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
                }
            }

            for (Int32 half = 1; half < _size; half <<= 1)
            {
                Int32 stride = _size / (half << 1);
                for (Int32 start = 0; start < _size; start += half << 1)
                {
                    for (Int32 k = 0; k < half; k++)
                    {
                        Single wr = _cos[k * stride];
                        Single wi = _sin[k * stride];
                        Int32 a = start + k;
                        Int32 b = a + half;
                        Single tr = real[b] * wr - imaginary[b] * wi;
                        Single ti = real[b] * wi + imaginary[b] * wr;
                        real[b] = real[a] - tr;
                        imaginary[b] = imaginary[a] - ti;
                        real[a] += tr;
                        imaginary[a] += ti;
                    }
                }
            }
        }

        /// <summary>Unscaled inverse: swapping the two parts turns the forward transform around.</summary>
        public void Inverse(Single[] real, Single[] imaginary)
        {
            Forward(imaginary, real);
        }
    }
}
