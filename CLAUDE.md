# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

PdfTradutor (nome do produto e da pasta raiz) traduz livros em PDF com um modelo de IA (local, como LM Studio, ou na nuvem, como Claude e OpenAI), mantendo títulos, listas, notas e imagens. O código .NET usa nomes em inglês (`PdfTranslator.*`); comentários e mensagens são em português. Veja também `README.md` (estrutura e passo a passo para adicionar um recurso), `PRODUCT.md` (escopo do produto) e `DESIGN.md` (sistema visual do front-end).

**Mantenha este arquivo em dia:** ao renomear, mover ou mudar algo citado aqui (classes, arquivos, comandos, fluxo, invariantes), atualize este `CLAUDE.md` e o `README.md` na mesma tarefa.

## Comandos

```
docker compose up --build                     # Postgres + Keycloak + API + front em http://localhost:8080 (única porta pública)
                                              # console do Keycloak em http://localhost:8081/idp/admin (admin/admin, só dev, só nesta máquina)
docker compose exec db psql -U tradutor -d tradutor   # o banco não publica porta: consultas só por aqui
dotnet build PdfTranslator.slnx
dotnet test                                   # todos os testes (xUnit)
dotnet test --filter "FullyQualifiedName~TranslationTests"       # uma classe
dotnet test --filter "FullyQualifiedName~PdfReaderTests.Rules"   # um teste
cd apps/web && npm run dev                    # front em dev; o Vite faz proxy de /traducoes, /ai, /auth, /signin-oidc e
                                              # /signout-callback-oidc para a API na 8080 (sem changeOrigin: o login volta para a 5173)
cd apps/web && npm run build
# o teste de OCR só verifica onde há tesseract; no Windows ele sai sem verificar. Para rodar no Linux:
#   um Dockerfile com sdk:10.0 + os pacotes apt do Dockerfile do app + `dotnet test apps/api/PdfTranslator.Tests`

# nova migration depois de mudar entidades ou o AppDbContext (a API aplica sozinha ao subir). O `dotnet ef` monta a API,
# que não sobe sem as variáveis de login: defina Auth__Authority, Auth__ClientId, Auth__ClientSecret, Auth__Audience e
# ConnectionStrings__Db com qualquer valor (o comando não conecta em nada)
cd apps/api && dotnet ef migrations add <Nome> -p PdfTranslator.Infrastructure -s PdfTranslator.Api -o Persistence/Migrations
```

O estilo do C# está em "Padrões de código" abaixo. Não há outro lint configurado além do `.editorconfig`, nem `appsettings.json`: a configuração vem de variáveis de ambiente (`docker-compose.yml`): `ConnectionStrings__Db`, `Dados` (pasta dos PDFs e das chaves de criptografia), `Auth__Authority` (URL do realm; sem ela a API não sobe), `Auth__ClientId`/`Auth__ClientSecret` (client confidencial do front; o segredo do compose é de dev, troque em produção), `Auth__Audience` (`pdftradutor-api`, exigida no JWT dos apps externos) e `Cors__Origens` (origens dos apps externos, separadas por vírgula). Para rodar a API fora do Docker é preciso defini-las.

Não renomeie a pasta raiz: o `docker-compose` deriva dela o nome dos volumes do banco (`pdftradutor_pgdata`) e do Keycloak (`pdftradutor_keycloak-data`). O realm vem de `keycloak/realm-pdftradutor.json`, importado só se ainda não existe (mudanças no JSON não chegam a um volume já criado: aplique também pelo console ou pela API de administração).

**Rede** (`docker-compose.yml`): só a `api` publica porta (8080). O `db` fica na rede `dados` (`internal`, sem saída), que só a API alcança; o `keycloak` fica na rede `identidade` com a API, servido em `/idp` (`KC_HTTP_RELATIVE_PATH`), com o console publicado só em `127.0.0.1:8081`. O navegador chega ao login pela API: `IdentityProviderProxy` (YARP) repassa só `/idp/realms/pdftradutor/**` e `/idp/resources/**`, derivados de `Auth__Authority`; console (`/idp/admin`) e realm master não passam. As URLs públicas do Keycloak vêm de `KC_HOSTNAME=http://localhost:8080/idp` (o issuer dos tokens); a API fala com `http://keycloak:8080/idp` (`KC_HOSTNAME_BACKCHANNEL_DYNAMIC`). Mudou a porta ou o domínio público? Mude `KC_HOSTNAME`, os redirects dos clients no realm e `Cors__Origens` juntos.

**Limites** (`deploy.resources.limits` no compose): `api` com 1,5 GiB e 2 CPUs (pico medido de ~1,26 GiB num livro de 78 MB; com 512 MiB o processo morre por falta de memória) e `db` com 512 MiB. O `keycloak` não tem limite (~850 MiB parado, nunca testado com limite). Baixou o limite da API? Teste antes com o maior livro.

## Padrões de código (C#, `apps/api`)

Valem para código novo e para todo trecho alterado, inclusive nos testes. O objetivo é código legível e explícito: ninguém deve precisar decifrar uma linha para entender o que ela faz.

**Formatação**
- Indentação de 4 espaços, definida no `.editorconfig` da raiz.
- Chaves em todo `if`/`else`/`for`/`foreach`/`while`, mesmo com uma linha só, e a instrução sempre na linha de baixo (nunca `if (x) return;`). O `.editorconfig` transforma a falta de chaves em aviso (IDE0011). Para corrigir em lote: `dotnet format style PdfTranslator.slnx --diagnostics IDE0011 --severity warn --exclude "apps/api/PdfTranslator.Infrastructure/Persistence/Migrations"`. Para só verificar, acrescente `--verify-no-changes`.
- Uma instrução por linha. Linhas com mais de ~130 colunas são quebradas: um argumento ou parâmetro por linha, e cadeias LINQ com um `.Select`/`.Where`/... por linha.
- O build deve terminar com 0 avisos.

**Nomes**
- Nada de nomes de uma letra ou abreviados (`s`, `p`, `t`, `b`, `st`, `ls`, `L`, `C`), inclusive em lambdas, `out`, `is`, `catch` e `foreach`. O nome diz o que está guardado: `translation`, `page`, `element`, `segment`, `word`, `exception`. Exceção: `X`/`Y` de coordenadas.
- Métodos e classes dizem o que fazem e o que são: `ExtractTextBlocks`, `BuildPageElements`, `PdfLine`, `BodyStats`. Evite siglas internas como `Ln`, `Feat` ou `R`.
- Os identificadores são em inglês; comentários e mensagens ao usuário, em português.

**Estrutura**
- **Métodos longos** viram etapas com nome. Por exemplo, `PdfReader.Read` chama `ScanPage`, `ExtractTextBlocks`, `ComputeBodyStats` e `BuildPageElements`. Uma sequência de tentativas vira passos explícitos (`TranslateSegmentAsync`: com contexto → sem contexto → sem marcação → texto puro), não um laço com `attempt == 3`.
- **Números mágicos** viram constantes com nome (`MaxSaveAttempts`, `CoverWidth`, `MaxUploadBytes`). Regex usadas mais de uma vez são compiladas uma vez só.
- **Parâmetros repassados juntos** por vários métodos viram um `record` (`RenderContext`, `TranslationJob`), em vez de cinco argumentos em cada chamada.
- **Código repetido** vira um método só (`ApplyTranslation`, `GroupTouching`).
- **Classes grandes** são divididas em `partial` por responsabilidade (`PdfReader.*.cs`, `PdfWriter.*.cs`), com um arquivo por assunto.
- **Endpoints**: cada rota aponta para um método estático com nome próprio (`Upload`, `List`, `DownloadPdf`, `StartNow`), não para uma lambda longa no `Map*`. O endpoint só traduz HTTP ↔ caso de uso; a lógica fica no service.
- **Simplificar sem trocar legibilidade por linhas a menos**: um `if` com nome claro é melhor que um ternário aninhado ou uma cadeia LINQ que precisa ser decifrada. Simplifique quando o código fica mais fácil de ler e o desempenho não piora.
- **Comentários** explicam o porquê, não repetem o que o código já diz.

**Testes**
- Os mesmos padrões valem nos testes. Auxiliares com nome (`Line`, `ClassifyLines`, `A4Page`, `RepeatWord`) no lugar de `L`, `C`, `P`.
- Um teste por comportamento, com nome que o descreve (`Reading_order_follows_rows_and_columns`), em vez de um teste gigante com tudo.
- Prefira um `Assert.Equal` por valor a um `Assert.True(a && b && c)`: quando falha, a mensagem diz o que veio errado.
- Dados repetidos (PNG de teste, estatísticas do corpo) ficam em campos `static readonly`.

**Antes de entregar:** `dotnet build PdfTranslator.slnx` sem avisos, `dotnet test` verde e o `dotnet format ... --verify-no-changes` acima sem pendências.

## Arquitetura

Clean architecture em `apps/api`, dependências para dentro: `Api → Infrastructure → Application → Domain`. Interfaces externas ficam em `Application/Abstractions`, implementações na `Infrastructure`, registro em `Infrastructure/DependencyInjection.cs`. O front React (`apps/web`) é compilado no `Dockerfile` e servido pela própria API a partir de `wwwroot`.

Erros: `InvalidInputException` (400), `NotFoundException` (404), `DomainException` (409); `Api/Endpoints/HttpErrors.cs` converte para HTTP.

### Autenticação

Identidade no Keycloak (realm `pdftradutor`, registro de usuário ligado); a API só valida. `Api/AuthSetup.cs` (`AddPdfTranslatorAuth`, `UseCsrfHeaderCheck`) escolhe o esquema por requisição (`AddPolicyScheme`): com `Authorization: Bearer` → JWT (`JwtBearer`, audience `pdftradutor-api`), senão → cookie.
- **Front (BFF)**: `GET /auth/login?returnUrl=` (só caminho local) faz o desafio OIDC (code + PKCE, `ResponseMode=Query`, porque o `form_post` exige cookie `SameSite=None`+Secure, que não funciona em http://localhost) com o client confidencial `pdftradutor-web`; a sessão fica num cookie `HttpOnly`/`Lax` e o token nunca chega ao JS, por isso `<img src=capa>` e o link do PDF funcionam. Sem sessão a API responde 401 (não redireciona; o `api.js` manda para o login). `GET /auth/me` → `{ nome, email }`. `POST /auth/logout` devolve `{ url }` da saída do Keycloak (fetch não segue redirect); a volta em `/signout-callback-oidc` redireciona para o front.
- **CSRF**: requisição que não é GET/HEAD/OPTIONS, autenticada por cookie, sem `X-CSRF: 1` → 400. O cabeçalho força o preflight de CORS, que barra outras origens. Bearer não precisa, nem os formulários do Keycloak que passam pelo proxy `/idp` (o Keycloak tem a proteção dele). O `api.js` manda em toda requisição.
- **Tela de login**: tema `keycloak/themes/pdftradutor/login` (`parent=base`; `theme.properties` liga as classes do Keycloak às do app, `template.ftl` é o do base com a marca ForgeLabs, `messages_pt_BR.properties` troca alguns textos). O CSS copia os tokens de `apps/web/src/app.css`: mudou cor ou medida no app, mude no tema também. Claro/escuro segue o tema escolhido no app (`localStorage['tema']`, legível porque o login está na mesma origem, em `/idp`) e, sem escolha, o sistema. Em `start-dev` o tema não tem cache: recarregue a página para ver mudanças.
- **Apps externos**: Bearer de um client público do realm (exemplo `app-externo`, PKCE) com o scope `pdftradutor-api`; a origem precisa estar em `Cors__Origens` (política `AppsExternos`, aplicada só nas rotas de dados).
- `Program.cs`: `/traducoes` e `/ai` exigem login (`RequireAuthorization`); estáticos, `/auth/login` e o proxy `/idp` (`MapReverseProxy`) são públicos. `HttpCurrentUser` (`ICurrentUser`) lê o claim `sub` (`MapInboundClaims = false`).

### Fluxo de uma tradução

1. `POST /traducoes` → `TranslationService.UploadAsync` valida o cabeçalho `%PDF-`, grava `dados/{id}/original.pdf` e cria a `Translation` com status `Queued`.
2. `TranslationWorker` (BackgroundService) processa **uma tradução por vez** (modelos locais só aguentam uma). Na inicialização, devolve para a fila tudo que estava `Translating`. A fila atende primeiro a priorizada mais recente (`PrioritizedAt`, coluna `PriorizadoEm`) e depois a mais antiga; `POST /traducoes/{id}/iniciar` ("Iniciar agora" no card da fila) prioriza uma tradução `Queued` e pausa a que está em andamento se for do mesmo usuário, que para ao fim do trecho atual. Pausar tira a prioridade.
3. `TranslationProcessor.TranslateAsync`: pega o cliente do **modelo de IA padrão do dono da tradução** (`AiSettingsService.CreateDefaultClientAsync(OwnerId)`; sem modelo padrão a tradução vai para `Failed` com mensagem pedindo o cadastro); `PdfReader` (PdfPig) lê o PDF → `DocumentContent` (`List<DocumentPage>` com tamanho da página, margens, `HasPageNumber` e elementos em ordem de leitura, cada um com `Box`, `FontSize`, `Bold`/`Italic`/`HasMarkup` e links `ElementLink`, mais `List<DocumentBookmark>` do outline original). Antes do texto corrido saem: tabelas com linhas (`.Tables.cs`: linhas finas → grade → `ElementType.Table`, uma célula por linha de `Text`, traduzida por `TranslateTableAsync` com células numeradas) e diagramas vetoriais (`.Figures.cs`: recorte do original em PNG via `PDFtoImage`/pdfium); blocos em fonte matemática também viram recorte. `.Links.cs` extrai anotações de link (internos GoTo/Dest e externos URI, preservando cor e sublinhado), bookmarks do outline, marcadores de lista vetoriais (`page.Paths`) e formatação inline (`**negrito**`, `*itálico*`, `[texto](lnk:N)` quando `HasMarkup` é `true`). Página escaneada passa pelo `tesseract` (`.Ocr.cs`, eng+por+spa, resultado em cache). Numeração de página só é ativada (`HasPageNumber`) quando o original tem números nas bordas de 3+ páginas (nunca em capas/páginas só de imagem). Detecta o idioma de origem; traduz cada elemento `IsTranslatable` e os bookmarks (`Segment` com `Page = -1` quando não casa com título da página); **salva cada `Segment` na hora**; no fim `PdfWriter` (QuestPDF) gera `traduzido.pdf`: uma página por página do original, mesmo tamanho, cada bloco na posição original, imagens reproduzindo a caixa exata do original (`FitUnproportionally`, capa full-bleed sem margem inferior quando não há rodapé), links internos via `Section`/`SectionLink` e externos via `Hyperlink`, e bookmarks anexados por atualização incremental PDF (`/Outlines`) sem reserializar páginas. A ordem de leitura e o posicionamento usam o mesmo XY-cut (`PdfReader.Cut`, em `PdfReader.Layout.cs`): primeiro separa colunas (com pelo menos 20% da largura da região), senão tira a faixa de cima; o que não dá para cortar vai por linhas (blocos na mesma altura ficam lado a lado). O texto maior desce e pode usar metade da margem de baixo; se não couber, `PdfWriter.Fit` gera a página sozinha em 100/95/90/85/80% e fica com a primeira que cabe; o que sobrar continua numa página extra. Notas de rodapé vão no `Footer`, e o número de página só aparece no rodapé se `HasPageNumber` for `true`. Página que o QuestPDF não monta (`DocumentLayoutException`: notas mais altas que a página, bloco que não cabe) cai para `Layout.NotesInBody` (notas no fim do texto) e depois `Layout.Simple` (blocos empilhados, sem posição); se nem assim montar, `Write` lança `DomainException` com o número da página. Coluna estreita demais para o conteúdo (`MinWidth`) é empilhada em vez de ficar lado a lado. Fonte: serifa (Liberation Serif/Times) se o original usa serifa, mono para código, senão a padrão (Lato); o `PdfWriter` só pede família disponível, porque família inexistente derruba o QuestPDF (`UseSystemFonts` ligado na DI; `fonts-liberation` no Dockerfile). Os prompts ficam no `TranslationProcessor`, não nos clientes de IA. **O prompt leva só o texto**, no formato do Hunyuan-MT (`hy-mt3-7b` e outros modelos de tradução traduzem tudo o que recebem, até instruções extras, que então aparecem no PDF): o contexto (trecho anterior e sua tradução) vai como um turno de conversa já respondido (`history` do `IAiClient.CompleteAsync`), e URLs/e-mails/`código`/alvos `lnk:N` vão trocados por marcadores `⟦n⟧` (`Protect`/`Restore`). A resposta é limpa (`Clean`); se um marcador sumir, o tamanho for absurdo, vierem linhas a mais (o modelo repetiu o contexto) ou a marcação inline ficar desbalanceada (`ValidInlineMarkup`), tenta sem contexto e por fim sem marcadores/marcação inline (`StripInlineMarkup`). Espaçamento: o leitor mede a entrelinha pelas linhas de base (`Element.LineHeight`) e o vão entre parágrafos de um lote (`ParagraphGap`); a caixa do PdfPig vai da linha de base ao topo das maiúsculas (~0,7 do tamanho), então o `PdfWriter` desconta `(entrelinha − 0,7) × tamanho` de cada vão (`Slack`).
4. Download: se `Completed`, entrega o arquivo; senão, gera na hora uma prévia parcial com as páginas já traduzidas.
5. Listagem: `GET /traducoes` pagina por cursor (keyset: data + id) e aceita `busca`, `situacao` (nomes de status separados por vírgula) e `idioma` (destino). `TranslationFilter.Parse` faz a busca "inteligente": cada palavra, sem acento e sem diferenciar maiúsculas (hífen/ponto/sublinhado contam como espaço), precisa estar no nome do arquivo ou ser um idioma ("inglês", "pt"...), que casa com a origem ou o destino; no banco vira `unaccent(Arquivo) ILIKE` (extensão `unaccent`, migration `AddUnaccent`). `GET /traducoes/resumo` devolve a contagem por status com o mesmo filtro (sem o de status), para o cabeçalho.
6. Capa do cartão na lista: `GET /traducoes/{id}/capa` → `TranslationService.CoverAsync` → `ITranslationFiles.OpenCover`, que renderiza a primeira página do original em JPEG de 480px (`PDFtoImage`) na primeira vez e guarda em `dados/{id}/capa.jpg`.

### Provedores de IA

- `Domain/Ai`: `AiConnection` (nome, `AiProvider`, URL, chave protegida) e `AiModel` (conexão, `ModelId` do provedor, `IsDefault`). `AiProvider` = padrão de API: `OpenAi`, `Anthropic`, `LmStudio`, `OpenAiCompatible` (Ollama, OpenRouter, Groq...). URL padrão e se exige chave: `AiProviders`.
- `Application/Ai/AiSettingsService`: cadastro, teste (`POST /ai/models/{id}/test`), modelo padrão (só um; o primeiro cadastrado vira padrão) e criação do `IAiClient`. Rotas em `Api/Endpoints/AiEndpoints.cs` (`/ai/providers`, `/ai/connections`, `/ai/models`).
- `Infrastructure/Ai`: `AiClientFactory` escolhe o cliente pelo provedor: `ClaudeClient` (SDK oficial `Anthropic`) ou `OpenAiCompatibleClient` (HTTP em `/v1/chat/completions`, aceita URL com ou sem `/v1`). Provedor novo = valor em `AiProvider` + case na fábrica + classe `IAiClient`.

### Invariantes que não são óbvias

- **Contratos externos continuam em português**, mapeados num lugar só: tabelas e colunas (`traducao.Traducoes`, `traducao.Trechos`...) em `Infrastructure/Persistence/AppDbContext.cs`; valores de status (`NaFila`, `Concluido`...) gravados no banco e expostos na API em `Domain/Translations/StatusNames.cs`; rotas e campos JSON (`/traducoes`, `arquivo`, `itens`...) em `TranslationEndpoints.cs` e `TranslationDto.cs`. Mudar qualquer um desses exige uma migration ou atualizar `apps/web/src/api.js`. Um status novo precisa entrar em `TranslationStatus` **e** em `StatusNames`. As rotas e tabelas de IA (`/ai`, `ia.AiConnections`, `ia.AiModels`) são novas e em inglês.
- **Esquema por migrations** (`Infrastructure/Persistence/Migrations`), aplicadas na subida por `MigrateDatabaseAsync`. A `InitialSchema` foi recriada quando o banco recomeçou do zero: bancos de antes dela (tabelas no `public`) não são migrados, apague o volume.
- **Um schema do Postgres por contexto**: `traducao` (`Traducoes`, `Trechos`) e `ia` (`AiConnections`, `AiModels`), definidos no `ToTable` de cada entidade no `AppDbContext`; o histórico de migrations e a extensão `unaccent` ficam no `public`. Contexto novo (ex.: dublagem) ganha o seu schema quando tiver a primeira tabela.
- **Chaves de API nunca saem do servidor nem ficam em texto puro**: `ISecretProtector` (Data Protection do ASP.NET) criptografa antes de gravar; os DTOs só expõem `hasApiKey`. As chaves mestras ficam em `{Dados}/.chaves`: perdê-las torna as chaves gravadas ilegíveis (recadastre as conexões).
- **Chave do `Segment` = (página, índice entre os elementos `IsTranslatable` da página)**, e o trecho guarda o hash do texto original (`SourceHash`, coluna `HashOriginal`). O processamento e o download parcial filtram com o mesmo critério e só usam o trecho se `Segment.Matches` o original atual; senão o worker traduz de novo e substitui a linha (`ReplaceSegment`). Por isso mudar o `PdfReader` só refaz os blocos que mudaram. Trechos antigos, sem hash, valem sempre (podem estar desalinhados se o leitor mudou antes do hash existir).
- **Todo recurso tem dono**: `Translation`, `AiConnection` e `AiModel` têm `OwnerId` (o `sub` do Keycloak; coluna `Dono` em `Traducoes`, `OwnerId` nas tabelas de IA). O filtro é explícito, não query filter global: os serviços filtram pelo `ICurrentUser` e dão 404 (não 403) para recurso de outro dono; modelo só usa conexão do mesmo dono; o modelo padrão é por dono. O worker vê a fila inteira (uma só, para todos) e usa o modelo padrão do dono da tradução (`CreateDefaultClientAsync(translation.OwnerId)`). "Iniciar agora" só pausa a tradução em andamento se for do mesmo usuário. Perder o volume do Keycloak muda o `sub` e esconde os dados de cada um.
- **Transições de status só pelos métodos de `Translation`** (`Start`, `Complete`, `Pause`, `Resume`, `Fail`); a matriz permitida está no comentário da classe.
- **Concorrência otimista via coluna `xmin` do Postgres**: a API (pausar/retomar/iniciar) e o worker (progresso) gravam a mesma linha. O repositório converte o conflito em `ConcurrencyConflictException`; o service relê e tenta de novo; o worker trata o conflito como "o usuário pausou". O worker também relê o status antes de cada trecho para respeitar pausas.
- `PdfReader` é uma classe `partial` (`PdfReader.cs`, `.Classification.cs`, `.Layout.cs`, `.Links.cs`, `.Tables.cs`, `.Figures.cs`, `.Ocr.cs`, `.Models.cs`) com membros `internal` testados diretamente (`InternalsVisibleTo PdfTranslator.Tests`, também na Application para os utilitários de prompt do `TranslationProcessor`).
- `PdfWriter` também é `partial`: posicionamento e escala em `PdfWriter.cs`, desenho do texto/listas/tabelas/marcação inline em `PdfWriter.Text.cs` e bookmarks incrementais em `PdfWriter.Bookmarks.cs`. As estruturas intermediárias do leitor são `PdfLine` (linha), `PdfBlock` (bloco de linhas) e `BodyStats` (medidas do corpo), em `PdfReader.Models.cs`.
- O executável se chama `PdfTranslator.dll` (`AssemblyName` no csproj da Api), usado pelo `Dockerfile`.

## Diretórios que não são código

- `dados/`: PDFs enviados e traduzidos (volume do Docker), cache do OCR (`dados/{id}/original.pdf.ocr/{página}.tsv`), capa da lista (`dados/{id}/capa.jpg`) e `dados/.chaves` (chaves de criptografia). Não editar.
- `.impeccable/`: artefatos da ferramenta de design (mocks, screenshots).
