// The browser half of BinaryVibrance.Sirrow.Web's audio device (WebAudioDevice), imported as the 'sirrow-audio' JS module by
// WebAudio.RegisterAsync. The mixer runs in C#; an AudioWorklet (sirrow-audio-worklet.js) plays what it mixes on the
// browser's audio thread. Two ways, as WebAudioDevice chooses:
//
// - The shared ring, where the runtime's memory is a SharedArrayBuffer (a threaded runtime on a cross-origin isolated
//   page): C# mixes on a thread of its own into a ring in its memory, and the worklet reads the ring in place. This module
//   only hands the worklet the memory and the ring's address, and keeps the ring's "audible" flag to the context's state.
// - Posted: C# mixes once a frame and hands each frame's samples here, and they are posted to the worklet. The worklet
//   counts what it has played back to us, so the C# side always knows how far ahead of the speaker it is.
//
// A browser lets a page make sound only after the player has clicked, tapped or pressed a key in it, so the context
// starts suspended and resumes on the first such input. Until it runs the C# side keeps the mix's time without sending
// anything: posting, audioFramesWanted answers -1; with the ring, its audible flag is 0.

let context = null;
let node = null;
let failure = null;
let ring = null;   // { buffer, address, capacity, header } with the shared ring, else null
let written = 0;   // posting: frames sent to the worklet
let played = 0;    // posting: frames the worklet last reported it had played in all
let playedAt = -1; // posting: the audio clock (seconds) at that report, or -1 before the first
let underruns = 0; // posting: times the worklet has run dry since it started playing, as it last reported
let dryFrames = 0; // posting: frames of silence it played in them

// The ring's header, as WebAudioRing lays it out: 32-bit integers
const WRITTEN = 0, READ = 1, UNDERRUNS = 2, DRY_FRAMES = 3, AUDIBLE = 4;

// How far the worklet has played by now: its last report, and since it the audio clock's time, none past what was sent. The
// page takes the worklet's reports as tasks, which the browser holds back while a mouse button is down and still (it waits
// to see a gesture), though it goes on drawing frames; counted by reports alone the queue would look full, nothing would be
// sent, and the music would stop until the mouse moved. The clock is the audio thread's, read here with no task.
function playedNow() {
	if (playedAt < 0)
		return played;
	const since = Math.max(0, (context.currentTime - playedAt) * context.sampleRate);
	return Math.min(written, played + Math.floor(since));
}

// The runtime's memory, if it can be shared with the worklet
function sharedMemory() {
	try {
		const buffer = globalThis.getDotnetRuntime?.(0)?.localHeapViewU8().buffer;
		return globalThis.crossOriginIsolated && typeof SharedArrayBuffer !== 'undefined' && buffer instanceof SharedArrayBuffer ? buffer : null;
	} catch {
		return null;
	}
}

// The worklet given the ring, once both exist
function sendRing() {
	if (ring && node)
		node.port.postMessage({ ring: ring.buffer, address: ring.address, capacity: ring.capacity });
}

// The ring's audible flag: 1 while the worklet plays it, so the mix fills it; 0 while nothing can be heard, so the mix
// keeps its time and drops what it renders
function markAudible() {
	if (ring)
		Atomics.store(ring.header, AUDIBLE, node && !failure && context?.state === 'running' ? 1 : 0);
}

// Opens the output at `sampleRate` (the AudioContext resamples to the hardware's rate where it differs) and returns the
// rate it runs at. The worklet loads asynchronously; frames are wanted once it has.
export function audioOpen(sampleRate) {
	context = new AudioContext({ sampleRate, latencyHint: 'interactive' });
	// Each change said at the console, so a page that stays silent shows whether it was ever let make sound
	console.info(`Sirrow: the audio context is ${context.state}`);
	context.onstatechange = () => {
		console.info(`Sirrow: the audio context is ${context?.state ?? 'closed'}`);
		markAudible();
	};
	const workletUrl = new URL('./sirrow-audio-worklet.js', import.meta.url);
	context.audioWorklet.addModule(workletUrl).then(() => {
		node = new AudioWorkletNode(context, 'sirrow-audio', { numberOfInputs: 0, numberOfOutputs: 1, outputChannelCount: [2] });
		node.port.onmessage = e => { [played, playedAt, underruns, dryFrames] = e.data; };
		node.connect(context.destination);
		sendRing();
		markAudible();
	}).catch(e => {
		failure = e;
		console.error('Sirrow: the AudioWorklet would not load, so the app is silent.', e);
	});
	const unlock = () => {
		if (context && context.state === 'suspended')
			context.resume().catch(e => console.warn('Sirrow: the audio context would not resume.', e));
	};
	for (const type of ['pointerdown', 'keydown', 'touchend'])
		window.addEventListener(type, unlock, { capture: true });
	return context.sampleRate;
}

// Whether the worklet can read the runtime's memory, and so play the shared ring
export function audioRingSupported() {
	return sharedMemory() !== null;
}

// The shared ring, at `address` in the runtime's memory, `capacity` frames: the worklet is given it, now or once it loads.
// The memory is taken after the ring is made, so the buffer reaches it even if the memory grew to make it.
export function audioRingOpen(address, capacity) {
	const buffer = sharedMemory();
	ring = { buffer, address, capacity, header: new Int32Array(buffer, address, 8) };
	sendRing();
	markAudible();
}

// Posting: how many frames to send to bring the worklet's queue up to `leadFrames`, or -1 while nothing can be heard (the
// page not yet clicked, the worklet still loading, or the context paused).
export function audioFramesWanted(leadFrames) {
	if (!node || failure || context.state !== 'running')
		return -1;
	const queued = written - playedNow();
	return Math.min(leadFrames, Math.max(0, leadFrames - queued));
}

// Posting: sends interleaved stereo float samples, as the bytes of a C# Span<float> (a MemoryView valid only for this call).
export function audioWrite(view) {
	const chunk = new Float32Array(view.byteLength / 4);
	view.copyTo(new Uint8Array(chunk.buffer));
	// Counted before it goes: transferring the buffer to the worklet empties this view of it
	written += chunk.length / 2;
	node.port.postMessage(chunk, [chunk.buffer]);
}

// Posting: times the worklet has run dry since it started playing, each a gap the player hears
export function audioUnderruns() {
	return underruns;
}

export function audioPause() {
	context?.suspend();
}

export function audioResume() {
	context?.resume();
}

// What the output is doing, for a person or a headless check at the console: its state, its rate, which way it plays,
// what is queued ahead of the speaker, and the times it has run dry and the silence played for them.
globalThis.__sirrowAudio = () => {
	const h = ring?.header;
	return JSON.stringify({
		state: context?.state ?? 'closed',
		sampleRate: context?.sampleRate ?? 0,
		baseLatency: context?.baseLatency ?? 0,
		outputLatency: context?.outputLatency ?? 0,
		worklet: node !== null,
		failure: failure ? String(failure) : null,
		mode: ring ? 'shared ring' : 'posted',
		written: h ? Atomics.load(h, WRITTEN) : written,
		played: h ? Atomics.load(h, READ) : played,
		queued: h ? (Atomics.load(h, WRITTEN) - Atomics.load(h, READ)) | 0 : context ? written - playedNow() : 0,
		underruns: h ? Atomics.load(h, UNDERRUNS) : underruns,
		dryFrames: h ? Atomics.load(h, DRY_FRAMES) : dryFrames,
	});
};

export function audioClose() {
	if (ring)
		Atomics.store(ring.header, AUDIBLE, 0);
	node?.disconnect();
	context?.close();
	node = null;
	context = null;
	ring = null;
}
