using FinanzApp.Api.Application;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Endpoints;

/// <summary>
/// Die KI-Anbindung ansehen und einstellen.
/// </summary>
/// <remarks>
/// <para><b>Nur der Haushaltsinhaber.</b> Dieselbe Schranke wie bei Benutzern und
/// Einladungen — <see cref="AuthPolicies.ManageUsers"/>. Begründung: Diese Einstellung sagt,
/// ob ein Beleg den Rechner verlässt. Das ist keine Entscheidung, die ein Mitglied für den
/// ganzen Haushalt treffen sollte, und auch keine, die sich am Abfragefilter festmachen
/// ließe: Es gibt nur einen Dienst auf diesem Rechner, nicht einen je Haushalt.</para>
/// <para><b>Das Lesen ebenfalls.</b> Die Werte verraten Adressen, Modellnamen und ob ein
/// Schlüssel hinterlegt ist. Der Schlüssel selbst steht in keiner Antwort, aber auch das
/// Übrige gehört nicht an jeden, der angemeldet ist.</para>
/// </remarks>
public static class AiSettingsEndpoints
{
    public static void MapAiSettings(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/ki")
            .WithTags("KI-Anbindung")
            .RequireAuthorization(AuthPolicies.ManageUsers);

        api.MapGet("/", async (AiSettingsService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        api.MapPut("/", async (
            SaveAiSettingsRequest request, AiSettingsService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SaveAsync(request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        // Anklopfen, ob der hinterlegte Schluessel gilt. POST, weil es nach aussen geht und
        // Geld kostet — ein GET darf ein Browser oder ein Zwischenspeicher von sich aus
        // wiederholen, und das soll hier nichts tun.
        api.MapPost("/probe", async (AiSettingsService service, CancellationToken ct)
            => Results.Ok(await service.ProbeAsync(ct)));
    }
}
