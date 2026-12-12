import './style.css';
import { PlaybackClock, formatTime } from './clock.ts';
import { connect, type Host } from './host.ts';
import { DEFAULT_PALETTE, extractPalette, type Palette } from './palette.ts';
import { clamp, cssName, type Command, type PlaybackPayload, type SceneMessage, type SettingsPayload, type TrackPayload } from './protocol.ts';
import { angleForProgress, REST_ANGLE } from './tonearm.ts';
import { RimVisualizer } from './visualizer.ts';
import { DeskClock } from './desk-clock.ts';

const element = <T extends HTMLElement>(id: string): T => document.getElementById(id) as T;
const scene = element('scene');
const title = element('title'), artist = element('artist'), album = element('album'), source = element('source');
const cover = element('cover'), label = element('label'), disc = element('disc'), record = element('record');
const arm = element('arm'), armShadow = element('arm-shadow');
const timeline = element('timeline'), elapsedText = element('elapsed'), totalText = element('total'), progress = element('progress'), seek = element('seek');
const controls = element('controls');
const dust = [...scene.querySelectorAll<HTMLElement>('.dust i')].map((speck, index) => ({ speck, seconds: [24, 33, 41][index] ?? 30, offset: index * .31 }));
const deskClock = new DeskClock(element('clock'), element('clock-time'), element('clock-date'));
const rim = new RimVisualizer(element<HTMLCanvasElement>('rim'));

const DEGREES_PER_SECOND = 200; // 33⅓ rpm
const AUDIO_TIMEOUT = 250;
const PRINTED_SLEEVES = new Set(['minimal-modern', 'black-luxury', 'white-minimal', 'vintage-vinyl', 'artwork-adaptive', 'spotify-inspired']);
const IDLE_TITLE = 'Play something to begin';

const clock = new PlaybackClock();
let settings: SettingsPayload | undefined;
let playback: PlaybackPayload = { isPlaying: false, canPlayPause: false, canSkipNext: false, canSkipPrevious: false, canSeek: false };
let host: Host;
let hasTrack = false;
let songKey: string | undefined;
let artworkUrl: string | null = null;
let artworkRequest = 0;
let paused = false;
let pointerParallax = { x: 0, y: 0 };

let rotation = 0;
let velocity = 0;
let armAngle = REST_ANGLE;
let armLift = 1;
let changingUntil = 0;
let bass = 0;
let bassTarget = 0;
let audioAt = -Infinity;
let shownSecond = -1;
let frameRequest = 0;
let dustTime = 0;
let dustDrawnAt = -Infinity;
let lastFrame = 0;

const reducedMotion = (): boolean => settings?.reduceMotion ?? false;
const lowPower = (): boolean => settings?.lowPowerMode ?? false;
const audioActive = (): boolean => Boolean(settings?.audioReactiveEnabled) && !reducedMotion() && !lowPower();

// ---- Media ---------------------------------------------------------------

function applyTrack(track: TrackPayload): void {
  hasTrack = Boolean(track.title) && track.title !== IDLE_TITLE;
  const changed = track.songKey !== songKey;
  const firstTrack = songKey === undefined;
  songKey = track.songKey;
  scene.classList.toggle('idle', !hasTrack);
  setText(title, hasTrack ? track.title : IDLE_TITLE);
  setText(artist, hasTrack ? track.artist : 'Your music will appear here');
  setText(album, track.album);
  setText(source, track.sourceApplication || 'WYNIL');
  title.classList.toggle('long', title.textContent!.length > 34);
  const animate = changed && !firstTrack && hasTrack && !reducedMotion() && !paused;
  if (animate) swapRecord();
  void loadArtwork(track.artworkUrl ?? null, animate ? transition() * 500 : 0);
  wake();
}

function setText(target: HTMLElement, value: string): void { if (target.textContent !== value) target.textContent = value; }

const transition = (): number => settings?.transitionSeconds ?? .8;

/** Slides the old record under its sleeve and brings the new one out. */
function swapRecord(): void {
  const seconds = transition();
  if (seconds <= 0) return;
  changingUntil = performance.now() + seconds * 1000;
  const side = settings?.mirrored ? 1 : -1;
  const away = { transform: `translateX(${side * 92}%) rotate(${side * 38}deg) scale(.97)`, opacity: 0 };
  disc.getAnimations().forEach((animation) => animation.cancel());
  disc.animate([
    { transform: 'none', opacity: 1, easing: 'cubic-bezier(.55,0,.85,.4)' },
    { ...away, offset: .46 }, { ...away, offset: .54, easing: 'cubic-bezier(.15,.6,.3,1)' },
    { transform: 'none', opacity: 1 }
  ], { duration: seconds * 1000 });
}

async function loadArtwork(url: string | null, delay: number): Promise<void> {
  const request = ++artworkRequest;
  if (url === artworkUrl) return;
  const image = url ? await preload(url) : null;
  // Change the label while the record is hidden under the sleeve.
  if (delay > 0) await new Promise((resolve) => window.setTimeout(resolve, delay));
  if (request !== artworkRequest) return;
  artworkUrl = image ? url : null;
  const background = image ? `url(${JSON.stringify(image.src)})` : '';
  for (const surface of [cover, label]) {
    surface.style.backgroundImage = background;
    surface.classList.toggle('fallback', !image);
  }
  if (!reducedMotion() && !paused) cover.animate([{ opacity: .3 }, { opacity: 1 }], { duration: 360, easing: 'ease-out' });
  applyPalette(image ? samplePalette(image) : DEFAULT_PALETTE);
}

async function preload(url: string): Promise<HTMLImageElement | null> {
  const image = new Image();
  image.crossOrigin = 'anonymous';
  image.src = url;
  try { await image.decode(); return image; } catch { return null; }
}

function samplePalette(image: HTMLImageElement): Palette {
  try {
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = 48;
    const context = canvas.getContext('2d', { willReadFrequently: true })!;
    context.drawImage(image, 0, 0, 48, 48);
    return extractPalette(context.getImageData(0, 0, 48, 48).data);
  } catch { return DEFAULT_PALETTE; }
}

function applyPalette(palette: Palette): void {
  scene.style.setProperty('--ambient-rgb', palette.ambient.join(', '));
  scene.style.setProperty('--accent-rgb', palette.accent.join(', '));
  rim.color = palette.accent;
}

function applyPlayback(next: PlaybackPayload): void {
  playback = next;
  clock.setPlaying(next.isPlaying, performance.now());
  scene.classList.toggle('playing', next.isPlaying);
  for (const [command, enabled] of [['toggle', next.canPlayPause], ['next', next.canSkipNext], ['previous', next.canSkipPrevious]] as const)
    controls.querySelector<HTMLButtonElement>(`[data-command=${command}]`)!.disabled = !enabled;
  wake();
}

function applyTimeline(position: number, duration: number): void {
  clock.setTimeline(position, duration, performance.now());
  shownSecond = -1;
  wake();
}

// ---- Settings --------------------------------------------------------------

function applySettings(next: SettingsPayload): void {
  settings = next;
  const desk = cssName(next.deskMaterial);
  // Until an image is chosen, "custom" shows the default wood instead of an empty desk.
  scene.dataset.desk = desk === 'custom-image' && !next.customDeskImageUrl ? 'warm-walnut' : desk;
  scene.style.setProperty('--desk-image', next.customDeskImageUrl ? `url(${JSON.stringify(next.customDeskImageUrl)})` : 'none');
  scene.dataset.sleeve = cssName(next.albumSleeveStyle);
  scene.classList.toggle('printed-sleeve', PRINTED_SLEEVES.has(scene.dataset.sleeve));
  scene.dataset.vinyl = cssName(next.vinylStyle);
  scene.dataset.deck = cssName(next.deckFinish);
  scene.dataset.light = cssName(next.lightMood);
  scene.dataset.quality = cssName(next.quality);
  const classes: Record<string, boolean> = {
    'grain-enabled': next.filmGrainEnabled, 'dust-enabled': next.dustParticlesEnabled, 'ambient-enabled': next.artworkAmbientLightingEnabled,
    'show-info': next.showSongInformation, 'reduce-motion': next.reduceMotion, 'mirrored': next.mirrored, 'low-power': next.lowPowerMode
  };
  for (const [name, enabled] of Object.entries(classes)) scene.classList.toggle(name, enabled);
  scene.style.setProperty('--grain-opacity', String(next.filmGrainIntensity * .45));
  scene.style.setProperty('--dust-opacity', String(next.dustIntensity));
  scene.style.setProperty('--ambient-opacity', String(next.ambientLightingIntensity));
  scene.style.setProperty('--scene-scale', String(next.sceneScale));
  scene.style.setProperty('--scene-offset', `${next.sceneOffset}%`);
  deskClock.update(next.showClock, next.locale);
  scene.style.setProperty('--transition-duration', `${next.transitionSeconds}s`);
  rim.enabled = audioActive() && next.audioVisualizerEnabled;
  rim.pixelRatio = next.quality === 'High' ? Math.min(2, window.devicePixelRatio) : 1;
  if (!audioActive()) bassTarget = 0;
  renderParallax();
  shownSecond = -1;
  wake();
}

// ---- Pointer ----------------------------------------------------------------

function movePointer(x: number, y: number): void {
  pointerParallax = { x: clamp(x, -1, 1), y: clamp(y, -1, 1) };
  renderParallax();
}

function renderParallax(): void {
  const strength = settings?.mouseParallaxEnabled && !reducedMotion() && !paused ? settings.parallaxStrength : 0;
  scene.style.setProperty('--parallax-x', `${(pointerParallax.x * strength).toFixed(3)}px`);
  scene.style.setProperty('--parallax-y', `${(pointerParallax.y * strength).toFixed(3)}px`);
}

/** The native host forwards positions, because Windows never delivers real mouse input behind the desktop icons. */
function elementAtPointer(): Element | null {
  return document.elementFromPoint((pointerParallax.x + 1) / 2 * window.innerWidth, (pointerParallax.y + 1) / 2 * window.innerHeight);
}

function updatePointerHover(): void {
  const hovered = scene.classList.contains('interactive') ? elementAtPointer()?.closest('button:not(:disabled), .track') : null;
  scene.querySelectorAll('.hovered').forEach((item) => { if (item !== hovered) item.classList.remove('hovered'); });
  hovered?.classList.add('hovered');
}

function activate(target: Element | null | undefined, clientX: number): void {
  const button = target?.closest<HTMLButtonElement>('[data-command]');
  if (button && !button.disabled) host.send({ command: button.dataset.command } as Command);
  else if (target?.closest('#seek') && playback.canSeek && clock.duration > 0) {
    const bounds = seek.getBoundingClientRect();
    host.send({ command: 'seek', seconds: clamp((clientX - bounds.left) / bounds.width, 0, 1) * clock.duration });
  }
}

// ---- Frame loop ----------------------------------------------------------------

/** Moves a value toward its target independently of the frame rate. */
const approach = (value: number, target: number, rate: number, elapsed: number): number => {
  const next = value + (target - value) * (1 - Math.exp(-rate * elapsed));
  return Math.abs(target - next) < .002 ? target : next;
};

function wake(): void {
  if (paused || frameRequest) return;
  lastFrame = performance.now();
  frameRequest = requestAnimationFrame(frame);
}

function frame(now: number): void {
  frameRequest = requestAnimationFrame(frame);
  const limit = lowPower() ? 30 : settings?.targetFps ?? 60;
  // Half a frame of tolerance keeps a 60 fps target at 60 on a 60 Hz display.
  if (now - lastFrame < 1000 / limit - 4) return;
  const elapsed = clamp((now - lastFrame) / 1000, 0, .1);
  lastFrame = now;
  if (!advance(now, elapsed)) { cancelAnimationFrame(frameRequest); frameRequest = 0; }
}

/** Draws one frame and reports whether anything is still moving; a silent desk costs no frames at all. */
function advance(now: number, elapsed: number): boolean {
  const spinning = clock.playing && hasTrack && !reducedMotion();
  // A heavy platter: quick to start, slow to stop.
  velocity = approach(velocity, spinning ? DEGREES_PER_SECOND * (settings?.vinylSpeed ?? 1) : 0, spinning ? 2.2 : 1.4, elapsed);
  if (velocity < .5 && !spinning) velocity = 0;
  if (velocity > 0) {
    rotation = (rotation + velocity * elapsed) % 360;
    record.style.transform = `rotate(${rotation.toFixed(2)}deg)`;
  }

  if (now - audioAt > AUDIO_TIMEOUT) { bassTarget = 0; rim.setTargets([]); }
  const previousBass = bass;
  bass = approach(bass, audioActive() ? bassTarget : 0, bassTarget > bass ? 22 : 6, elapsed);
  if (bass !== previousBass) scene.style.setProperty('--bass', bass.toFixed(3));
  const visualizing = rim.render(elapsed);

  if (spinning && settings?.dustParticlesEnabled && !lowPower()) driftDust(elapsed);
  const armMoving = moveArm(now, elapsed);
  const second = Math.floor(clock.seconds(now));
  if (second !== shownSecond) { shownSecond = second; renderTimeline(now); }
  return velocity > 0 || visualizing || bass > 0 || armMoving || clock.playing || now < changingUntil;
}

function driftDust(elapsed: number): void {
  dustTime += elapsed;
  // Dust spans the whole screen, so each step recomposites everything, at triple the cost of the record alone.
  // It moves a few pixels per second; twelve steps look the same as sixty.
  if (dustTime - dustDrawnAt < 1 / 12) return;
  dustDrawnAt = dustTime;
  for (const { speck, seconds, offset } of dust) {
    const swing = .5 - .5 * Math.cos(Math.PI * (dustTime / seconds + offset));
    speck.style.transform = `translate3d(${(swing * 60 - 12).toFixed(2)}px, ${(22 - swing * 86).toFixed(2)}px, 0)`;
  }
}

function moveArm(now: number, elapsed: number): boolean {
  const animated = settings?.tonearmAnimation ?? true;
  const changing = now < changingUntil;
  const onRecord = hasTrack && (clock.playing || clock.progress(now) > 0) && !changing;
  const target = !animated ? angleForProgress(0) : onRecord ? angleForProgress(clock.progress(now)) : REST_ANGLE;
  const immediate = reducedMotion();
  const next = immediate ? target : approach(armAngle, target, 3.2, elapsed);
  // The needle touches down only after the arm has arrived above its groove.
  const lowered = (!animated || (onRecord && clock.playing)) && Math.abs(target - next) < .6;
  const lift = immediate ? Number(!lowered) : approach(armLift, lowered ? 0 : 1, 6, elapsed);
  const tremble = lowered && bass > 0 ? bass * .12 : 0;
  if (next !== armAngle || lift !== armLift || tremble > 0 || lastFrame === now) {
    const angle = (next + tremble).toFixed(3);
    arm.style.transform = `translateY(${(-.5 * lift).toFixed(3)}%) rotate(${angle}deg)`;
    armShadow.style.transform = `translate(${(.35 + .9 * lift).toFixed(3)}%, ${(.6 + 1.5 * lift).toFixed(3)}%) rotate(${angle}deg)`;
  }
  const moving = next !== armAngle || lift !== armLift;
  armAngle = next; armLift = lift;
  return moving;
}

function renderTimeline(now: number): void {
  const visible = hasTrack && clock.duration > 0 && (settings?.showPlaybackProgress ?? true);
  timeline.hidden = !visible;
  if (!visible) return;
  setText(elapsedText, formatTime(clock.seconds(now)));
  setText(totalText, formatTime(clock.duration));
  progress.style.transform = `scaleX(${clock.progress(now).toFixed(4)})`;
}

// ---- Messages --------------------------------------------------------------------

function accept(message: SceneMessage): void {
  if (message?.version !== 1) return;
  switch (message.type) {
    case 'media.track': applyTrack(message.payload); break;
    case 'media.playback': applyPlayback(message.payload); break;
    case 'media.timeline': applyTimeline(message.payload.positionSeconds, message.payload.durationSeconds); break;
    case 'audio.level':
      if (!audioActive()) break;
      audioAt = performance.now();
      bassTarget = clamp(Number(message.payload.bass) || 0, 0, 1);
      rim.setTargets(message.payload.bands ?? []);
      wake();
      break;
    case 'settings.update': {
      let success = true;
      try { applySettings(message.payload); } catch (error) { success = false; console.error(error); }
      if (message.requestId) host.acknowledge(message.requestId, success);
      break;
    }
    case 'interaction.update':
      scene.classList.toggle('interactive', message.payload.enabled);
      updatePointerHover();
      break;
    case 'runtime.pause':
      paused = message.payload.paused;
      scene.classList.toggle('runtime-paused', paused);
      if (paused) { cancelAnimationFrame(frameRequest); frameRequest = 0; } else { renderParallax(); wake(); }
      break;
    case 'pointer.update':
      movePointer(message.payload.x, message.payload.y);
      if (scene.classList.contains('interactive')) updatePointerHover();
      break;
    case 'pointer.click': activate(elementAtPointer(), (pointerParallax.x + 1) / 2 * window.innerWidth); break;
  }
}

host = connect(accept);
if (host.receivesMouse) scene.classList.add('interactive');
scene.addEventListener('click', (event) => { if (host.receivesMouse) activate(event.target as Element, event.clientX); });
window.addEventListener('mousemove', (event) => movePointer((event.clientX / window.innerWidth - .5) * 2, (event.clientY / window.innerHeight - .5) * 2), { passive: true });
for (const name of ['selectstart', 'dragstart', 'contextmenu', 'drop', 'dragover']) document.addEventListener(name, (event) => event.preventDefault());
document.addEventListener('wheel', (event) => { if (event.ctrlKey) event.preventDefault(); }, { passive: false });
document.addEventListener('visibilitychange', () => { if (!document.hidden) wake(); });
wake();
host.ready();
