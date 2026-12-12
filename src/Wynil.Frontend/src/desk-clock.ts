/** Milliseconds until the displayed minute changes, plus a little so the timer never fires just before it. */
export const untilNextMinute = (now: Date): number => 60_000 - (now.getSeconds() * 1000 + now.getMilliseconds()) + 20;

/** Time and date on the desk. It wakes once a minute, so it costs nothing in between. */
export class DeskClock {
  private timer = 0;
  private locale: string | undefined;
  private readonly root: HTMLElement;
  private readonly time: HTMLElement;
  private readonly date: HTMLElement;

  constructor(root: HTMLElement, time: HTMLElement, date: HTMLElement) {
    this.root = root; this.time = time; this.date = date;
  }

  update(visible: boolean, locale: string | undefined): void {
    this.root.hidden = !visible;
    // An unknown or empty region name makes Intl throw; the engine's own language is the fallback.
    try { this.locale = locale && Intl.DateTimeFormat.supportedLocalesOf(locale)[0]; } catch { this.locale = undefined; }
    window.clearTimeout(this.timer);
    if (visible) this.tick();
  }

  private tick(): void {
    const now = new Date();
    this.time.textContent = now.toLocaleTimeString(this.locale, { hour: 'numeric', minute: '2-digit' });
    this.date.textContent = now.toLocaleDateString(this.locale, { weekday: 'long', day: 'numeric', month: 'long' });
    this.timer = window.setTimeout(() => this.tick(), untilNextMinute(now));
  }
}
