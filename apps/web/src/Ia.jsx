import { useCallback, useEffect, useRef, useState } from 'react'
import * as api from './api.js'
import { Acao, ICONES, Icone } from './ui.jsx'

// Nome, sigla do selo e exemplo de modelo de cada padrão de API (os valores vêm de GET /ai/providers).
const PROVEDOR = {
  Anthropic: { nome: 'Claude (Anthropic)', curto: 'Claude', sigla: 'C', exemplo: 'claude-opus-5-5' },
  OpenAi: { nome: 'OpenAI', curto: 'OpenAI', sigla: 'O', exemplo: 'gpt-5' },
  LmStudio: { nome: 'LM Studio', curto: 'LM Studio', sigla: 'LM', exemplo: 'hy-mt3-7b' },
  OpenAiCompatible: { nome: 'Compatível com OpenAI (Ollama, OpenRouter…)', curto: 'Compatível', sigla: '{ }', exemplo: 'llama3.1' },
}
const nomeProvedor = p => PROVEDOR[p]?.nome ?? p
const sem = s => (s ?? '').normalize('NFD').replace(/\p{Mn}/gu, '').toLowerCase()

/** Tela Modelos de IA: busca, filtro por provedor, um cartão por conexão com seus modelos e modal para cadastrar ou editar. */
export default function ModelosIa() {
  const [provedores, setProvedores] = useState([])
  const [conexoes, setConexoes] = useState([])
  const [modelos, setModelos] = useState([])
  const [carregando, setCarregando] = useState(true)
  const [erro, setErro] = useState(null)
  const [texto, setTexto] = useState('')
  const [provedor, setProvedor] = useState('')
  const [editando, setEditando] = useState(null) // conexão aberta no modal; null = nova
  const [aberturas, setAberturas] = useState(0) // remonta o formulário a cada abertura: campos limpos
  const modal = useRef(null)

  const carregar = useCallback(async () => {
    try {
      const [p, c, m] = await Promise.all([api.provedores(), api.conexoes(), api.modelos()])
      setProvedores(p); setConexoes(c); setModelos(m); setErro(null)
    } catch (e) { setErro(e.message) } finally { setCarregando(false) }
  }, [])
  useEffect(() => { carregar() }, [carregar])

  function abrir(conexao) {
    setEditando(conexao)
    setAberturas(n => n + 1)
    modal.current.showModal()
    // O formulário remonta na próxima pintura; aí o foco vai para o primeiro campo editável.
    requestAnimationFrame(() => modal.current.querySelector('.campo:not(:disabled)')?.focus())
  }
  const fechar = () => modal.current.close()

  const padrao = modelos.find(m => m.isDefault)
  const conexaoPadrao = padrao && conexoes.find(c => c.id === padrao.connectionId)
  const modelosDe = c => modelos.filter(m => m.connectionId === c.id)

  // Busca no navegador (são poucas conexões): cada palavra precisa aparecer no nome, provedor, URL ou em algum modelo.
  const termos = sem(texto).split(/\s+/).filter(Boolean)
  const achadas = conexoes.filter(c => {
    const alvo = sem([c.name, nomeProvedor(c.provider), c.baseUrl, ...modelosDe(c).flatMap(m => [m.name, m.modelId])].join(' '))
    return termos.every(w => alvo.includes(w))
  })
  const visiveis = achadas.filter(c => !provedor || c.provider === provedor)
  const porProvedor = Object.keys(PROVEDOR).map(p => [p, achadas.filter(c => c.provider === p).length]).filter(([p, n]) => n || p === provedor)

  return (
    <main aria-labelledby="titulo">
      <header className="cabecalho">
        <div>
          <h1 id="titulo">Modelos de IA</h1>
          <p className="resumo">
            {carregando ? 'Carregando…' : <>
              <strong>{conexoes.length}</strong> {conexoes.length === 1 ? 'conexão' : 'conexões'} · {modelos.length} {modelos.length === 1 ? 'modelo' : 'modelos'}
              {' · '}{padrao
                ? <>traduzindo com <strong>{padrao.name}</strong> ({conexaoPadrao?.name})</>
                : <span className="falta">nenhum modelo padrão: as traduções vão falhar até você cadastrar um</span>}
            </>}
          </p>
        </div>
      </header>

      <div className="filtros" role="search" aria-label="Filtrar conexões">
        <label className="busca">
          <Icone><path d="M10.5 18a7.5 7.5 0 1 1 0-15 7.5 7.5 0 0 1 0 15Zm5.3-2.2L21 21" /></Icone>
          <span className="sr">Buscar conexões e modelos</span>
          <input type="search" value={texto} onChange={e => setTexto(e.target.value)} placeholder="Buscar conexão, provedor ou modelo" />
        </label>
        <div className="chips" role="group" aria-label="Provedor">
          {[['', 'Todos', achadas.length], ...porProvedor.map(([p, n]) => [p, PROVEDOR[p].curto, n])].map(([p, nome, n]) => (
            <button key={p || 'todos'} type="button" className="chip" aria-pressed={provedor === p} onClick={() => setProvedor(p)}>
              {nome}<span className="chip-n">{n}</span>
            </button>
          ))}
        </div>
      </div>

      {erro && <p className="aviso" role="alert">Não foi possível carregar as conexões: {erro}</p>}

      {carregando ? (
        <ul className="conexoes" aria-hidden="true">
          {[0, 1].map(i => <li key={i} className="conexao esqueleto"><span /><span /><span /></li>)}
        </ul>
      ) : conexoes.length === 0 ? (
        <div className="cartao vazio">
          <p><strong>Nenhuma conexão ainda.</strong></p>
          <p>Toque em <button type="button" className="link" onClick={() => abrir(null)}>Nova conexão</button>, escolha o provedor (Claude, OpenAI, LM Studio…) e depois adicione um modelo nela.</p>
        </div>
      ) : visiveis.length === 0 ? (
        <div className="cartao vazio">
          <p><strong>Nenhuma conexão encontrada.</strong></p>
          <p>Nada combina com a busca e o provedor escolhidos. <button type="button" className="link" onClick={() => { setTexto(''); setProvedor('') }}>Limpar filtros</button></p>
        </div>
      ) : (
        <ul className="conexoes">
          {visiveis.map(c => <Conexao key={c.id} c={c} modelos={modelosDe(c)} onMudou={carregar} onEditar={() => abrir(c)} />)}
        </ul>
      )}

      <button type="button" className="fab" onClick={() => abrir(null)} aria-haspopup="dialog">
        <Icone><path d="M12 5v14M5 12h14" /></Icone>
        <span className="fab-rotulo">Nova conexão</span>
      </button>

      {/* Mesmo <dialog> da Nova tradução: showModal prende o foco, Esc fecha, clique fora fecha. */}
      <dialog ref={modal} className="modal" aria-labelledby="conexao-titulo" onClick={e => e.target === modal.current && fechar()}>
        <div className="modal-corpo">
          <header className="modal-topo">
            <div>
              <h2 id="conexao-titulo">{editando ? `Editar "${editando.name}"` : 'Nova conexão'}</h2>
              <p className="resumo">{editando ? 'Chave em branco mantém a atual.' : 'Depois de cadastrar, adicione um modelo no cartão da conexão.'}</p>
            </div>
            <button type="button" className="btn icone-btn" onClick={fechar}>
              <Icone><path d="M6 6l12 12M18 6 6 18" /></Icone>
              <span className="sr">Fechar</span>
            </button>
          </header>
          <FormConexao key={aberturas} provedores={provedores} conexao={editando}
            onSalvo={() => { fechar(); carregar() }} onCancelar={fechar} />
        </div>
      </dialog>
    </main>
  )
}

function Conexao({ c, modelos, onMudou, onEditar }) {
  const [erro, setErro] = useState(null)
  async function excluir() {
    if (!confirm(`Excluir a conexão "${c.name}" e os ${modelos.length} modelo(s) dela?`)) return
    try { await api.excluirConexao(c.id); onMudou() } catch (e) { setErro(e.message) }
  }
  const temPadrao = modelos.some(m => m.isDefault)
  return (
    <li className="conexao" data-padrao={temPadrao || undefined}>
      <header className="conexao-topo">
        <span className="selo" data-provider={c.provider} aria-hidden="true">{PROVEDOR[c.provider]?.sigla ?? '?'}</span>
        <div className="conexao-titulo">
          <h3>{c.name}</h3>
          <p className="conexao-info">
            {c.name !== nomeProvedor(c.provider) && <>{nomeProvedor(c.provider)} · </>}
            <span className="url">{c.baseUrl}</span> · {c.hasApiKey ? 'chave cadastrada' : 'sem chave'}
          </p>
        </div>
        <div className="conexao-acoes">
          <Acao className="mini" icone={ICONES.editar} rotulo="Editar conexão" onClick={onEditar} />
          <Acao className="mini perigo" icone={ICONES.excluir} rotulo="Excluir conexão" onClick={excluir} />
        </div>
      </header>
      {erro && <p className="motivo" role="alert">{erro}</p>}

      <ul className="modelos" aria-label={`Modelos de ${c.name}`}>
        {modelos.map(m => <Modelo key={m.id} m={m} onMudou={onMudou} />)}
        {modelos.length === 0 && <li className="modelos-vazio">Nenhum modelo. Adicione um abaixo para usar esta conexão.</li>}
      </ul>
      <FormModelo conexao={c} onSalvo={onMudou} />
    </li>
  )
}

function Modelo({ m, onMudou }) {
  const [ocupado, setOcupado] = useState(false)
  const [teste, setTeste] = useState(null)
  const [erro, setErro] = useState(null)

  async function acao(fn) {
    setOcupado(true); setErro(null)
    try { await fn() } catch (e) { setErro(e.message) } finally { setOcupado(false) }
  }
  const testar = () => acao(async () => { setTeste(null); setTeste(await api.testarModelo(m.id)) })
  const padrao = () => acao(async () => { await api.tornarPadrao(m.id); onMudou() })
  const excluir = () => confirm(`Excluir o modelo "${m.name}"?`) && acao(async () => { await api.excluirModelo(m.id); onMudou() })

  return (
    <li className="modelo">
      <div className="modelo-nome">
        <span>{m.name}</span>
        {m.name !== m.modelId && <span className="modelo-id">{m.modelId}</span>}
      </div>
      <div className="modelo-acoes">
        {m.isDefault
          ? <span className="estado padrao"><i className="marca" aria-hidden="true" />Padrão</span>
          : <Acao className="mini" icone={ICONES.estrela} rotulo="Tornar padrão" disabled={ocupado} onClick={padrao} />}
        <Acao className="mini" icone={ICONES.testar} rotulo={ocupado && !teste ? 'Testando…' : 'Testar'} disabled={ocupado} onClick={testar} />
        <Acao className="mini perigo" icone={ICONES.excluir} rotulo="Excluir modelo" disabled={ocupado} onClick={excluir} />
      </div>
      {teste && <p className={`modelo-teste ${teste.ok ? 'ok' : 'falhou'}`} role="status">{teste.ok ? '✓ ' : '✗ '}{teste.message}</p>}
      {erro && <p className="modelo-teste falhou" role="alert">{erro}</p>}
    </li>
  )
}

function FormModelo({ conexao, onSalvo }) {
  const [modelId, setModelId] = useState('')
  const [nome, setNome] = useState('')
  const [salvando, setSalvando] = useState(false)
  const [erro, setErro] = useState(null)

  async function salvar(e) {
    e.preventDefault()
    setSalvando(true); setErro(null)
    try {
      await api.criarModelo({ connectionId: conexao.id, name: nome || null, modelId })
      setModelId(''); setNome(''); onSalvo()
    } catch (e) { setErro(e.message) } finally { setSalvando(false) }
  }
  return (
    <form className="form-ia form-modelo" onSubmit={salvar}>
      <label>
        <span>Modelo</span>
        <input className="campo" required value={modelId} onChange={e => setModelId(e.target.value)} placeholder={PROVEDOR[conexao.provider]?.exemplo} />
      </label>
      <label>
        <span>Apelido <em>(opcional)</em></span>
        <input className="campo" value={nome} onChange={e => setNome(e.target.value)} />
      </label>
      <button className="btn acao mini" disabled={salvando}>{salvando ? 'Adicionando…' : 'Adicionar'}</button>
      {erro && <p className="erro-envio" role="alert">{erro}</p>}
    </form>
  )
}

function FormConexao({ provedores, conexao, onSalvo, onCancelar }) {
  const editando = !!conexao
  const [provider, setProvider] = useState(conexao?.provider ?? 'Anthropic')
  const [name, setName] = useState(conexao?.name ?? '')
  const [baseUrl, setBaseUrl] = useState(conexao?.baseUrl ?? '')
  const [apiKey, setApiKey] = useState('')
  const [salvando, setSalvando] = useState(false)
  const [erro, setErro] = useState(null)
  const info = provedores.find(p => p.provider === provider)

  async function salvar(e) {
    e.preventDefault()
    setSalvando(true); setErro(null)
    // Na edição, chave em branco mantém a atual (a API nunca devolve a chave).
    const body = { name, provider, baseUrl: baseUrl || null, apiKey: apiKey || null }
    try {
      await (editando ? api.editarConexao(conexao.id, body) : api.criarConexao(body))
      onSalvo()
    } catch (e) { setErro(e.message) } finally { setSalvando(false) }
  }

  return (
    <form className="form-ia form-conexao" onSubmit={salvar}>
      <label>
        <span>Padrão da API</span>
        <select className="campo" value={provider} disabled={editando} onChange={e => setProvider(e.target.value)}>
          {provedores.map(p => <option key={p.provider} value={p.provider}>{nomeProvedor(p.provider)}</option>)}
        </select>
      </label>
      <label>
        <span>Nome</span>
        <input className="campo" required value={name} onChange={e => setName(e.target.value)} placeholder={nomeProvedor(provider).split(' (')[0]} />
      </label>
      <label>
        <span>URL da API {info?.defaultBaseUrl && <em>(opcional)</em>}</span>
        <input className="campo" type="url" required={!info?.defaultBaseUrl} value={baseUrl} onChange={e => setBaseUrl(e.target.value)}
          placeholder={info?.defaultBaseUrl ?? 'http://host:11434'} />
      </label>
      <label>
        <span>Chave de API {!info?.requiresApiKey && <em>(opcional)</em>}</span>
        <input className="campo" type="password" autoComplete="off" required={info?.requiresApiKey && !(editando && conexao.hasApiKey)}
          value={apiKey} onChange={e => setApiKey(e.target.value)} placeholder={editando && conexao.hasApiKey ? 'Em branco mantém a atual' : ''} />
      </label>
      <div className="acoes-linha">
        <button type="button" className="btn" onClick={onCancelar}>Cancelar</button>
        <button className="btn primario" disabled={salvando}>{salvando ? 'Salvando…' : editando ? 'Salvar' : 'Cadastrar conexão'}</button>
      </div>
      {erro && <p className="erro-envio" role="alert">{erro}</p>}
    </form>
  )
}
