import type { Command, SceneMessage } from './protocol.ts';

interface WebViewBridge { postMessage(message: unknown): void; addEventListener(type: 'message', listener: (event: MessageEvent<SceneMessage>) => void): void }

export interface Host {
  /** True when the page gets real mouse input, as in Lively. The native desktop host forwards it as messages. */
  receivesMouse: boolean;
  send(command: Command): void;
  acknowledge(requestId: string, success: boolean): void;
  ready(): void;
}

const ENDPOINT = 'ws://127.0.0.1:17842/wynil/';

export function connect(accept: (message: SceneMessage) => void): Host {
  const webview = (window as { chrome?: { webview?: WebViewBridge } }).chrome?.webview;
  if (webview) {
    webview.addEventListener('message', (event) => accept(event.data));
    const post = (message: object): void => webview.postMessage({ version: 1, ...message });
    return {
      receivesMouse: false,
      send: (command) => post({ type: 'command', ...command }),
      acknowledge: (requestId, success) => post({ type: 'settings.applied', requestId, success }),
      ready: () => post({ type: 'ready' })
    };
  }

  if (import.meta.env.DEV && new URLSearchParams(location.search).has('demo')) {
    let demo: { send(command: Command): void } | undefined;
    return { receivesMouse: true, send: (command) => demo?.send(command), acknowledge: () => {}, ready: () => void import('./demo.ts').then((module) => { demo = module.startDemo(accept); }) };
  }

  let socket: WebSocket | undefined;
  const open = (token: string, attempt = 0): void => {
    socket = new WebSocket(`${ENDPOINT}?role=viewer&token=${token}`);
    socket.onopen = () => { attempt = 0; };
    socket.onmessage = (event) => { try { accept(JSON.parse(String(event.data)) as SceneMessage); } catch (error) { console.error(error); } };
    // Lively usually starts before Wynil, and Wynil may be restarted at any time.
    socket.onclose = () => window.setTimeout(() => open(token, attempt + 1), Math.min(15_000, 1000 * 1.6 ** attempt));
  };
  return {
    receivesMouse: true,
    send: (command) => { if (socket?.readyState === WebSocket.OPEN) socket.send(JSON.stringify({ type: 'command', ...command })); },
    acknowledge: () => {},
    ready: () => {
      const start = (token: string | null | undefined): void => { if (token && /^[a-f0-9]{64}$/.test(token)) open(token); };
      const query = new URLSearchParams(location.search).get('token');
      if (query) { start(query); return; }
      // Written next to index.html by configure-lively.ps1 and never committed.
      const script = document.createElement('script');
      script.src = './wynil-token.js';
      script.onload = () => start((window as { wynilToken?: string }).wynilToken);
      document.head.append(script);
    }
  };
}
