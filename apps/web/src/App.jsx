import { useCallback, useEffect, useRef, useState } from 'react'
import * as api from './api.js'
import ModelosIa from './Ia.jsx'

const IDIOMAS = [
  { v: 1, code: 'PT', nome: 'Português' },
  { v: 2, code: 'EN', nome: 'Inglês' },
  { v: 3, code: 'ES', nome: 'Espanhol' },
]
const STATUS = {
  NaFila: 'Na fila',
  Traduzindo: 'Traduzindo',
  Pausado: 'Pausado',
  Concluido: 'Concluído',
  Erro: 'Erro',
}
// idiomaOrigem vem do Worker como nome em inglês.
const ORIGEM = { Portuguese: 'português', English: 'inglês', Spanish: 'espanhol' }
const ATIVOS =['NaFila', 'Traduzindo']
const POLL_MS = 4000
const dataHora = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })

export default function App() {
  const [itens, setItens] = useState([])
  const [proximo, setProximo] = useState(null)
  const [carregando, setCarregando] = useState(true)
  const [erro, setErro] = useState(null)

  const carregar = useCallback(async cursor => {
    setCarregando(true)
    setErro(null)
    try {
      const r = await api.listar(cursor)
      setItens(prev => (cursor ? [...prev, ...r.itens] : r.itens))
      setProximo(r.proximo)
    } catch (e) {
      setErro(e.message)
    } finally {
      setCarregando(false)
    }
  }, [])

  useEffect(() => { carregar(null) }, [carregar])

  const substituir = t => setItens(prev => prev.map(x => (x.id === t.id ? t : x)))

  // Só os pedidos em andamento mudam sozinhos; consulta cada um pelo detalhe em vez de recarregar as páginas.
  const ativos = itens.filter(t => ATIVOS.includes(t.status)).map(t => t.id).join()
  useEffect(() => {
    if (!ativos) return
    const timer = setInterval(() => {
      for (const id of ativos.split(',')) api.obter(id).then(substituir).catch(() => {})
    }, POLL_MS)
    return () => clearInterval(timer)
  }, [ativos])

  const emAndamento = itens.filter(t => t.status === 'Traduzindo').length
  const naFila = itens.filter(t => t.status === 'NaFila').length

  return (
    <div className="pagina">
      <header className="topo">
        <h1>PdfTradutor</h1>
        <Temas />
      </header>

      <section className="cartao novo" aria-labelledby="novo-titulo">
        <h2 id="novo-titulo">Novo pedido</h2>
        <Envio onEnviado={t => setItens(prev => [t, ...prev])} />
      </section>

      <ModelosIa />

      <main className="cartao quadro" aria-labelledby="quadro-titulo">
        <div className="barra">
          <h2 id="quadro-titulo">Pedidos</h2>
          <p className="resumo" aria-live="polite">{emAndamento} traduzindo · {naFila} na fila</p>
          <button className="btn" onClick={() => carregar(null)} disabled={carregando}>Atualizar</button>
        </div>

        {erro && <p className="aviso" role="alert">Não foi possível carregar os pedidos: {erro}</p>}

        {itens.length === 0 && !carregando && !erro ? (
          <div className="vazio">
            <p><strong>Nenhum pedido ainda.</strong></p>
            <p>Escolha um PDF e o idioma de destino em Novo pedido. A tradução entra na fila e aparece aqui com o progresso por página.</p>
          </div>
        ) : (
          <table className="partidas">
            <thead>
              <tr>
                <th scope="col">Destino</th>
                <th scope="col">Arquivo</th>
                <th scope="col">Páginas</th>
                <th scope="col">Situação</th>
                <th scope="col">Enviado</th>
                <th scope="col"><span className="sr">Ações</span></th>
              </tr>
            </thead>
            <tbody>
              {itens.map(t => <Linha key={t.id} t={t} onAtualizado={substituir} onExcluido={id => setItens(prev => prev.filter(x => x.id !== id))} />)}
              {carregando && [0, 1, 2].map(i => (
                <tr key={`sk${i}`} className="esqueleto" aria-hidden="true">
                  <td colSpan={6}><span /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}

        <footer className="rodape">
          <span>{itens.length} {itens.length === 1 ? 'pedido' : 'pedidos'}{proximo ? ' carregados' : ''}</span>
          {proximo && (
            <button className="btn" onClick={() => carregar(proximo)} disabled={carregando}>
              {carregando ? 'Carregando…' : 'Mais antigos'}
            </button>
          )}
        </footer>
      </main>
    </div>
  )
}

const TEMAS = [
  { id: 'claro', nome: 'Claro' },
  { id: 'escuro', nome: 'Escuro' },
  { id: 'salvia', nome: 'Sálvia' },
  { id: 'argila', nome: 'Argila' },
  { id: 'nevoa', nome: 'Névoa' },
]

// O tema inicial é aplicado no index.html antes do React, para não piscar.
function Temas() {
  const [tema, setTema] = useState(document.documentElement.dataset.tema)
  function escolher(id) {
    document.documentElement.dataset.tema = id
    localStorage.setItem('tema', id)
    setTema(id)
  }
  return (
    <div className="temas" role="radiogroup" aria-label="Tema">
      {TEMAS.map(t => (
        <button key={t.id} type="button" role="radio" aria-checked={tema === t.id} data-amostra={t.id} title={t.nome} onClick={() => escolher(t.id)}>
          <span className="sr">{t.nome}</span>
        </button>
      ))}
    </div>
  )
}

function Envio({ onEnviado }) {
  const [arquivo, setArquivo] = useState(null)
  const [idioma, setIdioma] = useState(2)
  const [enviando, setEnviando] = useState(false)
  const [erro, setErro] = useState(null)
  const input = useRef(null)

  async function enviar(e) {
    e.preventDefault()
    if (!arquivo) return input.current.click()
    setEnviando(true)
    setErro(null)
    try {
      onEnviado(await api.enviar(arquivo, idioma))
      setArquivo(null)
      input.current.value = ''
    } catch (e) {
      setErro(e.message)
    } finally {
      setEnviando(false)
    }
  }

  return (
    <form className="envio" onSubmit={enviar}>
      <label className="arquivo">
        <span className="sr">Arquivo PDF</span>
        <input ref={input} type="file" accept="application/pdf,.pdf" onChange={e => setArquivo(e.target.files[0] ?? null)} />
        <span className="nome" aria-hidden="true">{arquivo ? arquivo.name : 'Escolher PDF…'}</span>
      </label>
      <label>
        <span className="sr">Idioma de destino</span>
        <select value={idioma} onChange={e => setIdioma(Number(e.target.value))}>
          {IDIOMAS.map(i => <option key={i.v} value={i.v}>{i.code} · {i.nome}</option>)}
        </select>
      </label>
      <button className="btn primario" disabled={enviando}>{enviando ? 'Enviando…' : 'Enviar'}</button>
      {erro && <p className="erro-envio" role="alert">{erro}</p>}
    </form>
  )
}

function Linha({ t, onAtualizado, onExcluido }) {
  const [ocupado, setOcupado] = useState(false)
  const [erro, setErro] = useState(null)

  async function acao(fn) {
    setOcupado(true)
    setErro(null)
    try { onAtualizado(await fn(t.id)) } catch (e) { setErro(e.message) } finally { setOcupado(false) }
  }

  async function excluir() {
    if (!confirm(`Excluir "${t.arquivo}" e seus arquivos? Não dá para desfazer.`)) return
    setOcupado(true)
    setErro(null)
    try { await api.excluir(t.id); onExcluido(t.id) } catch (e) { setErro(e.message); setOcupado(false) }
  }

  const pct = t.totalPaginas ? Math.round((t.paginasTraduzidas / t.totalPaginas) * 100) : 0
  const idioma = IDIOMAS.find(i => i.code.toLowerCase() === t.idiomaDestino)
  const concluido = t.status === 'Concluido'

  return (
    <tr data-status={t.status}>
      <td className="destino" data-lang={t.idiomaDestino}>
        <span className="codigo" title={idioma?.nome}>{t.idiomaDestino.toUpperCase()}</span>
        {t.idiomaOrigem && <span className="origem">de {ORIGEM[t.idiomaOrigem] ?? t.idiomaOrigem}</span>}
      </td>
      <td className="arquivo-nome">{t.arquivo}</td>
      <td className="paginas">
        <span className="progresso" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct} aria-label={`Progresso de ${t.arquivo}`}>
          <i style={{ width: `${pct}%` }} />
        </span>
        <span className="num">{t.totalPaginas ? `${t.paginasTraduzidas}/${t.totalPaginas}` : '—'}</span>
      </td>
      <td className="situacao">
        <span className="estado"><i className="marca" aria-hidden="true" />{STATUS[t.status]}</span>
        {t.status === 'Erro' && t.erro && <span className="motivo">{t.erro}</span>}
        {erro && <span className="motivo" role="alert">{erro}</span>}
      </td>
      <td className="enviado"><time dateTime={t.criadoEm}>{dataHora.format(new Date(t.criadoEm))}</time></td>
      <td className="acoes">
        {ATIVOS.includes(t.status) && <button className="btn" disabled={ocupado} onClick={() => acao(api.pausar)}>Pausar</button>}
        {['Pausado', 'Erro'].includes(t.status) && <button className="btn" disabled={ocupado} onClick={() => acao(api.retomar)}>Retomar</button>}
        {(concluido || t.paginasTraduzidas > 0) && (
          <a className={`btn${concluido ? ' primario' : ''}`} href={api.pdfUrl(t.id)} download>
            {concluido ? 'Baixar PDF' : 'Baixar prévia'}
          </a>
        )}
        {t.status !== 'Traduzindo' && <button className="btn" disabled={ocupado} onClick={excluir}>Excluir</button>}
      </td>
    </tr>
  )
}
