using System;
using System.Collections.Generic;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// Finds a place in the Mandelbrot set for music that was not made from it. It measures how strong the 3rd, 5th
    /// and 7th harmonic of the leading tone are and picks the c whose curve comes closest to those strengths.
    /// </summary>
    public sealed class ToneMeter
    {
        private const Int32 WindowBits = 13;
        private const Int32 Window = 1 << WindowBits;
        private const Int32 Harmonics = 3;
        private const Double GridStep = 0.02;

        /// <summary>How much of a new measurement counts at once. The rest follows in about a quarter of a second.</summary>
        private const Double Follow = 0.07;

        private readonly struct Place
        {
            public readonly Complex C;
            public readonly Single Third;
            public readonly Single Fifth;
            public readonly Single Seventh;

            public Place(Complex c)
            {
                // The first few terms of the series in JuliaWave, written out.
                Complex a1 = -c / 2.0;
                Complex a2 = (a1 - a1 * a1) / 2.0;
                Complex a3 = -a1 * a2;
                Complex a4 = (a2 - 2.0 * a1 * a3 - a2 * a2) / 2.0;
                Double first = Math.Sqrt(1.0 + a1.Magnitude * a1.Magnitude);
                C = c;
                Third = (Single)(a2.Magnitude / first);
                Fifth = (Single)(a3.Magnitude / first);
                Seventh = (Single)(a4.Magnitude / first);
            }
        }

        private static readonly Place[] Places = FindPlaces();

        private readonly Fft _fft;
        private readonly Single[] _ringLeft;
        private readonly Single[] _ringRight;
        private readonly Single[] _real;
        private readonly Single[] _imaginary;
        private readonly Single[] _window;
        private readonly Double[] _strengths;
        private Int32 _at;

        public ToneMeter()
        {
            _fft = new Fft(WindowBits);
            _ringLeft = new Single[Window];
            _ringRight = new Single[Window];
            _real = new Single[Window];
            _imaginary = new Single[Window];
            _window = new Single[Window];
            _strengths = new Double[Harmonics];
            for (Int32 i = 0; i < Window; i++)
            {
                _window[i] = (Single)(0.5 - 0.5 * Math.Cos(Math.Tau * i / Window));
            }
        }

        /// <summary>The place that sounds most like the music now.</summary>
        public Complex C { get; private set; }

        public void Add(Single[] left, Single[] right)
        {
            for (Int32 i = 0; i < left.Length; i++)
            {
                _ringLeft[_at] = left[i];
                _ringRight[_at] = right[i];
                _at = (_at + 1) & (Window - 1);
            }
        }

        public void Measure(StageRow row)
        {
            Int32 lead = -1;
            for (Int32 v = 0; v < Bits.VoiceRows; v++)
            {
                Double hz = Bits.ToHz(row.Words[v]);
                if (hz > 60.0 && hz < 1500.0 && row.Levels[v] > 0.05f && (lead < 0 || row.Levels[v] > row.Levels[lead]))
                {
                    lead = v;
                }
            }

            if (lead < 0)
            {
                return;
            }

            for (Int32 i = 0; i < Window; i++)
            {
                _real[i] = _ringLeft[(_at + i) & (Window - 1)] * _window[i];
                _imaginary[i] = _ringRight[(_at + i) & (Window - 1)] * _window[i];
            }

            _fft.Forward(_real, _imaginary);
            Double line = Bits.ToHz(row.Words[lead]) * Window / Bits.SampleRate;
            Double first = Strength(line);
            if (first < 1e-3)
            {
                return;
            }

            for (Int32 h = 0; h < Harmonics; h++)
            {
                Double now = Math.Min(0.6, Strength(line * (2 * h + 3)) / first);
                _strengths[h] += (now - _strengths[h]) * Follow;
            }

            Place best = Places[0];
            Double least = Double.MaxValue;
            foreach (Place place in Places)
            {
                Double third = place.Third - _strengths[0];
                Double fifth = place.Fifth - _strengths[1];
                Double seventh = place.Seventh - _strengths[2];

                // Between places that sound alike, the one nearby wins, so the point does not jump around.
                Double error = third * third + fifth * fifth + seventh * seventh + 0.00002 * (place.C - C).Magnitude;
                if (error < least)
                {
                    least = error;
                    best = place;
                }
            }

            C = Inside(C + (best.C - C) * Follow * 2.0);
        }

        /// <summary>The strongest of the grid lines around a frequency, with the power of both speakers added up.</summary>
        private Double Strength(Double line)
        {
            Int32 middle = (Int32)Math.Round(line);
            Double most = 0.0;
            for (Int32 k = Math.Max(1, middle - 1); k <= Math.Min(Window / 2 - 1, middle + 1); k++)
            {
                Int32 mirror = Window - k;
                most = Math.Max(most, _real[k] * _real[k] + _imaginary[k] * _imaginary[k] + _real[mirror] * _real[mirror] + _imaginary[mirror] * _imaginary[mirror]);
            }

            return Math.Sqrt(most);
        }

        /// <summary>A straight move can cross the outside, where no curve exists. Then the point is drawn towards 0.</summary>
        public static Complex Inside(Complex c)
        {
            for (Int32 i = 0; i < 40 && !Stays(c); i++)
            {
                c *= 0.96;
            }

            return c;
        }

        public static Boolean Stays(Complex c)
        {
            Complex z = Complex.Zero;
            for (Int32 i = 0; i < 400; i++)
            {
                z = z * z + c;
                if (z.Real * z.Real + z.Imaginary * z.Imaginary > 4.0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A grid over the upper half of the set. The lower half is its mirror image and sounds the same.</summary>
        private static Place[] FindPlaces()
        {
            List<Place> places = new List<Place>();
            for (Double y = 0.0; y < 1.15; y += GridStep)
            {
                for (Double x = -2.0; x < 0.5; x += GridStep)
                {
                    Complex c = new Complex(x, y);
                    if (Stays(c))
                    {
                        places.Add(new Place(c));
                    }
                }
            }

            return places.ToArray();
        }
    }
}
