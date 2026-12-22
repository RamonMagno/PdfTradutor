# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack

API .NET 10 (minimal API) + PostgreSQL; front-end em React (Vite), compilado no Dockerfile e servido pela própria API na porta 8080.

## Users

Um pequeno grupo de pessoas que enviam livros/documentos em PDF para tradução e acompanham a fila, tanto no desktop quanto no celular.

## Product Purpose

PdfTradutor traduz PDFs inteiros para português, inglês ou espanhol usando um modelo local (LM Studio), uma tradução por vez, salvando cada trecho para poder pausar e retomar. O front-end existe para operar a fila: enviar, acompanhar o progresso, pausar/retomar e baixar o PDF traduzido (ou a prévia parcial).

## Operating Context

Traduções levam muito tempo (páginas por minuto, não segundos). O usuário envia, sai, volta depois para ver o progresso e baixar. A tela não precisa mostrar o conteúdo traduzido do livro; basta a lista de traduções e o download.

## Capabilities and Constraints

- Endpoints: enviar PDF (até 200 MB, idioma 1=pt, 2=en, 3=es), listar traduções com paginação por cursor, detalhe, pausar (de NaFila/Traduzindo), retomar (de Pausado/Erro), baixar PDF (completo quando Concluido; parcial quando há páginas traduzidas).
- Status: NaFila, Traduzindo, Pausado, Concluido, Erro.
- Sem login nem perfis: é self-hosted e roda com recursos locais; quem abre o app vê e mexe em tudo.
- Dublagens: item de menu reservado, com aviso de "em construção".

## Product Principles

- O estado da fila deve ser legível de relance: status e progresso antes de tudo.
- Ações só aparecem quando a API as aceita no status atual.
- Funcionar bem no celular, não só no desktop.
