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

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Node-Prozess konnte nicht gestartet werden.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

            try
            {
                var stderr = await proc.StandardError.ReadToEndAsync(timeout.Token);
                await proc.WaitForExitAsync(timeout.Token);
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException(
                        $"PDF-Rendering fehlgeschlagen (Exit {proc.ExitCode}): {stderr}");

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
        throw new InvalidOperationException(
            "render-pdf.mjs nicht gefunden — Pdf:ScriptPath in der Konfiguration setzen.");
    }
}
