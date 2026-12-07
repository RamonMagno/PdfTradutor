import { useCallback, useEffect, useState } from 'react'
import * as api from './api.js'

// Nome e exemplo de modelo de cada padrão de API (os valores vêm de GET /ai/providers).
const PROVEDOR = {
  Anthropic: { nome: 'Claude (Anthropic)', exemplo: 'claude-opus-5-5' },
  OpenAi: { nome: 'OpenAI', exemplo: 'gpt-5' },
  LmStudio: { nome: 'LM Studio', exemplo: 'hy-mt3-7b' },
  OpenAiCompatible: { nome: 'Compatível com OpenAI (Ollama, OpenRouter…)', exemplo: 'llama3.1' },
}
const nomeProvedor = p => PROVEDOR[p]?.nome ?? p

/** Cartão de configuração: conexões com provedores de IA, modelos e o modelo padrão usado na tradução. */
export default function ModelosIa() {
  const [aberto, setAberto] = useState(false)
  const [provedores, setProvedores] = useState([])
  const [conexoes, setConexoes] = useState([])
  const [modelos, setModelos] = useState([])
  const [erro, setErro] = useState(null)
  const [editando, setEditando] = useState(null) // conexão em edição, ou null

  const carregar = useCallback(async () => {
    try {
      const [p, c, m] = await Promise.all([api.provedores(), api.conexoes(), api.modelos()])
      setProvedores(p); setConexoes(c); setModelos(m); setErro(null)
    } catch (e) { setErro(e.message) }
  }, [])
  useEffect(() => { carregar() }, [carregar])

  const padrao = modelos.find(m => m.isDefault)
  const conexaoPadrao = padrao && conexoes.find(c => c.id === padrao.connectionId)

  return (
    <section className="cartao ia" aria-labelledby="ia-titulo">
      <div className="ia-cabecalho">
        <h2 id="ia-titulo">Modelos de IA</h2>
        <p className="resumo">
          {padrao
            ? <>Traduzindo com <strong>{padrao.name}</strong> · {conexaoPadrao?.name}</>
            : <span className="falta">Nenhum modelo padrão: as traduções vão falhar até você cadastrar um.</span>}
        </p>
        <button className="btn" aria-expanded={aberto} aria-controls="ia-corpo" onClick={() => setAberto(a => !a)}>
          {aberto ? 'Fechar' : 'Gerenciar'}
        </button>
      </div>

      {aberto && (
        <div id="ia-corpo" className="ia-corpo">
          {erro && <p className="erro-envio" role="alert">{erro}</p>}

          {conexoes.length === 0 && <p className="ia-vazio">Nenhuma conexão ainda. Cadastre uma abaixo e depois adicione um modelo nela.</p>}
          {conexoes.map(c => (
            <Conexao key={c.id} c={c} modelos={modelos.filter(m => m.connectionId === c.id)}
              provedor={provedores.find(p => p.provider === c.provider)} onMudou={carregar} onEditar={() => setEditando(c)} />
          ))}

          <FormConexao key={editando?.id ?? 'nova'} provedores={provedores} conexao={editando}
            onSalvo={() => { setEditando(null); carregar() }} onCancelar={() => setEditando(null)} />
        </div>
      )}
    </section>
  )
}

function Conexao({ c, modelos, onMudou, onEditar }) {
  const [erro, setErro] = useState(null)
  async function excluir() {
    if (!confirm(`Excluir a conexão "${c.name}" e os ${modelos.length} modelo(s) dela?`)) return
    try { await api.excluirConexao(c.id); onMudou() } catch (e) { setErro(e.message) }
  }
  return (
    <article className="conexao" aria-label={`Conexão ${c.name}`}>
      <header className="conexao-topo">
        <div>
          <h3>{c.name}</h3>
          <p className="conexao-info">
            {nomeProvedor(c.provider)} · <span className="url">{c.baseUrl}</span> · {c.hasApiKey ? 'com chave' : 'sem chave'}
          </p>
        </div>
        <div className="acoes-linha">
          <button className="btn" onClick={onEditar}>Editar</button>
          <button className="btn" onClick={excluir}>Excluir</button>
        </div>
      </header>
      {erro && <p className="erro-envio" role="alert">{erro}</p>}

      <ul className="modelos">
        {modelos.map(m => <Modelo key={m.id} m={m} onMudou={onMudou} />)}
      </ul>
      <FormModelo conexao={c} onSalvo={onMudou} />
    </article>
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
      {m.isDefault ? <span className="estado padrao"><i className="marca" aria-hidden="true" />Padrão</span> : <span />}
      <div className="acoes-linha">
        <button className="btn" disabled={ocupado} onClick={testar}>{ocupado && !teste ? 'Testando…' : 'Testar'}</button>
        {!m.isDefault && <button className="btn" disabled={ocupado} onClick={padrao}>Tornar padrão</button>}
        <button className="btn" disabled={ocupado} onClick={excluir}>Excluir</button>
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
      <button className="btn" disabled={salvando}>{salvando ? 'Adicionando…' : 'Adicionar modelo'}</button>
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
      if (!editando) { setName(''); setBaseUrl(''); }
      setApiKey(''); onSalvo()
    } catch (e) { setErro(e.message) } finally { setSalvando(false) }
  }

  return (
    <form className="form-ia form-conexao" onSubmit={salvar} aria-labelledby="form-conexao-titulo">
      <h3 id="form-conexao-titulo">{editando ? `Editar conexão "${conexao.name}"` : 'Nova conexão'}</h3>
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
        {editando && <button type="button" className="btn" onClick={onCancelar}>Cancelar</button>}
        <button className="btn primario" disabled={salvando}>{salvando ? 'Salvando…' : editando ? 'Salvar' : 'Cadastrar conexão'}</button>
      </div>
      {erro && <p className="erro-envio" role="alert">{erro}</p>}
    </form>
  )
}
