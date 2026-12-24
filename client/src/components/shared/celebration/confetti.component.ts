import { afterNextRender, Component, DestroyRef, ElementRef, inject, viewChild } from '@angular/core';

const COLORS = ['#ffc72e', '#ff4d57', '#35b6ff', '#ffffff', '#ff8a1f', '#7be0a8'];

interface Piece {
  x: number; y: number; vx: number; vy: number;
  size: number; color: string; angle: number; spin: number; wobble: number;
}

/** Side cannons followed by a steady fall. Skipped when the viewer prefers reduced motion. */
@Component({
  selector: 'app-confetti',
  template: `<canvas #canvas aria-hidden="true"></canvas>`,
  styles: `
    :host, canvas { position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none; }
  `,
})
export class ConfettiComponent {
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private frame = 0;

  constructor() {
    afterNextRender(() => this.run());
    inject(DestroyRef).onDestroy(() => cancelAnimationFrame(this.frame));
  }

  private run(): void {
    const canvas = this.canvas().nativeElement;
    const context = canvas.getContext('2d');
    if (!context || window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) return;

    const pieces: Piece[] = [];
    const add = (x: number, y: number, vx: number, vy: number) => {
      if (pieces.length >= 420) return;
      pieces.push({
        x, y, vx, vy,
        size: 7 + Math.random() * 9,
        color: COLORS[Math.floor(Math.random() * COLORS.length)],
        angle: Math.random() * Math.PI,
        spin: (Math.random() - 0.5) * 0.3,
        wobble: Math.random() * Math.PI * 2,
      });
    };

    const began = performance.now();
    let last = began;
    let nextVolley = 0;

    const draw = (time: number) => {
      const width = canvas.clientWidth;
      const height = canvas.clientHeight;
      if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
      }
      const step = Math.min(3, (time - last) / 16.7);
      const elapsed = time - began;
      last = time;

      if (elapsed > nextVolley && elapsed < 9000) {
        nextVolley += 1500;
        for (let i = 0; i < 70; i++) {
          const left = i % 2 === 0;
          const power = (0.6 + Math.random() * 0.8) * height * 0.021;
          add(left ? 0 : width, height * 0.85, (left ? 1 : -1) * power * (0.3 + Math.random() * 0.75), -power * 1.15);
        }
      }
      if (Math.random() < 0.55 * step) add(Math.random() * width, -20, 0, 1 + Math.random() * 2);

      context.clearRect(0, 0, width, height);
      for (let i = pieces.length - 1; i >= 0; i--) {
        const piece = pieces[i];
        piece.vy = Math.min(piece.vy + 0.26 * step, 4.2);
        piece.vx *= 0.985 ** step;
        piece.wobble += 0.09 * step;
        piece.x += (piece.vx + Math.sin(piece.wobble) * 1.2) * step;
        piece.y += piece.vy * step;
        piece.angle += piece.spin * step;
        if (piece.y > height + 30) {
          pieces.splice(i, 1);
          continue;
        }
        context.save();
        context.translate(piece.x, piece.y);
        context.rotate(piece.angle);
        context.scale(1, Math.abs(Math.cos(piece.wobble)) * 0.8 + 0.2);
        context.fillStyle = piece.color;
        context.fillRect(-piece.size / 2, -piece.size / 4, piece.size, piece.size / 2);
        context.restore();
      }
      this.frame = requestAnimationFrame(draw);
    };
    this.frame = requestAnimationFrame(draw);
  }
}
