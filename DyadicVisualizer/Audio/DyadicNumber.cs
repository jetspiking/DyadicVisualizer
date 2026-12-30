using System;

namespace Bitwave.Audio
{
    /// <summary>
    /// One exact point on the rim of the set, as a part of a turn: Part / Whole. Doubling it is the step t -> 2t of the
    /// equation, and what runs over the top is its next binary digit. Whole is a prime for which doubling visits every
    /// possible part once, so the digits only start again after Whole - 1 of them. At 256 digits per song of three
    /// minutes that takes 51 billion years.
    /// </summary>
    public sealed class DyadicNumber
    {
        public const Int32 DigitsPerSong = 1 << 8;
        private const UInt64 Whole = 2305843009213691579ul;

        private readonly Int32 _degree = 2;
        private UInt64 _part;

        /// <summary>
        /// Every song starts 256 digits further on in the same number, so any song can be found again. The number is made
        /// by tripling, because with plain counting 2 and 4 would be the same point, one doubling apart.
        /// </summary>
        public DyadicNumber(Int64 series, Int64 song)
        {
            _part = Times(Power(3ul, (UInt64)series), Power(2ul, (UInt64)(song + 1) * DigitsPerSong));
        }

        /// <summary>
        /// The same for another formula. There the step is t -> d t, with d the highest power of z. Every formula has
        /// songs of its own, because its text, read as a number, moves the point on.
        /// </summary>
        public DyadicNumber(Int64 series, Int64 song, FormulaSet set) : this(series, song)
        {
            if (set.IsPlain)
            {
                return;
            }

            UInt64 text = 0ul;
            foreach (Char letter in set.Text)
            {
                text = (UInt64)(((UInt128)text * 65537ul + letter) % Whole);
            }

            _degree = set.Degree;
            _part = Times(_part, Power(3ul, text));
        }

        private DyadicNumber(UInt64 part, Int32 degree)
        {
            _part = part;
            _degree = degree;
        }

        /// <summary>Where the point is now, from 0 to 1.</summary>
        public Double Turn
        {
            get { return (Double)_part / Whole; }
        }

        public DyadicNumber Copy()
        {
            return new DyadicNumber(_part, _degree);
        }

        /// <summary>The point after a third of all its digits, where no song will get to.</summary>
        public DyadicNumber FarAhead()
        {
            return new DyadicNumber(Times(_part, Power(2ul, Whole / 3ul)), _degree);
        }

        /// <summary>Doubles the point this many times and gives the digits that came out.</summary>
        public Int32 Next(Int32 digits)
        {
            Int32 value = 0;
            if (_degree != 2)
            {
                // The point says which of the choices it is, and then takes as many steps as it takes to forget that.
                value = (Int32)(((UInt128)_part << digits) / Whole);
                for (Double left = digits; left > 0.0; left -= Math.Log2(_degree))
                {
                    _part = Times(_part, (UInt64)_degree);
                }

                return value;
            }

            for (Int32 i = 0; i < digits; i++)
            {
                _part <<= 1;
                value <<= 1;
                if (_part >= Whole)
                {
                    _part -= Whole;
                    value |= 1;
                }
            }

            return value;
        }

        /// <summary>The next eight digits as a number from 0 to 1.</summary>
        public Double NextPart()
        {
            return Next(8) / 255.0;
        }

        private static UInt64 Times(UInt64 a, UInt64 b)
        {
            return (UInt64)((UInt128)a * b % Whole);
        }

        private static UInt64 Power(UInt64 number, UInt64 exponent)
        {
            UInt64 result = 1ul;
            while (exponent > 0ul)
            {
                if ((exponent & 1ul) != 0ul)
                {
                    result = Times(result, number);
                }

                number = Times(number, number);
                exponent >>= 1;
            }

            return result;
        }
    }
}
