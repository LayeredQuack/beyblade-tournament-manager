import { DOCUMENT } from '@angular/common';
import { Injectable, inject, signal } from '@angular/core';

export interface RestTargetSettings {
  ip: string;
  port: number;
}

@Injectable({ providedIn: 'root' })
export class RestTargetSettingsService {
  private readonly document = inject(DOCUMENT);
  private readonly storageKey = 'beyblade-tournament-manager.rest-target.v2';
  private readonly legacyStorageKey = 'beyblade-tournament-manager.rest-target';

  readonly ip = signal('localhost');
  readonly port = signal(9001);
  private hasStoredOverrideValue = false;

  hasStoredOverride(): boolean {
    return this.hasStoredOverrideValue;
  }

  applyServerSettings(ip: string, port: number): void {
    if (this.hasStoredOverrideValue || !this.isValidHost(ip) ||
        !Number.isInteger(port) || port < 1 || port > 65535) {
      return;
    }

    this.ip.set(ip.trim());
    this.port.set(port);
  }

  constructor() {
    this.restore();
  }

  save(ip: string, portValue: string | number): RestTargetSettings {
    const normalizedIp = ip.trim();
    const normalizedPortText = String(portValue).trim();
    const normalizedPort = Number(normalizedPortText);

    if (!this.isValidHost(normalizedIp)) {
      throw new Error('Enter a valid IP address or host name.');
    }

    if (!/^\d+$/.test(normalizedPortText) || !Number.isInteger(normalizedPort) || normalizedPort < 1 || normalizedPort > 65535) {
      throw new Error('Port must be a whole number between 1 and 65535.');
    }

    const settings = { ip: normalizedIp, port: normalizedPort };
    this.ip.set(settings.ip);
    this.port.set(settings.port);
    this.hasStoredOverrideValue = true;

    try {
      this.document.defaultView?.localStorage.setItem(this.storageKey, JSON.stringify(settings));
    } catch {
      // The setting remains active for this session if browser storage is unavailable.
    }

    return settings;
  }

  private restore(): void {
    try {
      const storage = this.document.defaultView?.localStorage;
      if (!storage) return;

      const currentRaw = storage.getItem(this.storageKey);
      const legacyRaw = currentRaw ? null : storage.getItem(this.legacyStorageKey);
      const raw = currentRaw ?? legacyRaw;
      if (!raw) return;

      const parsed = JSON.parse(raw) as Partial<RestTargetSettings>;
      if (typeof parsed.ip !== 'string' || !this.isValidHost(parsed.ip) ||
          !Number.isInteger(parsed.port) || Number(parsed.port) < 1 || Number(parsed.port) > 65535) {
        return;
      }

      // The previous release's default was saved as 127.0.0.1:5000. Treat
      // that specific legacy value as the old default, not a user override.
      const isPreviousDefault = !currentRaw && parsed.ip === '127.0.0.1' && Number(parsed.port) === 5000;
      if (isPreviousDefault) {
        storage.removeItem(this.legacyStorageKey);
        return;
      }

      this.ip.set(parsed.ip);
      this.port.set(Number(parsed.port));
      this.hasStoredOverrideValue = true;

      if (legacyRaw) {
        storage.setItem(this.storageKey, JSON.stringify({ ip: parsed.ip, port: Number(parsed.port) }));
        storage.removeItem(this.legacyStorageKey);
      }
    } catch {
      // Keep the safe defaults when storage contains invalid or unavailable data.
    }
  }

  private isValidHost(host: string): boolean {
    if (!host || /[\s/@?#]/.test(host)) return false;

    try {
      const url = host.includes(':') && !host.startsWith('[')
        ? new URL(`http://[${host}]/`)
        : new URL(`http://${host}/`);
      return !!url.hostname && url.username === '' && url.password === '';
    } catch {
      return false;
    }
  }
}
