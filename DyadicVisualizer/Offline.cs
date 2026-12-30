using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Bitwave.Audio;
using Bitwave.Visual;
using NAudio.Wave;
using SkiaSharp;

namespace Bitwave
{
    /// <summary>
    /// Runs without a window: "--wav out.wav [song]" writes the sound,
    /// "--png out.png seconds [width height] [song]" writes one picture of the stage.
    /// A song is a file, or "endless:7:3" for song 3 of number 7. With "endless:7:3:z^3 + c:z^2 + c" that song follows
    /// other formulas, the first for the set and the second for the one inside. Without a song it is "endless:1:1".
    /// </summary>
    public static class Offline
    {
        public static Int32 Run(String[] args)
        {
            try
            {
                switch (args[0])
                {
                    case "--wav" when args.Length >= 2:
                        WriteSound(args[1], args.Length > 2 ? args[2] : null, args.Length > 3 ? Int32.Parse(args[3], CultureInfo.InvariantCulture) : 8);
                        return 0;
                    case "--png" when args.Length >= 3:
                        WritePicture(
                            args[1],
                            Double.Parse(args[2], CultureInfo.InvariantCulture),
                            args.Length > 4 ? Int32.Parse(args[3], CultureInfo.InvariantCulture) : 1280,
                            args.Length > 4 ? Int32.Parse(args[4], CultureInfo.InvariantCulture) : 736,
                            args.Length > 5 ? args[5] : null);
                        return 0;
                    default:
                        Console.WriteLine("Use --wav out.wav [song] or --png out.png seconds [width height] [song].");
                        return 1;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                return 1;
            }
        }

        private static ISoundSource Open(String? song)
        {
            return song switch
            {
                null => OpenEndless(new String[] { "endless", "1", "1" }),
                _ when song.StartsWith("endless:", StringComparison.Ordinal) => OpenEndless(song.Split(':')),
                _ => new SongFile(song)
            };
        }

        private static EndlessTrack OpenEndless(String[] parts)
        {
            SongRules rules = parts.Length < 4 ? SongRules.Plain : SongRules.Read(parts[3], parts.Length > 4 ? parts[4] : "z^2 + c");
            return new EndlessTrack(Int64.Parse(parts[1], CultureInfo.InvariantCulture), Int64.Parse(parts[2], CultureInfo.InvariantCulture) - 1, 180.0, rules);
        }

        private static void WriteSound(String path, String? song, Int32 toneExponent)
        {
            using ISoundSource source = Open(song);
            if (source is SongFile file)
            {
                file.ToneExponent = toneExponent;
            }

            using WaveFileWriter writer = new WaveFileWriter(path, new WaveFormat(Bits.SampleRate, 16, 2));
            Single[] left = new Single[Bits.BlockSize];
            Single[] right = new Single[Bits.BlockSize];
            Stopwatch watch = Stopwatch.StartNew();
            Single peak = 0.0f;
            String title = source.Now.Title;
            while (!source.Ended)
            {
                source.Render(left, right, Bits.AllBits);
                if (source.Now.Title != title)
                {
                    break;
                }

                for (Int32 i = 0; i < Bits.BlockSize; i++)
                {
                    peak = Math.Max(peak, Math.Max(Math.Abs(left[i]), Math.Abs(right[i])));
                    writer.WriteSample(Math.Clamp(left[i], -1.0f, 1.0f));
                    writer.WriteSample(Math.Clamp(right[i], -1.0f, 1.0f));
                }
            }

            Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "peak {0:0.000}, {1:0.0} s of sound in {2:0.0} s", peak, source.Position, watch.Elapsed.TotalSeconds));
            if (source is IStemLevels track)
            {
                for (Int32 i = 0; i < track.StemNames.Length; i++)
                {
                    Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0,-15} {1,6:0.0} dB", track.StemNames[i], 20.0 * Math.Log10(track.StemLevel(i) + 1e-9)));
                }
            }
        }

        private static void WritePicture(String path, Double seconds, Int32 width, Int32 height, String? song)
        {
            AudioEngine engine = new AudioEngine(Open(song));
            Double lead = Math.Min(seconds, 5.0);
            engine.Seek(seconds - lead);
            engine.IsPlaying = true;
            Int32 samples = (Int32)(lead * Bits.SampleRate) / Bits.RowSize * Bits.RowSize;
            Single[] buffer = new Single[Bits.RowSize * 2];
            Rotors rotors = new Rotors();
            BitMotion motion = new BitMotion();
            for (Int32 done = 0; done < samples; done += Bits.RowSize)
            {
                engine.Read(buffer, 0, buffer.Length);
                rotors.Advance(engine.Timeline, engine.Timeline.Last);
                motion.Update(engine.Timeline, engine.Timeline.Last - 1);
            }

            StageFrame frame = new StageFrame();
            frame.Width = width;
            frame.Height = height;
            frame.Mask = engine.Mask;
            frame.Fill(engine.Timeline, engine.Timeline.Last - 0.5, engine.Source.Voices);
            frame.Read(rotors, motion, engine.Timeline.Last - 0.5);
            StageRow heard = engine.Timeline.At(engine.Timeline.Last - 1);
            frame.Orbit = new OrbitTracker().Update(heard.Now?.Orbits, frame.Place, heard.Position, 10.0);
            using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            new StageRenderer().Draw(surface.Canvas, frame);
            using SKImage image = surface.Snapshot();
            using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
            using FileStream file = File.Create(path);
            data.SaveTo(file);
            engine.Dispose();
        }
    }
}
