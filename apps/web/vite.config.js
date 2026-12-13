import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// Em dev, a API roda no Docker (porta 8080); em produção a própria API serve este build.
// changeOrigin: false (a forma curta '/rota': url liga o changeOrigin): a API vê o Host da 5173
// e o login do Keycloak volta para cá, não para a 8080.
const api = { target: 'http://localhost:8080', changeOrigin: false }
export default defineConfig({
  plugins: [react()],
  server: {
    proxy: Object.fromEntries(['/traducoes', '/ai', '/auth', '/signin-oidc', '/signout-callback-oidc'].map(rota => [rota, api])),
  },
})
