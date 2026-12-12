const input = document.querySelector('#token');
const status = document.querySelector('#status');

function probe(token) {
  return new Promise((resolve) => {
    const socket = new WebSocket(`ws://127.0.0.1:17842/wynil/?token=${encodeURIComponent(token)}`);
    const timer = setTimeout(() => { socket.close(); resolve(false); }, 3000);
    socket.onopen = () => { clearTimeout(timer); socket.close(); resolve(true); };
    socket.onerror = () => { clearTimeout(timer); resolve(false); };
  });
}

chrome.storage.local.get('token').then(({ token }) => { input.value = token || ''; });
document.querySelector('form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const token = input.value.trim().toLowerCase();
  if (!/^[a-f0-9]{64}$/.test(token)) { status.textContent = 'The token must contain exactly 64 hexadecimal characters.'; return; }
  await chrome.storage.local.set({ token });
  status.textContent = 'Saved. Checking the connection…';
  status.textContent = await probe(token)
    ? 'Connected to Wynil. Reload open music tabs once to start sending.'
    : 'Saved, but Wynil did not answer. Check that it is running and that the token is current.';
});
