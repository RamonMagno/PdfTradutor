// Capa do PDF escolhido, desenhada no navegador antes do envio (pdf.js, da Mozilla).
// O pdf.js só é baixado na primeira vez que alguém escolhe um arquivo: o resto do app não fica mais pesado.
const LARGURA_CAPA = 480 // a mesma largura da capa que a API gera para a lista

export async function desenharCapa(arquivo) {
  const [pdfjs, { default: worker }] = await Promise.all([
    import('pdfjs-dist'),
    import('pdfjs-dist/build/pdf.worker.min.mjs?url'),
  ])
  pdfjs.GlobalWorkerOptions.workerSrc = worker
  const carregamento = pdfjs.getDocument({ data: new Uint8Array(await arquivo.arrayBuffer()) })
  try {
    const pdf = await carregamento.promise
    const pagina = await pdf.getPage(1)
    const viewport = pagina.getViewport({ scale: LARGURA_CAPA / pagina.getViewport({ scale: 1 }).width })
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(viewport.width)
    canvas.height = Math.round(viewport.height)
    await pagina.render({ canvas, viewport }).promise
    const imagem = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', 0.85))
    return { url: URL.createObjectURL(imagem), paginas: pdf.numPages }
  } finally {
    carregamento.destroy() // libera o worker e a memória do PDF
  }
}
