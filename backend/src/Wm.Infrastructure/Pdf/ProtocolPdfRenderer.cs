using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Wm.Infrastructure.Pdf;

public sealed class PdfRenderOptions
{
    /// <summary>Pfad zu render-pdf.mjs. Leer ⇒ automatische Suche ab dem App-Verzeichnis.</summary>
    public string? ScriptPath { get; set; }
    public string NodePath { get; set; } = "node";
    public string NodeModulesPath { get; set; } = "/opt/node22/lib/node_modules/";
    public string ChromiumPath { get; set; } = "/opt/pw-browsers/chromium";
    public int TimeoutSeconds { get; set; } = 60;
    /// <summary>Höchstzahl gleichzeitiger Render-Prozesse (Review-Fix F6) — begrenzt Speicher/CPU und
    /// die Auswirkung hängender Renderungen. Mindestens 1.</summary>
    public int MaxConcurrentRenders { get; set; } = 3;
}

/// <summary>
/// Zweitprüfung Etappe 0 — Die PDF-Erzeugung ist NICHT verfügbar (Chromium fehlt oder ist nicht
/// startbar, Node-Prozess scheitert, Render-Timeout, Skript nicht gefunden).
///
/// Vorher flog an dieser Stelle eine nackte <see cref="InvalidOperationException"/>, die ungefiltert
/// als HTTP 500 „Interner Fehler" beim Büro ankam — ohne jeden Hinweis, was zu tun ist. Da an der
/// PDF-Erzeugung der komplette Beleg-Mailweg hängt (Angebot, Rechnung, JEDE Mahnung), traf das nicht
/// nur den Download, sondern auch den Versand und den Sammel-Mahnlauf.
///
/// Als eigener Typ ist das jetzt sauber auf 503 abbildbar: der Dienst ist vorübergehend nicht
/// verfügbar, die Anfrage war korrekt, ein späterer Versuch kann klappen.
/// </summary>
public sealed class PdfRendererUnavailableException(string grund)
    : Exception("Die PDF-Erzeugung ist derzeit nicht verfügbar: " + grund);

public interface IProtocolPdfRenderer
{
    Task<byte[]> RenderAsync(string html, CancellationToken ct = default);
}

/// <summary>
/// C2 (ADR-0006) — rendert HTML→PDF über das Node-Skript render-pdf.mjs (nutzt
/// das installierte Node-Playwright + Chromium, garantiert versionskompatibel).
/// HTML/PDF reisen über Temp-Dateien, kein Binär-über-stdout.
/// </summary>
public sealed class NodePlaywrightPdfRenderer(PdfRenderOptions options, ILogger<NodePlaywrightPdfRenderer> logger)
    : IProtocolPdfRenderer
{
    private readonly string _scriptPath = options.ScriptPath ?? FindScript();
    // F6: gleichzeitige Renderungen begrenzen (jede startet einen Chromium/Node-Prozess).
    private readonly SemaphoreSlim _gate = new(Math.Max(1, options.MaxConcurrentRenders));

    public async Task<byte[]> RenderAsync(string html, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await RenderCoreAsync(html, ct); }
        finally { _gate.Release(); }
    }

    private async Task<byte[]> RenderCoreAsync(string html, CancellationToken ct)
    {
        var htmlPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".html");
        var pdfPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".pdf");
        try
        {
            await File.WriteAllTextAsync(htmlPath, html, ct);

            var psi = new ProcessStartInfo
            {
                FileName = options.NodePath,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(_scriptPath);
            psi.ArgumentList.Add(htmlPath);
            psi.ArgumentList.Add(pdfPath);
            psi.Environment["WM_NODE_MODULES"] = options.NodeModulesPath;
            psi.Environment["WM_CHROMIUM"] = options.ChromiumPath;

            Process proc;
            try
            {
                proc = Process.Start(psi)
                    ?? throw new PdfRendererUnavailableException("Der Render-Prozess konnte nicht gestartet werden.");
            }
            catch (Exception ex) when (ex is not PdfRendererUnavailableException)
            {
                // Node fehlt/ist nicht ausführbar ⇒ Win32Exception. Auch das ist „nicht verfügbar".
                throw new PdfRendererUnavailableException($"Der Render-Prozess ließ sich nicht starten ({ex.Message}).");
            }
            using var _proc = proc;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

            try
            {
                var stderr = await proc.StandardError.ReadToEndAsync(timeout.Token);
                await proc.WaitForExitAsync(timeout.Token);
                if (proc.ExitCode != 0)
                    throw new PdfRendererUnavailableException(
                        $"Der Renderer endete mit Code {proc.ExitCode}. {stderr}".TrimEnd());

                return await File.ReadAllBytesAsync(pdfPath, ct);
            }
            catch (OperationCanceledException)
            {
                // Timeout oder Abbruch: der Node/Chromium-Prozess läuft sonst als Waise weiter
                // (Process.Dispose beendet ihn NICHT). Prozessbaum beenden (Review-Fix F6).
                TryKill(proc);
                throw;
            }
        }
        finally
        {
            TryDelete(htmlPath);
            TryDelete(pdfPath);
        }
    }

    private void TryKill(Process proc)
    {
        try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); }
        catch (Exception ex) { logger.LogWarning(ex, "PDF-Renderer-Prozess konnte nicht beendet werden."); }
    }

    private void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { logger.LogWarning(ex, "Temp-Datei {Path} nicht löschbar.", path); }
    }

    /// <summary>Sucht backend/tools/render-pdf.mjs ab dem App-Verzeichnis aufwärts.</summary>
    private static string FindScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "backend", "tools", "render-pdf.mjs");
            if (File.Exists(candidate)) return candidate;
            var direct = Path.Combine(dir.FullName, "tools", "render-pdf.mjs");
            if (File.Exists(direct)) return direct;
            dir = dir.Parent;
        }
        throw new PdfRendererUnavailableException(
            "render-pdf.mjs wurde nicht gefunden — bitte Pdf:ScriptPath in der Konfiguration setzen.");
    }
}
