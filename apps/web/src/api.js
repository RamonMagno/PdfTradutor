// Cliente fino da API. Erros viram Error com o texto que a API devolveu.
// Leituras (GET) tentam de novo quando a API está fora do ar ou reiniciando (rede caiu, 502/503/504),
// para a tela mostrar o carregamento em vez de um erro que some ao recarregar.
// Toda requisição leva `X-CSRF: 1` (a API recusa escrita por cookie sem ele); 401 manda para o login e volta à mesma tela.
const ESPERAS = [500, 1000, 2000]
async function req(url, opts = {}) {
  const leitura = !opts.method || opts.method === 'GET'
  // Sem Content-Type aqui: com FormData o navegador põe o multipart com o boundary.
  const comCsrf = { ...opts, headers: { ...opts.headers, 'X-CSRF': '1' } }
  let r
  for (let i = 0; ; i++) {
    try {
      r = await fetch(url, comCsrf)
      if (!leitura || i === ESPERAS.length || ![502, 503, 504].includes(r.status)) break
    } catch (e) {
      if (!leitura || i === ESPERAS.length) throw new Error('Não foi possível falar com o servidor. Verifique se a API está rodando.', { cause: e })
    }
    await new Promise(ok => setTimeout(ok, ESPERAS[i]))
  }
  if (r.status === 401) {
    location.href = '/auth/login?returnUrl=' + encodeURIComponent(location.pathname + location.search + location.hash)
    return new Promise(() => {}) // a página vai sair: quem chamou fica carregando em vez de mostrar um erro
  }
  if (!r.ok) {
    let msg = await r.text()
    try { msg = JSON.parse(msg) } catch { /* texto puro */ }
    if (typeof msg !== 'string') msg = msg?.title ?? `Erro ${r.status}`
    throw new Error(msg || (r.status === 404 ? 'Não encontrado.' : `Erro ${r.status}`))
  }
  return r.status === 204 ? null : r.json()
}
const json = (method, body) => ({ method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })

// Sessão (/auth): eu() devolve { nome, email }; sair() encerra o cookie e segue para a saída do Keycloak,
// que a API devolve em { url } porque o fetch não segue esse redirecionamento.
export let eu = () => req('/auth/me')
export let sair = async () => { location.href = (await req('/auth/logout', { method: 'POST' })).url }

// Traduções (/traducoes)
// filtros: { busca, situacao, idioma }; vazios ficam fora da URL.
const consulta = obj => new URLSearchParams(Object.entries(obj).filter(([, v]) => v)).toString()
export let listar = (cursor, filtros = {}, limite = 20) =>
  req(`/traducoes?${consulta({ limite, cursor, ...filtros })}`)
export let resumo = ({ busca, idioma } = {}) => req(`/traducoes/resumo?${consulta({ busca, idioma })}`)
export let obter = id => req(`/traducoes/${id}`)
export let pausar = id => req(`/traducoes/${id}/pausar`, { method: 'POST' })
export let retomar = id => req(`/traducoes/${id}/retomar`, { method: 'POST' })
export let iniciar = id => req(`/traducoes/${id}/iniciar`, { method: 'POST' })
export let excluir = id => req(`/traducoes/${id}`, { method: 'DELETE' })
export let pdfUrl = id => `/traducoes/${id}/pdf`
export let capaUrl = id => `/traducoes/${id}/capa`
export let enviar = function (arquivo, idioma) {
  const f = new FormData()
  f.append('arquivo', arquivo)
  f.append('idioma', idioma)
  return req('/traducoes', { method: 'POST', body: f })
}

// Modo de teste (só em `npm run dev`): /?mock troca as rotas de traduções por dados falsos em memória (src/mock.js).
if (import.meta.env.DEV && new URLSearchParams(location.search).has('mock'))
  ({ eu, sair, listar, resumo, obter, pausar, retomar, iniciar, excluir, pdfUrl, capaUrl, enviar } = await import('./mock.js'))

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
