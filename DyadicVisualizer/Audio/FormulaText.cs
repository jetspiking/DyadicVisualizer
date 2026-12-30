using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Bitwave.Audio
{
    /// <summary>Says in plain words what is wrong with a formula.</summary>
    public sealed class FormulaException : Exception
    {
        public FormulaException(String message) : base(message)
        {
        }
    }

    public enum FormulaAct
    {
        Number,
        Z,
        C,
        Add,
        Subtract,
        Times,
        Over,
        Power,
        Root,
        Exp,
        Log,
        Sin,
        Cos
    }

    /// <summary>A part of a formula the way it was typed.</summary>
    public sealed class FormulaTerm
    {
        public FormulaTerm(FormulaAct act, FormulaTerm? first = null, FormulaTerm? second = null, Complex value = default)
        {
            Act = act;
            First = first;
            Second = second;
            Value = value;
        }

        public FormulaAct Act { get; }

        public FormulaTerm? First { get; }

        public FormulaTerm? Second { get; }

        public Complex Value { get; }

        /// <summary>
        /// The formula with proper powers and minus signs. In a caption the letters are slanted and z can be written as
        /// something longer. Without a caption it can be typed in again.
        /// </summary>
        public String Write(Boolean caption, String z)
        {
            return Write(caption, z, 0);
        }

        private String Write(Boolean caption, String z, Int32 outer)
        {
            (Int32 own, String text) = Act switch
            {
                FormulaAct.Number => WriteNumber(caption),
                FormulaAct.Z => (4, z),
                FormulaAct.C => (4, caption ? "~c~" : "c"),
                FormulaAct.Add => (1, First!.Write(caption, z, 1) + " + " + Second!.Write(caption, z, 2)),
                FormulaAct.Subtract when First!.Act == FormulaAct.Number && First.Value == Complex.Zero => (1, (caption ? "\u2212" : "-") + Second!.Write(caption, z, 2)),
                FormulaAct.Subtract => (1, First!.Write(caption, z, 1) + (caption ? " \u2212 " : " - ") + Second!.Write(caption, z, 2)),
                FormulaAct.Times => (2, WriteProduct(caption, z)),
                FormulaAct.Over => (2, First!.Write(caption, z, 2) + "/" + Second!.Write(caption, z, 3)),
                FormulaAct.Power => (3, First!.Write(caption, z, 4) + (caption ? "^{" + Second!.Write(true, z, 0) + "}" : "^" + Second!.Write(false, z, 4))),
                FormulaAct.Root => (4, "\u221A" + First!.Write(caption, z, 4)),
                _ => (4, Act.ToString().ToLowerInvariant() + "(" + First!.Write(caption, z, 0) + ")")
            };
            return own < outer ? "(" + text + ")" : text;
        }

        private String WriteProduct(Boolean caption, String z)
        {
            String first = First!.Write(caption, z, 2);
            String second = Second!.Write(caption, z, 3);
            return first + (Char.IsAsciiDigit(second[0]) ? " \u00B7 " : caption ? "" : " ") + second;
        }

        private (Int32 Own, String Text) WriteNumber(Boolean caption)
        {
            if (Value == Math.E || Value == Math.PI)
            {
                String name = Value == Math.E ? "e" : "\u03C0";
                return (4, caption ? "~" + name + "~" : name);
            }

            String i = caption ? "~i~" : "i";
            String real = Value.Real.ToString("0.############", CultureInfo.InvariantCulture);
            if (Value.Imaginary == 0.0)
            {
                return (Value.Real < 0.0 ? 1 : 4, caption ? real.Replace('-', '\u2212') : real);
            }

            String imaginary = (Value.Imaginary == 1.0 ? "" : Value.Imaginary.ToString("0.############", CultureInfo.InvariantCulture)) + i;
            return Value.Real == 0.0 ? (Value.Imaginary == 1.0 ? 4 : 2, imaginary) : (1, real + " + " + imaginary);
        }
    }

    /// <summary>
    /// Reads what somebody types: z^2 + c, z³ + c, c z (1 - z), z^2 + √c, 2z^4/3 + c^2. A product needs no sign. What comes
    /// before an arrow or an equals sign is left out.
    /// </summary>
    public sealed class FormulaReader
    {
        private const String Powers = "\u2070\u00B9\u00B2\u00B3\u2074\u2075\u2076\u2077\u2078\u2079";
        private static readonly String[] Names = { "sqrt", "root", "conj", "sin", "cos", "exp", "log", "abs", "pi", "ln", "re", "im", "z", "c", "i", "e", "\u03C0", "\u221A" };

        private readonly String _text;
        private Int32 _at;
        private Int32 _depth;

        private FormulaReader(String text)
        {
            _text = text;
        }

        public static FormulaTerm Read(String text)
        {
            text = text.Replace("\u2212", "-").Replace("\u2192", ">").Replace("**", "^").ToLowerInvariant();
            text = text[(Math.Max(text.LastIndexOf('='), text.LastIndexOf('>')) + 1)..].Trim();
            if (text.Length == 0)
            {
                throw new FormulaException("Type a formula with z and c in it, like z^2 + c.");
            }

            if (text.Length > 200)
            {
                throw new FormulaException("This formula is too long.");
            }

            FormulaReader reader = new FormulaReader(text);
            FormulaTerm term = reader.ReadSum();
            if (reader.Peek() != '\0')
            {
                throw new FormulaException(reader.Peek() == ')' ? "There is a ) too many." : "I can't read \u201C" + reader.Peek() + "\u201D here.");
            }

            return term;
        }

        private Char Peek()
        {
            while (_at < _text.Length && (Char.IsWhiteSpace(_text[_at]) || _text[_at] == '_'))
            {
                _at++;
            }

            return _at < _text.Length ? _text[_at] : '\0';
        }

        private Boolean Take(Char sign)
        {
            if (Peek() != sign)
            {
                return false;
            }

            _at++;
            return true;
        }

        private FormulaTerm ReadSum()
        {
            if (++_depth > 60)
            {
                throw new FormulaException("This formula has too many brackets.");
            }

            FormulaTerm sum = ReadProduct();
            while (true)
            {
                if (Take('+'))
                {
                    sum = new FormulaTerm(FormulaAct.Add, sum, ReadProduct());
                }
                else if (Take('-'))
                {
                    sum = new FormulaTerm(FormulaAct.Subtract, sum, ReadProduct());
                }
                else
                {
                    _depth--;
                    return sum;
                }
            }
        }

        private FormulaTerm ReadProduct()
        {
            FormulaTerm product = ReadSigned();
            while (true)
            {
                Char next = Peek();
                if (Take('*') || Take('\u00B7') || Take('\u00D7'))
                {
                    product = new FormulaTerm(FormulaAct.Times, product, ReadSigned());
                }
                else if (Take('/') || Take('\u00F7') || Take(':'))
                {
                    product = new FormulaTerm(FormulaAct.Over, product, ReadSigned());
                }
                else if (Char.IsLetterOrDigit(next) && Powers.IndexOf(next) < 0 || next is '(' or '[' or '\u221A' or '|')
                {
                    product = new FormulaTerm(FormulaAct.Times, product, ReadPower());
                }
                else
                {
                    return product;
                }
            }
        }

        private FormulaTerm ReadSigned()
        {
            if (Take('-'))
            {
                return new FormulaTerm(FormulaAct.Subtract, new FormulaTerm(FormulaAct.Number), ReadSigned());
            }

            return Take('+') ? ReadSigned() : ReadPower();
        }

        private FormulaTerm ReadPower()
        {
            FormulaTerm value = ReadValue();
            Int32 power = -1;
            while (_at < _text.Length && Powers.IndexOf(_text[_at]) >= 0)
            {
                power = Math.Max(0, power) * 10 + Powers.IndexOf(_text[_at]);
                _at++;
                if (power > 999)
                {
                    throw new FormulaException("That power is too high.");
                }
            }

            if (power >= 0)
            {
                value = new FormulaTerm(FormulaAct.Power, value, new FormulaTerm(FormulaAct.Number, value: power));
            }

            return Take('^') ? new FormulaTerm(FormulaAct.Power, value, ReadSigned()) : value;
        }

        private FormulaTerm ReadValue()
        {
            Char next = Peek();
            if (Take('(') || Take('['))
            {
                FormulaTerm inside = ReadSum();
                if (!Take(next == '(' ? ')' : ']'))
                {
                    throw new FormulaException("A bracket is not closed.");
                }

                return inside;
            }

            if (Char.IsAsciiDigit(next) || next == '.')
            {
                return ReadNumber();
            }

            foreach (String name in Names)
            {
                if (String.CompareOrdinal(_text, _at, name, 0, name.Length) == 0)
                {
                    _at += name.Length;
                    return ReadName(name);
                }
            }

            throw new FormulaException(next switch
            {
                '\0' => "The formula stops halfway.",
                '|' => Smooth,
                _ => "I can't read \u201C" + next + "\u201D here. The letters are z and c."
            });
        }

        private const String Smooth = "This needs a formula that is smooth everywhere. Sizes and mirror images, like |z|, abs or conj, are not.";

        private FormulaTerm ReadName(String name)
        {
            switch (name)
            {
                case "z":
                    return new FormulaTerm(FormulaAct.Z);
                case "c":
                    return new FormulaTerm(FormulaAct.C);
                case "i":
                    return new FormulaTerm(FormulaAct.Number, value: Complex.ImaginaryOne);
                case "e":
                    return new FormulaTerm(FormulaAct.Number, value: Math.E);
                case "pi" or "\u03C0":
                    return new FormulaTerm(FormulaAct.Number, value: Math.PI);
                case "abs" or "conj" or "re" or "im":
                    throw new FormulaException(Smooth);
            }

            FormulaAct act = name switch
            {
                "sin" => FormulaAct.Sin,
                "cos" => FormulaAct.Cos,
                "exp" => FormulaAct.Exp,
                "log" or "ln" => FormulaAct.Log,
                _ => FormulaAct.Root
            };
            return new FormulaTerm(act, act == FormulaAct.Root ? ReadValue() : ReadPower());
        }

        private FormulaTerm ReadNumber()
        {
            StringBuilder digits = new StringBuilder();
            while (_at < _text.Length && (Char.IsAsciiDigit(_text[_at]) || _text[_at] is '.' or ','))
            {
                digits.Append(_text[_at] == ',' ? '.' : _text[_at]);
                _at++;
            }

            if (!Double.TryParse(digits.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out Double value))
            {
                throw new FormulaException("I can't read the number " + digits + ".");
            }

            return new FormulaTerm(FormulaAct.Number, value: value);
        }
    }
}
