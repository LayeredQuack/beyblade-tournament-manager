import { Component, computed, input } from '@angular/core';
import { encode } from 'uqr';

/** Drawn as one shape on white, so that phone cameras can read it in either theme. */
@Component({
  selector: 'app-qr-code',
  template: `
    <svg [attr.viewBox]="'0 0 ' + code().size + ' ' + code().size" role="img" [attr.aria-label]="'QR code for ' + value()"
      shape-rendering="crispEdges">
      <rect width="100%" height="100%" fill="#fff" />
      <path [attr.d]="path()" fill="#0c1040" />
    </svg>
  `,
  styles: `
    :host { display: block; }
    svg { display: block; width: 100%; height: auto; }
  `,
})
export class QrCodeComponent {
  readonly value = input.required<string>();

  protected readonly code = computed(() => encode(this.value(), { border: 3 }));
  protected readonly path = computed(() =>
    this.code().data
      .flatMap((row, y) => row.map((dark, x) => (dark ? `M${x} ${y}h1v1h-1z` : '')))
      .join(''),
  );
}
