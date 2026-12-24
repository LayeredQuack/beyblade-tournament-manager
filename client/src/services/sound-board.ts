/**
 * Tournament sound effects, synthesized with Web Audio. There are no audio files to load,
 * so everything works offline at a venue. All melodies are original.
 */
export class SoundBoard {
  private readonly out: AudioNode;
  private readonly noiseBuffer: AudioBuffer;

  constructor(private readonly ctx: BaseAudioContext, destination: AudioNode) {
    const compressor = ctx.createDynamicsCompressor();
    compressor.threshold.value = -16;
    compressor.ratio.value = 5;
    compressor.connect(destination);

    const hall = ctx.createConvolver();
    hall.buffer = this.stadiumImpulse(2.2);
    const wet = ctx.createGain();
    wet.gain.value = 0.22;
    hall.connect(wet).connect(compressor);

    const mix = ctx.createGain();
    mix.gain.value = 0.7;
    mix.connect(compressor);
    mix.connect(hall);
    this.out = mix;

    this.noiseBuffer = ctx.createBuffer(1, ctx.sampleRate * 2, ctx.sampleRate);
    const data = this.noiseBuffer.getChannelData(0);
    for (let i = 0; i < data.length; i++) data[i] = Math.random() * 2 - 1;
  }

  /** Finish buttons: a metal tick that climbs with the value of the finish. */
  point(points: number): void {
    const t = this.now();
    this.clash(t, 0.35 + points * 0.12, 900 + points * 420);
    this.tone('triangle', 440 * 2 ** ((points * 4) / 12), t, 0.16, 0.55);
  }

  /** A Swiss win: steel on steel, then a quick three-note rise. */
  victory(): void {
    const t = this.now();
    this.clash(t, 0.7, 1500);
    this.impact(t, 0.5);
    [67, 72, 76].forEach((note, i) => this.brass(note, t + 0.12 + i * 0.1, i === 2 ? 0.45 : 0.12, 0.34));
  }

  /** A knockout win: impact, riser, and a full brass hit. */
  advance(): void {
    const t = this.now();
    this.impact(t, 0.7);
    this.clash(t, 0.45, 1300);
    this.sweep(t, 0.55, 400, 5000, 0.16);
    [[62, 0.2], [65, 0.34], [69, 0.48]].forEach(([note, at]) => this.brass(note, t + at, 0.14, 0.2));
    this.chord([62, 69, 74, 77], t + 0.64, 1, 0.16);
    this.cymbal(t + 0.64, 1.4, 0.2);
  }

  /** A new round: launcher rip, gong, and a two-chord call. */
  stage(isFinal = false): void {
    const t = this.now();
    this.launch(t);
    this.impact(t + 0.42, 1);
    this.gong(t + 0.42);
    this.chord([57, 64, 69, 72], t + 0.5, 0.45, 0.14);
    this.chord([60, 67, 72, 76], t + 1, isFinal ? 0.45 : 1.2, 0.16);
    if (isFinal) {
      this.impact(t + 1.5, 1);
      this.chord([62, 69, 74, 78, 81], t + 1.5, 1.7, 0.16);
      this.cymbal(t + 1.5, 2.2, 0.24);
    }
  }

  /** Tournament start: three countdown beats, then the launch. */
  start(): void {
    const t = this.now();
    for (let i = 0; i < 3; i++) {
      this.impact(t + i * 0.5, 0.6);
      this.tone('square', 440, t + i * 0.5, 0.12, 0.1);
    }
    this.launch(t + 1.4);
    this.impact(t + 1.8, 1);
    this.chord([60, 67, 72, 76, 79], t + 1.8, 1.5, 0.16);
    this.cymbal(t + 1.8, 2, 0.24);
  }

  /** The big one. `reveal` is when the name lands, in seconds after the call. */
  champion(reveal: number): void {
    const t = this.now();

    // Drum roll and riser that swell into the reveal.
    for (let at = 0.05; at < reveal - 0.05; at += 0.055) {
      const swell = at / reveal;
      this.noise(t + at, 0.07, 'bandpass', 240, 180, 0.5 + 1.8 * swell);
      this.noise(t + at, 0.05, 'bandpass', 2200, 1800, 0.1 + 0.5 * swell);
    }
    this.sweep(t, reveal, 200, 7000, 0.18);

    // Reveal.
    const r = t + reveal;
    this.impact(r, 1.2);
    this.gong(r);
    this.clash(r, 0.5, 1700);
    this.cymbal(r, 3, 0.34);
    this.chord([48, 60, 64, 67, 72], r, 0.7, 0.15);

    // Victory march.
    const beat = 0.21;
    const melody: [note: number, start: number, length: number][] = [
      [67, 4, 0.8], [67, 5, 0.8], [67, 6, 0.8], [72, 7, 2.6], [76, 10, 1.6], [74, 12, 0.8], [72, 13, 0.8],
      [74, 14, 1.6], [79, 16, 3.6],
      [77, 20, 0.8], [76, 21, 0.8], [74, 22, 0.8], [76, 23, 2.6], [72, 26, 1.6], [77, 28, 1.6], [79, 30, 1.6],
      [84, 32, 9],
    ];
    for (const [note, start, length] of melody) this.brass(note, r + start * beat, length * beat, 0.26);

    const harmony: [notes: number[], start: number, length: number][] = [
      [[48, 60, 64, 67], 7, 5], [[53, 60, 65, 69], 12, 3.6], [[55, 62, 67, 71], 16, 3.6],
      [[57, 60, 64, 69], 20, 5.6], [[53, 60, 65, 69], 26, 3.6], [[55, 62, 65, 71], 30, 1.8],
      [[48, 60, 67, 72, 76], 32, 9],
    ];
    for (const [notes, start, length] of harmony) this.chord(notes, r + start * beat, length * beat, 0.075);
    for (const start of [7, 12, 16, 20, 26, 30, 32]) this.impact(r + start * beat, 0.75);

    const finale = r + 32 * beat;
    this.cymbal(finale, 3.2, 0.34);
    this.gong(finale);

    // Glitter over the last chord, and the crowd throughout.
    for (let i = 0; i < 22; i++) {
      this.tone('sine', 1400 + ((i * 577) % 2600), finale + i * 0.075, 0.35, 0.05);
    }
    this.crowd(r, 11);
  }

  private now(): number {
    return this.ctx.currentTime + 0.02;
  }

  private envelope(t: number, attack: number, duration: number, peak: number): GainNode {
    const gain = this.ctx.createGain();
    gain.gain.setValueAtTime(0.0001, t);
    gain.gain.exponentialRampToValueAtTime(Math.max(peak, 0.0002), t + attack);
    gain.gain.exponentialRampToValueAtTime(0.0001, t + Math.max(duration, attack + 0.02));
    gain.connect(this.out);
    return gain;
  }

  private tone(type: OscillatorType, frequency: number, t: number, duration: number, volume: number): void {
    const osc = this.ctx.createOscillator();
    osc.type = type;
    osc.frequency.value = frequency;
    osc.connect(this.envelope(t, 0.005, duration, volume));
    osc.start(t);
    osc.stop(t + duration + 0.05);
  }

  private brass(note: number, t: number, duration: number, volume: number): void {
    const frequency = 440 * 2 ** ((note - 69) / 12);
    const gain = this.ctx.createGain();
    gain.gain.setValueAtTime(0, t);
    gain.gain.linearRampToValueAtTime(volume, t + 0.025);
    gain.gain.linearRampToValueAtTime(volume * 0.72, t + Math.max(0.05, duration * 0.5));
    gain.gain.setValueAtTime(volume * 0.72, t + Math.max(0.06, duration));
    gain.gain.linearRampToValueAtTime(0, t + Math.max(0.06, duration) + 0.12);

    const filter = this.ctx.createBiquadFilter();
    filter.type = 'lowpass';
    filter.frequency.setValueAtTime(frequency * 1.5, t);
    filter.frequency.exponentialRampToValueAtTime(Math.min(frequency * 7, 9000), t + 0.06);
    filter.frequency.exponentialRampToValueAtTime(frequency * 3.2, t + duration + 0.1);
    filter.connect(gain).connect(this.out);

    for (const detune of [-7, 6]) {
      const osc = this.ctx.createOscillator();
      osc.type = 'sawtooth';
      osc.frequency.value = frequency;
      osc.detune.value = detune;
      osc.connect(filter);
      osc.start(t);
      osc.stop(t + duration + 0.25);
    }
  }

  private chord(notes: number[], t: number, duration: number, volume: number): void {
    for (const note of notes) this.brass(note, t, duration, volume);
  }

  private noise(t: number, duration: number, type: BiquadFilterType, from: number, to: number, volume: number, attack = 0.004): void {
    const source = this.ctx.createBufferSource();
    source.buffer = this.noiseBuffer;
    source.loop = true;
    const filter = this.ctx.createBiquadFilter();
    filter.type = type;
    filter.Q.value = type === 'bandpass' ? 1.2 : 0.7;
    filter.frequency.setValueAtTime(from, t);
    filter.frequency.exponentialRampToValueAtTime(to, t + duration);
    source.connect(filter).connect(this.envelope(t, attack, duration, volume));
    source.start(t, Math.random());
    source.stop(t + duration + 0.05);
  }

  private sweep(t: number, duration: number, from: number, to: number, volume: number): void {
    this.noise(t, duration, 'bandpass', from, to, volume, duration * 0.85);
  }

  /** The rasp of a ripcord. */
  private launch(t: number): void {
    this.noise(t, 0.4, 'bandpass', 700, 6000, 0.45, 0.3);
    for (let i = 0; i < 14; i++) this.noise(t + i * 0.026, 0.02, 'highpass', 2500, 3500, 0.2);
  }

  private impact(t: number, volume: number): void {
    const osc = this.ctx.createOscillator();
    osc.frequency.setValueAtTime(150, t);
    osc.frequency.exponentialRampToValueAtTime(42, t + 0.3);
    osc.connect(this.envelope(t, 0.004, 0.55, volume * 0.8));
    osc.start(t);
    osc.stop(t + 0.6);
    this.noise(t, 0.12, 'lowpass', 1800, 200, volume * 0.35);
  }

  /** Two metal rims meeting: inharmonic partials over a bright scrape. */
  private clash(t: number, volume: number, base: number): void {
    [1, 1.47, 2.09, 2.56, 3.41].forEach((ratio, i) =>
      this.tone('triangle', base * ratio, t, 0.5 / (i + 1) + 0.08, (volume * 0.34) / (i + 1)));
    this.noise(t, 0.09, 'highpass', 5000, 7000, volume * 0.5);
  }

  private gong(t: number): void {
    [1, 1.52, 2.27, 2.91].forEach((ratio, i) =>
      this.tone('sine', 98 * ratio, t, 2.6 / (i * 0.5 + 1), 0.2 / (i + 1)));
  }

  private cymbal(t: number, duration: number, volume: number): void {
    this.noise(t, duration, 'highpass', 6500, 4500, volume);
  }

  private crowd(t: number, duration: number): void {
    const source = this.ctx.createBufferSource();
    source.buffer = this.noiseBuffer;
    source.loop = true;
    const filter = this.ctx.createBiquadFilter();
    filter.type = 'bandpass';
    filter.Q.value = 0.8;
    filter.frequency.setValueAtTime(700, t);
    filter.frequency.linearRampToValueAtTime(1150, t + 1);
    const gain = this.ctx.createGain();
    gain.gain.setValueAtTime(0, t);
    gain.gain.linearRampToValueAtTime(0.13, t + 0.7);
    for (let at = 1.2; at < duration - 2; at += 0.45) {
      gain.gain.linearRampToValueAtTime(0.08 + 0.05 * Math.abs(Math.sin(at * 2.3)), t + at);
    }
    gain.gain.linearRampToValueAtTime(0, t + duration);
    source.connect(filter).connect(gain).connect(this.out);
    source.start(t);
    source.stop(t + duration + 0.1);
  }

  private stadiumImpulse(seconds: number): AudioBuffer {
    const length = Math.floor(this.ctx.sampleRate * seconds);
    const buffer = this.ctx.createBuffer(2, length, this.ctx.sampleRate);
    for (let channel = 0; channel < 2; channel++) {
      const data = buffer.getChannelData(channel);
      for (let i = 0; i < length; i++) data[i] = (Math.random() * 2 - 1) * (1 - i / length) ** 3;
    }
    return buffer;
  }
}
