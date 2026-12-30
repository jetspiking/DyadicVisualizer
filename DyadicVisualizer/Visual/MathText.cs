using System;
using System.Globalization;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>
    /// Small formula typesetter. "~" switches italics on and off, "^{...}" raises and "_{...}" lowers,
    /// so "~f~ = 2^{8}" comes out the way it looks in a textbook. An italic c has the colour of c.
    /// </summary>
    public sealed class MathText
    {
        private readonly SKFont _upright;
        private readonly SKFont _italic;
        private readonly SKPaint _paint;

        public MathText()
        {
            _upright = Create(false);
            _italic = Create(true);
            _paint = new SKPaint();
            _paint.IsAntialias = true;
        }

        private static SKFont Create(Boolean italic)
        {
            SKFont font = new SKFont(Typefaces.Math(italic), 14.0f);
            font.Edging = SKFontEdging.Antialias;
            font.Subpixel = true;
            return font;
        }

        /// <summary>A power of two with a proper minus sign.</summary>
        public static String PowerOfTwo(Int32 exponent)
        {
            return "2^{" + exponent.ToString(CultureInfo.InvariantCulture).Replace('-', '\u2212') + "}";
        }

        public Single Measure(String text, Single size)
        {
            return Run(null, text, 0.0f, 0.0f, size);
        }

        /// <summary>Draws a formula and returns its width.</summary>
        public Single Draw(SKCanvas canvas, String text, Single x, Single y, Single size, SKColor color, SKTextAlign align)
        {
            Single width = Measure(text, size);
            Single start = align == SKTextAlign.Left ? x : align == SKTextAlign.Center ? x - width * 0.5f : x - width;
            _paint.Color = color;
            Run(canvas, text, start, y, size);
            return width;
        }

        /// <summary>Draws the same digit centred on many places at once, which is far cheaper than one text each.</summary>
        public void DrawDigits(SKCanvas canvas, Char digit, SKPoint[] places, Int32 count, Single size, SKColor color)
        {
            if (count == 0)
            {
                return;
            }

            _upright.Size = size;
            UInt16 glyph = _upright.GetGlyph(digit);
            Single half = _upright.MeasureText(digit == '0' ? "0" : "1") * 0.5f;
            using SKTextBlobBuilder builder = new SKTextBlobBuilder();
            SKPositionedRunBuffer run = builder.AllocatePositionedRun(_upright, count);
            for (Int32 i = 0; i < count; i++)
            {
                run.Glyphs[i] = glyph;
                run.Positions[i] = new SKPoint(places[i].X - half, places[i].Y);
            }

            using SKTextBlob? blob = builder.Build();
            if (blob != null)
            {
                _paint.Color = color;
                canvas.DrawText(blob, 0.0f, 0.0f, _paint);
            }
        }

        private Single Run(SKCanvas? canvas, String text, Single x, Single y, Single size)
        {
            Single start = x;
            Boolean italic = false;
            Int32 script = 0;
            Int32 from = 0;
            for (Int32 i = 0; i <= text.Length; i++)
            {
                Boolean opens = i + 1 < text.Length && (text[i] == '^' || text[i] == '_') && text[i + 1] == '{';
                Boolean closes = i < text.Length && text[i] == '}' && script != 0;
                Boolean slants = i < text.Length && text[i] == '~';
                if (i < text.Length && !opens && !closes && !slants)
                {
                    continue;
                }

                if (i > from)
                {
                    x += Piece(canvas, text.Substring(from, i - from), x, y, size, italic, script);
                }

                if (opens)
                {
                    script = text[i] == '^' ? 1 : -1;
                    i++;
                }
                else if (closes)
                {
                    script = 0;
                }
                else if (slants)
                {
                    italic = !italic;
                }

                from = i + 1;
            }

            return x - start;
        }

        private Single Piece(SKCanvas? canvas, String text, Single x, Single y, Single size, Boolean italic, Int32 script)
        {
            SKFont font = italic ? _italic : _upright;
            font.Size = script == 0 ? size : size * 0.66f;
            Single lift = script > 0 ? size * 0.38f : script < 0 ? -size * 0.16f : 0.0f;
            Int32 at = italic ? text.IndexOf('c') : -1;
            canvas?.DrawText(text, x, y - lift, SKTextAlign.Left, font, _paint);
            if (canvas != null && at >= 0)
            {
                SKColor color = _paint.Color;
                _paint.Color = Palette.Place;
                canvas.DrawText("c", x + font.MeasureText(text.Substring(0, at)), y - lift, SKTextAlign.Left, font, _paint);
                _paint.Color = color;
            }

            return font.MeasureText(text) + (script == 0 ? 0.0f : size * 0.05f);
        }
    }
}
