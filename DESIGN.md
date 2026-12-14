---
name: PdfTradutor
description: A quiet ForgeLabs translation queue drawn in hairlines and soft corners, in a pearl-white light theme and a deep-navy dark theme.
colors:
  fundo: "#f6f1e7"
  superficie: "#fffcf6"
  campo: "#fbf7ef"
  linha: "#e8dfcf"
  linha-forte: "#d5c9b4"
  texto: "#1c2333"
  texto-2: "#5b6272"
  acento: "#b44c15"
  sobre-acento: "#ffffff"
  azul: "#1f4e8c"
  ouro: "#8d6516"
  ok: "#2d7550"
  erro: "#b0304a"
  pausa: "#1f4e8c"
typography:
  title:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "1.375rem"
    fontWeight: 600
    letterSpacing: "-0.01em"
  title-sm:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "1rem"
    fontWeight: 600
  body:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "0.9375rem"
    fontWeight: 400
    lineHeight: 1.5
    fontFeature: "tnum"
  body-sm:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "0.875rem"
    fontWeight: 400
  label:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "0.875rem"
    fontWeight: 500
    lineHeight: 1
  label-sm:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "0.8125rem"
    fontWeight: 500
  code:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "0.75rem"
    fontWeight: 600
    letterSpacing: "0.06em"
rounded:
  xs: "6px"
  sm: "8px"
  md: "14px"
  pill: "999px"
spacing:
  xs: "0.4rem"
  sm: "0.6rem"
  md: "1rem"
  lg: "1.5rem"
  xl: "2.5rem"
components:
  button:
    backgroundColor: "transparent"
    textColor: "{colors.texto}"
    typography: "{typography.label}"
    rounded: "{rounded.sm}"
    height: "2.25rem"
    padding: "0 0.9rem"
  button-primary:
    backgroundColor: "{colors.acento}"
    textColor: "{colors.sobre-acento}"
    typography: "{typography.label}"
    rounded: "{rounded.sm}"
    height: "2.25rem"
    padding: "0 0.9rem"
  input:
    backgroundColor: "{colors.campo}"
    textColor: "{colors.texto}"
    typography: "{typography.body}"
    rounded: "{rounded.sm}"
    height: "2.5rem"
    padding: "0 0.85rem"
  card:
    backgroundColor: "{colors.superficie}"
    rounded: "{rounded.md}"
    padding: "1.25rem 1.5rem"
  status-pill:
    textColor: "{colors.texto-2}"
    typography: "{typography.label-sm}"
    rounded: "{rounded.pill}"
    padding: "0.2rem 0.6rem 0.2rem 0.5rem"
  language-chip:
    textColor: "{colors.texto}"
    typography: "{typography.code}"
    rounded: "{rounded.xs}"
    padding: "0.15rem 0.45rem"
  progress-bar:
    backgroundColor: "{colors.linha}"
    rounded: "{rounded.pill}"
    height: "4px"
    width: "8rem"
  side-menu:
    backgroundColor: "{colors.superficie}"
    width: "15rem"
    padding: "1.25rem 0.85rem"
  menu-item:
    textColor: "{colors.texto-2}"
    rounded: "{rounded.sm}"
    padding: "0.55rem 0.75rem"
---

# Design System: PdfTradutor

## Overview

**Creative North Star: "The Quiet Ledger"**

A small working app for a small group, published under the ForgeLabs brand: send a PDF, watch it move, pause it, download it, manage the AI models. Each task has its own view behind a side menu. The system is deliberately calm. Every surface is a flat sheet outlined by a 1px hairline, corners are softly rounded, and colour is reduced to one accent per theme plus three status inks. Nothing shouts; each order is a card led by its book cover, so the queue reads at a glance without decoration.

Structure carries the calm; the ForgeLabs palette carries the brand. Two themes, Claro (branco pérola ground, laranja action, azul ink and titles, dourado brand details) and Escuro (deep navy ground with the same four hues lifted for dark), redefine only the colour tokens; every size, radius, weight and spacing is shared. The matte Sálvia, Argila and Névoa themes were retired on 2026-12-07; a stored value of one of them falls back to the system preference. The initial theme comes from the stored choice, otherwise from `prefers-color-scheme` (Escuro for dark, Claro for light), and the swap animates the page background over 200ms.

This world replaced a loud timetable/goldenrod world the user rejected as exaggerated. Heavy condensed type, saturated fills and theatrical contrast are confirmed rejections.

**Key Characteristics:**
- Hairline 1px borders on every container, control and row divider.
- Two-step radius: 14px on cards, 8px on controls, full pill on status and progress.
- One typeface, Manrope variable, at 400-600 with tabular numerals everywhere.
- Colour is tokens only; two themes swap the custom properties on `<html data-tema>`.
- Navigation is one list of views in groups (Ferramentas: Traduções, Dublagens; Configurações: Modelos de IA), declared once in `TELAS` (App.jsx). Desktop shows every group in the side menu; phones show up to three views marked `aba` as bottom tabs plus a "Menu" tab that opens a sheet with every group, the account, the theme and Sair. A new view is one entry in `TELAS`; it never adds a tab unless marked. A new translation starts from a floating "+" button on Traduções that opens a modal. Dublagens is reserved: its view only says it is under construction.
- Flat surfaces; depth comes from the fundo/superficie tonal step and the hairline.

## Colors

The ForgeLabs palette: pearl-white paper, navy ink, one orange action colour, blue for titles, links and the paused state, gold only for the brand.

| Role | Claro | Escuro |
|---|---|---|
| fundo | #f6f1e7 | #0f131b |
| superficie | #fffcf6 | #161b25 |
| campo | #fbf7ef | #131823 |
| linha | #e8dfcf | #252c39 |
| linha-forte | #d5c9b4 | #364052 |
| texto | #1c2333 | #efe9df |
| texto-2 | #5b6272 | #a3a9b5 |
| acento (laranja) | #b44c15 | #f08c4e |
| sobre-acento | #ffffff | #1b0e05 |
| azul | #1f4e8c | #8db5ee |
| ouro (dourado) | #8d6516 | #d8b366 |
| ok | #2d7550 | #78c59a |
| erro | #b0304a | #f0899c |
| pausa | = azul | = azul |

Claro declares `color-scheme: light`, Escuro `dark`. Every text pairing clears 4.5:1 on the surface (orange on pearl 5.2:1, white on orange 5.3:1, gold on pearl 5.1:1).

### Primary
- **Accent** (acento, laranja): the action colour. Fills the floating "+" button, the primary button (Enviar, Cadastrar conexão, Baixar PDF on finished orders), the active menu item (text plus a 10% tint), the progress bar fill, the "Traduzindo" status pill, the 7% tint on in-progress rows, the focus outline, the caret and the selection tint (25%).
- **On Accent** (sobre-acento): text on accent fills.

### Brand
- **Blue** (azul): view titles (h1), links, the connection URL, and the paused state (pausa points at it).
- **Gold** (ouro): the ForgeLabs mark (outlined diamond around a dragon eye), the "por ForgeLabs" byline in the logo, the default-model pill and the moon icon when the dark theme is on. Nowhere else.

### Neutral
- **Ground** (fundo): page background, one tonal step below the surfaces.
- **Surface** (superficie): cards and the side menu.
- **Field** (campo): input and select fill, a half step off the surface.
- **Hairline** (linha): card borders, the cover band's lower edge, the menu's edge, progress track, skeleton bars.
- **Strong Hairline** (linha-forte): control borders and the scrollbar thumb.
- **Ink** (texto, navy in Claro) and **Quiet Ink** (texto-2): body text; quiet ink carries inactive menu items, language lines, counts, timestamps and hover borders.

### Status
- **Done** (ok), **Error** (erro), **Paused** (pausa = azul): status ink for the pill, the dot and the progress fill of that state. Queued uses quiet ink; translating uses the accent.

### Named Rules
**The Tokens-Only Theme Rule.** A theme redefines the colour properties and nothing else. No theme may change a size, radius, weight or layout.

**The One Action Colour Rule.** Orange is the only colour that means "act here". Blue and gold are brand voices with fixed jobs (blue: titles, links, paused; gold: the mark and the default model) and never fill a button.

**The Soft Ink Rule.** Tints are mixed from the token, never new hexes: pills at 11% of their ink, active menu item at 10% of the accent, in-progress rows at 7% of the accent, hover at 3-6% of text, pressed at 10%.

## Typography

**Display Font:** none
**Body Font:** Manrope variable, self-hosted (with system-ui, Segoe UI, sans-serif)

**Character:** One humanist-geometric sans at moderate weights; quiet and legible, with tabular numerals so page counts and times line up.

### Hierarchy
- **Title** (600, 1.375rem, -0.01em, azul): the view title (Traduções, Dublagens, Modelos de IA).
- **Title Small** (600, 1rem): card headings (Conexões). The logo wordmark is 600 at body size, with "por ForgeLabs" below it in 0.75rem gold.
- **Body** (400, 0.9375rem, 1.5): default text, file names at 500.
- **Body Small** (400, 0.875rem): summary line, page counts, timestamps, source language, footer, inline errors.
- **Label** (500, 0.875rem, line-height 1): buttons.
- **Label Small** (500, 0.8125rem): field labels and status pills.
- **Code** (600, 0.75rem, 0.06em, uppercase content): language code chip.

### Named Rules
**The No-Display Rule.** There is no display size. The largest text is the 1.375rem view title; hierarchy comes from weight and quiet ink, not scale.

**The Tabular Rule.** `font-variant-numeric: tabular-nums` is set on body and inherited everywhere.

## Layout

A two-column shell: a 15rem side menu (surface, hairline on its right edge, sticky, full height) and a content column that fills the rest of the screen, padded `2rem clamp(1rem, 4vw, 2.5rem) 3rem`. The menu holds the ForgeLabs logo at the top, the view groups in the middle (quiet group name above each list) and the account at the foot. Views are switched by hash (`#/traducoes`, `#/dublagens`, `#/modelos`; anything else falls back to Traduções), so the browser back button works. Each view opens with a header row: blue title and a quiet summary line left, its actions right, if any. On Traduções the summary is the server-side count for the current search and language ("**3** traduções · 1 traduzindo · 1 na fila"; "encontrados" when filtered), and below the header sits the filter bar: a search field (2.5rem, field fill, magnifier icon inset left, debounced 300ms) beside a 13rem "Todos os idiomas / Para …" select, then a row of status chips. There is no count at the end of the list. Below sits the translation grid (Traduções) or one card with the AI connections (Modelos de IA). On Traduções, a floating accent button opens the Nova tradução modal: a 3.5rem-tall pill with a plus icon and "Nova tradução" in the bottom-right corner (`clamp(1rem, 3vw, 2rem)` from the edges), a 3.75rem icon-only circle above the tab bar on phones. The content keeps 7rem of bottom padding (10rem on phones) so the button never covers the last row. The order grid is `repeat(auto-fill, minmax(17rem, 1fr))` with a 1rem gap, followed, when there is a next cursor page, by a centred "Carregar mais antigos" button.

Rhythm comes from xs 0.4rem (gaps between small controls), sm 0.6rem (form gaps, phone row gaps), md 1rem, lg 1.5rem (card inset) and xl 2.5rem (empty state).

**List breakpoints:** none needed: the card grid reflows from one column on phones to as many 17rem columns as fit.

**Phone (max-width 52rem):** the side menu is replaced by a fixed bottom tab bar (the `aba` views plus Menu, icon over a 0.75rem label, safe-area padding) and the logo moves to a top bar that holds nothing else. Content padding tightens to 0.75rem with room for the bar below; cards to 1rem; header actions stretch to full width.

## Elevation & Depth

Flat. The one drop shadow belongs to the floating "+" button, which sits over the list and must read as above it: a 5px ring of the accent at 24%, `0 10px 24px -8px` accent at 70% and `0 2px 6px -2px` black at 30%; on hover it rises 2px and the ring grows to 7px at 28%. The modal is lifted by its backdrop (near-black at 62% with a 2px blur), not by a shadow. Nothing else has a drop shadow. Depth is the tonal step from ground to surface plus the 1px hairline. The only box-shadows are rings, not elevation: only the hollow queued dot (`inset 0 0 0 1.5px currentColor`).

### Named Rules
**The Hairline Not Shadow Rule.** Separate with a 1px line or a tonal step. Never lift a surface with a shadow.

## Shapes

Softly rounded, never sharp, never bubbly. Cards 14px; buttons, inputs and selects 8px; the language chip 6px; status pills, progress bars, skeleton bars fully round (999px); status dots are circles. Every border is 1px. The select arrow is drawn with two gradient triangles, not a glyph.

## Components

### Buttons
Outlined and light-footed.
- **Shape:** gently rounded (8px), 2.25rem tall, 0 0.9rem padding; 2.5rem tall and 1.25rem padding inside the new-order form to match field height.
- **Default:** transparent, ink text, strong-hairline border.
- **Primary:** accent fill and border, on-accent text. Used for Enviar and for the download link once an order is complete; never more than one per row.
- **Hover / Active:** default gains a 6% ink wash and quiet-ink border, 10% when pressed; primary mixes 12% ink into the accent. 150ms ease-out.
- **Disabled:** 50% opacity, progress cursor.
- **Focus:** 2px accent outline, 2px offset (global).

### Chips
- **Language code:** 1px strong-hairline outline, 6px radius, uppercase code type, min 2.25rem wide.
- **Status pill:** dot plus word in the state's ink on an 11% tint of that ink. Queued shows a hollow dot; translating pulses its dot (1.6s, disabled under reduced motion).

### Modal (Nova tradução)
- Native `<dialog>` opened with `showModal()`: focus is trapped, Esc closes, the page behind is inert. A click on the backdrop closes it; the dialog has no padding so only the backdrop hits the element itself.
- Surface, 1px hairline, 14px radius, `min(34rem, 100% - 2rem)` wide, body padded 1.25rem 1.5rem 1.5rem (1rem on phones).
- Header: "Nova tradução" (title small) with a quiet summary line, and an icon-only close button. Form: every field has a visible quiet label above it (label small): "Arquivo PDF (até 200 MB)" over the file field (file icon in the accent, placeholder in quiet ink until a file is chosen), then "Traduzir para" over the language select (options read "Inglês (EN)") beside Enviar, and a quiet hint below: "O idioma do original é detectado sozinho." Opening focuses the file field; a successful send adds the order to the list and closes the modal.
- Cover preview: once a file is chosen, a 2:1 strip appears between the label and the file field with the cover look of the list cards (the first page over a blurred copy of itself, 8px radius, hairline) and the page count in the top-left code chip ("269 págs."). It is drawn in the browser by pdf.js, loaded only on the first pick; while it renders the strip shimmers like the list skeleton; a PDF it cannot read shows the file icon and "Sem prévia da capa", and sending still works.
- Enters with a 200ms fade and a 0.75rem rise (`@starting-style`); no motion under reduced motion.

### Cards / Containers
- **Corner Style:** 14px.
- **Background:** surface.
- **Shadow Strategy:** none (see Elevation).
- **Border:** 1px hairline.
- **Internal Padding:** 1.25rem 1.5rem; 1rem on phone; 0 for the list card.

### Inputs / Fields
- **Style:** field fill, 1px strong hairline, 8px radius, 2.5rem tall, 0 0.85rem padding. The file input is a transparent native input over a styled name box.
- **Hover:** border to quiet ink. **Focus:** 2px accent outline, 2px offset.
- **Error:** message below in error ink, body small.

### Navigation
- **Side menu:** links with a 20px line icon (1.6 stroke, authored inline SVG) and a label, 0.55rem 0.75rem padding, 8px radius, quiet ink. Hover: ink text on a 5% ink wash. Current view (`aria-current="page"`): accent text at 600 on a 10% accent tint; no side bar.
- **Group name:** label-small (0.75rem, 600, quiet ink) above each list of views, sentence case, never uppercase.
- **Account:** initials in a 2rem circle (azul ink on a 14% azul tint), name (600) over the e-mail (quiet, 0.75rem), both truncating. On desktop it is a button at the foot of the side menu (hairline above it, up-down chevron) that opens a native popover just above it, surface with a linha-forte hairline and 14px radius, holding the theme toggle and Sair as menu-style rows; Esc and a click outside close it.
- **Theme toggle:** a menu-style button, "Tema escuro" with `aria-pressed`; a moon icon that turns gold when Escuro is on. It lives with Sair, under the account (desktop popover, phone Menu sheet).
- **Logo:** the ForgeLabs mark, 30px: a gold outlined diamond around a dragon eye (almond iris in a fixed radial gradient #ffd76a → #f08a24 → #8a2d0c, dark rim #5a1e08, vertical slit pupil #1b0b04 with a small highlight). The pupil follows the pointer (up to 4.5 units sideways and 2 vertically, eased 120ms, clipped to the eye) and stays centred under `prefers-reduced-motion`. Beside it, "PdfTradutor" over "por ForgeLabs". The favicon (`apps/web/public/favicon.svg`) is the same eye on a navy diamond with a light-gold rim, so it reads on light and dark tabs.

### Dublagens
The view template with nothing to manage yet: header (blue title "Dublagens", summary "Em construção") and one empty-state card ("Ainda não dá para dublar por aqui." in ink 600, then a quiet line with a link back to Traduções). The tab uses a microphone icon.

### Modelos de IA
Same template as Traduções: header (blue title; summary "**1** conexão · 1 modelo · traduzindo com **hy-mt3-7b** (LM Studio)", or the missing-default warning in error ink once loading has finished), the filter bar (search across connection name, provider, URL and model names, filtered in the browser; provider chips with counts), a card grid, and a floating "+ Nova conexão" button.
- **Connection row:** one full-width row per connection (surface, hairline, 14px radius). Header grid: seal | name over a meta line (provider when it differs · URL in blue · key status) | Editar conexão + icon-only Excluir. Below it the model rows (field-filled, 3.25rem min height: name and model id on the left; Padrão pill or Tornar padrão, Testar, icon-only Excluir on the right) and the add-model form on a matching grid (Modelo | Apelido | Adicionar, bottom-aligned). Every button in the card is 2rem high. Below 40rem the actions drop under the title and the form button spans the row.
- **Modal:** the same dialog as Nova tradução, titled "Nova conexão" or "Editar "<nome>"", with Padrão da API, Nome, URL and Chave fields, Cancelar and the primary "Cadastrar conexão" / "Salvar". Opening focuses the first editable field; the form remounts on every opening so fields start clean.

### Mobile and installed app (below 52rem)
- **Top bar:** sticky, translucent ground with a 12px blur and a hairline; the logo only; respects the top safe area.
- **Tab bar:** fixed bottom, translucent surface with blur; at most three view tabs plus Menu (hamburger icon); each tab is an icon inside a pill (accent tint on the current tab) over a 0.75rem label; respects the bottom safe area. Menu lights up as current when the open view is not one of the tabs.
- **Menu sheet:** the same bottom sheet as the modals: account header with a close button, hairline, the view groups (44px rows, current view tinted as on desktop), hairline, then Tema escuro and Sair side by side as outlined 44px buttons. Choosing a view closes it.
- **Body:** 1rem side margins, 1.5rem title; status and provider chips sit on one line that scrolls sideways edge to edge; fields use 16px text so iOS does not zoom on focus.
- **Touch:** on coarse pointers every button, field and icon button is at least 44px; chips 40px.
- **Modal = bottom sheet:** full width, pinned to the bottom, 1.25rem top corners, a grab handle, slides up from below, scrolls inside up to 92% of the screen, primary buttons 48px.
- **Installable:** `manifest.webmanifest` (standalone, portrait, starts at Traduções, dragon-eye SVG icon); the `theme-color` meta follows the chosen theme.

### Loading
- **Boot splash** (in `index.html`, replaced when React mounts): the dragon-eye favicon at 3.5rem pulsing gently, over "Carregando PdfTradutor…" on the theme's ground; no pulse under reduced motion.
- Every screen shows skeleton cards until its first load finishes, never an empty or error message before that. Reads (GET) retry quietly after 0.5, 1 and 2 s when the API is unreachable or answers 502/503/504, so a restarting API shows loading instead of an error.

### Filter chips
- Pill buttons (2rem tall, 0.75rem padding, strong hairline, label small) with `aria-pressed`: Todos, then one per status with its status-ink dot (static, no pulse) and a count badge (0.75rem, 12% tint of the text colour). The pressed chip takes the accent: accent text at 600, accent border, 10% accent fill. A status with zero orders is disabled at 45% opacity unless it is the one selected. Single choice; Todos clears it.
- Empty result with filters active: a card "Nenhuma tradução encontrada." with a "Limpar filtros" link button.

### Order Card (signature)
One card per order, in the order grid. Surface, 1px hairline, 14px radius, clipped.
- **Cover band:** 16:10 strip on top showing the first page of the original (`GET /traducoes/{id}/capa`, a cached 480px JPEG). The page sits centred, anchored to the top and inset 0.9rem, with a soft drop shadow (the one other shadow in the system, because it is a physical page); behind it the same image blurred 18px at 55% fills the band. The target-language chip sits top-left on a surface fill. If the cover fails, a large quiet document icon replaces it.
- **Body** (1rem 1.1rem 1.1rem, 0.7rem gaps): file name without `.pdf` (600, 0.9375rem, two lines max), a quiet language line ("De inglês para português", or "Para português · original ainda não detectado"), the 4px progress bar full width with "n/total pág.", then status pill left and timestamp right, then the error reason if any, then actions pinned to the bottom.
- **Actions:** 1rem line icons with labels (Pausar, Retomar, Baixar PDF / Baixar prévia); Excluir is a 2.25rem icon-only square pushed to the right, hovering in the error ink. Baixar PDF on finished orders is the filled accent button.
- **Translating:** the border mixes 45% accent into the hairline and the body carries a 5% accent tint; the status dot pulses.
- **Loading:** skeleton cards with a shimmering cover band and two bars (1.4s, off under reduced motion).

## Do's and Don'ts

### Do:
- **Do** outline every container and control with a 1px hairline (linha for surfaces and dividers, linha-forte for controls).
- **Do** keep the radius pair: 14px cards, 8px controls, pill for status and progress.
- **Do** express any new theme as the same tokens on `[data-tema]`; the toggle only knows Claro and Escuro, so a third theme needs a new switcher.
- **Do** derive tints with `color-mix` from the existing tokens.
- **Do** keep motion short and eased out (150ms controls, 200ms surfaces and theme swap) and disable looping animation under `prefers-reduced-motion`.

### Don't:
- **Don't** add drop shadows or elevated surfaces.
- **Don't** fill a button with blue or gold, spread gold beyond the mark and the default model, or use status inks decoratively.
- **Don't** use heavy or condensed display type, saturated colour fields or high-drama contrast; the user rejected that world as exaggerated.
- **Don't** let a theme change anything other than colour.
