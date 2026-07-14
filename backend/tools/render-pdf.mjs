// C2 (ADR-0006): HTML → PDF via Playwright/Chromium.
// Aufruf:  node render-pdf.mjs <html-in> <pdf-out>
// Umgebung: WM_NODE_MODULES (Ort des playwright-Pakets), WM_CHROMIUM (Browser).
// HTML/PDF über Dateien statt stdout — kein Binär-Encoding-Risiko.
import { createRequire } from 'module'
import { readFileSync, writeFileSync } from 'fs'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromium = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium: pw } = require('playwright')

const [, , htmlPath, pdfPath] = process.argv
if (!htmlPath || !pdfPath) {
  console.error('Aufruf: node render-pdf.mjs <html-in> <pdf-out>')
  process.exit(2)
}

const html = readFileSync(htmlPath, 'utf8')
const browser = await pw.launch({ executablePath: chromium, args: ['--no-sandbox'] })
try {
  const page = await browser.newPage()
  // Das HTML trägt sein print-CSS selbst (@page A4, Footer je Seite); wir geben
  // nur printBackground durch und lassen die Ränder aus dem @page greifen.
  await page.setContent(html, { waitUntil: 'load' })
  const pdf = await page.pdf({ printBackground: true, preferCSSPageSize: true })
  writeFileSync(pdfPath, pdf)
} finally {
  await browser.close()
}
