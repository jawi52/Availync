import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  base: '/',
  plugins: [react()],
  optimizeDeps: {
    exclude: ['maplibre-gl'],
  },
  server: {
    proxy: {
      '/api': { target: 'http://localhost:5002', changeOrigin: true },
      '/hubs': { target: 'http://localhost:5002', changeOrigin: true, ws: true },
      '/signin-google': { target: 'http://localhost:5002', changeOrigin: true },
    },
  },
  test: {
    include: ['src/tests/**/*.test.{js,jsx}'],
    environment: 'jsdom',
    setupFiles: ['./src/tests/setup.js'],
  },
})
