import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// AP 0.2: Dev-Proxy statt CORS-Freischaltung (Stolperfallen-Hinweis im Plan)
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    proxy: {
      '/health': 'http://localhost:5000',
      '/api': 'http://localhost:5000',
    },
  },
})
