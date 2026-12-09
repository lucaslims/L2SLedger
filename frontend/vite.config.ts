import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { VitePWA } from 'vite-plugin-pwa';
import path from 'path';

const devHost = process.env.FRONTEND_DEV_HOST || '127.0.0.1';
const previewHost = process.env.FRONTEND_PREVIEW_HOST || '127.0.0.1';
const shouldGenerateSourceMaps = process.env.GENERATE_SOURCEMAP === 'true';

// https://vitejs.dev/config/
export default defineConfig(({ mode }) => ({
  // Em produção nenhuma variável VITE_* entra em import.meta.env: a configuração chega
  // ao navegador só pelo Runtime_Env (window.__ENV__, gerado por docker/env.sh).
  envPrefix: mode === 'production' ? 'L2S_NO_CLIENT_ENV_' : 'VITE_',
  plugins: [
    react(),
    VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['favicon.ico', 'robots.txt', 'icons/*.png'],
      manifest: {
        name: 'L2SLedger - Controle Financeiro',
        short_name: 'L2SLedger',
        description: 'Sistema de controle financeiro pessoal',
        theme_color: '#0EA5E9',
        background_color: '#ffffff',
        display: 'standalone',
        orientation: 'portrait',
        scope: '/',
        start_url: '/',
        icons: [
          {
            src: '/icons/icon-192.png',
            sizes: '192x192',
            type: 'image/png',
          },
          {
            src: '/icons/icon-512.png',
            sizes: '512x512',
            type: 'image/png',
          },
          {
            src: '/icons/icon-512.png',
            sizes: '512x512',
            type: 'image/png',
            purpose: 'any maskable',
          },
        ],
      },
      workbox: {
        cleanupOutdatedCaches: true,
        skipWaiting: true,
        clientsClaim: true,
        runtimeCaching: [
          {
            urlPattern: /^https:\/\/fonts\.googleapis\.com\/.*/i,
            handler: 'CacheFirst',
            options: {
              cacheName: 'google-fonts-cache',
              expiration: {
                maxEntries: 10,
                maxAgeSeconds: 60 * 60 * 24 * 365, // 1 year
              },
              cacheableResponse: {
                statuses: [0, 200],
              },
            },
          },
        ],
      },
    }),
  ],
  resolve: {
    alias: {
      '@': path.resolve(__dirname, './src'),
    },
  },
  build: {
    rollupOptions: {
      output: {
        manualChunks(id) {
          // Core bundle - loaded first
          if (
            id.includes('node_modules/react/') ||
            id.includes('node_modules/react-dom/') ||
            id.includes('node_modules/react-router-dom/')
          ) {
            return 'vendor';
          }

          // Public pages (login, register)
          if (
            id.includes('/src/features/auth/pages/LoginPage') ||
            id.includes('/src/features/auth/pages/RegisterPage') ||
            id.includes('/src/features/auth/pages/VerifyEmailPage') ||
            id.includes('/src/features/auth/pages/PendingApprovalPage')
          ) {
            return 'public';
          }

          // Protected pages (lazy loaded after auth)
          // Will be split automatically by dynamic imports
          return undefined;
        },
      },
    },
    sourcemap: shouldGenerateSourceMaps,
    minify: 'esbuild',
    target: 'es2020',
  },
  server: {
    port: 3000,
    strictPort: true,
    host: devHost,
    proxy: {
      '/api': {
        target: 'http://localhost:8080',
        changeOrigin: true,
        secure: false,
      },
    },
  },
  preview: {
    port: 5173,
    strictPort: true,
    host: previewHost,
  },
}));
