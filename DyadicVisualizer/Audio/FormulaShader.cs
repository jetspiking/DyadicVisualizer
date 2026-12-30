using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Bitwave.Audio
{
    /// <summary>
    /// Writes the acts of a formula as a piece of a shader. In the text z, c and flip are known, and every act gets a
    /// name of its own. Next to its value an act can also have its difference: how far it is from the same act for one
    /// exact orbit. A difference is made of differences only, so it stays exact when it is a billion times smaller than
    /// the value.
    /// </summary>
    public sealed partial class Formula
    {
        /// <summary>The acts that only have c in them. They come before the loop.</summary>
        public String WriteStill(Boolean differences, Int32 upTo)
        {
            return WriteActs(differences, upTo, false);
        }

        /// <summary>One step: everything that has z in it.</summary>
        public String WriteStep(Boolean differences, Int32 upTo)
        {
            return WriteActs(differences, upTo, true);
        }

        /// <summary>What a result is called in that text.</summary>
        public String NameOf(Int32 result)
        {
            return Name(_results[result]);
        }

        /// <summary>What the difference of the next z is called.</summary>
        public String NameOfDifference
        {
            get { return Difference(_results[Next]); }
        }

        private String WriteActs(Boolean differences, Int32 upTo, Boolean moving)
        {
            HashSet<Int32> values = new HashSet<Int32>();
            HashSet<Int32> apart = new HashSet<Int32>();
            for (Int32 k = differences ? ByZ : Next; k <= upTo; k++)
            {
                Gather(_results[k], values);
            }

            if (differences)
            {
                Gather(_results[Next], apart);
                foreach (Int32 at in apart)
                {
                    Act act = _acts[at];
                    if (act.Kind is FormulaAct.Number or FormulaAct.Z or FormulaAct.C or FormulaAct.Add or FormulaAct.Subtract)
                    {
                        continue;
                    }

                    Gather(act.First, values);
                    Gather(act.Second, values);
                    if (act.Kind is FormulaAct.Over or FormulaAct.Root or FormulaAct.Exp)
                    {
                        Gather(at, values);
                    }
                }
            }

            StringBuilder text = new StringBuilder();
            for (Int32 at = 0; at < _acts.Count; at++)
            {
                if (_hasZ[at] != moving || _acts[at].Kind is FormulaAct.Number or FormulaAct.Z or FormulaAct.C)
                {
                    continue;
                }

                if (values.Contains(at))
                {
                    text.Append("float2 v").Append(at).Append(" = ").Append(WriteValue(_acts[at])).Append(";\n");
                }

                if (apart.Contains(at))
                {
                    WriteDifference(text, at, _acts[at]);
                }
            }

            return text.ToString();
        }

        private String WriteValue(Act act)
        {
            String a = Name(act.First);
            String b = act.Second < 0 ? "" : Name(act.Second);
            return act.Kind switch
            {
                FormulaAct.Add => a + " + " + b,
                FormulaAct.Subtract => a + " - " + b,
                FormulaAct.Times => Times(act.First, a, b),
                FormulaAct.Over => IsNumber(act.Second) ? TimesNumber(1.0 / _acts[act.Second].Value, a) : "over(" + a + ", " + b + ")",
                _ => act.Kind.ToString().ToLowerInvariant() + "Of(" + a + ")"
            };
        }

        private void WriteDifference(StringBuilder text, Int32 at, Act act)
        {
            String a = Name(act.First);
            String da = Difference(act.First);
            String b = act.Second < 0 ? "" : Name(act.Second);
            String db = act.Second < 0 ? "" : Difference(act.Second);
            String me = "d" + at.ToString(CultureInfo.InvariantCulture);
            String from = "r" + at.ToString(CultureInfo.InvariantCulture);
            String value = "v" + at.ToString(CultureInfo.InvariantCulture);
            switch (act.Kind)
            {
                case FormulaAct.Add or FormulaAct.Subtract when IsNumber(act.Second):
                    text.Append("float2 ").Append(me).Append(" = ").Append(da).Append(";\n");
                    break;
                case FormulaAct.Add or FormulaAct.Subtract when IsNumber(act.First):
                    text.Append("float2 ").Append(me).Append(act.Kind == FormulaAct.Add ? " = " : " = -").Append(db).Append(";\n");
                    break;
                case FormulaAct.Add or FormulaAct.Subtract:
                    text.Append("float2 ").Append(me).Append(" = ").Append(da).Append(act.Kind == FormulaAct.Add ? " + " : " - ").Append(db).Append(";\n");
                    break;
                case FormulaAct.Times when IsNumber(act.First):
                    text.Append("float2 ").Append(me).Append(" = ").Append(TimesNumber(_acts[act.First].Value, db)).Append(";\n");
                    break;
                case FormulaAct.Times when IsNumber(act.Second):
                    text.Append("float2 ").Append(me).Append(" = ").Append(TimesNumber(_acts[act.Second].Value, da)).Append(";\n");
                    break;
                case FormulaAct.Times when act.First == act.Second:
                    text.Append("float2 ").Append(from).Append(" = ").Append(a).Append(" + ").Append(a).Append(" - ").Append(da).Append(";\n");
                    text.Append("float2 ").Append(me).Append(" = ").Append(Matrix(from)).Append(" * ").Append(da).Append(";\n");
                    break;
                case FormulaAct.Times:
                    text.Append("float2 ").Append(from).Append(" = ").Append(a).Append(" - ").Append(da).Append(";\n");
                    text.Append("float2 ").Append(me).Append(" = ").Append(Matrix(from)).Append(" * ").Append(db).Append(" + ").Append(Matrix(da)).Append(" * ").Append(b).Append(";\n");
                    break;
                case FormulaAct.Over when IsNumber(act.Second):
                    text.Append("float2 ").Append(me).Append(" = ").Append(TimesNumber(1.0 / _acts[act.Second].Value, da)).Append(";\n");
                    break;
                case FormulaAct.Over:
                    text.Append("float2 ").Append(me).Append(" = over(").Append(IsNumber(act.First) ? "" : da).Append(" - ").Append(Matrix(value)).Append(" * ").Append(db).Append(", ").Append(b).Append(" - ").Append(db).Append(");\n");
                    break;
                case FormulaAct.Root:
                    text.Append("float2 ").Append(me).Append(" = over(").Append(da).Append(", ").Append(value).Append(" + rootOf(").Append(a).Append(" - ").Append(da).Append("));\n");
                    break;
                case FormulaAct.Exp:
                    text.Append("float2 ").Append(me).Append(" = expApart(").Append(value).Append(", ").Append(da).Append(");\n");
                    break;
                default:
                    text.Append("float2 ").Append(me).Append(" = ").Append(act.Kind.ToString().ToLowerInvariant()).Append("Apart(").Append(a).Append(", ").Append(da).Append(");\n");
                    break;
            }
        }

        private Boolean IsNumber(Int32 at)
        {
            return _acts[at].Kind == FormulaAct.Number;
        }

        /// <summary>A product as a matrix with a vector. Skia limits how long a shader may be, and this is the shortest way.</summary>
        private String Times(Int32 first, String a, String b)
        {
            return IsNumber(first) ? TimesNumber(_acts[first].Value, b) : Matrix(a) + " * " + b;
        }

        private static String Matrix(String a)
        {
            return "float2x2(" + a + ", " + a + ".yx * flip)";
        }

        private static String TimesNumber(Complex number, String b)
        {
            return number.Imaginary == 0.0
                ? Digits(number.Real) + " * " + b
                : "float2x2(float2(" + Digits(number.Real) + ", " + Digits(number.Imaginary) + "), float2(" + Digits(-number.Imaginary) + ", " + Digits(number.Real) + ")) * " + b;
        }

        private String Name(Int32 at)
        {
            Act act = _acts[at];
            return act.Kind switch
            {
                FormulaAct.Z => "z",
                FormulaAct.C => "c",
                FormulaAct.Number => "float2(" + Digits(act.Value.Real) + ", " + Digits(act.Value.Imaginary) + ")",
                _ => "v" + at.ToString(CultureInfo.InvariantCulture)
            };
        }

        private String Difference(Int32 at)
        {
            return _acts[at].Kind switch
            {
                FormulaAct.Z => "d",
                FormulaAct.C => "e",
                FormulaAct.Number => "float2(0.0, 0.0)",
                _ => "d" + at.ToString(CultureInfo.InvariantCulture)
            };
        }

        private static String Digits(Double value)
        {
            String text = value.ToString("0.0###########", CultureInfo.InvariantCulture);
            return value < 0.0 ? "(" + text + ")" : text;
        }
    }
}
