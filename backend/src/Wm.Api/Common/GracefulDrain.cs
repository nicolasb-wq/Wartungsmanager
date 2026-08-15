namespace Wm.Api.Common;

/// <summary>
/// Wartung ohne Ausfall: Beim rollierenden Deploy wird immer nur EINE API-Instanz
/// ersetzt, die andere bedient weiter. Damit das wirklich lückenlos ist, muss der
/// Proxy die scheidende Instanz aus dem Lastausgleich nehmen, BEVOR sie aufhört,
/// Verbindungen anzunehmen.
///
/// Ohne Abklingzeit klafft genau dort ein Loch: zwischen SIGTERM und dem nächsten
/// Health-Check des Proxys (Sekunden) schickt der Proxy weiter Anfragen an einen
/// Prozess, der gerade schliesst. Der Nutzer sieht in dieser Zeit Fehler — also
/// genau das, was der ganze Aufwand verhindern soll.
///
/// Deshalb zweistufig: SIGTERM ⇒ <see cref="IsDraining"/> wird gesetzt,
/// <c>/health/ready</c> meldet ab sofort 503, der Prozess bedient aber noch
/// <see cref="DefaultDelay"/> lang ganz normal weiter. Erst danach fährt der
/// Webserver herunter und beendet die verbliebenen Anfragen sauber.
///
/// Wichtig ist die REIHENFOLGE: Der Generic Host stoppt HostedServices in
/// umgekehrter Registrierungsreihenfolge. Kestrel wird vom WebApplicationBuilder
/// als erstes registriert und daher als letztes gestoppt — dieser Dienst wird
/// später registriert, läuft also VOR Kestrel in StopAsync und wartet dort,
/// während Kestrel noch bedient. Genau das ist gewollt.
/// </summary>
public sealed class GracefulDrain(TimeSpan delay, ILogger<GracefulDrain> log) : IHostedService
{
    /// <summary>
    /// Muss länger sein als das Prüfintervall des Proxys (Caddyfile:
    /// <c>health_interval</c> + <c>health_timeout</c>), sonst nimmt der Proxy die
    /// Instanz nicht rechtzeitig heraus. 3s + 2s ⇒ 8s liegt komfortabel darüber.
    /// </summary>
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(8);

    private volatile bool _draining;

    /// <summary>Läuft die Instanz gerade aus? Dann meldet die Bereitschaft 503.</summary>
    public bool IsDraining => _draining;

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken ct)
    {
        _draining = true;
        log.LogInformation(
            "Beendigung angekündigt: /health/ready meldet ab jetzt 503, {Sekunden}s Abklingzeit — "
            + "laufende Anfragen werden normal zu Ende bedient.", delay.TotalSeconds);
        try
        {
            await Task.Delay(delay, ct);
        }
        catch (OperationCanceledException)
        {
            // Der Host hat das Herunterfahren abgebrochen (ShutdownTimeout erreicht oder
            // zweites SIGTERM) — dann eben sofort weiter, das ist kein Fehler.
        }
    }
}
