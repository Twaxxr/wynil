const ENDPOINT = 'ws://127.0.0.1:17842/wynil/';
const PING_INTERVAL = 20_000; // Chrome suspends a worker after 30 s without socket traffic.
const MAXIMUM_ARTWORK_BYTES = 3 * 1024 * 1024;

/** Frames that currently expose media, keyed by "tab:frame". */
const frames = new Map();
let socket;
let pingTimer;
let retryAt = 0;
let sentFrame;
let sentArtworkFor = '';

const keyOf = (sender) => `${sender.tab?.id}:${sender.frameId ?? 0}`;

function selected() {
  return [...frames.values()].sort((a, b) => Number(b.payload.isPlaying) - Number(a.payload.isPlaying) || b.at - a.at)[0];
}

async function setStatus(text, color) {
  await chrome.action.setBadgeText({ text });
  if (color) await chrome.action.setBadgeBackgroundColor({ color });
}

async function connect() {
  if (socket || Date.now() < retryAt) return;
  retryAt = Date.now() + 3000;
  const { token } = await chrome.storage.local.get('token');
  if (!token || !/^[a-f0-9]{64}$/.test(token)) { void setStatus('!', '#b3541e'); return; }
  if (socket) return;
  const current = new WebSocket(`${ENDPOINT}?token=${encodeURIComponent(token)}`);
  socket = current;
  current.onopen = () => {
    sentArtworkFor = '';
    pingTimer = setInterval(() => current.send('{"type":"ping"}'), PING_INTERVAL);
    void setStatus('', undefined);
    void publish();
  };
  current.onmessage = (event) => {
    let message;
    try { message = JSON.parse(event.data); } catch { return; }
    if (message.type !== 'command' || !sentFrame) return;
    chrome.tabs.sendMessage(sentFrame.tabId, { type: 'command', command: message.command, seconds: message.seconds }, { frameId: sentFrame.frameId }).catch(() => {});
  };
  current.onclose = () => {
    clearInterval(pingTimer);
    if (socket === current) socket = undefined;
    void setStatus('off', '#5a6472');
  };
}

async function artworkDataUrl(url) {
  if (!url) return null;
  if (url.startsWith('data:image/')) return url.length < MAXIMUM_ARTWORK_BYTES ? url : null;
  if (!url.startsWith('https://')) return null;
  try {
    const response = await fetch(url, { credentials: 'omit', referrerPolicy: 'no-referrer' });
    const blob = await response.blob();
    if (!response.ok || !blob.type.startsWith('image/') || blob.size > MAXIMUM_ARTWORK_BYTES) return null;
    const bytes = new Uint8Array(await blob.arrayBuffer());
    let binary = '';
    for (let offset = 0; offset < bytes.length; offset += 0x8000) binary += String.fromCharCode(...bytes.subarray(offset, offset + 0x8000));
    return `data:${blob.type};base64,${btoa(binary)}`;
  } catch { return null; } // Many sites do not allow cross-origin reads of their covers; the track still works without one.
}

const post = (message) => { if (socket?.readyState === WebSocket.OPEN) socket.send(JSON.stringify(message)); };

async function publish() {
  const frame = selected();
  sentFrame = frame;
  if (socket?.readyState !== WebSocket.OPEN) { if (frame) await connect(); return; }
  if (!frame) { post({ type: 'idle' }); return; }
  const { artwork, ...payload } = frame.payload;
  const elapsed = payload.isPlaying ? (Date.now() - frame.at) / 1000 : 0;
  const positionSeconds = payload.durationSeconds > 0 ? Math.min(payload.durationSeconds, payload.positionSeconds + elapsed) : payload.positionSeconds + elapsed;
  post({ ...payload, positionSeconds });

  const song = [payload.sourceId, payload.title, payload.artist, payload.album, artwork].join('\u001f');
  if (!artwork || song === sentArtworkFor) return;
  sentArtworkFor = song;
  const data = await artworkDataUrl(artwork);
  // The song may have changed while the cover was loading.
  if (data && sentFrame === frames.get(frame.key) && sentArtworkFor === song) post({ ...payload, positionSeconds, artworkDataUrl: data });
}

chrome.runtime.onMessage.addListener((message, sender) => {
  if (!sender.tab) return;
  const key = keyOf(sender);
  if (message?.type === 'media') frames.set(key, { key, tabId: sender.tab.id, frameId: sender.frameId ?? 0, payload: message.payload, at: Date.now() });
  else if (message?.type === 'idle') { if (!frames.delete(key)) return; }
  else return;
  void publish();
});

chrome.tabs.onRemoved.addListener((tabId) => {
  let changed = false;
  for (const [key, frame] of frames) if (frame.tabId === tabId) changed = frames.delete(key) || changed;
  if (changed) void publish();
});

chrome.action.onClicked.addListener(() => chrome.runtime.openOptionsPage());
chrome.storage.onChanged.addListener(() => { retryAt = 0; socket?.close(); socket = undefined; void connect(); });
