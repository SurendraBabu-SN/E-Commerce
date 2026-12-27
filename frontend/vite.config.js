import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    // Calls to /api go to the .NET API, so the login cookie works without CORS
    proxy: { '/api': 'http://localhost:5080' }
  }
})
