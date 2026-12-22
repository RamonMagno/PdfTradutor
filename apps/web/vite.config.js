import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// Em dev, a API roda no Docker (porta 8080); em produção a própria API serve este build.
export default defineConfig({
  plugins: [react()],
  server: {
    proxy: { '/traducoes': 'http://localhost:8080', '/ai': 'http://localhost:8080' },
  },
})
