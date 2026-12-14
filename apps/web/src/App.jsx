import { useCallback, useEffect, useId, useRef, useState } from 'react'
import * as api from './api.js'
import { desenharCapa } from './capaPdf.js'
import ModelosIa from './Ia.jsx'
import { Acao, ICONES, Icone } from './ui.jsx'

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

export default function App({ usuario }) {
  const [itens, setItens] = useState([])
  const [proximo, setProximo] = useState(null)
  const [carregando, setCarregando] = useState(true)
  const [erro, setErro] = useState(null)
  const [texto, setTexto] = useState('') // o que está no campo de busca
  const [busca, setBusca] = useState('') // o mesmo, depois de uma pausa na digitação
  const [situacao, setSituacao] = useState('')
  const [idioma, setIdioma] = useState('')
  const [contagem, setContagem] = useState(null)
  const consulta = useRef(0) // descarta respostas de filtros antigos que chegam atrasadas

  useEffect(() => {
    const t = setTimeout(() => setBusca(texto.trim()), 300)
    return () => clearTimeout(t)
  }, [texto])

  const carregar = useCallback(async cursor => {
    const n = ++consulta.current
    setCarregando(true)
    setErro(null)
    try {
      const r = await api.listar(cursor, { busca, situacao, idioma })
      if (n !== consulta.current) return
      setItens(prev => (cursor ? [...prev, ...r.itens] : r.itens))
      setProximo(r.proximo)
    } catch (e) {
      if (n === consulta.current) setErro(e.message)
    } finally {
      if (n === consulta.current) setCarregando(false)
    }
  }, [busca, situacao, idioma])

  // A contagem ignora a situação escolhida: cada filtro mostra quantas traduções tem.
  const contar = useCallback(() => api.resumo({ busca, idioma }).then(setContagem).catch(() => {}), [busca, idioma])

  useEffect(() => { carregar(null) }, [carregar])
  useEffect(() => { contar() }, [contar])

  const substituir = t => setItens(prev => prev.map(x => (x.id === t.id ? t : x)))
  const filtrando = Boolean(busca || situacao || idioma)
  const limpar = () => { setTexto(''); setBusca(''); setSituacao(''); setIdioma('') }

  const tela = useTela()

  // Só as traduções em andamento mudam sozinhas, e só a tela de Traduções precisa delas: consulta cada uma pelo detalhe.
  // Com filtro de situação, uma tradução que mudou de situação pode ter saído (ou outra entrado): recarrega a lista.
  const ativos = itens.filter(t => ATIVOS.includes(t.status)).map(t => `${t.id}:${t.status}`).join()
  useEffect(() => {
    if (!ativos || tela !== 'traducoes') return
    const timer = setInterval(() => {
      for (const par of ativos.split(',')) {
        const [id, antes] = par.split(':')
        api.obter(id).then(t => (situacao && t.status !== antes ? carregar(null) : substituir(t))).catch(() => {})
      }
      contar()
    }, POLL_MS)
    return () => clearInterval(timer)
  }, [ativos, contar, carregar, situacao, tela])

  // Fora da tela o polling para; ao voltar, a lista e a contagem podem estar velhas.
  const saiu = useRef(false)
  useEffect(() => {
    if (tela !== 'traducoes') saiu.current = true
    else if (saiu.current) { saiu.current = false; carregar(null); contar() }
  }, [tela])

  const por = contagem?.porSituacao ?? {}
  const modal = useRef(null)
  const abrirNovo = () => { modal.current.showModal(); modal.current.querySelector('input[type="file"]').focus() }

  return (
    <div className="app">
      <Lateral tela={tela} usuario={usuario} />
      <div className="conteudo">
        <header className="topo-movel"><Logo /></header>

        {tela === 'traducoes' && (
          <main aria-labelledby="titulo">
            <header className="cabecalho">
              <div>
                <h1 id="titulo">Traduções</h1>
                <p className="resumo" aria-live="polite">
                  {!contagem ? 'Carregando…' : <>
                    <strong>{contagem.total}</strong> {contagem.total === 1 ? 'tradução' : 'traduções'}{(busca || idioma) && (contagem.total === 1 ? ' encontrada' : ' encontradas')}
                    {' · '}{por.Traduzindo} traduzindo · {por.NaFila} na fila
                  </>}
                </p>
              </div>
            </header>

            <div className="filtros" role="search" aria-label="Filtrar traduções">
              <label className="busca">
                <Icone><path d="M10.5 18a7.5 7.5 0 1 1 0-15 7.5 7.5 0 0 1 0 15Zm5.3-2.2L21 21" /></Icone>
                <span className="sr">Buscar traduções</span>
                <input type="search" value={texto} onChange={e => setTexto(e.target.value)} placeholder="Buscar por nome ou idioma" />
              </label>
              <label className="filtro-idioma">
                <span className="sr">Idioma de destino</span>
                <select value={idioma} onChange={e => setIdioma(e.target.value)}>
                  <option value="">Todos os idiomas</option>
                  {IDIOMAS.map(i => <option key={i.v} value={i.code.toLowerCase()}>Para {i.nome.toLowerCase()}</option>)}
                </select>
              </label>
              <div className="chips" role="group" aria-label="Situação">
                {[['', 'Todos', contagem?.total], ...Object.entries(STATUS).map(([k, nome]) => [k, nome, por[k]])].map(([k, nome, n]) => (
                  <button key={k || 'todos'} type="button" className="chip" data-status={k || undefined} aria-pressed={situacao === k}
                    onClick={() => setSituacao(k)} disabled={k !== '' && situacao !== k && !n}>
                    {k && <i className="marca" aria-hidden="true" />}{nome}{n != null && <span className="chip-n">{n}</span>}
                  </button>
                ))}
              </div>
            </div>

            <section aria-label="Lista de traduções">
              {erro && <p className="aviso" role="alert">Não foi possível carregar as traduções: {erro}</p>}

              {itens.length === 0 && !carregando && !erro && filtrando ? (
                <div className="cartao vazio">
                  <p><strong>Nenhuma tradução encontrada.</strong></p>
                  <p>Nada combina com a busca e os filtros escolhidos. <button type="button" className="link" onClick={limpar}>Limpar filtros</button></p>
                </div>
              ) : itens.length === 0 && !carregando && !erro ? (
                <div className="cartao vazio">
                  <p><strong>Nenhuma tradução ainda.</strong></p>
                  <p>Toque em <button type="button" className="link" onClick={abrirNovo}>Nova tradução</button>, escolha um PDF e o idioma de destino. A tradução entra na fila e aparece aqui com o progresso por página.</p>
                </div>
              ) : (
                <ul className="livros">
                  {itens.map(t => <Livro key={t.id} t={t} onAtualizado={t => { substituir(t); contar() }} onExcluido={id => { setItens(prev => prev.filter(x => x.id !== id)); contar() }} />)}
                  {carregando && [0, 1, 2].map(i => (
                    <li key={`sk${i}`} className="livro esqueleto" aria-hidden="true">
                      <div className="capa" />
                      <div className="livro-corpo"><span /><span /></div>
                    </li>
                  ))}
                </ul>
              )}

              {proximo && (
                <footer className="rodape">
                  <button className="btn" onClick={() => carregar(proximo)} disabled={carregando}>
                    {carregando ? 'Carregando…' : 'Carregar mais antigos'}
                  </button>
                </footer>
              )}
            </section>

            <button type="button" className="fab" onClick={abrirNovo} aria-haspopup="dialog">
              <Icone><path d="M12 5v14M5 12h14" /></Icone>
              <span className="fab-rotulo">Nova tradução</span>
            </button>
            <NovaTraducao ref={modal} onEnviado={t => { setItens(prev => [t, ...prev]); contar() }} />
          </main>
        )}

        {tela === 'dublagens' && <Dublagens />}
        {tela === 'modelos' && <ModelosIa />}
      </div>
      <Abas tela={tela} usuario={usuario} />
    </div>
  )
}

// Menu novo: uma entrada aqui. Ela aparece no grupo dela na lateral (desktop) e na folha Menu (celular);
// com `aba`, vira também atalho na barra de baixo do celular, que mostra no máximo 3 para os rótulos caberem.
const TELAS = [
  { id: 'traducoes', nome: 'Traduções', grupo: 'Ferramentas', aba: true, icone: <path d="M9 6h11M9 12h11M9 18h11M4.5 6h.01M4.5 12h.01M4.5 18h.01" /> },
  { id: 'dublagens', nome: 'Dublagens', grupo: 'Ferramentas', aba: true, icone: <path d="M12 3a3 3 0 0 0-3 3v6a3 3 0 0 0 6 0V6a3 3 0 0 0-3-3Zm-7 9a7 7 0 0 0 14 0m-7 7v2" /> },
  { id: 'modelos', nome: 'Modelos de IA', grupo: 'Configurações', icone: <path d="M9 3v3m6-3v3M9 18v3m6-3v3M3 9h3m-3 6h3m12-6h3m-3 6h3M7 6h10a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H7a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1Zm3 4h4v4h-4z" /> },
]
const GRUPOS = [...new Set(TELAS.map(t => t.grupo))]
const ABAS = TELAS.filter(t => t.aba).slice(0, 3)
const telaDoHash = () => TELAS.find(t => location.hash === `#/${t.id}`)?.id ?? 'traducoes'

// Dublagens ainda não existe: a tela só avisa, para o menu já mostrar onde ela vai ficar.
function Dublagens() {
  return (
    <main aria-labelledby="titulo">
      <header className="cabecalho">
        <div>
          <h1 id="titulo">Dublagens</h1>
          <p className="resumo">Em construção</p>
        </div>
      </header>
      <div className="cartao vazio">
        <p><strong>Ainda não dá para dublar por aqui.</strong></p>
        <p>Esta área está sendo construída. Enquanto isso, seus PDFs continuam em <a href="#/traducoes">Traduções</a>.</p>
      </div>
    </main>
  )
}

// Navegação por hash: sem roteador, e o voltar do navegador funciona.
function useTela() {
  const [tela, setTela] = useState(telaDoHash)
  useEffect(() => {
    const mudou = () => { setTela(telaDoHash()); scrollTo(0, 0) }
    addEventListener('hashchange', mudou)
    return () => removeEventListener('hashchange', mudou)
  }, [])
  return tela
}


// Marca ForgeLabs: olho de dragão num losango dourado; a pupila segue o ponteiro.
// O mesmo desenho, parado, está em public/favicon.svg.
const OLHO = 'M5.5 16Q16 6.5 26.5 16 16 25.5 5.5 16Z'
function Logo() {
  const id = useId().replace(/[^a-zA-Z0-9_-]/g, '')
  const pupila = useRef(null)
  useEffect(() => {
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return
    let quadro = 0
    function mover(e) {
      cancelAnimationFrame(quadro)
      quadro = requestAnimationFrame(() => {
        const svg = pupila.current?.ownerSVGElement
        const r = svg?.getBoundingClientRect()
        if (!r?.width) return // logo escondido (a versão do celular no desktop e vice-versa)
        const dx = e.clientX - (r.left + r.width / 2), dy = e.clientY - (r.top + r.height / 2)
        const d = Math.hypot(dx, dy) || 1
        const k = Math.min(d / 200, 1) // perto do olho a pupila anda menos
        pupila.current.setAttribute('transform', `translate(${(dx / d * 4.5 * k).toFixed(2)} ${(dy / d * 2 * k).toFixed(2)})`)
      })
    }
    addEventListener('pointermove', mover)
    return () => { removeEventListener('pointermove', mover); cancelAnimationFrame(quadro) }
  }, [])
  return (
    <span className="logo">
      <svg viewBox="0 0 32 32" width="30" height="30" aria-hidden="true">
        <defs>
          <radialGradient id={`${id}i`} cx="50%" cy="50%" r="55%">
            <stop offset="0" stopColor="#ffd76a" />
            <stop offset="0.45" stopColor="#f08a24" />
            <stop offset="1" stopColor="#8a2d0c" />
          </radialGradient>
          <clipPath id={`${id}c`}><path d={OLHO} /></clipPath>
        </defs>
        <path d="M16 2.5 29.5 16 16 29.5 2.5 16Z" fill="none" stroke="var(--ouro)" strokeWidth="1.8" strokeLinejoin="round" />
        <path d={OLHO} fill={`url(#${id}i)`} />
        <g clipPath={`url(#${id}c)`}>
          <g ref={pupila} className="pupila">
            <ellipse cx="16" cy="16" rx="1.5" ry="6" fill="#1b0b04" />
            <circle cx="17.6" cy="13.6" r="0.9" fill="#fff" opacity="0.75" />
          </g>
        </g>
        <path d={OLHO} fill="none" stroke="#5a1e08" strokeWidth="0.8" />
      </svg>
      <span>PdfTradutor<small>por ForgeLabs</small></span>
    </span>
  )
}

// Os grupos de telas, iguais na lateral do desktop e na folha Menu do celular.
function Navegacao({ tela, aoEscolher }) {
  const id = useId()
  return (
    <div className="navegacao">
      {GRUPOS.map((grupo, i) => (
        <div key={grupo}>
          <p className="grupo-nome" id={`${id}-${i}`}>{grupo}</p>
          <ul className="menu" aria-labelledby={`${id}-${i}`}>
            {TELAS.filter(t => t.grupo === grupo).map(t => (
              <li key={t.id}>
                <a href={`#/${t.id}`} aria-current={tela === t.id ? 'page' : undefined} onClick={aoEscolher}>
                  <Icone>{t.icone}</Icone><span>{t.nome}</span>
                </a>
              </li>
            ))}
          </ul>
        </div>
      ))}
    </div>
  )
}

function Lateral({ tela, usuario }) {
  return (
    <nav className="lateral" aria-label="Principal">
      <Logo />
      <Navegacao tela={tela} />
      <ContaLateral usuario={usuario} />
    </nav>
  )
}

// Pé da lateral: quem entrou. Tema e Sair ficam no menu que ele abre (popover nativo: Esc e clique fora fecham).
function ContaLateral({ usuario }) {
  const id = useId()
  return (
    <div className="conta">
      <button type="button" className="conta-btn" popoverTarget={id}>
        <Identidade usuario={usuario} />
        <Icone><path d="m8 9 4-4 4 4M8 15l4 4 4-4" /></Icone>
        <span className="sr">Conta, tema e Sair</span>
      </button>
      <div id={id} popover="auto" className="conta-menu">
        <AcoesConta />
      </div>
    </div>
  )
}

// Celular: as telas com `aba` viram atalhos na barra de baixo; "Menu" abre a folha com todas as telas, a conta, o tema e Sair.
function Abas({ tela, usuario }) {
  const folha = useRef(null)
  const fechar = () => folha.current.close()
  const foraDasAbas = !ABAS.some(t => t.id === tela)
  return (
    <>
      <nav className="abas" aria-label="Atalhos">
        <ul>
          {ABAS.map(t => (
            <li key={t.id}>
              <a className="aba" href={`#/${t.id}`} aria-current={tela === t.id ? 'page' : undefined}>
                <Icone>{t.icone}</Icone><span>{t.nome}</span>
              </a>
            </li>
          ))}
          <li>
            {/* Acende quando a tela atual só está no Menu (ex.: Modelos de IA), para mostrar onde a pessoa está. */}
            <button type="button" className="aba" data-atual={foraDasAbas || undefined} aria-haspopup="dialog" onClick={() => folha.current.showModal()}>
              <Icone><path d="M4 7h16M4 12h16M4 17h16" /></Icone><span>Menu</span>
            </button>
          </li>
        </ul>
      </nav>
      <dialog ref={folha} className="modal folha-menu" aria-label="Menu" onClick={e => e.target === folha.current && fechar()}>
        <div className="modal-corpo">
          <header className="modal-topo">
            <Identidade usuario={usuario} />
            <button type="button" className="btn icone-btn" onClick={fechar}>
              <Icone><path d="M6 6l12 12M18 6 6 18" /></Icone>
              <span className="sr">Fechar</span>
            </button>
          </header>
          <Navegacao tela={tela} aoEscolher={fechar} />
          <AcoesConta />
        </div>
      </dialog>
    </>
  )
}

const iniciais = nome => nome.split(/[\s@._-]+/).filter(Boolean).slice(0, 2).map(parte => parte[0]).join('').toUpperCase()

function Identidade({ usuario }) {
  const nome = usuario.nome ?? usuario.email ?? ''
  return (
    <span className="identidade">
      <span className="avatar" aria-hidden="true">{iniciais(nome)}</span>
      <span className="identidade-texto">
        <span className="identidade-nome">{nome}</span>
        {usuario.nome && usuario.email && <span className="identidade-email">{usuario.email}</span>}
      </span>
    </span>
  )
}

function AcoesConta() {
  const [saindo, setSaindo] = useState(false)
  async function sair() {
    setSaindo(true)
    try { await api.sair() } catch { setSaindo(false) }
  }
  return (
    <div className="conta-acoes">
      <Tema />
      <button type="button" className="sair" onClick={sair} disabled={saindo}>
        <Icone><path d="M15 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3M10 16l4-4-4-4m4 4H4" /></Icone>
        <span>Sair</span>
      </button>
    </div>
  )
}

// O tema inicial é aplicado no index.html antes do React, para não piscar.
function Tema() {
  const [tema, setTema] = useState(document.documentElement.dataset.tema)
  // Há dois botões de tema (menu da conta no desktop e folha Menu no celular): um avisa o outro.
  useEffect(() => { const ouvir = e => setTema(e.detail); addEventListener('tema', ouvir); return () => removeEventListener('tema', ouvir) }, [])
  const escuro = tema === 'escuro'
  function alternar() {
    const novo = escuro ? 'claro' : 'escuro'
    document.documentElement.dataset.tema = novo
    localStorage.setItem('tema', novo)
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', novo === 'escuro' ? '#0f131b' : '#f6f1e7')
    dispatchEvent(new CustomEvent('tema', { detail: novo }))
  }
  return (
    <button type="button" className="tema" aria-pressed={escuro} onClick={alternar}>
      <Icone><path d="M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5Z" /></Icone>
      <span>Tema escuro</span>
    </button>
  )
}

// <dialog> nativo: showModal prende o foco, Esc fecha e o fundo fica inerte.
// O clique fora fecha: o <dialog> não tem padding, então só o fundo acerta o próprio elemento.
function NovaTraducao({ ref, onEnviado }) {
  const fechar = () => ref.current.close()
  return (
    <dialog ref={ref} className="modal" aria-labelledby="novo-titulo" onClick={e => e.target === ref.current && fechar()}>
      <div className="modal-corpo">
      <header className="modal-topo">
        <div>
          <h2 id="novo-titulo">Nova tradução</h2>
          <p className="resumo">O PDF entra na fila e é traduzido uma página por vez.</p>
        </div>
        <button type="button" className="btn icone-btn" onClick={fechar}>
          <Icone><path d="M6 6l12 12M18 6 6 18" /></Icone>
          <span className="sr">Fechar</span>
        </button>
      </header>
      <Envio onEnviado={t => { onEnviado(t); fechar() }} />
      </div>
    </dialog>
  )
}

function Envio({ onEnviado }) {
  const [arquivo, setArquivo] = useState(null)
  const [idioma, setIdioma] = useState(2)
  const [enviando, setEnviando] = useState(false)
  const [erro, setErro] = useState(null)
  const input = useRef(null)
  const previa = useCapaPdf(arquivo)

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
      <div className="grupo grupo-arquivo">
        <span className="rotulo" id="rotulo-arquivo">Arquivo PDF <em>(até 200 MB)</em></span>
        {previa && <PreviaCapa previa={previa} />}
        <label className="arquivo">
          <input ref={input} type="file" accept="application/pdf,.pdf" aria-labelledby="rotulo-arquivo" onChange={e => setArquivo(e.target.files[0] ?? null)} />
          <span className={`nome${arquivo ? ' escolhido' : ''}`} aria-hidden="true">
            <Icone><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Zm0 0v5h5" /></Icone>
            <span>{arquivo ? arquivo.name : 'Escolher PDF…'}</span>
          </span>
        </label>
      </div>
      <label className="grupo grupo-idioma">
        <span className="rotulo">Traduzir para</span>
        <select value={idioma} onChange={e => setIdioma(Number(e.target.value))}>
          {IDIOMAS.map(i => <option key={i.v} value={i.v}>{i.nome} ({i.code})</option>)}
        </select>
      </label>
      <button className="btn primario" disabled={enviando}>{enviando ? 'Enviando…' : 'Enviar'}</button>
      <p className="dica">O idioma do original é detectado sozinho.</p>
      {erro && <p className="erro-envio" role="alert">{erro}</p>}
    </form>
  )
}



// Prévia da capa do arquivo escolhido: null sem arquivo, 'carregando', 'falhou' ou { url, paginas }.
function useCapaPdf(arquivo) {
  const [previa, setPrevia] = useState(null)
  useEffect(() => {
    if (!arquivo) {
      setPrevia(null)
      return
    }
    let cancelado = false
    let url = null
    setPrevia('carregando')
    desenharCapa(arquivo)
      .then(capa => {
        url = capa.url
        if (cancelado) URL.revokeObjectURL(url)
        else setPrevia(capa)
      })
      .catch(erro => {
        console.warn('Prévia da capa:', erro) // PDF protegido ou corrompido: o envio continua, a API valida
        if (!cancelado) setPrevia('falhou')
      })
    return () => {
      cancelado = true
      if (url) URL.revokeObjectURL(url)
    }
  }, [arquivo])
  return previa
}

// O mesmo visual da capa nos cartões da lista: a capa inteira sobre um fundo desfocado dela mesma.
function PreviaCapa({ previa }) {
  if (previa === 'carregando') return <div className="esqueleto" aria-hidden="true"><div className="capa previa" /></div>
  if (previa === 'falhou') {
    return (
      <div className="capa previa">
        <span className="capa-vazia">
          <Icone><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Zm0 0v5h5" /></Icone>
          <span>Sem prévia da capa</span>
        </span>
      </div>
    )
  }
  return (
    <div className="capa previa">
      <img className="capa-fundo" src={previa.url} alt="" aria-hidden="true" />
      <img className="capa-img" src={previa.url} alt="Capa do PDF escolhido" />
      <span className="codigo">{previa.paginas} {previa.paginas === 1 ? 'pág.' : 'págs.'}</span>
    </div>
  )
}

function Livro({ t, onAtualizado, onExcluido }) {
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
    <li className="livro" data-status={t.status}>
      <Capa id={t.id} destino={t.idiomaDestino} idioma={idioma} />
      <div className="livro-corpo">
        <h3 className="livro-titulo" title={t.arquivo}>{t.arquivo.replace(/.pdf$/i, '')}</h3>
        <p className="livro-idiomas">
          {t.idiomaOrigem ? `De ${ORIGEM[t.idiomaOrigem] ?? t.idiomaOrigem} para` : 'Para'} {idioma?.nome.toLowerCase() ?? t.idiomaDestino}{!t.idiomaOrigem && ' · original ainda não detectado'}
        </p>
        <div className="paginas">
          <span className="progresso" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct} aria-label={`Progresso de ${t.arquivo}`}>
            <i style={{ width: `${pct}%` }} />
          </span>
          <span className="num">{t.totalPaginas ? `${t.paginasTraduzidas}/${t.totalPaginas} pág.` : '—'}</span>
        </div>
        <div className="livro-linha">
          <span className="estado"><i className="marca" aria-hidden="true" />{STATUS[t.status]}</span>
          <time className="enviado" dateTime={t.criadoEm}>{dataHora.format(new Date(t.criadoEm))}</time>
        </div>
        {t.status === 'Erro' && t.erro && <span className="motivo">{t.erro}</span>}
        {erro && <span className="motivo" role="alert">{erro}</span>}
        <div className="acoes">
          {t.status === 'Traduzindo' && <Acao icone={ICONES.pausar} rotulo="Pausar" disabled={ocupado} onClick={() => acao(api.pausar)} />}
          {t.status === 'NaFila' && <Acao icone={ICONES.retomar} rotulo="Iniciar agora" title="Pausa a tradução em andamento e começa esta" disabled={ocupado} onClick={() => acao(api.iniciar)} />}
          {['Pausado', 'Erro'].includes(t.status) && <Acao icone={ICONES.retomar} rotulo="Retomar" disabled={ocupado} onClick={() => acao(api.retomar)} />}
          {(concluido || t.paginasTraduzidas > 0) && (
            <Acao as="a" className={concluido ? 'primario' : ''} icone={ICONES.baixar} rotulo={concluido ? 'Baixar PDF' : 'Baixar prévia'} href={api.pdfUrl(t.id)} download />
          )}
          {t.status !== 'Traduzindo' && <Acao className="perigo" icone={ICONES.excluir} rotulo="Excluir" disabled={ocupado} onClick={excluir} />}
        </div>
      </div>
    </li>
  )
}

// Primeira página do original (GET /traducoes/{id}/capa). Se falhar, fica um ícone de documento.
function Capa({ id, destino, idioma }) {
  const [falhou, setFalhou] = useState(false)
  const src = api.capaUrl(id)
  return (
    <div className="capa">
      {falhou ? (
        <span className="capa-vazia"><Icone><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Zm0 0v5h5" /></Icone></span>
      ) : <>
        <img className="capa-fundo" src={src} alt="" aria-hidden="true" loading="lazy" />
        <img className="capa-img" src={src} alt="" loading="lazy" onError={() => setFalhou(true)} />
      </>}
      <span className="codigo" title={`Traduzido para ${idioma?.nome ?? destino}`}>{destino.toUpperCase()}</span>
    </div>
  )
}
