# Dyadic Visualizer

Music and visuals generated from the Mandelbrot set.

![Dyadic Visualizer](Readme/Overview.png)

It runs in the browser at [jetspiking.com/visualizer](https://jetspiking.com/visualizer/index.html).

## How it works

- **Sound:** every point *c* of the Mandelbrot set has its own shape, the Julia set of *c*. A note is a point that runs around the outline of that shape. 256 rounds per second is a tone of 256 Hz. Up and down is the left speaker, sideways the right one. Nothing is recorded, every sound is calculated.
- **Melody:** repeating z² + c visits a number of points in a fixed order. That order is the melody.
- **Rhythm:** the outside angle of a place in the set, written in binary, gives the rhythm.
- **Tempo:** the closer to the edge of a bulb, the slower the song.
- **Key:** the root note follows from the place on the edge of the set. A song from above the x-axis is minor, one from below it is major. The lower half of the set is the mirror image of the upper half, and a minor chord with its steps mirrored is a major chord.
- **Songs:** every song follows from one number. On the website that is the date and time at which it starts, for example `29 Dec 2026, 22:43:45`. The same number gives the same song again.
- **Light bars:** a frequency is a 16-bit number. One octave up moves its bits one place to the left.

The chords and notes that belong to a key, the basic drum patterns and the parts of a song are rules of the program and do not come from the set.

Other formulas are possible as well, such as z³ + c.

## Building

Requires the .NET 10 SDK, and the workload for WebAssembly for the website:

```
dotnet workload install wasm-tools
```

Open `DyadicVisualizer.sln` in Visual Studio, or build it with `dotnet build`. The solution has two projects.

**DyadicVisualizer** is the program for Windows. It can also open an audio file and rebuild it from tones on the same 16-bit grid.

```
dotnet run --project DyadicVisualizer -c Release
```

**DyadicVisualizerWeb** is the website. It uses the same C# code, compiled to WebAssembly.

```
dotnet run --project DyadicVisualizerWeb -c Release
```

To put it on a web server, publish it. The folder `wwwroot` in the output is the complete website, and works on any server for static files.

```
dotnet publish DyadicVisualizerWeb -c Release
```

## License

MIT. The fonts in `DyadicVisualizerWeb/Fonts` have their own licenses, which are in the same folder.
