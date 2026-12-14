// Peças de interface usadas nas telas (Traduções, Dublagens e Modelos de IA).

// Ícones de traço em 24×24; o tamanho final vem do CSS.
export const Icone = ({ children }) => (
  <svg className="icone" viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{children}</svg>
)

export const ICONES = {
  pausar: <path d="M9 5v14M15 5v14" />,
  retomar: <path d="M8 5.5v13l10.5-6.5Z" />,
  baixar: <path d="M12 4v11m0 0-4.5-4.5M12 15l4.5-4.5M5 19.5h14" />,
  editar: <path d="M4 20h4L19 9l-4-4L4 16v4Zm9.5-13.5 4 4" />,
  testar: <path d="M13 3 5 14h6l-1 7 8-11h-6l1-7Z" />,
  estrela: <path d="m12 3.5 2.6 5.3 5.9.9-4.3 4.1 1 5.8L12 16.9l-5.2 2.7 1-5.8-4.3-4.1 5.9-.9Z" />,
  excluir: <path d="M4.5 7h15M10 11v6m4-6v6M9 7l.8-2.5h4.4L15 7m-8.5 0 .9 12.1a1.5 1.5 0 0 0 1.5 1.4h6.2a1.5 1.5 0 0 0 1.5-1.4L17.5 7" />,
}

// Botão de ação do cartão: ícone e rótulo; o rótulo também vira dica (title).
export function Acao({ as: Tag = 'button', icone, rotulo, className = '', ...props }) {
  return (
    <Tag className={`btn acao ${className}`} title={rotulo} {...(Tag === 'button' && { type: 'button' })} {...props}>
      <Icone>{icone}</Icone><span className="acao-rotulo">{rotulo}</span>
    </Tag>
  )
}
