import { clamp } from './protocol.ts';

/** Extrapolates the playback position between the sparse updates players send. Times are in milliseconds. */
export class PlaybackClock {
  private position = 0;
  private at = 0;
  duration = 0;
  playing = false;

  seconds(now: number): number {
    const value = this.position + (this.playing ? Math.max(0, now - this.at) / 1000 : 0);
    return this.duration > 0 ? clamp(value, 0, this.duration) : Math.max(0, value);
  }

  progress(now: number): number { return this.duration > 0 ? this.seconds(now) / this.duration : 0; }

  setPlaying(playing: boolean, now: number): void {
    // Bank the elapsed time first, or pausing would jump back to the last reported position.
    this.position = this.seconds(now);
    this.at = now;
    this.playing = playing;
  }

  setTimeline(position: number, duration: number, now: number): void {
    this.position = Number.isFinite(position) ? Math.max(0, position) : 0;
    this.duration = Number.isFinite(duration) ? Math.max(0, duration) : 0;
    this.at = now;
  }
}

export function formatTime(seconds: number): string {
  const whole = Math.max(0, Math.floor(seconds));
  const hours = Math.floor(whole / 3600);
  const minutes = Math.floor(whole / 60) % 60;
  const rest = String(whole % 60).padStart(2, '0');
  return hours > 0 ? `${hours}:${String(minutes).padStart(2, '0')}:${rest}` : `${minutes}:${rest}`;
}
