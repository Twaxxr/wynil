// Bridges the page world and the extension. The page can only publish metadata; it never sees the token.
const CHANNEL = 'wynil-media-v1';

const send = (message) => {
  // After an extension update the old content script is orphaned and every call throws.
  if (!chrome.runtime?.id) return;
  chrome.runtime.sendMessage(message).catch(() => {});
};

window.addEventListener('message', (event) => {
  if (event.source !== window || event.data?.channel !== CHANNEL) return;
  if (event.data.type === 'media') send({ type: 'media', payload: event.data.payload });
  else if (event.data.type === 'idle') send({ type: 'idle' });
});

window.addEventListener('pagehide', () => send({ type: 'idle' }));

chrome.runtime.onMessage.addListener((message) => {
  if (message?.type === 'command') window.postMessage({ channel: CHANNEL, type: 'command', command: message.command, seconds: message.seconds }, location.origin);
  else if (message?.type === 'resend') window.postMessage({ channel: CHANNEL, type: 'resend' }, location.origin);
});
