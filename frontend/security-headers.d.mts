// Typen zu security-headers.mjs. Die Datei bleibt bewusst .mjs (kein .ts):
// `scripts/print-security-headers.mjs` lädt sie mit nackten Node ohne Build-
// Schritt, und `deploy/Dockerfile.frontend` baut nur frontend/ — ein zusätzlicher
// Kompilierschritt für eine Konstantendatei wäre eine Stolperfalle mehr.

/** CSP-Direktiven als Name → Liste erlaubter Quellen. */
export declare const CSP_DIRECTIVES: Readonly<Record<string, readonly string[]>>

/** Permissions-Policy-Fähigkeiten als Name → Liste erlaubter Origins. */
export declare const PERMISSIONS_POLICY_FEATURES: Readonly<Record<string, readonly string[]>>

/** Die CSP in Header-Form (`default-src 'self'; …`). */
export declare function cspValue(): string

/** Die Permissions-Policy in Header-Form (`camera=(self), …`). */
export declare function permissionsPolicyValue(): string

/**
 * Header-Satz für Dev-/Preview-Server.
 * `report-only` schickt die CSP als `Content-Security-Policy-Report-Only`.
 */
export declare function securityHeaders(
  mode?: 'enforce' | 'report-only',
): Record<string, string>
