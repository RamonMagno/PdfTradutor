---
name: PdfTradutor
description: A quiet translation queue drawn in hairlines and soft corners, wearing one of five interchangeable colour themes.
colors:
  fundo: "#f6f6f3"
  superficie: "#ffffff"
  campo: "#fafaf8"
  linha: "#e3e3de"
  linha-forte: "#cfcfc8"
  texto: "#1f2124"
  texto-2: "#61656b"
  acento: "#3e5c7e"
  sobre-acento: "#ffffff"
  ok: "#2f7a52"
  erro: "#b23b3b"
  pausa: "#8a6516"
typography:
  title:
    fontFamily: "Manrope, system-ui, Segoe UI, sans-serif"
    fontSize: "1.125rem"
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
  theme-switcher:
    backgroundColor: "{colors.superficie}"
    rounded: "{rounded.pill}"
    padding: "0.3rem"
---

# Design System: PdfTradutor

## Overview

**Creative North Star: "The Quiet Ledger"**

A single working screen for a small group: send a PDF, watch it move, pause it, download it. The system is deliberately calm. Every surface is a flat sheet outlined by a 1px hairline, corners are softly rounded, and colour is reduced to one accent per theme plus three status inks. Nothing shouts; information density comes from a clean table, not from decoration.

The identity lives in structure, not in palette. Five themes (Claro, Escuro, and the matte Sálvia, Argila, Névoa) redefine only the twelve colour tokens; every size, radius, weight and spacing is shared. A theme is a change of paper, never a change of layout. The initial theme comes from the stored choice, otherwise from `prefers-color-scheme` (Escuro for dark, Claro for light), and the swap animates the page background over 200ms.

This world replaced a loud timetable/goldenrod world the user rejected as exaggerated. Heavy condensed type, saturated fills and theatrical contrast are confirmed rejections.

**Key Characteristics:**
- Hairline 1px borders on every container, control and row divider.
- Two-step radius: 14px on cards, 8px on controls, full pill on status and progress.
- One typeface, Manrope variable, at 400-600 with tabular numerals everywhere.
- Colour is tokens only; five themes swap twelve custom properties on `<html data-tema>`.
- Flat surfaces; depth comes from the fundo/superficie tonal step and the hairline.

## Colors

A restrained, near-neutral palette with one muted accent and three status inks, re-tinted per theme.

The frontmatter records the default Claro theme. The other themes assign the same twelve roles:

| Role | Claro | Escuro | Sálvia | Argila | Névoa |
|---|---|---|---|---|---|
| fundo | #f6f6f3 | #131517 | #e2e7df | #ebe2db | #e0e5eb |
| superficie | #ffffff | #1a1d20 | #edf0ea | #f4eee9 | #ecf0f4 |
| campo | #fafaf8 | #16181b | #e7ebe4 | #efe7e1 | #e6ebf0 |
| linha | #e3e3de | #2a2e33 | #d0d8cc | #dfd2c8 | #cfd7e0 |
| linha-forte | #cfcfc8 | #3a3f45 | #b9c3b4 | #cbbbaf | #b7c2ce |
| texto | #1f2124 | #e6e8eb | #25302a | #34281f | #242c37 |
| texto-2 | #61656b | #9aa1a9 | #55625a | #6a584c | #545f6d |
| acento | #3e5c7e | #9db7d6 | #4d6b55 | #87604b | #4c6381 |
| sobre-acento | #ffffff | #12161b | #f3f6f1 | #fbf6f2 | #f4f7fa |
| ok | #2f7a52 | #7cc49b | #2d6c46 | #3b6948 | #2e6a51 |
| erro | #b23b3b | #ee8c8c | #a33f3a | #a13c33 | #a33d43 |
| pausa | #8a6516 | #dcb46a | #82601a | #80601c | #7b601f |

Escuro declares `color-scheme: dark`; the rest declare light.

### Primary
- **Accent** (acento): the single voice of the theme. Fills the primary button (Enviar, and Baixar PDF on finished orders), the progress bar fill, the "Traduzindo" status pill, the 7% tint on in-progress rows, the focus outline, the text caret and the selection tint (25%). Claro is a muted steel blue, Sálvia a grey-green, Argila a clay brown, Névoa a dusty blue, Escuro a pale blue for dark ground.
- **On Accent** (sobre-acento): text on accent fills.

### Neutral
- **Ground** (fundo): page background, one tonal step below the surfaces.
- **Surface** (superficie): cards and the theme switcher tray.
- **Field** (campo): input and select fill, a half step off the surface.
- **Hairline** (linha): card borders, table row dividers, toolbar and footer rules, progress track, skeleton bars.
- **Strong Hairline** (linha-forte): control borders (buttons, inputs, selects, language chip).
- **Ink** (texto) and **Quiet Ink** (texto-2): body text; quiet ink carries table headers, counts, timestamps, source language and hover borders.

### Status
- **Done** (ok), **Error** (erro), **Paused** (pausa): used only as status ink, for the pill, the dot and the progress fill of that state. Queued uses quiet ink; translating uses the accent.

### Named Rules
**The Tokens-Only Theme Rule.** A theme redefines the twelve colour properties and nothing else. No theme may change a size, radius, weight or layout.

**The One Accent Rule.** Each theme has exactly one accent. Status inks are reserved for status and never decorate.

**The Soft Ink Rule.** Tints are mixed from the token, never new hexes: pills at 11% of their ink, in-progress rows at 7% of the accent, hover at 3-6% of text, pressed at 10%.

## Typography

**Display Font:** none
**Body Font:** Manrope variable, self-hosted (with system-ui, Segoe UI, sans-serif)

**Character:** One humanist-geometric sans at moderate weights; quiet and legible, with tabular numerals so page counts and times line up.

### Hierarchy
- **Title** (600, 1.125rem, -0.01em): the product name in the top bar.
- **Title Small** (600, 1rem): card headings (Novo pedido, Pedidos).
- **Body** (400, 0.9375rem, 1.5): default text, file names at 500.
- **Body Small** (400, 0.875rem): summary line, page counts, timestamps, source language, footer, inline errors.
- **Label** (500, 0.875rem, line-height 1): buttons.
- **Label Small** (500, 0.8125rem): table headers and status pills.
- **Code** (600, 0.75rem, 0.06em, uppercase content): language code chip.

### Named Rules
**The No-Display Rule.** There is no display size. The largest text is 1.125rem; hierarchy comes from weight and quiet ink, not scale.

**The Tabular Rule.** `font-variant-numeric: tabular-nums` is set on body and inherited everywhere.

## Layout

A single centred column, max 72rem, padded `1.75rem clamp(1rem, 4vw, 2.5rem) 3rem`. A top bar holds the title left and theme switcher right. Below, two stacked cards 1rem apart: the new-order form (file field grows from 16rem, language select, Enviar, wrapping) and the order list. The list card has zero padding; its toolbar, table and footer carry their own 1.5rem side inset, so hairlines run edge to edge. Table cells pad 0.85rem 1rem, headers 0.7rem 1rem.

Rhythm comes from xs 0.4rem (gaps between small controls), sm 0.6rem (form gaps, phone row gaps), md 1rem, lg 1.5rem (card and table inset) and xl 2.5rem (empty state).

**Phone (max-width 52rem):** page padding tightens to 1rem 0.75rem, cards to 1rem. The table becomes stacked rows: each order is a three-column grid (code + file name; progress full width; status + time; actions wrapping) separated by a hairline. Header row is visually hidden, source language is dropped, selects go full width.

## Elevation & Depth

Flat. There are no drop shadows. Depth is the tonal step from ground to surface plus the 1px hairline. The only box-shadows are rings, not elevation: the selected theme swatch (`0 0 0 2px surface, 0 0 0 3px quiet ink`) and the hollow queued dot (`inset 0 0 0 1.5px currentColor`).

### Named Rules
**The Hairline Not Shadow Rule.** Separate with a 1px line or a tonal step. Never lift a surface with a shadow.

## Shapes

Softly rounded, never sharp, never bubbly. Cards 14px; buttons, inputs and selects 8px; the language chip 6px; status pills, progress bars, skeleton bars and the theme tray fully round (999px); theme swatches and status dots are circles. Every border is 1px. The select arrow is drawn with two gradient triangles, not a glyph.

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
- **Theme switcher:** a pill tray (surface, hairline, 0.3rem padding) of five 1.5rem circular swatches, each split diagonally into its theme's surface and accent. Radiogroup semantics. Hover scales to 1.08; the selected swatch gets a two-ring halo.

### Order Table (signature)
Hairline-ruled table with no zebra striping: language chip, file name (500), a 4px pill progress bar (8rem, accent fill animating width over 600ms `cubic-bezier(0.16, 1, 0.3, 1)`, recoloured ok/pausa/erro by state) with a quiet `n/total` count, status pill, timestamp, right-aligned actions. Rows wash 3% ink on hover; the translating row carries a 7% accent tint. Loading uses hairline-coloured shimmer bars (1.4s, off under reduced motion).

## Do's and Don'ts

### Do:
- **Do** outline every container and control with a 1px hairline (linha for surfaces and dividers, linha-forte for controls).
- **Do** keep the radius pair: 14px cards, 8px controls, pill for status and progress.
- **Do** express a new theme as the same twelve tokens on `[data-tema]`, and add its swatch pair to the switcher.
- **Do** derive tints with `color-mix` from the existing tokens.
- **Do** keep motion short and eased out (150ms controls, 200ms surfaces and theme swap) and disable looping animation under `prefers-reduced-motion`.

### Don't:
- **Don't** add drop shadows or elevated surfaces.
- **Don't** introduce a second accent or use status inks decoratively.
- **Don't** use heavy or condensed display type, saturated colour fields or high-drama contrast; the user rejected that world as exaggerated.
- **Don't** let a theme change anything other than colour.
