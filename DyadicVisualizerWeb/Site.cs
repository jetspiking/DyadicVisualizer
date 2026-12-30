using System;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Bitwave.Audio;
using Bitwave.Visual;
using SkiaSharp;

namespace Bitwave.Web
{
    /// <summary>
    /// The same music and the same picture as the program, for a page in a browser. The page asks for sound a little ahead
    /// of what is heard and for a picture of what is heard now. Everything runs on one thread, away from the page.
    /// </summary>
    [SupportedOSPlatform("browser")]
    public static partial class Site
    {
        private static readonly Single[] Left = new Single[Bits.BlockSize];
        private static readonly Single[] Right = new Single[Bits.BlockSize];
        private static readonly Single[] Sound = new Single[Bits.RowSize * 2];
        private static readonly Timeline Rows = new Timeline();
        private static readonly StageFrame Frame = new StageFrame();
        private static Rotors _rotors = new Rotors();
        private static BitMotion _motion = new BitMotion();
        private static OrbitTracker _orbits = new OrbitTracker();
        private static EndlessTrack? _track;
        private static SongRules _rules = SongRules.Plain;
        private static StageRenderer? _renderer;
        private static GRContext? _graphics;
        private static GRBackendRenderTarget? _target;
        private static SKSurface? _surface;
        private static Int64 _rendered;
        private static Double _heard;
        private static Double _zoom = 1.0;
        private static UInt16 _mask = Bits.AllBits;
        private static Int32 _hover = -1;
        private static Boolean _warm;

        public static void Main()
        {
        }

        /// <summary>The date and time on the clock of the visitor, in milliseconds since 1970.</summary>
        [JSImport("now", "engine")]
        private static partial Double Now();

        /// <summary>One slice of sound, first left and then right. The numbers go over as they are, 32 bits each.</summary>
        [JSImport("speak", "engine")]
        private static partial void Speak([JSMarshalAs<JSType.MemoryView>] Span<Int32> samples);

        /// <summary>The date and time at which a song starts, written as one number: year, month, day, hours, minutes and seconds.</summary>
        private static Int64 Seed(Double secondsAhead)
        {
            Double waiting = (_rendered - _heard) / Bits.SampleRate;
            DateTime start = DateTime.UnixEpoch.AddMilliseconds(Now()).AddSeconds(secondsAhead + waiting);
            return Int64.Parse(start.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        /// <summary>Starts with a song of this moment. Says what is wrong with the formulas, and then starts with z^2 + c.</summary>
        [JSExport]
        public static String Open(Double songSeconds, String formula, String inner)
        {
            String problem = Read(formula, inner);
            _track = new EndlessTrack(new Func<Double, Int64>(Seed), songSeconds, _rules);
            return problem;
        }

        /// <summary>Other formulas for the next songs. Says what is wrong with them, or nothing.</summary>
        [JSExport]
        public static String Take(String formula, String inner)
        {
            String problem = Read(formula, inner);
            if (problem.Length == 0)
            {
                _track!.Rules = _rules;
                _track.Ask(null);
            }

            return problem;
        }

        /// <summary>
        /// The next song is the one that this text stands for. A whole text without formulas means those of z^2 + c, and
        /// otherwise they stay as they are. Says what is wrong, or nothing.
        /// </summary>
        [JSExport]
        public static String Ask(String text, Boolean whole)
        {
            SongName? name = SongName.Read(text);
            if (name == null)
            {
                return "Not a date and time";
            }

            String problem = whole || name.Formula != null ? Read(name.Formula ?? "", name.Inner ?? "") : "";
            if (problem.Length == 0)
            {
                _track!.Rules = _rules;
                _track.Ask(name);
            }

            return problem;
        }

        private static String Read(String formula, String inner)
        {
            try
            {
                SongRules rules = SongRules.Read(formula, inner);
                if (SongRules.Show(rules.Set) != SongRules.Show(_rules.Set) || SongRules.Show(rules.Inner.Set) != SongRules.Show(_rules.Inner.Set))
                {
                    _rules = rules;
                }

                return "";
            }
            catch (FormulaException problem)
            {
                return problem.Message;
            }
        }

        /// <summary>The two formulas as they are written by hand, with a line between them.</summary>
        [JSExport]
        public static String Formulas()
        {
            return SongRules.Show(_rules.Set) + "|" + SongRules.Show(_rules.Inner.Set);
        }

        /// <summary>
        /// Gets one of the three shaders of the new formulas ready, while the old song plays on. For a browser that can take
        /// a second.
        /// </summary>
        [JSExport]
        public static void Warm(Int32 which)
        {
            using SKSurface? small = _graphics == null ? null : SKSurface.Create(_graphics, true, new SKImageInfo(4, 4, SKColorType.Rgba8888, SKAlphaType.Premul));
            if (small != null)
            {
                _renderer!.Warm(small.Canvas, _rules, which);
                small.Flush(true);
                _graphics!.ResetContext();
            }
        }

        /// <summary>Makes the next slices of sound and hands them over one by one.</summary>
        [JSExport]
        public static void Play(Int32 slices)
        {
            EndlessTrack track = _track!;
            for (Int32 slice = 0; slice < slices; slice++)
            {
                for (Int32 at = 0; at < Bits.RowSize; at += Bits.BlockSize)
                {
                    track.Render(Left, Right, _mask);
                    Left.CopyTo(Sound, at);
                    Right.CopyTo(Sound, Bits.RowSize + at);
                }

                _rendered += Bits.RowSize;
                Int64 index = _rendered / Bits.RowSize;
                StageRow row = Rows.Begin(index);
                track.Capture(row, _mask);
                row.Now = track.Now;
                Rows.Publish(index);
                Speak(MemoryMarshal.Cast<Single, Int32>(Sound.AsSpan()));
            }
        }

        /// <summary>Works on what is needed later. Says whether there was anything to do.</summary>
        [JSExport]
        public static Boolean Work()
        {
            return Ahead.Work();
        }

        /// <summary>
        /// Calls in a song of this moment and works on it for a bit, while the old one plays on. Says whether it is ready.
        /// </summary>
        [JSExport]
        public static Boolean Call()
        {
            // The song starts as soon as it is there, so what is still waiting to be heard does not count.
            Int64 rendered = _rendered;
            _rendered = (Int64)_heard;
            Boolean ready = _track!.Call();
            _rendered = rendered;
            return ready || (!Ahead.Work() && _track.Call());
        }

        /// <summary>Goes to the song that was called in. What was made but not heard yet is dropped by the page.</summary>
        [JSExport]
        public static void Next()
        {
            _heard = _rendered;
            _track!.Skip(1);
        }

        [JSExport]
        public static void Push(Int32 part)
        {
            _track!.Push((Stage)part);
        }

        [JSExport]
        public static void Stay(Boolean stay)
        {
            _track!.Stay = stay;
        }

        [JSExport]
        public static void Length(Double seconds)
        {
            _track!.LengthSeconds = seconds;
        }

        /// <summary>The light bar under the pointer, or -1.</summary>
        [JSExport]
        public static Int32 Hover(Double x, Double y)
        {
            _hover = Frame.Width < 1.0f ? -1 : new StageLayout(Frame.Width, Frame.Height).ColumnAt(x, y);
            return _hover;
        }

        [JSExport]
        public static void Switch(Int32 column)
        {
            _mask = (UInt16)(_mask ^ Bits.ColumnBit(column));
        }

        /// <summary>How many numbers a shader can hold here, in groups of four.</summary>
        [JSExport]
        public static void Room(Int32 numbers)
        {
            PlaneShader.Fit(numbers);
        }

        /// <summary>The page got another size. Zoom is the number of pixels in one unit of the page.</summary>
        [JSExport]
        public static void Resize(Int32 width, Int32 height, Double zoom)
        {
            _zoom = zoom;
            _renderer ??= new StageRenderer();
            _graphics ??= GRContext.CreateGl(GRGlInterface.Create());
            _surface?.Dispose();
            _target?.Dispose();
            _target = new GRBackendRenderTarget(width, height, 0, 8, new GRGlFramebufferInfo(0, SKColorType.Rgba8888.ToGlSizedFormat()));
            _surface = SKSurface.Create(_graphics, _target, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);
            Frame.Width = (Single)(width / zoom);
            Frame.Height = (Single)(height / zoom);
        }

        /// <summary>
        /// Draws the moment that is heard now, as a number of samples since the start. Gives what the page has to show:
        /// the name of the song, where it is, where it ends, which part it is in and which part comes next.
        /// </summary>
        [JSExport]
        public static String Draw(Double heard, Double elapsed)
        {
            _heard = heard;
            Double row = heard / Bits.RowSize;
            Int64 whole = (Int64)Math.Floor(row);
            StageRow now = Rows.At(whole);
            NowPlaying song = now.Now ?? _track!.Now;
            Frame.Mask = _mask;
            Frame.HoverColumn = _hover;
            Frame.Fill(Rows, row, _track!.Voices);
            _rotors.Advance(Rows, row);
            _motion.Update(Rows, whole);
            Frame.Read(_rotors, _motion, row);
            Double position = now.Position;
            Double next = Rows.At(whole + 1).Position;
            position += next > position && next < position + 0.1 ? (next - position) * (row - whole) : 0.0;
            Frame.Orbit = _orbits.Update(song.Orbits, Frame.Place, position, Math.Min(0.1, elapsed));
            if (_surface != null)
            {
                if (!_warm && Frame.Orbit.Inner == 0.0f)
                {
                    // The browser takes a second to get each shader ready. That is better done now than in the middle of a song.
                    Frame.Orbit.Bulb = new Complex[] { Frame.Orbit.C, Complex.One, 0.0, 0.0, 0.0, 0.0, 0.0 };
                    Frame.Orbit.Inner = 0.004f;
                }

                _warm = true;
                SKCanvas canvas = _surface.Canvas;
                canvas.ResetMatrix();
                canvas.Scale((Single)_zoom);
                _renderer!.Draw(canvas, Frame);
                _surface.Flush(true);
                _graphics!.ResetContext();
            }

            Int32 part = song.PartAt(position);
            Int32 coming = part + 1 < song.Parts.Length ? (Int32)song.Parts[part + 1].Stage : -1;
            return String.Create(CultureInfo.InvariantCulture, $"{song.Name}|{position:0.0}|{song.Duration:0.0}|{(song.Parts.Length > 0 ? (Int32)song.Parts[part].Stage : -1)}|{coming}");
        }
    }
}
