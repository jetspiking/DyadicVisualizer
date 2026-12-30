// Plays the slices of sound that the worker sends, and tells it how far it is.
class Speaker extends AudioWorkletProcessor {
    constructor() {
        super();
        this.slices = [];
        this.at = 0;
        this.played = 0;
        this.told = 0;
        this.gain = 0;
        this.run = 0;
        this.rest = [0, 0];
        this.step = 65536 / sampleRate;
        this.port.onmessage = event => {
            this.worker = event.data;
            this.worker.onmessage = message => {
                if (message.data.clear) {
                    this.run = message.data.clear;
                    this.slices = [];
                    this.at = this.gain = this.played = this.told = 0;
                } else {
                    this.slices.push(message.data);
                }
            };
        };
    }

    process(inputs, outputs) {
        const [left, right] = outputs[0];
        for (let i = 0; i < left.length; i++) {
            const slice = this.slices[0];
            if (!slice || (this.gain === 0 && Math.abs(this.rest[0]) + Math.abs(this.rest[1]) > 0.001)) {
                // Nothing to play, or something else from here on. What sounded last dies out instead of stopping with a click.
                this.gain = 0;
                left[i] = this.rest[0] *= 0.985;
                (right ?? left)[i] = this.rest[1] *= 0.985;
                continue;
            }

            // Normally every sample is played as it is. Only when a browser insists on its own rate this lies in between.
            const half = slice.length >> 1, whole = this.at | 0, part = this.at - whole;
            const next = whole + 1 < half ? slice : this.slices[1] ?? slice, then = whole + 1 < half ? whole + 1 : next === slice ? whole : 0;
            this.gain = Math.min(1, this.gain + 0.002);
            left[i] = this.gain * (slice[whole] + (next[then] - slice[whole]) * part);
            (right ?? left)[i] = this.gain * (slice[half + whole] + (next[half + then] - slice[half + whole]) * part);
            this.rest[0] = left[i];
            this.rest[1] = (right ?? left)[i];
            this.at += this.step;
            this.played += this.step;
            if (this.at >= half) {
                this.at -= half;
                this.slices.shift();
            }
        }

        if (this.worker && this.played - this.told >= 1024) {
            this.told = this.played;
            this.worker.postMessage({ run: this.run, played: this.played, at: Date.now() });
        }

        return true;
    }
}

registerProcessor('speaker', Speaker);
