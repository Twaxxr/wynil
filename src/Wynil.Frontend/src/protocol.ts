export interface TrackPayload {
  identity: string; songKey: string; title: string; artist: string; album: string; sourceApplication: string; artworkUrl?: string | null;
}
export interface PlaybackPayload { isPlaying: boolean; canPlayPause: boolean; canSkipNext: boolean; canSkipPrevious: boolean; canSeek: boolean }
export interface TimelinePayload { positionSeconds: number; durationSeconds: number }
export interface AudioPayload { level: number; bass: number; bands: number[] }
export interface PointPayload { x: number; y: number }
export interface SettingsPayload {
  deskMaterial: string; albumSleeveStyle: string; vinylStyle: string; quality: 'Low' | 'Balanced' | 'High'; customDeskImageUrl?: string | null;
  deckFinish: string; lightMood: string; mirrored: boolean; sceneScale: number; sceneOffset: number; showClock: boolean; locale?: string;
  filmGrainEnabled: boolean; dustParticlesEnabled: boolean; mouseParallaxEnabled: boolean; artworkAmbientLightingEnabled: boolean;
  showSongInformation: boolean; showPlaybackProgress: boolean; audioVisualizerEnabled: boolean;
  filmGrainIntensity: number; dustIntensity: number; parallaxStrength: number; ambientLightingIntensity: number;
  vinylSpeed: number; transitionSeconds: number; tonearmAnimation: boolean; audioReactiveEnabled: boolean; reduceMotion: boolean;
  targetFps: number; lowPowerMode: boolean;
}
export type SceneMessage =
  | { version: 1; type: 'media.track'; payload: TrackPayload }
  | { version: 1; type: 'media.playback'; payload: PlaybackPayload }
  | { version: 1; type: 'media.timeline'; payload: TimelinePayload }
  | { version: 1; type: 'audio.level'; payload: AudioPayload }
  | { version: 1; type: 'settings.update'; requestId?: string; payload: SettingsPayload }
  | { version: 1; type: 'interaction.update'; payload: { enabled: boolean } }
  | { version: 1; type: 'runtime.pause'; payload: { paused: boolean } }
  | { version: 1; type: 'pointer.update'; payload: PointPayload }
  | { version: 1; type: 'pointer.click'; payload: PointPayload };

export type Command = { command: 'toggle' | 'next' | 'previous' } | { command: 'seek'; seconds: number };

export const clamp = (value: number, min: number, max: number): number => Math.max(min, Math.min(max, value));

/** "WarmWalnut" and "Warm Walnut" both become the "warm-walnut" used by the style sheet. */
export const cssName = (value: string): string => value.replace(/([a-z])([A-Z])/g, '$1-$2').replaceAll(' ', '-').toLowerCase();
