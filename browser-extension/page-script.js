// Runs in the page's own world: only there are navigator.mediaSession metadata and handlers visible.
(() => {
  const CHANNEL = 'wynil-media-v1';
  const handlers = new Map();
  const session = navigator.mediaSession;
  if (session?.setActionHandler) {
    const original = session.setActionHandler.bind(session);
    session.setActionHandler = (action, handler) => {
      if (handler) handlers.set(action, handler); else handlers.delete(action);
      return original(action, handler);
    };
  }

  const elements = new Set();
  const track = (event) => { if (event.target instanceof HTMLMediaElement) { elements.add(event.target); publish(); } };
  const currentMedia = () => {
    for (const element of document.querySelectorAll('audio,video')) elements.add(element);
    const candidates = [...elements].filter((item) => item.currentSrc || item.srcObject);
    // Muted autoplaying previews and adverts are not what the user is listening to.
    return candidates.find((item) => !item.paused && !item.ended && !item.muted) ||
      candidates.find((item) => !item.paused && !item.ended && session?.metadata) ||
      (session?.metadata ? candidates[0] : undefined);
  };

  let last = '';
  let active = false;
  let lastPosition = 0;
  let lastAt = 0;

  function publish() {
    const media = currentMedia();
    const metadata = session?.metadata;
    const playing = media ? !media.paused && !media.ended : Boolean(metadata) && session.playbackState === 'playing';
    if (!media && !metadata) {
      if (active) { active = false; last = ''; window.postMessage({ channel: CHANNEL, type: 'idle' }, location.origin); }
      return;
    }
    const duration = media && Number.isFinite(media.duration) ? media.duration : 0;
    const position = media && Number.isFinite(media.currentTime) ? media.currentTime : 0;
    const artwork = [...(metadata?.artwork ?? [])].sort((a, b) => parseInt(b.sizes || '0', 10) - parseInt(a.sizes || '0', 10))[0]?.src ?? null;
    const payload = {
      title: (metadata?.title || document.title || 'Browser media').slice(0, 500),
      artist: (metadata?.artist || '').slice(0, 500),
      album: (metadata?.album || '').slice(0, 500),
      sourceApplication: location.hostname.replace(/^www\./, '').slice(0, 100),
      sourceId: `browser:${location.hostname}`.slice(0, 200),
      isPlaying: playing,
      durationSeconds: duration,
      canPlayPause: Boolean(media) || handlers.has('play') || handlers.has('pause'),
      canSkipNext: handlers.has('nexttrack'),
      canSkipPrevious: handlers.has('previoustrack'),
      canSeek: Boolean(media) && duration > 0,
      artwork
    };
    // The companion extrapolates time itself, so only real jumps are worth a message.
    const now = performance.now();
    const expected = lastPosition + (playing ? (now - lastAt) / 1000 * (media?.playbackRate ?? 1) : 0);
    const serialized = JSON.stringify(payload);
    if (serialized === last && Math.abs(position - expected) < 1.5) return;
    last = serialized; lastPosition = position; lastAt = now; active = true;
    window.postMessage({ channel: CHANNEL, type: 'media', payload: { ...payload, positionSeconds: position } }, location.origin);
  }

  function run(command, seconds) {
    const media = currentMedia();
    if (command === 'toggle') {
      const playing = media ? !media.paused : session?.playbackState === 'playing';
      const handler = handlers.get(playing ? 'pause' : 'play');
      if (handler) handler({ action: playing ? 'pause' : 'play' });
      else if (media) { if (playing) media.pause(); else void media.play(); }
    } else if (command === 'next') handlers.get('nexttrack')?.({ action: 'nexttrack' });
    else if (command === 'previous') handlers.get('previoustrack')?.({ action: 'previoustrack' });
    else if (command === 'seek' && media && Number.isFinite(seconds)) media.currentTime = seconds;
    setTimeout(publish, 120);
  }

  window.addEventListener('message', (event) => {
    if (event.source !== window || event.data?.channel !== CHANNEL) return;
    if (event.data.type === 'command') run(event.data.command, event.data.seconds);
    else if (event.data.type === 'resend') { last = ''; publish(); }
  });
  for (const name of ['play', 'playing', 'pause', 'ended', 'seeked', 'durationchange', 'emptied', 'volumechange'])
    document.addEventListener(name, track, true);
  setInterval(publish, 1000);
})();
