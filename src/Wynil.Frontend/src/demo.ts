import type { Command, SceneMessage, SettingsPayload } from './protocol.ts';

/** Development only: `npm run dev`, then open /?demo. Query values override settings, e.g. ?demo&deskMaterial=LightMarble. */
export function startDemo(accept: (message: SceneMessage) => void): { send(command: Command): void } {
  const query = new URLSearchParams(location.search);
  const settings: SettingsPayload = {
    deskMaterial: 'WarmWalnut', albumSleeveStyle: 'Automatic', vinylStyle: 'ClassicBlack', quality: 'High',
    filmGrainEnabled: true, dustParticlesEnabled: true, mouseParallaxEnabled: true, artworkAmbientLightingEnabled: true,
    showSongInformation: true, showPlaybackProgress: true, audioVisualizerEnabled: true,
    filmGrainIntensity: .2, dustIntensity: .35, parallaxStrength: .25, ambientLightingIntensity: .6,
    deckFinish: 'Cream', lightMood: 'Daylight', mirrored: false, sceneScale: 1, sceneOffset: 0, showClock: false,
    vinylSpeed: 1, transitionSeconds: .8, tonearmAnimation: true, audioReactiveEnabled: true, reduceMotion: false, targetFps: 60, lowPowerMode: false
  };
  for (const [key, value] of query) if (key in settings) Object.assign(settings, { [key]: /^(true|false|-?[\d.]+)$/.test(value) ? JSON.parse(value) : value });

  const tracks = [
    { title: 'Golden Hour', artist: 'The Paper Suns', album: 'Rooms of Light', duration: 222, hue: 28 },
    { title: 'Night Drive Through the Violet City (Extended Mix)', artist: 'Violet Transit', album: 'After Images', duration: 246, hue: 285 },
    { title: 'Tidal', artist: 'Low Harbour', album: 'North Sea', duration: 187, hue: 195 }
  ];
  let index = 0, playing = !query.has('paused'), position = Number(query.get('position') ?? 42), since = performance.now();
  const seconds = (): number => position + (playing ? (performance.now() - since) / 1000 : 0);

  const artwork = (hue: number): string => {
    const canvas = document.createElement('canvas'); canvas.width = canvas.height = 600;
    const context = canvas.getContext('2d')!;
    const sky = context.createLinearGradient(0, 0, 0, 600);
    sky.addColorStop(0, `hsl(${hue} 60% 16%)`); sky.addColorStop(1, `hsl(${hue + 20} 80% 58%)`);
    context.fillStyle = sky; context.fillRect(0, 0, 600, 600);
    context.fillStyle = `hsl(${hue + 12} 95% 72%)`; context.beginPath(); context.arc(300, 330, 130, 0, 7); context.fill();
    context.fillStyle = `hsl(${hue} 45% 12%)`;
    for (let row = 0; row < 7; row++) context.fillRect(0, 380 + row * 34, 600, 6 + row * 4);
    return canvas.toDataURL('image/png');
  };
  const publish = (): void => {
    const track = tracks[index]!;
    accept({ version: 1, type: 'media.track', payload: { ...track, identity: String(index), songKey: String(index), sourceApplication: 'Demo', artworkUrl: artwork(track.hue) } });
    state();
  };
  const state = (): void => {
    accept({ version: 1, type: 'media.playback', payload: { isPlaying: playing, canPlayPause: true, canSkipNext: true, canSkipPrevious: true, canSeek: true } });
    accept({ version: 1, type: 'media.timeline', payload: { positionSeconds: seconds(), durationSeconds: tracks[index]!.duration } });
  };

  accept({ version: 1, type: 'settings.update', payload: settings });
  if (!query.has('idle')) publish();
  window.setInterval(() => {
    if (!playing || query.has('idle')) return;
    const time = performance.now() / 1000, beat = Math.max(0, 1 - (time % .5) * 4);
    const bands = Array.from({ length: 48 }, (_, band) => Math.max(0, Math.min(1, .25 + .35 * Math.sin(time * 3 + band * .55) + beat * .6 * (1 - band / 30) + Math.random() * .15)));
    accept({ version: 1, type: 'audio.level', payload: { level: .4, bass: beat, bands } });
  }, 33);

  return {
    send(command) {
      position = seconds(); since = performance.now();
      if (command.command === 'seek') position = command.seconds;
      else if (command.command === 'toggle') playing = !playing;
      else { index = (index + (command.command === 'next' ? 1 : tracks.length - 1)) % tracks.length; position = 0; publish(); return; }
      state();
    }
  };
}
