import { DOCUMENT } from '@angular/common';
import { inject, Service, signal } from '@angular/core';
import { SoundBoard } from './sound-board';

const STORAGE_KEY = 'beyblade-tournament-manager.sound';

/**
 * Plays the tournament's sound effects. Audio is decoration: any failure here is swallowed
 * so it can never interrupt saving a result.
 */
@Service()
export class SoundService {
  private readonly window = inject(DOCUMENT).defaultView;
  private context: AudioContext | null = null;
  private master: GainNode | null = null;
  private board: SoundBoard | null = null;

  /** Off by default on phones and tablets, or every player's pocket would cheer at once. */
  readonly enabled = signal(!this.window?.matchMedia?.('(pointer: coarse)').matches);
  readonly volume = signal(0.8);
  /** Browsers keep audio locked until the first click or key press on the page. */
  readonly unlocked = signal(false);

  constructor() {
    try {
      const saved = JSON.parse(this.window?.localStorage.getItem(STORAGE_KEY) ?? '{}') as {
        enabled?: unknown;
        volume?: unknown;
      };
      if (typeof saved.enabled === 'boolean') this.enabled.set(saved.enabled);
      if (typeof saved.volume === 'number' && saved.volume >= 0 && saved.volume <= 1) this.volume.set(saved.volume);
    } catch {
      // Fall back to the defaults.
    }

    for (const type of ['pointerdown', 'keydown']) {
      this.window?.addEventListener(type, () => this.unlock(), { capture: true });
    }
  }

  setEnabled(enabled: boolean): void {
    this.enabled.set(enabled);
    this.applyVolume();
    this.save();
  }

  setVolume(volume: number): void {
    this.volume.set(Math.min(1, Math.max(0, volume)));
    this.applyVolume();
    this.save();
  }

  play(effect: (board: SoundBoard) => void): void {
    if (!this.enabled()) return;
    try {
      this.prepare();
      // Anything scheduled while locked would all fire at once on the first click.
      if (this.board && this.context?.state === 'running') effect(this.board);
    } catch (error) {
      console.warn('Sound effect skipped', error);
    }
  }

  /** Fades out whatever is playing, for example when the champion screen is closed early. */
  stop(): void {
    const { context, master } = this;
    if (!context || !master) return;
    try {
      master.gain.setTargetAtTime(0, context.currentTime, 0.12);
      this.master = null;
      this.board = null;
      setTimeout(() => master.disconnect(), 1000);
    } catch {
      // Nothing to stop.
    }
  }

  private unlock(): void {
    if (this.unlocked()) {
      if (this.context?.state === 'suspended') void this.context.resume().catch(() => undefined);
      return;
    }
    try {
      this.prepare();
      void this.context?.resume()
        .then(() => this.unlocked.set(this.context?.state === 'running'))
        .catch(() => undefined);
    } catch {
      // Audio is unavailable in this browser.
    }
  }

  private prepare(): void {
    if (!this.context) {
      const AudioContextClass = this.window?.AudioContext;
      if (!AudioContextClass) return;
      this.context = new AudioContextClass();
    }
    if (!this.master) {
      this.master = this.context.createGain();
      this.master.connect(this.context.destination);
      this.board = new SoundBoard(this.context, this.master);
      this.applyVolume();
    }
  }

  private applyVolume(): void {
    if (this.master && this.context) {
      this.master.gain.setTargetAtTime(this.enabled() ? this.volume() : 0, this.context.currentTime, 0.01);
    }
  }

  private save(): void {
    try {
      this.window?.localStorage.setItem(
        STORAGE_KEY,
        JSON.stringify({ enabled: this.enabled(), volume: this.volume() }),
      );
    } catch {
      // The choice still applies until the page is reloaded.
    }
  }
}
