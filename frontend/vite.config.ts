import { fileURLToPath, URL } from 'node:url'
import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url))
    }
  },
  server: {
    port: 5173,
    proxy: {
      // Anchored with a trailing slash: a bare '/api' prefix also swallowed the SPA routes
      // /api-tester, /api-builder and /api-docs on a hard refresh (404 from the backend).
      '^/api/': {
        target: process.env.BACKEND_URL || 'http://localhost:5000',
        changeOrigin: true
      },
      // Local APIM gateway — clients call /gateway/<api-path>/<operation>; the /gateway page itself stays in the SPA
      '^/gateway/': {
        target: process.env.BACKEND_URL || 'http://localhost:5000',
        changeOrigin: true
      }
    }
  }
})
