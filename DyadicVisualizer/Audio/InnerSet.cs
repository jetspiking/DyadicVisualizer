using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Bitwave.Audio
{
    /// <summary>
    /// The set inside a place of the set. Every bulb is a disc: each point in it has its own settling number, which is 0 in
    /// the middle and has size 1 at the edge. So a whole second set fits in there. Its bulbs are discs again, with a third
    /// set inside, and so on without end.
    /// </summary>
    public sealed class InnerSet
    {
        public static readonly InnerSet Plain = new InnerSet(FormulaSet.Plain);

        private const Double Far = 2.0;

        public InnerSet(FormulaSet set)
        {
            Set = set;
        }

        /// <summary>Which set that is. It can be another one than the set the music walks through.</summary>
        public FormulaSet Set { get; }

        /// <summary>The place in the inner set that belongs to a place in the bulb. A disc just holds a whole set.</summary>
        public Complex Into(Complex settling)
        {
            return Set.InnerMiddle + Set.InnerReach * settling;
        }

        /// <summary>One step of the orbit in the inner set, or the last one before it leaves, measured from where it starts.</summary>
        public Complex Step(Complex settling, Int32 step)
        {
            Complex c = Into(settling);
            if (!Set.IsPlain)
            {
                return StepOther(c, step);
            }

            Complex w = c;
            for (Int32 i = 0; i < step; i++)
            {
                Complex next = w * w + c;
                if (next.Magnitude > Far)
                {
                    break;
                }

                w = next;
            }

            return w;
        }

        /// <summary>
        /// How large the settling number of the orbit in the inner set is. Outside that set there is none, and then this is
        /// closer to 1 the longer the orbit stays.
        /// </summary>
        public Double Settling(Complex c)
        {
            const Int32 Before = 600;
            const Int32 Longest = 48;
            const Double Close = 1e-5;
            if (!Set.IsPlain)
            {
                return SettlingOther(c, Before, Longest, Close);
            }

            Complex w = c;
            for (Int32 i = 1; i <= Before; i++)
            {
                w = w * w + c;
                if (w.Magnitude > Far)
                {
                    return 1.0 - 1.0 / (i + 1.0);
                }
            }

            Complex start = w;
            Double shrink = 1.0;
            for (Int32 i = 0; i < Longest; i++)
            {
                shrink *= 2.0 * w.Magnitude;
                w = w * w + c;
                if ((w - start).Magnitude < Close)
                {
                    return Math.Min(shrink, 1.0);
                }
            }

            return 1.0;
        }

        private Complex StepOther(Complex c, Int32 step)
        {
            const Double Most = 3.0;
            Complex start = Set.Start(c);
            FormulaRun run = Set.Run;
            run.C = c;
            Complex w = run.Step(start);
            for (Int32 i = 0; i < step; i++)
            {
                Complex next = run.Step(w);
                if (!((next - start).Magnitude < Most * Set.OrbitSize))
                {
                    break;
                }

                w = next;
            }

            return (w - start) / Set.OrbitSize;
        }

        private Double SettlingOther(Complex c, Int32 before, Int32 longest, Double close)
        {
            Int32 stays = Set.Stays(c, before);
            if (stays < before)
            {
                return 1.0 - 1.0 / (stays + 2.0);
            }

            Complex w = Set.Orbit(c, before)[^1];
            Complex start = w;
            Double shrink = 1.0;
            FormulaRun run = Set.Run;
            run.C = c;
            for (Int32 i = 0; i < longest; i++)
            {
                run.Look(w, Formula.ByZ);
                shrink *= run.Get(Formula.ByZ).Magnitude;
                w = run.Get(Formula.Next);
                if ((w - start).Magnitude < close * Set.OrbitSize)
                {
                    return Math.Min(shrink, 1.0);
                }
            }

            return 1.0;
        }
    }

    /// <summary>What a song follows: one formula for its places and its sound, and one for the set inside each bulb.</summary>
    public sealed record SongRules(FormulaSet Set, InnerSet Inner)
    {
        /// <summary>The Mandelbrot set, with the Mandelbrot set inside.</summary>
        public static readonly SongRules Plain = new SongRules(FormulaSet.Plain, InnerSet.Plain);

        /// <summary>Formulas to start from.</summary>
        public static readonly String[] Examples =
        {
            "z\u00B2 + c", "z\u00B3 + c", "z\u2074 + c", "c z (1 \u2212 z)", "z\u00B3 + z + c", "z\u00B2 + c/z", "z\u00B2 + \u221Ac", "z\u00B3/3 + c z", "e^c z\u00B2 + c"
        };

        /// <summary>Nothing typed means z^2 + c.</summary>
        public static SongRules Read(String formula, String inner)
        {
            formula = String.IsNullOrWhiteSpace(formula) ? Examples[0] : formula;
            inner = String.IsNullOrWhiteSpace(inner) ? Examples[0] : inner;
            FormulaSet set = FormulaSet.Of(formula);
            FormulaSet second = inner.Trim() == formula.Trim() ? set : FormulaSet.Of(inner);
            return new SongRules(set, second.IsPlain ? InnerSet.Plain : new InnerSet(second));
        }

        /// <summary>A formula the way it is written by hand, with raised powers.</summary>
        public static String Show(FormulaSet set)
        {
            const String Raised = "\u2070\u00B9\u00B2\u00B3\u2074\u2075\u2076\u2077\u2078\u2079";
            StringBuilder text = new StringBuilder();
            Boolean power = false;
            for (Int32 i = 0; i < set.Text.Length; i++)
            {
                Char letter = set.Text[i];
                Boolean digit = Char.IsAsciiDigit(letter);
                if (letter == '^' && i + 1 < set.Text.Length && Char.IsAsciiDigit(set.Text[i + 1]) && set.Text.IndexOf('.', i) != i + 2)
                {
                    power = true;
                    continue;
                }

                power &= digit;
                text.Append(power ? Raised[letter - '0'] : letter == '-' ? '\u2212' : letter);
            }

            return text.ToString();
        }
    }

    /// <summary>
    /// The walk from set to set inwards. It starts at a place in the home of the song. There lies a point of the inner set,
    /// and its orbit gives the first few choices. How that orbit settles gives how far out to go in the bulb there, the
    /// digits of the song give the direction, and that is a point of the next set inside.
    /// </summary>
    public sealed class InnerWalk
    {
        private const Int32 StepsPerSet = 4;
        private const Double Nearest = 0.2;
        private const Double Furthest = 0.97;

        private readonly InnerSet _set;
        private readonly DyadicNumber _number;
        private readonly Queue<Double> _values = new Queue<Double>();
        private Double _settling;

        public InnerWalk(InnerSet set, DyadicNumber number, Double settling)
        {
            _set = set;
            _number = number;
            _settling = settling;
        }

        /// <summary>How many sets deep the walk is.</summary>
        public Int32 Depth { get; private set; }

        /// <summary>The next choice, from 0 to 1: the angle of the next point of the orbit, three doublings on.</summary>
        public Double Next()
        {
            if (_values.Count == 0)
            {
                Double size = Math.Clamp(_settling, Nearest, Furthest);
                Complex settling = Complex.FromPolarCoordinates(size, Math.Tau * _number.Turn);
                for (Int32 step = 0; step < StepsPerSet; step++)
                {
                    Double turns = _set.Step(settling, step).Phase / Math.Tau * 8.0;
                    _values.Enqueue(turns - Math.Floor(turns));
                }

                _settling = _set.Settling(_set.Into(settling));
                _number.Next(8);
                Depth++;
            }

            return _values.Dequeue();
        }

        /// <summary>One of a number of choices that are all as likely.</summary>
        public Int32 Next(Int32 choices)
        {
            return Math.Min((Int32)(Next() * choices), choices - 1);
        }

        /// <summary>One of the choices, each with its own weight.</summary>
        public Int32 Pick(params ReadOnlySpan<Int32> weights)
        {
            Int32 total = 0;
            foreach (Int32 weight in weights)
            {
                total += weight;
            }

            Double at = Next() * total;
            Int32 choice = 0;
            while (choice < weights.Length - 1 && at >= weights[choice])
            {
                at -= weights[choice];
                choice++;
            }

            return choice;
        }

        /// <summary>An order for a number of things: that of the points of the orbit when they are sorted.</summary>
        public Int32[] Order(Int32 count)
        {
            Double[] values = new Double[count];
            Int32[] order = new Int32[count];
            for (Int32 i = 0; i < count; i++)
            {
                values[i] = Next();
                order[i] = i;
            }

            Array.Sort(values, order);
            return order;
        }
    }
}
