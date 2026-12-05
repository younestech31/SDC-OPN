import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

const dotnetApiTarget = process.env.DOTNET_API_URL || 'http://127.0.0.1:3000';

export default defineConfig({
  plugins: [react(), tailwindcss()],
  build: {
    outDir: 'dist',
    emptyOutDir: true,
    sourcemap: false,
  },
  server: {
    // Loopback by default (SEC-01); set HOST=0.0.0.0 explicitly for sandbox/preview use.
    host: process.env.HOST ?? '127.0.0.1',
    allowedHosts: true,
    proxy: {
      '/api': {
        target: dotnetApiTarget,
        changeOrigin: false,
      },
    },
  },
  preview: {
    host: process.env.HOST ?? '127.0.0.1',
    allowedHosts: true,
  },
});
