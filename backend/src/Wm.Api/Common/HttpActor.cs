namespace Wm.Api.Common;

/// <summary>Liest die handelnde Person (Actor) aus dem "sub"-Claim des JWT — für
/// das Aktivitätsprotokoll. null, wenn kein/ungültiger Claim vorliegt.</summary>
public static class HttpActor
{
    public static Guid? ActorUserId(this HttpContext http)
        => Guid.TryParse(http.User.FindFirst("sub")?.Value, out var id) ? id : null;
}
