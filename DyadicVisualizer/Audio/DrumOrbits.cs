using System;

namespace Bitwave.Audio
{
    /// <summary>
    /// An orbit of z -> z^2 + c that was pushed away from its resting point and falls back to it. Measured from there, with
    /// the other resting point at 1, the same step is w -> s w + (1 - s) w^2, where s is the settling number. Its angle is
    /// the pitch and its size says how fast the sound dies. Far out the orbit is not round, so it starts fuller and ends
    /// as a pure sine.
    /// </summary>
    public struct FallingOrbit
    {
        private const Double Turns = Math.Tau / 4294967296.0;

        private Double _x;
        private Double _y;
        private Double _push;
        private Double _gain;
        private Double _settlingX;
        private Double _settlingY;

        /// <summary>Whether it was pushed at all.</summary>
        public readonly Boolean Runs
        {
            get { return _push > 0.0; }
        }

        /// <summary>
        /// With small steps the orbit is w = u / (1 + u), where u runs on a clean spiral from p / (1 - p) inwards. The
        /// overtones are the powers of u, which says exactly how loud it starts, whatever the push.
        /// </summary>
        public void Push(Double push)
        {
            Double start = push / (1.0 - push);
            _push = push;
            _gain = push > 0.0 ? Math.Sqrt(1.0 - start * start) / start : 0.0;
            _x = push;
            _y = 0.0;
        }

        /// <summary>The part of a turn for every step, and what is left of the push after one block.</summary>
        public void Turn(UInt32 step, Double left)
        {
            Double size = Math.Pow(left, 1.0 / Bits.BlockSize);
            (Double sin, Double cos) = Math.SinCos(step * Turns);
            _settlingX = size * cos;
            _settlingY = size * sin;
            if (Math.Abs(_x) + Math.Abs(_y) < 1e-9)
            {
                // At rest. Going on would only make ever smaller numbers, and those are slow.
                _x = 0.0;
                _y = 0.0;
            }
        }

        public Double Next()
        {
            Double value = _y * _gain;
            Double squareX = _x * _x - _y * _y;
            Double squareY = 2.0 * _x * _y;
            Double x = _settlingX * _x - _settlingY * _y + (1.0 - _settlingX) * squareX + _settlingY * squareY;
            _y = _settlingX * _y + _settlingY * _x + (1.0 - _settlingX) * squareY - _settlingY * squareX;
            _x = x;
            return value;
        }
    }

    /// <summary>
    /// An orbit of x -> x^2 + c near the tip of the needle. It never repeats, and its steps are as good as unrelated, so it
    /// sounds like noise. Its last sixteen binary digits are the word that goes with it.
    /// </summary>
    public struct WildOrbit
    {
        private Double _place;
        private Double _x;
        private Double _middle;
        private Double _gain;

        public readonly Boolean Runs
        {
            get { return _place != 0.0; }
        }

        public UInt16 Word { readonly get; private set; }

        /// <summary>As loud as the usual noise, which jumps between -1 and 1.</summary>
        public void MoveTo(Double place)
        {
            const Int32 Steps = 1 << 12;
            if (place == _place)
            {
                return;
            }

            _place = place;
            _x = place;
            Double sum = 0.0;
            Double squares = 0.0;
            for (Int32 i = 0; i < Steps; i++)
            {
                _x = _x * _x + place;
                sum += _x;
                squares += _x * _x;
            }

            _middle = sum / Steps;
            _gain = 1.0 / Math.Sqrt(Math.Max(1e-6, squares / Steps - _middle * _middle));
        }

        public Double Next()
        {
            _x = _x * _x + _place;
            Word = (UInt16)(Word << 1 | (_x < 0.0 ? 1 : 0));
            return (_x - _middle) * _gain;
        }
    }
}
