import { createRoot } from 'react-dom/client'
import App from './App.jsx'
import { eu } from './api.js'
import './app.css'

// A abertura do index.html fica na tela até saber quem entrou; sem login, eu() leva ao Keycloak e nunca resolve.
const usuario = await eu()
createRoot(document.getElementById('root')).render(<App usuario={usuario} />)
