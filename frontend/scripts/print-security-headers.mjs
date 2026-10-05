#!/usr/bin/env node
// WM-01 — druckt die beiden Header-Zeilen genau so, wie sie in
// deploy/Caddyfile stehen müssen. Caddy kann security-headers.mjs nicht lesen,
// deshalb ist der Caddyfile eine gespiegelte Kopie; dieses Skript erzeugt die
// Zeilen zum Hineinkopieren, und securityHeaders.test.ts wacht über die Gleichheit.
import { cspValue, permissionsPolicyValue } from '../security-headers.mjs'

process.stdout.write(
  `        Content-Security-Policy "${cspValue()}"\n` +
  `        Permissions-Policy "${permissionsPolicyValue()}"\n`,
)
