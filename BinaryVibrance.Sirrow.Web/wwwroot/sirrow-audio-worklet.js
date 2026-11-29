// Sirrow's AudioWorklet: plays the mix on the browser's audio thread, 128 frames a call, one of two ways (sirrow-audio.js):
//
// - The shared ring: given the runtime's memory and the ring's address once, it reads the ring in place. The header's
//   integers (WebAudioRing) say how far the mix has written; it advances how far it has read, and counts its underruns
//   there, all through Atomics.
// - Posted: it plays the interleaved stereo chunks the page sends, and reports back how many it has played in all, with
//   the audio clock it was told at.
//
// Run dry (the mix's thread stalled, or the page's frames) it plays silence and counts none of it as read, so the count of
// what is queued stays true; it counts instead each time it runs dry after it has started (an underrun, however many calls
// it lasts) and the frames of silence played for them.
const WRITTEN = 0, READ = 1, UNDERRUNS = 2, DRY_FRAMES = 3;
const HEADER_BYTES = 32;

class SirrowAudioProcessor extends AudioWorkletProcessor {
	constructor() {
		super();
		this.header = null;  // the shared ring's header and samples, once given them
		this.samples = null;
		this.mask = 0;
		this.read = 0;
		this.chunks = [];    // posted: the chunks waiting
		this.offset = 0;     // posted: frames of chunks[0] already played
		this.played = 0;     // frames played in all
		this.calls = 0;
		this.underruns = 0;  // posted: times run dry since the first chunk
		this.dryFrames = 0;  // posted: frames of silence played in them
		this.dry = false;    // whether the last call ran dry
		this.port.onmessage = e => {
			const d = e.data;
			if (d instanceof Float32Array)
				this.chunks.push(d);
			else if (d?.ring) {
				this.header = new Int32Array(d.ring, d.address, 8);
				this.samples = new Float32Array(d.ring, d.address + HEADER_BYTES, d.capacity * 2);
				this.mask = d.capacity - 1;
				this.read = Atomics.load(this.header, READ);
			}
		};
	}

	process(inputs, outputs) {
		const output = outputs[0];
		const left = output[0];
		const right = output[1] ?? output[0];
		const frames = left.length;
		const i = this.header ? this.fromRing(left, right, frames) : this.fromChunks(left, right, frames);
		this.played += i;
		if (i < frames && this.played > 0) {
			if (!this.dry) {
				this.underruns++;
				if (this.header)
					Atomics.add(this.header, UNDERRUNS, 1);
			}
			this.dry = true;
			this.dryFrames += frames - i;
			if (this.header)
				Atomics.add(this.header, DRY_FRAMES, frames - i);
		} else if (i === frames)
			this.dry = false;
		for (let f = i; f < frames; f++) {
			left[f] = 0;
			right[f] = 0;
		}
		// Posted, every fourth call (about 11 ms at 48 kHz): often enough to keep the page's count close, rarely enough to
		// cost nothing. The total, not what is new, and when: a report the page takes late (its tasks held back while a
		// button is down) is still exact, and it reckons on from the clock until the next.
		if (!this.header && ++this.calls >= 4) {
			this.port.postMessage([this.played, currentTime + frames / sampleRate, this.underruns, this.dryFrames]);
			this.calls = 0;
		}
		return true;
	}

	// The ring's frames waiting, up to a call's worth, into the output; how many there were
	fromRing(left, right, frames) {
		const written = Atomics.load(this.header, WRITTEN);
		const n = Math.max(0, Math.min(frames, (written - this.read) | 0));
		const samples = this.samples;
		for (let f = 0; f < n; f++) {
			const s = ((this.read + f) & this.mask) * 2;
			left[f] = samples[s];
			right[f] = samples[s + 1];
		}
		this.read = (this.read + n) | 0;
		Atomics.store(this.header, READ, this.read);
		return n;
	}

	// The posted chunks' frames, up to a call's worth, into the output; how many there were
	fromChunks(left, right, frames) {
		let i = 0;
		while (i < frames && this.chunks.length > 0) {
			const chunk = this.chunks[0];
			const n = Math.min(frames - i, chunk.length / 2 - this.offset);
			for (let f = 0; f < n; f++) {
				left[i + f] = chunk[(this.offset + f) * 2];
				right[i + f] = chunk[(this.offset + f) * 2 + 1];
			}
			i += n;
			this.offset += n;
			if (this.offset * 2 >= chunk.length) {
				this.chunks.shift();
				this.offset = 0;
			}
		}
		return i;
	}
}

registerProcessor('sirrow-audio', SirrowAudioProcessor);
