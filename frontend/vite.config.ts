import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import { VitePWA } from 'vite-plugin-pwa'

export default defineConfig(({ isSsrBuild }) => ({
  plugins: [vue(), ...(!isSsrBuild ? [VitePWA({
    strategies: 'injectManifest', srcDir: 'src', filename: 'sw.ts', registerType: 'prompt',
    manifest: {
      id: '/', name: 'DayDropCal', short_name: 'DayDropCal', description: 'A little joy behind every door.',
      start_url: '/', scope: '/', display: 'standalone', theme_color: '#123a35', background_color: '#123a35',
      icons: [
        { src: '/icon-192.png', sizes: '192x192', type: 'image/png', purpose: 'any' },
        { src: '/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any maskable' }
      ]
    },
    includeAssets: ['apple-touch-icon.png'],
    injectManifest: { globPatterns: ['**/*.{js,css,html,svg,png,webmanifest}'] }
  })] : [])],
  server: { proxy: { '/api': 'http://localhost:5080', '/healthz': 'http://localhost:5080' } },
}))
