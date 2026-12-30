using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Bitwave.Audio;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>
    /// Draws a StageFrame on any Skia canvas. One page, one equation: the map says which c, c gives the curve, a point
    /// on the curve gives the sound, and the binary frequencies below say how fast each point runs.
    /// </summary>
    public sealed class StageRenderer
    {
        private readonly SKRuntimeEffect _effect;
        private readonly LabelText _label;
        private readonly MathText _math;
        private readonly MatrixPainter _matrix;
        private readonly MatrixPlace _place;
        private readonly MapPainter _map;
        private readonly CurvePainter _curve;
        private readonly PlaneShader _planes;
        private readonly SKPaint _shaderPaint;

        public StageRenderer()
        {
            using Stream stream = typeof(StageRenderer).Assembly.GetManifestResourceStream("Stage.sksl")
                ?? throw new InvalidOperationException("The stage shader is missing from the build.");
            using StreamReader reader = new StreamReader(stream);
            _effect = SKRuntimeEffect.CreateShader(reader.ReadToEnd(), out String errors)
                ?? throw new InvalidOperationException("The stage shader does not compile: " + errors);
            _shaderPaint = new SKPaint();
            _math = new MathText();
            _label = new LabelText();
            GlowBatch glow = new GlowBatch();
            _planes = new PlaneShader();
            _matrix = new MatrixPainter(_math, _label, glow);
            _place = new MatrixPlace();
            _map = new MapPainter(_planes, _math, glow);
            _curve = new CurvePainter(_planes, _math, glow);
        }

        public void Draw(SKCanvas canvas, StageFrame frame)
        {
            StageLayout layout = new StageLayout(frame.Width, frame.Height);
            Single s = layout.Scale;
            canvas.Clear(new SKColor(0x05, 0x05, 0x04));
            _map.Draw(canvas, frame, layout);
            _curve.Draw(canvas, frame, layout);
            DrawLights(canvas, frame, layout, layout.RowsTop - 14.0f * s, layout.RowsTop + 6.0f * s);
            DrawMatrix(canvas, frame, layout);
            DrawBarLabels(canvas, frame, layout);
            _label.Draw(canvas, frame.Note, 28.0f * s, 32.0f * s, 13.0f * s, Palette.Ink, SKTextAlign.Left);
        }

        /// <summary>
        /// Draws a few pixels of the map, the curve or the inner set of these formulas. After that the graphics chip has the
        /// shader ready, and the first picture of a song does not have to wait for it.
        /// </summary>
        public void Warm(SKCanvas canvas, SongRules rules, Int32 which)
        {
            StageLayout layout = new StageLayout(1280.0f, 736.0f);
            SKRect area = SKRect.Create(4.0f, 4.0f);
            OrbitPoint heart = rules.Set.Heart;
            PlaneWindow window = new PlaneWindow(2.0f, 2.0f, heart.C, rules.Set.Span / layout.MapSize, 0.0);
            switch (which)
            {
                case 0:
                    _planes.DrawMap(canvas, area, window, rules.Set, heart, heart.C, 1, 0.0f, 160, 0.0f, layout);
                    break;
                case 1:
                    _planes.DrawJulia(canvas, area, window, rules.Set, heart.C, 0.0f, layout, new Single[PlaneShader.Voices * 4], 0.0f, 0.0f);
                    break;
                default:
                    _planes.DrawInner(canvas, area, window, rules.Inner.Set, new Complex[] { heart.C, Complex.One, 0.0, 0.0, 0.0, 0.0, 0.0 }, 0.01f, 0.0f, layout);
                    break;
            }
        }

        private void DrawLights(SKCanvas canvas, StageFrame frame, StageLayout layout, Single fadeTop, Single fadeEnd)
        {
            SKImageInfo info = new SKImageInfo(Bits.Count, StageFrame.HistoryRows, SKColorType.Rgba8888, SKAlphaType.Opaque);
            GCHandle handle = GCHandle.Alloc(frame.Texture, GCHandleType.Pinned);
            SKImage image;
            try
            {
                image = SKImage.FromPixelCopy(info, handle.AddrOfPinnedObject(), info.RowBytes);
            }
            finally
            {
                handle.Free();
            }

            Single[] on = new Single[Bits.Count];
            for (Int32 c = 0; c < on.Length; c++)
            {
                on[c] = (frame.Mask & Bits.ColumnBit(c)) != 0 ? (c == frame.HoverColumn ? 2.4f : 1.0f) : 0.0f;
            }

            using (image)
            using (SKShader rows = image.ToRawShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)))
            {
                SKRuntimeEffectUniforms uniforms = new SKRuntimeEffectUniforms(_effect);
                uniforms["uSize"] = new Single[] { frame.Width, frame.Height };
                uniforms["uLeft"] = layout.Left;
                uniforms["uStep"] = layout.Step;
                uniforms["uGap"] = layout.Gap;
                uniforms["uTop"] = layout.BarTop;
                uniforms["uBase"] = layout.BarBase;
                uniforms["uHorizon"] = layout.Horizon;
                uniforms["uFlow"] = frame.Flow;
                uniforms["uPulse"] = frame.Pulse;
                uniforms["uFade"] = new Single[] { fadeTop, fadeEnd };
                uniforms["uOn"] = on;
                SKRuntimeEffectChildren children = new SKRuntimeEffectChildren(_effect);
                children["uRows"] = rows;
                using SKShader shader = _effect.ToShader(uniforms, children);
                _shaderPaint.Shader = shader;
                canvas.DrawRect(0.0f, fadeTop, frame.Width, frame.Height - fadeTop, _shaderPaint);
                _shaderPaint.Shader = null;
            }
        }

        /// <summary>Bits times powers of two equals frequencies: one matrix row per voice.</summary>
        private void DrawMatrix(SKCanvas canvas, StageFrame frame, StageLayout layout)
        {
            Single s = layout.Scale;
            for (Int32 c = 0; c < Bits.Count; c++)
            {
                _place.Columns[c] = layout.ColumnX(c);
            }

            _place.Scale = s;
            _place.Top = layout.RowsTop;
            _place.RowHeight = layout.RowHeight;
            _place.DigitSize = 14.0f * s;
            _place.NamesRight = layout.Left - 16.0f * s;
            _place.MatrixLeft = layout.Left - 2.0f * s;
            _place.MatrixRight = layout.Right + 2.0f * s;
            _place.ResultLeft = layout.ResultLeft;
            _place.ResultRight = layout.ResultRight;
            _place.OperationsLeft = layout.ResultRight + 9.0f * s;
            _place.HasOperations = !layout.Upright;
            _place.UnitY = layout.LabelY;
            _matrix.Draw(canvas, frame, _place);
        }

        private void DrawBarLabels(SKCanvas canvas, StageFrame frame, StageLayout layout)
        {
            Single s = layout.Scale;
            for (Int32 c = 0; c < Bits.Count; c++)
            {
                Boolean enabled = (frame.Mask & Bits.ColumnBit(c)) != 0;
                Boolean lit = false;
                for (Int32 v = 0; v < Bits.VoiceRows; v++)
                {
                    lit |= frame.Levels[v] > 0.08f && (frame.Words[v] & Bits.ColumnBit(c)) != 0;
                }

                SKColor color = !enabled ? Palette.Faint : lit || c == frame.HoverColumn ? Palette.Ink : Palette.Quiet;
                _math.Draw(canvas, MathText.PowerOfTwo(Bits.HighestExponent - c), layout.ColumnX(c), layout.LabelY, layout.LabelSize, color, SKTextAlign.Center);
            }
        }
    }
}
