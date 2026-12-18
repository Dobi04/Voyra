import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  test: {
    environment: 'jsdom',
    setupFiles: './src/test/setup.ts',
    restoreMocks: true,
  },
  server: {
    proxy: {
      '/api': {
        target: 'https://localhost:7084',
        changeOrigin: true,
        secure: false,
      },
    },
  },
})
