// The page around the worker: the controls, and the one click that a browser wants before it makes any sound.
const root = document.documentElement;
const find = id => document.getElementById(id);
const picture = find('picture'), start = find('start'), bar = find('bar'), parts = [...find('parts').children];
const Stages = parts.length;
let sound = null, gain = null, on = false, awake = null, idle = 0;

function fail(text) {
    root.classList.add('failed');
    root.classList.remove('playing');
    find('problem').textContent = text;
    find('problem').hidden = false;
}

const size = () => {
    const box = picture.getBoundingClientRect();
    return { width: box.width, height: box.height, zoom: Math.min(devicePixelRatio || 1, 2) };
};

// Browsers only allow this kind of sound on a secure address.
if (!isSecureContext) {
    location.protocol = 'https:';
}

if (!picture.transferControlToOffscreen || !window.AudioWorkletNode) {
    fail('This browser is too old for this page. It needs a recent Chrome, Edge, Firefox or Safari 17.');
    throw new Error('OffscreenCanvas or AudioWorklet is missing.');
}

const worker = new Worker('engine.js', { type: 'module' });
const ask = (task, data = {}, move = []) => worker.postMessage({ task, ...data }, move);

worker.onerror = () => fail('The music engine did not start. Reload the page to try again.');
worker.onmessage = event => {
    const data = event.data;
    if (data.ready) {
        const canvas = picture.transferControlToOffscreen();
        ask('open', { canvas, size: size(), length: 180, formula, inner }, [canvas]);
    } else if (data.open) {
        start.disabled = false;
    } else if (data.failed) {
        fail('This page draws with WebGL 2, and that is switched off or missing here.');
    } else if (data.note) {
        note(data.note);
    } else if (data.formulas) {
        accept(...data.formulas);
    } else if (data.problem) {
        about.textContent = data.problem;
    } else if (data.hover !== undefined) {
        picture.style.cursor = data.hover < 0 ? '' : 'pointer';
    } else if (data.state) {
        show(data.state.split('|'));
    }
};

// The formulas are in the address as well, so a link brings them along.
const boxes = [find('formula'), find('inner')], about = find('about'), usual = boxes.map(box => box.value).join();
let [formula = '', inner = ''] = location.hash.slice(1).split('&').map(part => { try { return decodeURIComponent(part); } catch { return ''; } });

function accept(...texts) {
    boxes.forEach((box, i) => { box.value = texts[i]; });
    about.textContent = '';
    history.replaceState(null, '', texts.join() === usual ? location.pathname : '#' + texts.map(encodeURIComponent).join('&'));
}

find('formulas').onsubmit = event => {
    event.preventDefault();
    ask('formula', { formula: boxes[0].value, inner: boxes[1].value });
};
for (const each of boxes) {
    each.onfocus = () => boxes.forEach(box => box.classList.toggle('to', box === each));
}

for (const example of find('examples').children) {
    example.onclick = () => { boxes.find(box => box.classList.contains('to')).value = example.textContent; };
}

window.onhashchange = () => location.reload();

const time = seconds => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}`;

// The date and time of the song can be copied, and another one can be put in its place. Other formulas come along.
const date = find('date'), copy = find('copy'), clock = find('clock');
let name = '', asked = false, fresh = false, noted = 0, clocked = '';
const dated = () => name.split(';')[0];
const whole = () => date.selectionEnd - date.selectionStart === date.value.length;

function play(all) {
    asked = true;
    ask('song', { text: date.value, whole: all });
    date.blur();
}

function note(text) {
    asked = false;
    date.value = dated();
    clock.textContent = text;
    clearTimeout(noted);
    noted = setTimeout(() => { noted = 0; clock.textContent = clocked; }, 3000);
}

date.onfocus = () => { fresh = true; date.select(); };
date.onclick = () => { fresh && date.select(); fresh = false; };
date.onblur = () => { asked || (date.value = dated()); };
date.onpaste = () => { whole() && setTimeout(play, 0, true); };
date.onkeydown = event => { event.key === 'Enter' ? play(false) : event.key === 'Escape' && date.blur(); };
date.oncopy = event => {
    if (whole() && date.value === dated()) {
        event.clipboardData.setData('text/plain', name);
        event.preventDefault();
    }
};
copy.onclick = async () => {
    try {
        await navigator.clipboard.writeText(name);
        copy.classList.add('done');
        setTimeout(() => copy.classList.remove('done'), 1500);
    } catch {
        date.focus();
    }
};

function show([title, position, length, part, coming]) {
    if (title !== name || asked && position < 0.5) {
        name = title;
        const text = dated();
        if (asked || document.activeElement !== date) {
            date.value = text;
        }

        asked = false;
        document.title = `${text} - Dyadic Visualizer`;
        if (navigator.mediaSession) {
            navigator.mediaSession.metadata = new MediaMetadata({ title: text, artist: 'Dyadic Visualizer' });
        }
    }

    clocked = `${time(position)} / ${time(length)}`;
    noted || (clock.textContent = clocked);
    find('line').firstElementChild.style.transform = `scaleX(${Math.min(1, position / length)})`;
    for (let i = 0; i < Stages; i++) {
        parts[i].classList.toggle('on', i === +part);
        parts[i].classList.toggle('coming', i === +coming && i !== +part);
    }
}

async function open() {
    try {
        sound = new AudioContext({ sampleRate: 65536, latencyHint: 'playback' });
    } catch {
        sound = new AudioContext({ latencyHint: 'playback' });
    }

    await sound.audioWorklet.addModule('speaker.js');
    const speaker = new AudioWorkletNode(sound, 'speaker', { numberOfInputs: 0, outputChannelCount: [2] });
    gain = sound.createGain();
    speaker.connect(gain).connect(sound.destination);
    const { port1, port2 } = new MessageChannel();
    speaker.port.postMessage(port1, [port1]);
    ask('speaker', { port: port2 }, [port2]);
}

async function run(wanted) {
    if (start.disabled) {
        return;
    }

    on = wanted;
    root.classList.add('playing');
    root.classList.toggle('running', on);
    find('play').ariaLabel = on ? 'Pause' : 'Play';
    bar.inert = false;
    if (!sound) {
        await open();
    }

    const volume = find('volume').value ** 2;
    if (on) {
        await sound.resume();
        gain.gain.setTargetAtTime(volume, sound.currentTime, 0.02);
        ask('run', { on: true, late: (sound.outputLatency || sound.baseLatency || 0) });
        awake = await navigator.wakeLock?.request('screen').catch(() => null);
    } else {
        gain.gain.setTargetAtTime(0, sound.currentTime, 0.02);
        await new Promise(done => setTimeout(done, 120));
        if (!on) {
            await sound.suspend();
            ask('run', { on: false, late: 0 });
            awake?.release();
        }
    }
}

const full = () => document.fullscreenElement ? document.exitFullscreen() : root.requestFullscreen?.();
const auto = () => ask('stay', { on: !find('auto').checked });
start.onclick = () => run(true);
find('play').onclick = () => run(!on);
find('next').onclick = () => ask('next');
find('full').onclick = full;
find('auto').onchange = auto;
find('volume').oninput = event => on && gain.gain.setTargetAtTime(event.target.value ** 2, sound.currentTime, 0.02);
parts.forEach((button, part) => { button.onclick = () => ask('push', { part }); });
find('full').hidden = !root.requestFullscreen;
new ResizeObserver(() => ask('size', { size: size() })).observe(picture);

const hover = (event, press) => {
    const box = picture.getBoundingClientRect();
    ask('hover', { x: event.clientX - box.left, y: event.clientY - box.top, press });
};
picture.onpointermove = event => hover(event, false);
picture.onpointerdown = event => hover(event, true);
picture.onpointerleave = () => ask('hover', { x: -1, y: -1, press: false });

document.addEventListener('pointermove', () => {
    root.classList.remove('still');
    clearTimeout(idle);
    idle = setTimeout(() => root.classList.add('still'), 2500);
});
document.addEventListener('visibilitychange', async () => {
    ask('hidden', { on: document.hidden });
    if (!document.hidden && on) {
        awake = await navigator.wakeLock?.request('screen').catch(() => null);
    }
});
document.addEventListener('keydown', event => {
    if (event.ctrlKey || event.metaKey || event.altKey || event.target.matches('input:not([type=checkbox])')) {
        return;
    }

    const key = event.key.toLowerCase();
    if (key === ' ') {
        if (!event.target.matches('button, input')) {
            run(!on);
            event.preventDefault();
        }
    } else if (key === 'n') {
        ask('next');
    } else if (key === 'f') {
        full();
    } else if (key === 'a') {
        find('auto').checked = !find('auto').checked;
        auto();
    } else if (key >= '1' && key <= '4') {
        ask('push', { part: key - 1 });
    }
});
navigator.mediaSession?.setActionHandler('play', () => run(true));
navigator.mediaSession?.setActionHandler('pause', () => run(false));
navigator.mediaSession?.setActionHandler('nexttrack', () => ask('next'));
