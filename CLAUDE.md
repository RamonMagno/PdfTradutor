# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

PdfTradutor (nome do produto e da pasta raiz) traduz livros em PDF com um modelo de IA (local, como LM Studio, ou na nuvem, como Claude e OpenAI), mantendo títulos, listas, notas e imagens. O código .NET usa nomes em inglês (`PdfTranslator.*`); comentários e mensagens são em português. Veja também `README.md` (estrutura e passo a passo para adicionar um recurso), `PRODUCT.md` (escopo do produto) e `DESIGN.md` (sistema visual do front-end).

**Mantenha este arquivo em dia:** ao renomear, mover ou mudar algo citado aqui (classes, arquivos, comandos, fluxo, invariantes), atualize este `CLAUDE.md` e o `README.md` na mesma tarefa.

## Comandos

```
docker compose up --build                     # Postgres + API + front em http://localhost:8080
dotnet build PdfTranslator.slnx
dotnet test                                   # todos os testes (xUnit)
dotnet test --filter "FullyQualifiedName~TranslationTests"       # uma classe
dotnet test --filter "FullyQualifiedName~PdfReaderTests.Rules"   # um teste
cd apps/web && npm run dev                    # front em dev; o Vite faz proxy de /traducoes e /ai para a API na 8080
cd apps/web && npm run build
# o teste de OCR só verifica onde há tesseract; no Windows ele sai sem verificar. Para rodar no Linux:
#   um Dockerfile com sdk:10.0 + os pacotes apt do Dockerfile do app + `dotnet test apps/api/PdfTranslator.Tests`

# nova migration depois de mudar entidades ou o AppDbContext (a API aplica sozinha ao subir)
cd apps/api && dotnet ef migrations add <Nome> -p PdfTranslator.Infrastructure -s PdfTranslator.Api -o Persistence/Migrations
```

Não há lint configurado nem `appsettings.json`: a configuração vem de variáveis de ambiente (`docker-compose.yml`): `ConnectionStrings__Db`, `Dados` (pasta dos PDFs e das chaves de criptografia) e `LmStudio__Url` (legado: só é lida na primeira subida, quando ainda não há conexão de IA cadastrada, e vira a conexão "LM Studio" com o modelo `hy-mt3-7b` como padrão). Para rodar a API fora do Docker é preciso defini-las.

Não renomeie a pasta raiz: o `docker-compose` deriva dela o nome do volume do banco (`pdftradutor_pgdata`).

## Arquitetura

Clean architecture em `apps/api`, dependências para dentro: `Api → Infrastructure → Application → Domain`. Interfaces externas ficam em `Application/Abstractions`, implementações na `Infrastructure`, registro em `Infrastructure/DependencyInjection.cs`. O front React (`apps/web`) é compilado no `Dockerfile` e servido pela própria API a partir de `wwwroot`.

Erros: `InvalidInputException` (400), `NotFoundException` (404), `DomainException` (409); `Api/Endpoints/HttpErrors.cs` converte para HTTP.

### Fluxo de uma tradução

1. `POST /traducoes` → `TranslationService.UploadAsync` valida o cabeçalho `%PDF-`, grava `dados/{id}/original.pdf` e cria a `Translation` com status `Queued`.
2. `TranslationWorker` (BackgroundService) processa **uma tradução por vez** (modelos locais só aguentam uma). Na inicialização, devolve para a fila tudo que estava `Translating`.
3. `TranslationProcessor.TranslateAsync`: pega o cliente do **modelo de IA padrão** (`AiSettingsService.CreateDefaultClientAsync`; sem modelo padrão a tradução vai para `Failed` com mensagem pedindo o cadastro); `PdfReader` (PdfPig) lê o PDF → `DocumentContent` (`List<DocumentPage>` com tamanho da página, margens, `HasPageNumber` e elementos em ordem de leitura, cada um com `Box`, `FontSize`, `Bold`/`Italic`/`HasMarkup` e links `ElementLink`, mais `List<DocumentBookmark>` do outline original). Antes do texto corrido saem: tabelas com linhas (`.Tables.cs`: linhas finas → grade → `ElementType.Table`, uma célula por linha de `Text`, traduzida por `TranslateTableAsync` com células numeradas) e diagramas vetoriais (`.Figures.cs`: recorte do original em PNG via `PDFtoImage`/pdfium); blocos em fonte matemática também viram recorte. `.Links.cs` extrai anotações de link (internos GoTo/Dest e externos URI, preservando cor e sublinhado), bookmarks do outline, marcadores de lista vetoriais (`page.Paths`) e formatação inline (`**negrito**`, `*itálico*`, `[texto](lnk:N)` quando `HasMarkup` é `true`). Página escaneada passa pelo `tesseract` (`.Ocr.cs`, eng+por+spa, resultado em cache). Numeração de página só é ativada (`HasPageNumber`) quando o original tem números nas bordas de 3+ páginas (nunca em capas/páginas só de imagem). Detecta o idioma de origem; traduz cada elemento `IsTranslatable` e os bookmarks (`Segment` com `Page = -1` quando não casa com título da página); **salva cada `Segment` na hora**; no fim `PdfWriter` (QuestPDF) gera `traduzido.pdf`: uma página por página do original, mesmo tamanho, cada bloco na posição original, imagens reproduzindo a caixa exata do original (`FitUnproportionally`, capa full-bleed sem margem inferior quando não há rodapé), links internos via `Section`/`SectionLink` e externos via `Hyperlink`, e bookmarks anexados por atualização incremental PDF (`/Outlines`) sem reserializar páginas. A ordem de leitura e o posicionamento usam o mesmo XY-cut (`PdfReader.Cut`, em `PdfReader.Layout.cs`): primeiro separa colunas (com pelo menos 20% da largura da região), senão tira a faixa de cima; o que não dá para cortar vai por linhas (blocos na mesma altura ficam lado a lado). O texto maior desce e pode usar metade da margem de baixo; se não couber, `PdfWriter.Fit` gera a página sozinha em 100/95/90/85/80% e fica com a primeira que cabe; o que sobrar continua numa página extra. Notas de rodapé vão no `Footer`, e o número de página só aparece no rodapé se `HasPageNumber` for `true`. Página que o QuestPDF não monta (`DocumentLayoutException`: notas mais altas que a página, bloco que não cabe) cai para `Layout.NotesInBody` (notas no fim do texto) e depois `Layout.Simple` (blocos empilhados, sem posição); se nem assim montar, `Write` lança `DomainException` com o número da página. Coluna estreita demais para o conteúdo (`MinWidth`) é empilhada em vez de ficar lado a lado. Fonte: serifa (Liberation Serif/Times) se o original usa serifa, mono para código, senão a padrão (Lato); o `PdfWriter` só pede família disponível, porque família inexistente derruba o QuestPDF (`UseSystemFonts` ligado na DI; `fonts-liberation` no Dockerfile). Os prompts ficam no `TranslationProcessor`, não nos clientes de IA. **O prompt leva só o texto**, no formato do Hunyuan-MT (`hy-mt3-7b` e outros modelos de tradução traduzem tudo o que recebem, até instruções extras, que então aparecem no PDF): o contexto (trecho anterior e sua tradução) vai como um turno de conversa já respondido (`history` do `IAiClient.CompleteAsync`), e URLs/e-mails/`código`/alvos `lnk:N` vão trocados por marcadores `⟦n⟧` (`Protect`/`Restore`). A resposta é limpa (`Clean`); se um marcador sumir, o tamanho for absurdo, vierem linhas a mais (o modelo repetiu o contexto) ou a marcação inline ficar desbalanceada (`ValidInlineMarkup`), tenta sem contexto e por fim sem marcadores/marcação inline (`StripInlineMarkup`). Espaçamento: o leitor mede a entrelinha pelas linhas de base (`Element.LineHeight`) e o vão entre parágrafos de um lote (`ParagraphGap`); a caixa do PdfPig vai da linha de base ao topo das maiúsculas (~0,7 do tamanho), então o `PdfWriter` desconta `(entrelinha − 0,7) × tamanho` de cada vão (`Slack`).
4. Download: se `Completed`, entrega o arquivo; senão, gera na hora uma prévia parcial com as páginas já traduzidas.
5. Listagem: `GET /traducoes` pagina por cursor (keyset: data + id) e aceita `busca`, `situacao` (nomes de status separados por vírgula) e `idioma` (destino). `TranslationFilter.Parse` faz a busca "inteligente": cada palavra, sem acento e sem diferenciar maiúsculas (hífen/ponto/sublinhado contam como espaço), precisa estar no nome do arquivo ou ser um idioma ("inglês", "pt"...), que casa com a origem ou o destino; no banco vira `unaccent(Arquivo) ILIKE` (extensão `unaccent`, migration `AddUnaccent`). `GET /traducoes/resumo` devolve a contagem por status com o mesmo filtro (sem o de status), para o cabeçalho.
6. Capa do cartão na lista: `GET /traducoes/{id}/capa` → `TranslationService.CoverAsync` → `ITranslationFiles.OpenCover`, que renderiza a primeira página do original em JPEG de 480px (`PDFtoImage`) na primeira vez e guarda em `dados/{id}/capa.jpg`.

### Provedores de IA

- `Domain/Ai`: `AiConnection` (nome, `AiProvider`, URL, chave protegida) e `AiModel` (conexão, `ModelId` do provedor, `IsDefault`). `AiProvider` = padrão de API: `OpenAi`, `Anthropic`, `LmStudio`, `OpenAiCompatible` (Ollama, OpenRouter, Groq...). URL padrão e se exige chave: `AiProviders`.
- `Application/Ai/AiSettingsService`: cadastro, teste (`POST /ai/models/{id}/test`), modelo padrão (só um; o primeiro cadastrado vira padrão) e criação do `IAiClient`. Rotas em `Api/Endpoints/AiEndpoints.cs` (`/ai/providers`, `/ai/connections`, `/ai/models`).
- `Infrastructure/Ai`: `AiClientFactory` escolhe o cliente pelo provedor: `ClaudeClient` (SDK oficial `Anthropic`) ou `OpenAiCompatibleClient` (HTTP em `/v1/chat/completions`, aceita URL com ou sem `/v1`). Provedor novo = valor em `AiProvider` + case na fábrica + classe `IAiClient`.

### Invariantes que não são óbvias

- **Contratos externos continuam em português**, mapeados num lugar só: tabelas e colunas (`Traducoes`, `Trechos`...) em `Infrastructure/Persistence/AppDbContext.cs`; valores de status (`NaFila`, `Concluido`...) gravados no banco e expostos na API em `Domain/Translations/StatusNames.cs`; rotas e campos JSON (`/traducoes`, `arquivo`, `itens`...) em `TranslationEndpoints.cs` e `TranslationDto.cs`. Mudar qualquer um desses exige uma migration ou atualizar `apps/web/src/api.js`. Um status novo precisa entrar em `TranslationStatus` **e** em `StatusNames`. As rotas e tabelas de IA (`/ai`, `AiConnections`, `AiModels`) são novas e em inglês.
- **Esquema por migrations** (`Infrastructure/Persistence/Migrations`), aplicadas na subida por `MigrateDatabaseAsync`. Bancos antigos, criados por `EnsureCreated`, recebem a `InitialSchema` como já aplicada (baseline em `DependencyInjection.cs`); não renomeie nem apague essa migration.
- **Chaves de API nunca saem do servidor nem ficam em texto puro**: `ISecretProtector` (Data Protection do ASP.NET) criptografa antes de gravar; os DTOs só expõem `hasApiKey`. As chaves mestras ficam em `{Dados}/.chaves`: perdê-las torna as chaves gravadas ilegíveis (recadastre as conexões).
- **Chave do `Segment` = (página, índice entre os elementos `IsTranslatable` da página)**, e o trecho guarda o hash do texto original (`SourceHash`, coluna `HashOriginal`). O processamento e o download parcial filtram com o mesmo critério e só usam o trecho se `Segment.Matches` o original atual; senão o worker traduz de novo e substitui a linha (`ReplaceSegment`). Por isso mudar o `PdfReader` só refaz os blocos que mudaram. Trechos antigos, sem hash, valem sempre (podem estar desalinhados se o leitor mudou antes do hash existir).
- **Transições de status só pelos métodos de `Translation`** (`Start`, `Complete`, `Pause`, `Resume`, `Fail`); a matriz permitida está no comentário da classe.
- **Concorrência otimista via coluna `xmin` do Postgres**: a API (pausar/retomar) e o worker (progresso) gravam a mesma linha. O repositório converte o conflito em `ConcurrencyConflictException`; o service relê e tenta de novo; o worker trata o conflito como "o usuário pausou". O worker também relê o status antes de cada trecho para respeitar pausas.
- `PdfReader` é uma classe `partial` (`PdfReader.cs`, `.Classification.cs`, `.Layout.cs`, `.Links.cs`, `.Tables.cs`, `.Figures.cs`, `.Ocr.cs`, `.Models.cs`) com membros `internal` testados diretamente (`InternalsVisibleTo PdfTranslator.Tests`, também na Application para os utilitários de prompt do `TranslationProcessor`).
- O executável se chama `PdfTranslator.dll` (`AssemblyName` no csproj da Api), usado pelo `Dockerfile`.

## Diretórios que não são código

- `dados/`: PDFs enviados e traduzidos (volume do Docker), cache do OCR (`dados/{id}/original.pdf.ocr/{página}.tsv`), capa da lista (`dados/{id}/capa.jpg`) e `dados/.chaves` (chaves de criptografia). Não editar.
- `.impeccable/`: artefatos da ferramenta de design (mocks, screenshots).
