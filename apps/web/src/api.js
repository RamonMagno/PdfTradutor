// Cliente fino da API. Erros viram Error com o texto que a API devolveu.
async function req(url, opts) {
  const r = await fetch(url, opts)
  if (!r.ok) {
    let msg = await r.text()
    try { msg = JSON.parse(msg) } catch { /* texto puro */ }
    if (typeof msg !== 'string') msg = msg?.title ?? `Erro ${r.status}`
    throw new Error(msg || (r.status === 404 ? 'Não encontrado.' : `Erro ${r.status}`))
  }
  return r.status === 204 ? null : r.json()
}
const json = (method, body) => ({ method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })

// Traduções (/traducoes)
export const listar = (cursor, limite = 20) =>
  req(`/traducoes?limite=${limite}` + (cursor ? `&cursor=${encodeURIComponent(cursor)}` : ''))
export const obter = id => req(`/traducoes/${id}`)
export const pausar = id => req(`/traducoes/${id}/pausar`, { method: 'POST' })
export const retomar = id => req(`/traducoes/${id}/retomar`, { method: 'POST' })
export const excluir = id => req(`/traducoes/${id}`, { method: 'DELETE' })
export const pdfUrl = id => `/traducoes/${id}/pdf`
export function enviar(arquivo, idioma) {
  const f = new FormData()
  f.append('arquivo', arquivo)
  f.append('idioma', idioma)
  return req('/traducoes', { method: 'POST', body: f })
}

// Provedores de IA (/ai)
export const provedores = () => req('/ai/providers')
export const conexoes = () => req('/ai/connections')
export const criarConexao = c => req('/ai/connections', json('POST', c))
export const editarConexao = (id, c) => req(`/ai/connections/${id}`, json('PUT', c))
export const excluirConexao = id => req(`/ai/connections/${id}`, { method: 'DELETE' })
export const modelos = () => req('/ai/models')
export const criarModelo = m => req('/ai/models', json('POST', m))
export const tornarPadrao = id => req(`/ai/models/${id}/default`, { method: 'POST' })
export const testarModelo = id => req(`/ai/models/${id}/test`, { method: 'POST' })
export const excluirModelo = id => req(`/ai/models/${id}`, { method: 'DELETE' })
