# PdfTradutor

Traduz livros em PDF com um modelo de IA (local, como LM Studio, ou na nuvem, como Claude e OpenAI),
mantendo títulos, listas, notas, tabelas e imagens. Fórmulas e diagramas vetoriais vão como imagem do original;
páginas escaneadas passam por OCR (tesseract, instalado no Dockerfile).

## Estrutura (monorepo)

```
PdfTranslator.slnx          solução .NET (abra esta)
Directory.Build.props       net10.0, nullable, usings: vale para todos os projetos
Dockerfile, docker-compose.yml
apps/
  web/                      front-end React (Vite)
  api/
    PdfTranslator.Domain/          regras de negócio, sem dependências
      Translations/                Translation (estados e transições), Segment, Languages, StatusNames
      Documents/                   Element, ElementLink, DocumentPage, DocumentBookmark, DocumentContent
      Ai/                          AiConnection, AiModel, AiProvider (padrão de API)
    PdfTranslator.Application/     casos de uso; depende só do Domain
      Abstractions/                interfaces que a Infrastructure implementa (repositórios, PDF, IA, arquivos, segredos)
      Translations/                TranslationService (ações do usuário), TranslationProcessor (worker + prompts), DTOs
      Ai/                          AiSettingsService: conexões, modelos, modelo padrão, teste
    PdfTranslator.Infrastructure/  implementações técnicas
      Persistence/                 EF Core + Postgres; Migrations/
      Pdf/                         PdfReader (PdfPig, guarda a posição de cada bloco; ordem de leitura por XY-cut; links internos/externos, bookmarks e marcadores vetoriais em .Links.cs; formatação inline **negrito**/*itálico*; tabelas com linhas; fórmulas e diagramas vetoriais recortados como imagem via PDFtoImage; OCR com tesseract em páginas escaneadas) e PdfWriter (QuestPDF, partial: layout em .cs, texto em .Text.cs, bookmarks em .Bookmarks.cs; 1 página por página do original, proporção fiel de imagens/capa, rodapé/numeração condicional, links clicáveis, outlines incrementais e fonte com serifa/mono quando o original usa)
      Ai/                          ClaudeClient (SDK Anthropic), OpenAiCompatibleClient, AiClientFactory, criptografia das chaves
      Storage/                     PDFs em disco (pasta Dados)
    PdfTranslator.Api/             host: endpoints HTTP, worker em segundo plano, Program.cs
    PdfTranslator.Tests/           xUnit
```

As dependências apontam para dentro: `Api → Infrastructure → Application → Domain`.

## Provedores de IA

A tradução usa o **modelo padrão**, escolhido entre os modelos cadastrados. Cada modelo pertence a uma
**conexão** (URL + chave de API) com um **padrão de API**:

| Provedor (`provider`) | Para | URL padrão | Chave |
|---|---|---|---|
| `Anthropic` | Claude | `https://api.anthropic.com` | obrigatória |
| `OpenAi` | OpenAI | `https://api.openai.com` | obrigatória |
| `LmStudio` | LM Studio local | `http://localhost:1234` | opcional |
| `OpenAiCompatible` | Ollama, OpenRouter, Groq, vLLM... | informar | opcional |

Rotas (`/ai`):

```
GET    /ai/providers                     provedores, URL padrão e se exigem chave
GET    /ai/connections                   (a chave nunca volta: só "hasApiKey")
POST   /ai/connections                   {"name","provider","baseUrl"?,"apiKey"?}
PUT    /ai/connections/{id}              apiKey: null mantém, "" remove
DELETE /ai/connections/{id}              apaga também os modelos dela
GET    /ai/models
POST   /ai/models                        {"connectionId","name"?,"modelId","isDefault"?}  (o primeiro vira padrão)
PUT    /ai/models/{id}
POST   /ai/models/{id}/default           torna padrão
POST   /ai/models/{id}/test              manda um prompt curto e devolve {"ok","message"}
DELETE /ai/models/{id}
```

Exemplo (Claude):

```
curl -X POST localhost:8080/ai/connections -H "Content-Type: application/json" \
  -d '{"name":"Claude","provider":"Anthropic","apiKey":"sk-ant-..."}'
curl -X POST localhost:8080/ai/models -H "Content-Type: application/json" \
  -d '{"connectionId":"<id>","name":"Opus","modelId":"claude-opus-5-5","isDefault":true}'
```

As chaves são gravadas criptografadas; as chaves mestras ficam em `dados/.chaves`.
As conexões também se cadastram na tela **Modelos de IA**. Com a API no Docker, o LM Studio do computador
fica em `http://host.docker.internal:1234` (não em `localhost`).

## Sem login

O PdfTradutor é self-hosted e roda com recursos locais, então não tem login, usuários nem permissões: quem alcança
a porta 8080 vê e mexe em todas as traduções e modelos de IA. Rode na própria máquina ou numa rede de confiança;
para expor na internet, ponha na frente um proxy com autenticação.

## Rede (docker-compose)

Só a porta 8080 da API (que também serve o front) fica aberta para fora.

| Container | Rede | Porta publicada | Quem alcança |
|---|---|---|---|
| `api` | `dados` + `default` | 8080 | qualquer um |
| `db` | `dados` (interna, sem saída) | nenhuma | só a API; para consultar: `docker compose exec db psql -U tradutor -d tradutor` |

Limites de recursos: API com 1,5 GiB e 2 CPUs (livros grandes chegam a ~1,26 GiB) e Postgres com 512 MiB.

## Convenção de nomes

O código usa nomes em inglês. Três contratos externos continuam com os nomes originais em português,
mapeados explicitamente num lugar só:

| Contrato | Onde está o mapeamento |
|---|---|
| Tabelas e colunas do banco (`traducao.Traducoes`, `traducao.Trechos`...) | `Infrastructure/Persistence/AppDbContext.cs` |
| Valores de status (`NaFila`, `Concluido`...) no banco e na API | `Domain/Translations/StatusNames.cs` |
| Rotas e JSON da API (`/traducoes`, `arquivo`, `itens`...) | `Api/Endpoints/TranslationEndpoints.cs`, `Application/Translations/TranslationDto.cs` |

Mudar qualquer um deles exige uma migration ou atualizar o front (`apps/web/src/api.js`).
O que é novo (rotas `/ai`, tabelas `ia.AiConnections` e `ia.AiModels`) já nasce em inglês.

Cada contexto tem o seu schema no Postgres: `traducao` (traduções e trechos) e `ia` (conexões e modelos).
A migration `InitialSchema` foi recriada quando o banco recomeçou do zero: um banco de antes dela (tabelas no `public`) não é migrado sozinho.
A API cria as tabelas novas ao lado das antigas, com as mesmas colunas: faça um `pg_dump`, pare a API e copie os dados com
`INSERT INTO ... SELECT ... FROM public.<tabela>` (conexões, modelos, traduções e trechos, numa transação).

## Padrões de código

As regras completas estão na seção "Padrões de código" do [`CLAUDE.md`](CLAUDE.md) e valem também nos testes. Em resumo:
- chaves em todo `if`/`else`/`for`/`foreach`/`while`, com a instrução na linha de baixo (o `.editorconfig` avisa quando faltam);
- nomes que dizem o que guardam (`translation`, `page`, `element`), nunca `s`, `p` ou `t`;
- métodos longos divididos em etapas com nome, números mágicos em constantes, código repetido em um método só;
- antes de entregar: build sem avisos, testes verdes e
  `dotnet format style PdfTranslator.slnx --diagnostics IDE0011 --severity warn --verify-no-changes --exclude "apps/api/PdfTranslator.Infrastructure/Persistence/Migrations"` sem pendências.

## Como adicionar um recurso

Exemplo: "cancelar tradução".
1. **Domain**: método `Cancel()` em `Translation` (e o status novo em `TranslationStatus` + `StatusNames`). A regra fica aqui.
2. **Application**: `CancelAsync` em `TranslationService`, que carrega, chama o domínio e salva.
3. **Api**: a rota em `Endpoints/TranslationEndpoints.cs`, apontando para um método estático com nome próprio.
4. **Tests**: um teste em `TranslationTests`.
5. **Banco** (se mudou entidade): gere uma migration (comando abaixo).

Precisa de algo externo novo (outro serviço, S3...)? Crie a interface em `Application/Abstractions`,
implemente na `Infrastructure` e registre em `Infrastructure/DependencyInjection.cs`.
Um provedor de IA novo: valor em `AiProvider`, um `case` em `Infrastructure/Ai/AiClientFactory.cs` e uma classe `IAiClient`.

Erros: lance `InvalidInputException` (400), `NotFoundException` (404) ou `DomainException` (409);
`Api/Endpoints/HttpErrors.cs` converte para HTTP.

## Rodar

```
docker compose up --build      # API + front em http://localhost:8080 (aplica as migrations ao subir)
dotnet test                    # testes
cd apps/web && npm run dev     # front em modo dev em http://localhost:5173 (usa a API do Docker)

# nova migration
cd apps/api && dotnet ef migrations add <Nome> -p PdfTranslator.Infrastructure -s PdfTranslator.Api -o Persistence/Migrations
```
