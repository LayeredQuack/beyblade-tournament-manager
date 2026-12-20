import { TestBed } from '@angular/core/testing';
import { RestTargetSettingsService } from './rest-target-settings.service';

describe('RestTargetSettingsService', () => {
  beforeEach(() => {
    try {
      localStorage.removeItem('beyblade-tournament-manager.rest-target');
      localStorage.removeItem('beyblade-tournament-manager.rest-target.v2');
    } catch {
      // Storage may be unavailable in a restricted test environment.
    }
    TestBed.configureTestingModule({ providers: [RestTargetSettingsService] });
  });

  it('defaults to the configured local REST endpoint', () => {
    const service = TestBed.inject(RestTargetSettingsService);
    expect(service.ip()).toBe('localhost');
    expect(service.port()).toBe(9001);
  });

  it('does not preserve the previous release default as a user override', () => {
    localStorage.setItem('beyblade-tournament-manager.rest-target', JSON.stringify({ ip: '127.0.0.1', port: 5000 }));
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [RestTargetSettingsService] });

    const service = TestBed.inject(RestTargetSettingsService);
    expect(service.ip()).toBe('localhost');
    expect(service.port()).toBe(9001);
    expect(service.hasStoredOverride()).toBe(false);
  });

  it('migrates a custom target saved by the previous release', () => {
    localStorage.setItem('beyblade-tournament-manager.rest-target', JSON.stringify({ ip: '192.168.1.25', port: 5100 }));
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [RestTargetSettingsService] });

    const service = TestBed.inject(RestTargetSettingsService);
    expect(service.ip()).toBe('192.168.1.25');
    expect(service.port()).toBe(5100);
    expect(service.hasStoredOverride()).toBe(true);
    expect(localStorage.getItem('beyblade-tournament-manager.rest-target')).toBeNull();
  });

  it('accepts the server appsettings target when there is no browser override', () => {
    const service = TestBed.inject(RestTargetSettingsService);
    service.applyServerSettings('192.168.1.40', 9010);

    expect(service.ip()).toBe('192.168.1.40');
    expect(service.port()).toBe(9010);
  });

  it('keeps an explicitly saved browser target when the server sends its defaults', () => {
    const service = TestBed.inject(RestTargetSettingsService);
    service.save('192.168.1.25', '5100');
    service.applyServerSettings('localhost', 9001);

    expect(service.ip()).toBe('192.168.1.25');
    expect(service.port()).toBe(5100);
  });

  it('validates and persists a custom REST endpoint', () => {
    const service = TestBed.inject(RestTargetSettingsService);
    const saved = service.save('192.168.1.25', '5100');

    expect(saved).toEqual({ ip: '192.168.1.25', port: 5100 });
    expect(service.ip()).toBe('192.168.1.25');
    expect(service.port()).toBe(5100);
    expect(JSON.parse(localStorage.getItem('beyblade-tournament-manager.rest-target.v2') ?? '{}'))
      .toEqual({ ip: '192.168.1.25', port: 5100 });
  });

  it('rejects invalid hosts and ports', () => {
    const service = TestBed.inject(RestTargetSettingsService);
    expect(() => service.save('not a host', '5000')).toThrow();
    expect(() => service.save('127.0.0.1', '70000')).toThrow();
  });
});
