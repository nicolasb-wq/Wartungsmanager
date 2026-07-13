using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Wm.Api.Common;

/// <summary>
/// ADR-0004: Validierung von Hand statt FluentValidation. Wenige DTOs, keine
/// weitere Abhängigkeit, testbar, konsistent mit der Auth-Validierung (B5).
/// Sammelt Feld→Fehler und liefert bei Verstößen ein 422-ValidationProblem
/// (Vertrag: Validierungsfehler = 422, nicht der ASP.NET-Default 400).
/// </summary>
public sealed class Validator
{
    private readonly Dictionary<string, List<string>> _errors = [];

    public Validator Require(string field, string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value)) Add(field, message);
        return this;
    }

    public Validator Check(bool condition, string field, string message)
    {
        if (!condition) Add(field, message);
        return this;
    }

    /// <summary>Optionales Feld: nur prüfen, wenn gesetzt.</summary>
    public Validator IfPresent(string? value, Action<string> validate)
    {
        if (!string.IsNullOrWhiteSpace(value)) validate(value);
        return this;
    }

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list))
            _errors[field] = list = [];
        list.Add(message);
    }

    public bool HasErrors => _errors.Count > 0;

    /// <summary>Kurzform: ein einzelner Feldfehler direkt als 422-Result.</summary>
    public static IResult Single(string field, string message)
    {
        var v = new Validator();
        v.Add(field, message);
        return v.ToResult()!;
    }

    /// <summary>422-ValidationProblem, wenn Fehler vorliegen; sonst null.</summary>
    public IResult? ToResult()
        => HasErrors
            ? Results.ValidationProblem(
                _errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
                title: "Eingabe ungültig",
                statusCode: StatusCodes.Status422UnprocessableEntity)
            : null;

    // ---- Wiederverwendbare deutsche Feldregeln ----

    private static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex PlzRegex = new(@"^\d{5}$", RegexOptions.Compiled);

    public Validator Email(string field, string? value)
        => IfPresent(value, v => Check(EmailRegex.IsMatch(v), field, "Bitte eine gültige E-Mail-Adresse angeben."));

    public Validator PostalCode(string field, string? value)
        => IfPresent(value, v => Check(PlzRegex.IsMatch(v), field, "Die Postleitzahl muss 5-stellig sein."));
}
