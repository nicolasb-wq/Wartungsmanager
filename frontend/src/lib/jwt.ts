// Liest den `sub`-Claim (User-Id) aus einem JWT. Reines Base64URL-Dekodieren des
// Payloads — KEINE Signaturprüfung (die macht der Server; der Token liegt nur im
// RAM). Dient als AUTORITATIVE Identität für die Tenant-Isolation im AuthContext:
// anders als ein /me-Read ist das nicht cache-gestützt und kann nicht fehl-offen
// einen alten Stand liefern. Ungültiges/leeres Token ⇒ null.
export function subjectFromJwt(token: string | null | undefined): string | null {
  if (!token) return null
  try {
    const payload = token.split('.')[1]
    if (!payload) return null
    const json = JSON.parse(atob(payload.replace(/-/g, '+').replace(/_/g, '/'))) as { sub?: unknown }
    return typeof json.sub === 'string' && json.sub.length > 0 ? json.sub : null
  } catch {
    return null
  }
}
