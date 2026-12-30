using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using Bitwave.Audio;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>The shaders for formulas other than z^2 + c. They are made the first time a formula is drawn, and the last few stay.</summary>
    public sealed class FormulaShaders
    {
        private const Int32 Most = 4;
        private const Int32 LeastPairs = 24;

        private readonly Dictionary<FormulaSet, (SKRuntimeEffect Effect, Single[] Orbit)> _maps = new Dictionary<FormulaSet, (SKRuntimeEffect Effect, Single[] Orbit)>();
        private readonly Dictionary<FormulaSet, SKRuntimeEffect> _julias = new Dictionary<FormulaSet, SKRuntimeEffect>();
        private readonly Dictionary<FormulaSet, SKRuntimeEffect> _inners = new Dictionary<FormulaSet, SKRuntimeEffect>();

        /// <summary>The map of a set, with room for as many steps of the exact orbit as the shader can take.</summary>
        public (SKRuntimeEffect Effect, Single[] Orbit) MapOf(FormulaSet set)
        {
            if (_maps.TryGetValue(set, out (SKRuntimeEffect Effect, Single[] Orbit) known))
            {
                return known;
            }

            // Every step of a long formula takes more room, and Skia limits how long a shader may be.
            Int32 pairs = PlaneShader.MostSteps / 2;
            String errors = "";
            while (pairs >= LeastPairs)
            {
                SKRuntimeEffect? effect = SKRuntimeEffect.CreateShader("const int Pairs = " + pairs.ToString(CultureInfo.InvariantCulture) + ";\n" + Fill("MapOf.sksl", set, true), out errors);
                if (effect != null)
                {
                    (SKRuntimeEffect Effect, Single[] Orbit) map = (effect, new Single[pairs * 4]);
                    Forget(_maps);
                    _maps.Add(set, map);
                    return map;
                }

                pairs = pairs * 3 / 4;
            }

            throw new InvalidOperationException("The map of " + set.Text + " does not compile: " + errors);
        }

        public SKRuntimeEffect JuliaOf(FormulaSet set)
        {
            return Get(_julias, set, "JuliaOf.sksl");
        }

        public SKRuntimeEffect InnerOf(FormulaSet set)
        {
            return Get(_inners, set, "InnerOf.sksl");
        }

        private static SKRuntimeEffect Get(Dictionary<FormulaSet, SKRuntimeEffect> known, FormulaSet set, String name)
        {
            if (!known.TryGetValue(set, out SKRuntimeEffect? effect))
            {
                effect = SKRuntimeEffect.CreateShader(Fill(name, set, false), out String errors)
                    ?? throw new InvalidOperationException(name + " for " + set.Text + " does not compile: " + errors);
                Forget(known);
                known.Add(set, effect);
            }

            return effect;
        }

        private static void Forget<T>(Dictionary<FormulaSet, T> known)
        {
            if (known.Count >= Most)
            {
                known.Clear();
            }
        }

        private static String Fill(String name, FormulaSet set, Boolean differences)
        {
            Formula formula = set.Formula!;
            OrbitPoint heart = set.Heart;
            Int32 upTo = name == "JuliaOf.sksl" ? Formula.ByZ : Formula.ByC;
            String power = "return w;";
            Boolean high = set.Fold > 8;
            if (high)
            {
                // By squaring, because one by one takes too long with a high power.
                StringBuilder steps = new StringBuilder("float2 a = w;\n");
                for (Int32 bit = BitOperations.Log2((UInt32)(set.Fold - 1)) - 1; bit >= 0; bit--)
                {
                    steps.Append("a = float2x2(a, a.yx * flip) * a;\n").Append(((set.Fold - 1) >> bit & 1) != 0 ? "a = float2x2(a, a.yx * flip) * w;\n" : "");
                }

                power = steps.Append("return a;").ToString();
            }

            for (Int32 k = 2; k < set.Fold && !high; k++)
            {
                power = k == 2 ? "return float2x2(w, w.yx * flip) * w;" : power.Replace("return ", "return float2x2(w, w.yx * flip) * (").Replace(";", ");");
            }

            StringBuilder functions = new StringBuilder();
            if (!set.StartsStill)
            {
                functions.Append("float2 startOf(float2 c, float2 z) {\n").Append(formula.WriteStill(false, Formula.ByZZ)).Append("for (int i = 0; i < 9; i++) {\n").Append(formula.WriteStep(false, Formula.ByZZ))
                    .Append("z -= over(").Append(formula.NameOf(Formula.ByZ)).Append(", ").Append(formula.NameOf(Formula.ByZZ)).Append(");\n}\n\nreturn z;\n}\n\n");
            }

            if (!set.LeadIsOne)
            {
                Double away = set.Degree <= 8 ? 1000.0 : Math.ScaleB(1.0, set.EdgeBits);
                functions.Append("float2 leadOf(float2 c) {\nfloat2 z = float2(").Append(away.ToString("0.0", CultureInfo.InvariantCulture)).Append(", 0.0);\n").Append(formula.WriteStill(false, Formula.Next)).Append(formula.WriteStep(false, Formula.Next))
                    .Append("float2 far = ").Append(formula.NameOf(Formula.Next)).Append(" * ").Append(Math.Pow(away, -set.Degree).ToString("0.0######e-0", CultureInfo.InvariantCulture)).Append(";\nreturn float2(atan(far.y, far.x), log(max(length(far), 1e-20))) / ").Append(set.Degree - 1).Append(".0;\n}\n");
            }

            String start = set.StartsStill
                ? ""
                : "d += float2x2(uStart, uStart.yx * flip) * e;\nslope += uStart * uUnit;\nif (uWhole > 0.5) {\nd = startOf(c, uOrbit[0].xy + d) - uOrbit[0].xy;\n}\n";
            StringBuilder text = new StringBuilder();
            text.Append("const float Fold = ").Append(set.Fold).Append(".0;\nconst float Degree = ").Append(set.Degree).Append(".0;\nconst int Leaves = ").Append(heart.Leaves)
                .Append(";\nconst float Wide = ").Append(high ? "4.0" : "8.0").Append(";\nconst float Far = ").Append(Math.Pow(4.0, set.EdgeBits).ToString("0.0", CultureInfo.InvariantCulture)).Append(";\n");
            text.Append(PlaneShader.Read("Set.sksl")).Append(PlaneShader.Read("Formula.sksl")).Append(PlaneShader.Read(name));
            text.Replace("@power@", power)
                .Replace("@functions@", functions.ToString())
                .Replace("@start@", start)
                .Replace("@still@", formula.WriteStill(differences, upTo))
                .Replace("@step@", formula.WriteStep(differences, upTo))
                .Replace("@byZ@", formula.NameOf(Formula.ByZ))
                .Replace("@byC@", formula.NameOf(Formula.ByC))
                .Replace("@next@", formula.NameOf(Formula.Next))
                .Replace("@apart@", formula.NameOfDifference)
                .Replace("@lead@", set.LeadIsOne ? "float2(0.0, 0.0)" : "leadOf(c)")
                .Replace("@from@", set.StartsStill ? Write(set.Start(Complex.Zero)) : "startOf(c, " + Write(set.StartNear) + ")")
                .Replace("@middle@", Write(set.InnerMiddle))
                .Replace("@reach@", set.InnerReach.ToString("0.0#######", CultureInfo.InvariantCulture))
                .Replace("@heart@", Write(heart.C))
                .Replace("@back@", Write(1.0 / heart.LeadC))
                .Replace("@bent@", heart.Bends > 1 ? "away = rootOf(away);" : "");
            return text.ToString();
        }

        private static String Write(Complex value)
        {
            return "float2(" + value.Real.ToString("0.0########", CultureInfo.InvariantCulture) + ", " + value.Imaginary.ToString("0.0########", CultureInfo.InvariantCulture) + ")";
        }
    }
}
