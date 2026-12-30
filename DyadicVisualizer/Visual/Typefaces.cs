using System;
using System.IO;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>The letters on the page. A browser has no typefaces of its own for this, so there they come with the program.</summary>
    public static class Typefaces
    {
        public static SKTypeface Math(Boolean italic)
        {
            SKFontStyle style = italic ? SKFontStyle.Italic : SKFontStyle.Normal;
            return Own(italic ? "math-italic.otf" : "math.otf")
                ?? SKTypeface.FromFamilyName("Cambria", style)
                ?? SKTypeface.FromFamilyName("Georgia", style)
                ?? SKTypeface.Default;
        }

        public static SKTypeface Label()
        {
            return Own("label.ttf") ?? SKTypeface.FromFamilyName("Bahnschrift") ?? SKTypeface.Default;
        }

        private static SKTypeface? Own(String name)
        {
            using Stream? stream = typeof(Typefaces).Assembly.GetManifestResourceStream(name);
            return stream == null ? null : SKTypeface.FromStream(stream);
        }
    }
}
