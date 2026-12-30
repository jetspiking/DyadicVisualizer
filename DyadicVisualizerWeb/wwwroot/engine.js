// The worker: runs the C# engine, keeps the sound a little ahead and draws the picture. No music is made in this file.
import { dotnet } from './_framework/dotnet.js';

const Rate = 65536;
const Slice = 1024;
const Ahead = 2.5 * Rate;

let speaker, canvas, gl, sizes;
let made = 0, played = 0, start = null, epoch = null, heard = 0, late = 0, running = false;
let waiting = [], run = 0, base = 0, shown = '', dirty = true, called = false, hidden = false;

// The large files of the published website are packed, and unpacked here. That way it does not matter how the server is set up.
const net = await dotnet.withResourceLoader((type, name, uri) => type === 'dotnetwasm' || type === 'assembly' ? unpack(uri) : undefined).create();

async function unpack(uri) {
    const packed = await fetch(uri + '.packed');
    if (!packed.ok) {
        return fetch(uri);
    }

    return new Response(packed.body.pipeThrough(new DecompressionStream('gzip')), { headers: { 'Content-Type': 'application/wasm' } });
}

net.setModuleImports('engine', {
    now: () => Date.now() - new Date().getTimezoneOffset() * 60000,
    speak: view => {
        const slice = new Float32Array(view.slice().buffer);
        made += Slice;
        if (speaker) {
            speaker.postMessage(slice, [slice.buffer]);
        } else {
            waiting.push(slice);
        }
    }
});

const site = (await net.getAssemblyExports(net.getConfig().mainAssemblyName)).Bitwave.Web.Site;

// The time in milliseconds, as fine as the browser gives it and the same here as for the speaker.
function now() {
    const away = Date.now() - performance.now();
    epoch = epoch === null || Math.abs(away - epoch) > 50 ? away : epoch + (away - epoch) * 0.02;
    return epoch + performance.now();
}

// The speaker says how far it was at what time. It moves in jumps and its messages can be late, so this follows evenly.
function follow(count, at) {
    const began = base + count - at * Rate / 1000;
    start = start === null || Math.abs(began - start) > Rate / 8 ? began : start + (began - start) * 0.05;
}

function reached() {
    return start === null || !running ? played : Math.min(start + now() * Rate / 1000, made);
}

// The sample that is heard now. It never goes back.
function hear() {
    if (start !== null && running) {
        heard = Math.max(heard, reached() - late);
    }

    return heard;
}

function fill(most) {
    const until = reached() + Ahead;
    for (let i = 0; i < most && made < until; i++) {
        site.Play(1);
    }
}

// What is needed later gets the time that is left, but only while enough sound is ready.
let worked = 0;
function work(until) {
    while (made - reached() > Ahead * 0.8 && (performance.now() < until || performance.now() - worked > 250) && site.Work()) {
        worked = performance.now();
    }
}

// Sixty pictures per second are enough. A faster screen gets one picture for every two or more refreshes.
let refresh = 1000 / 60, every = 1, skipped = 0, more = 0, tick = 0, last = 0, cost = 0, slow = 0, idle = true;
const gaps = [];
function draw(time) {
    const gap = time - tick;
    tick = time;

    // How fast the screen is only shows when there was nothing to draw, or when it is clearly faster than thought.
    if (gap > 2 && gap < 40 && (idle || gap < refresh * 0.8) && gaps.push(gap) >= 60) {
        gaps.sort((a, b) => a - b);
        refresh = gaps[30];
        gaps.length = 0;
        every = Math.max(1, Math.floor(17.2 / refresh));
    }

    idle = true;
    if (++skipped < every + more) {
        requestAnimationFrame(draw);
        return;
    }

    skipped = 0;
    if (!running && !dirty) {
        last = time;
        requestAnimationFrame(draw);
        return;
    }

    dirty = idle = false;
    const begin = performance.now(), wanted = (every + more) * refresh;
    if (running) {
        fill(made - reached() < Ahead * 0.6 ? 4 : 2);
    }

    show((time - last) / 1000);
    cost += (performance.now() - begin - cost) * 0.1;
    adapt(time - last, wanted);
    last = time;
    work(begin + wanted * 0.6);

    // Some browsers let pictures go before everything else. Then nothing else would get a turn when they take long.
    if (cost > wanted * 0.7) {
        setTimeout(() => requestAnimationFrame(draw), 0);
    } else {
        requestAnimationFrame(draw);
    }
}

function show(elapsed) {
    const state = site.Draw(hear(), elapsed);
    if (state !== shown) {
        if (state.split('|')[0] !== shown.split('|')[0]) {
            // Something else may have kept the computer busy. Every song tries again.
            more = 0;
            if (sizes.share < 1) {
                sizes.share = Math.min(1, sizes.share * 1.25);
                resize();
            }
        }

        shown = state;
        postMessage({ state });
    }
}

// On a slow computer the picture gets fewer pixels, and only after that there are fewer pictures.
function adapt(frame, wanted) {
    slow = (frame > wanted * 1.4 || cost > wanted * 0.8) && frame < 200 ? slow + 1 : Math.max(0, slow - 0.25);
    if (slow < 40) {
        return;
    }

    slow = 0;
    if ((every + more + 1) * refresh < 21) {
        more++;
    } else if (sizes.share > 0.5) {
        sizes.share *= 0.8;
        resize();
    } else if ((every + more + 1) * refresh < 45) {
        more++;
    }
}

function resize() {
    const zoom = sizes.zoom * sizes.share;
    canvas.width = Math.max(1, Math.round(sizes.width * zoom));
    canvas.height = Math.max(1, Math.round(sizes.height * zoom));
    site.Resize(canvas.width, canvas.height, zoom);
    dirty = true;
}

const tasks = {
    open(data) {
        const GL = net.Module.GL;
        const context = GL.createContext(data.canvas, { majorVersion: 2, minorVersion: 0, alpha: false, antialias: false, depth: false, stencil: true, premultipliedAlpha: true, powerPreference: 'high-performance' });
        if (!context) {
            postMessage({ failed: true });
            return;
        }

        GL.makeContextCurrent(context);
        canvas = data.canvas;
        gl = GL.currentContext.GLctx;
        sizes = { ...data.size, share: 1 };
        site.Room(gl.getParameter(gl.MAX_FRAGMENT_UNIFORM_VECTORS));
        tell(site.Open(data.length, data.formula, data.inner));
        fill(24);
        resize();

        // The first pictures take longest. They come before the play button does.
        site.Draw(made, 0.02);
        heard = made;
        show(0.02);
        heard = 0;
        gl.finish();
        postMessage({ open: true });
        requestAnimationFrame(draw);
        rest();
    },
    speaker(data) {
        speaker = data.port;
        speaker.onmessage = event => {
            if (event.data.run !== run) {
                return;
            }

            played = base + event.data.played;
            follow(event.data.played, event.data.at);
            fill(4);

            // A hidden page draws nothing, so the work for later is done here.
            if (hidden) {
                work(performance.now() + 40);
            }
        };
        for (const slice of waiting) {
            speaker.postMessage(slice, [slice.buffer]);
        }

        waiting = [];
    },
    run(data) {
        running = data.on;
        late = data.late * Rate;
        start = null;
    },

    // The old song plays on until the new one is ready.
    next() {
        if (!called) {
            called = true;
            setTimeout(call, 0);
        }
    },
    formula(data) {
        const problem = site.Take(data.formula, data.inner);
        tell(problem);
        if (!problem) {
            warm(0);
        }
    },
    song(data) {
        const before = site.Formulas(), problem = site.Ask(data.text, data.whole);
        if (problem) {
            postMessage({ note: problem });
        } else if (site.Formulas() !== before) {
            tell('');
            warm(0);
        } else {
            tasks.next();
        }
    },
    push: data => site.Push(data.part),
    hidden(data) {
        hidden = data.on;
    },
    stay: data => site.Stay(data.on),
    size(data) {
        if (gl) {
            sizes = { ...data.size, share: sizes.share };
            resize();
        }
    },
    hover(data) {
        const column = site.Hover(data.x, data.y);
        postMessage({ hover: column });
        if (data.press && column >= 0) {
            site.Switch(column);
        }

        dirty = true;
    }
};

function tell(problem) {
    postMessage(problem ? { problem } : { formulas: site.Formulas().split('|') });
}

// Every new shader stops this thread for a moment, so there has to be enough sound to get through that.
function warm(which) {
    fill(200);
    if (which < 3) {
        site.Warm(which);
        gl.finish();
        setTimeout(warm, 0, which + 1);
    } else {
        tasks.next();
    }
}

function call() {
    if (!site.Call()) {
        setTimeout(call, 0);
        return;
    }

    called = false;
    speaker?.postMessage({ clear: ++run });
    waiting = [];
    base = played = heard = made;
    start = null;
    site.Next();
    fill(8);
    dirty = true;
}

// Before the first click there is no sound to keep going, so everything that can be made ahead is made now.
function rest() {
    fill(4);
    const busy = site.Work();
    if (!running && (busy || made - played < Ahead)) {
        setTimeout(rest, 0);
    }
}

onmessage = event => tasks[event.data.task](event.data);
postMessage({ ready: true });
