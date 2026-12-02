import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'VITE_');
  const connections = new Set(["'self'"]);
  for (const value of [env.VITE_API_URL, env.VITE_SIGNALR_URL]) {
    if (!value || value.startsWith('/')) continue;
    const url = new URL(value);
    if (!['https:', 'http:', 'wss:', 'ws:'].includes(url.protocol)) throw new Error('Invalid API origin');
    connections.add(url.origin);
    if (url.protocol === 'https:' || url.protocol === 'http:') connections.add(url.origin.replace(/^http/, 'ws'));
  }
  const policy = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; img-src 'self' data: blob:; font-src 'self' data: https://fonts.gstatic.com; media-src 'self' blob: data:; object-src 'none'; base-uri 'none'; form-action 'self'; connect-src " + [...connections].join(' ');
  return {
    plugins: [react(), {
      name: 'production-csp',
      apply: 'build',
      transformIndexHtml: { order: 'pre', handler: () => [
        { tag: 'meta', attrs: { 'http-equiv': 'Content-Security-Policy', content: policy }, injectTo: 'head-prepend' },
      ] },
    }],
    server: { host: '0.0.0.0' },
  };
});
