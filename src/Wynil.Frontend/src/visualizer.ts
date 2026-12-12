import { clamp } from './protocol.ts';
import type { Rgb } from './palette.ts';

/** Draws the spectrum as light segments in the platter rim, mirrored so bass meets at the bottom. */
export class RimVisualizer {
  private readonly context: CanvasRenderingContext2D;
  private levels = new Float32Array(0);
  private targets: ArrayLike<number> = [];
  private size = 0;
  private cleared = true;
  color: Rgb = [233, 164, 73];
  pixelRatio = 1;
  enabled = false;

  private readonly canvas: HTMLCanvasElement;

  constructor(canvas: HTMLCanvasElement) {
    this.canvas = canvas;
    this.context = canvas.getContext('2d')!;
    new ResizeObserver(() => { this.size = 0; this.cleared = false; }).observe(canvas);
  }

  setTargets(bands: ArrayLike<number>): void {
    this.targets = bands;
    if (this.levels.length < bands.length) this.levels = new Float32Array(bands.length);
  }

  /** Advances and draws one frame. Returns false once everything has faded out. */
  render(elapsed: number): boolean {
    let peak = 0;
    for (let index = 0; index < this.levels.length; index++) {
      const target = this.enabled ? clamp(Number(this.targets[index]) || 0, 0, 1) : 0;
      const current = this.levels[index]!;
      const rate = target > current ? 28 : 7;
      const next = current + (target - current) * (1 - Math.exp(-rate * elapsed));
      this.levels[index] = next < .004 ? 0 : next;
      peak = Math.max(peak, this.levels[index]!);
    }
    if (peak === 0) {
      if (!this.cleared) { this.context.clearRect(0, 0, this.canvas.width, this.canvas.height); this.cleared = true; }
      return false;
    }
    this.draw();
    this.cleared = false;
    return true;
  }

  private draw(): void {
    if (this.size === 0) {
      this.size = Math.max(1, Math.round(this.canvas.clientWidth * this.pixelRatio));
      this.canvas.width = this.canvas.height = this.size;
    }
    const { context, size, levels } = this;
    const radius = size / 2;
    const inner = radius * .905, reach = radius * .085;
    const step = Math.PI / levels.length;
    context.clearRect(0, 0, size, size);
    context.lineWidth = Math.max(1, inner * step * .5);
    context.lineCap = 'round';
    for (let index = 0; index < levels.length; index++) {
      const level = levels[index]!;
      if (level === 0) continue;
      context.strokeStyle = `rgba(${this.color.join(',')},${(.25 + level * .75).toFixed(3)})`;
      context.beginPath();
      for (const side of [1, -1]) {
        const angle = Math.PI / 2 + side * (index + .5) * step;
        const cosine = Math.cos(angle), sine = Math.sin(angle);
        context.moveTo(radius + cosine * inner, radius + sine * inner);
        context.lineTo(radius + cosine * (inner + reach * level), radius + sine * (inner + reach * level));
      }
      context.stroke();
    }
  }
}
