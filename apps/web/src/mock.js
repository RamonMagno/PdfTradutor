// Dados falsos da lista de traduções, só no servidor de desenvolvimento: `npm run dev` e abra /?mock.
// Imita a API: paginação por cursor, busca sem acento por palavras e idiomas, filtros e resumo.
// Pausar, retomar e excluir mudam só a memória; recarregar a página volta tudo ao início.

const TITULOS = [
  'Clean Architecture', 'Domain-Driven Design', 'Designing Data-Intensive Applications', 'The Pragmatic Programmer',
  'Refactoring', 'Site Reliability Engineering', 'Kubernetes in Action', 'Building Microservices', 'Release It!',
  'Cien años de soledad', 'Don Quijote de la Mancha', 'Dom Casmurro', 'Memórias Póstumas de Brás Cubas',
  'The Phoenix Project', 'Accelerate', 'Team Topologies', 'Working Effectively with Legacy Code', 'Code Complete',
]
const CORES = ['#1f4e8c', '#b44c15', '#2d7550', '#6b3fa0', '#8d6516', '#0f6e7a', '#9c2f4a', '#34495e']
const SITUACOES = ['Concluido', 'Concluido', 'Concluido', 'NaFila', 'NaFila', 'Pausado', 'Erro', 'Concluido']
const ORIGENS = { pt: 'Portuguese', en: 'English', es: 'Spanish' }
const ALIAS = { pt: 'pt', portugues: 'pt', portuguese: 'pt', en: 'en', ingles: 'en', english: 'en', es: 'es', espanhol: 'es', spanish: 'es', espanol: 'es' }
const PAGINA = 20
const espera = () => new Promise(r => setTimeout(r, 450)) // dá tempo de ver o esqueleto

const sem = s => s.normalize('NFD').replace(/\p{Mn}/gu, '').toLowerCase()

let itens = Array.from({ length: 57 }, (_, i) => {
  const titulo = TITULOS[i % TITULOS.length] + (i >= TITULOS.length ? ` vol ${Math.floor(i / TITULOS.length) + 1}` : '')
  const origem = /[ñá]|soledad|Quijote/.test(titulo) ? 'es' : /[ãóá]|Casmurro|Brás/.test(titulo) ? 'pt' : 'en'
  const destino = origem === 'pt' ? 'en' : 'pt'
  const status = i === 0 ? 'Traduzindo' : SITUACOES[i % SITUACOES.length]
  const total = 120 + ((i * 37) % 380)
  const feitas = status === 'Concluido' ? total : status === 'NaFila' ? 0 : Math.floor(total * ((i * 13) % 90) / 100)
  return {
    id: `00000000-0000-4000-8000-${String(i).padStart(12, '0')}`,
    arquivo: `${titulo.replaceAll(' ', '-')}.pdf`,
    idiomaDestino: destino,
    idiomaOrigem: status === 'NaFila' ? null : ORIGENS[origem],
    status, totalPaginas: status === 'NaFila' ? 0 : total, paginasTraduzidas: feitas,
    erro: status === 'Erro' ? 'O modelo de IA não respondeu (tempo esgotado).' : null,
    criadoEm: new Date(Date.UTC(2026, 11, 8, 12) - i * 5.5 * 3600e3).toISOString(),
    _cor: CORES[i % CORES.length], _titulo: titulo,
  }
})

function filtrar({ busca, situacao, idioma } = {}) {
  const termos = sem(busca ?? '').split(/[\s\-_.,;/()]+/).filter(Boolean)
  return itens.filter(t =>
    (!situacao || situacao.split(',').includes(t.status)) &&
    (!idioma || t.idiomaDestino === idioma) &&
    termos.every(w => sem(t.arquivo).includes(w) ||
      (ALIAS[w] && (t.idiomaDestino === ALIAS[w] || t.idiomaOrigem === ORIGENS[ALIAS[w]]))))
}

const publico = ({ _cor, _titulo, ...t }) => t

export async function listar(cursor, filtros = {}, limite = PAGINA) {
  await espera()
  const lista = filtrar(filtros)
  const inicio = cursor ? lista.findIndex(t => t.id === cursor) + 1 : 0 // cursor = id do último recebido
  const pagina = lista.slice(inicio, inicio + limite)
  return { itens: pagina.map(publico), proximo: inicio + limite < lista.length ? pagina.at(-1).id : null }
}

export async function resumo(filtros = {}) {
  const lista = filtrar({ ...filtros, situacao: '' })
  const porSituacao = { NaFila: 0, Traduzindo: 0, Pausado: 0, Concluido: 0, Erro: 0 }
  for (const t of lista) porSituacao[t.status]++
  return { total: lista.length, porSituacao }
}

const achar = id => itens.find(t => t.id === id)

// A tradução em andamento avança algumas páginas a cada consulta, para ver a barra andar.
export async function obter(id) {
  const t = achar(id)
  if (t.status === 'Traduzindo') {
    t.totalPaginas ||= 240
    t.paginasTraduzidas = Math.min(t.totalPaginas, t.paginasTraduzidas + 3)
    if (t.paginasTraduzidas === t.totalPaginas) t.status = 'Concluido'
  }
  return publico(t)
}
export async function pausar(id) { await espera(); const t = achar(id); t.status = 'Pausado'; return publico(t) }
export async function retomar(id) { await espera(); const t = achar(id); t.status = 'NaFila'; t.erro = null; return publico(t) }
export async function iniciar(id) {
  await espera()
  for (const t of itens) if (t.status === 'Traduzindo') t.status = 'Pausado'
  const t = achar(id)
  t.status = 'Traduzindo'
  return publico(t)
}
export const eu = async () => ({ nome: 'Leitora de Teste', email: 'teste@exemplo.com' })
export const sair = () => { location.href = '/?mock' }
export async function excluir(id) { await espera(); itens = itens.filter(t => t.id !== id); return null }
export const pdfUrl = () => '#'

const esc = s => s.replace(/[&<>]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' })[c])
export function capaUrl(id) {
  const t = achar(id)
  if (!t) return ''
  const linhas = t._titulo.split(' ').reduce((acc, w) => {
    const ult = acc.at(-1)
    if (ult && (ult + ' ' + w).length <= 14) acc[acc.length - 1] = ult + ' ' + w
    else acc.push(w)
    return acc
  }, [])
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 300 424">
    <rect width="300" height="424" fill="${t._cor}"/>
    <rect x="22" y="22" width="256" height="380" fill="none" stroke="#fff" stroke-opacity=".35" stroke-width="2"/>
    ${linhas.map((l, i) => `<text x="150" y="${120 + i * 38}" font-family="Georgia,serif" font-size="30" fill="#fff" text-anchor="middle">${esc(l)}</text>`).join('')}
    <circle cx="150" cy="300" r="34" fill="#fff" fill-opacity=".18"/>
    <text x="150" y="380" font-family="sans-serif" font-size="14" fill="#fff" fill-opacity=".75" text-anchor="middle">LIVRO DE TESTE</text>
  </svg>`
  return `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`
}

export async function enviar(arquivo, idioma) {
  await espera()
  const t = {
    ...itens[0], id: crypto.randomUUID(), arquivo: arquivo.name, idiomaDestino: ['pt', 'en', 'es'][idioma - 1], idiomaOrigem: null,
    status: 'NaFila', totalPaginas: 0, paginasTraduzidas: 0, erro: null, criadoEm: new Date().toISOString(), _titulo: arquivo.name.replace(/\.pdf$/i, ''),
  }
  itens = [t, ...itens]
  return publico(t)
}
