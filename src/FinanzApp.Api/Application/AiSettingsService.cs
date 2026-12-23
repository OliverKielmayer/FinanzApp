using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Die KI-Anbindung lesen und einstellen.
/// </summary>
/// <remarks>
/// <para><b>Der Schlüssel geht nie hinaus.</b> Es gibt keine Methode, die ihn zurückgibt, und
/// der Vertrag hat kein Feld dafür — nur die Frage, ob einer hinterlegt ist. Herein kommt er
/// über <see cref="SaveAiSettingsRequest.ClaudeKey"/>, und dort darf er leer bleiben: Dann
/// ändert sich am hinterlegten nichts. Dasselbe Verfahren wie beim Postfach-Kennwort.</para>
/// <para><b>Verschlüsselt mit dem Schlüsselbund neben der Datenbank</b>
/// (<c>Betrieb__DataProtectionRoot</c>). Wer nur die Datenbank kopiert — ins Labor, in eine
/// Prüfkopie — bekommt eine Zeile, deren Schlüssel sich dort nicht entschlüsseln lässt. Das
/// ist der gewollte Ausgang und kein Fehler: Die Kopie läuft dann ohne Claude weiter.</para>
/// <para><b>Gespeichert schlägt Datei.</b> Steht keine Zeile da, gilt, was in der Umgebung
/// steht. Nach dem ersten Speichern gilt die Zeile, und eine spätere Änderung der Datei
/// bewirkt nichts mehr. Der Schirm sagt, welches von beidem gerade gilt — sonst wäre es
/// nirgends zu sehen.</para>
/// </remarks>
public sealed class AiSettingsService(
    FinanzAppDbContext db,
    AiSettingsStore ablage,
    CurrentUser current,
    IClock clock,
    IDataProtectionProvider schutz,
    IDocumentReader leser,
    ILogger<AiSettingsService> log)
{
    private IDataProtector Schutz => schutz.CreateProtector("FinanzApp.KI.Schluessel");

    /// <summary>
    /// Holt die gespeicherte Zeile und legt sie der Ablage vor — einmal beim Start.
    /// </summary>
    /// <remarks>
    /// Scheitert das Entschlüsseln, läuft die Anwendung ohne Schlüssel weiter statt gar nicht.
    /// Ein Start, der an einer Einstellung zerbricht, nimmt alles mit, was nichts damit zu tun
    /// hat — und genau dieser Fall tritt bei jeder Kopie der Datenbank ein.
    /// </remarks>
    public async Task UebernehmenBeimStartAsync(ILogger logger)
    {
        if (await db.AiSettings.AsNoTracking().FirstOrDefaultAsync() is not { } zeile)
        {
            return;
        }

        ablage.Uebernehmen(zeile, Entschluesselt(zeile.ClaudeSecretCipher, logger));
        logger.LogInformation(
            "KI-Anbindung aus der Anwendung übernommen (zuletzt geändert {Wann:d}).",
            zeile.ChangedAt);
    }

    public async Task<AiSettingsDto> GetAsync(CancellationToken ct = default)
    {
        var zeile = await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(ct);

        return Zeigen(zeile);
    }

    /// <summary>
    /// Speichert und lässt den neuen Stand sofort gelten.
    /// </summary>
    /// <remarks>
    /// Erst in die Datenbank, dann in die Ablage. Andersherum gälte nach einem gescheiterten
    /// Speichern ein Stand, den kein Neustart wiederfände.
    /// </remarks>
    public async Task<AiSettingsDto> SaveAsync(
        SaveAiSettingsRequest request, CancellationToken ct = default)
    {
        var adresse = request.LocalUrl.Trim();

        if (request.LocalEnabled || request.LocalReadsDocuments)
        {
            // Geprüft wird hier und nicht erst beim Aufruf: Eine unbrauchbare Adresse fiele
            // sonst erst am Beleg auf, als „Modell nicht erreichbar" — und das heißt sonst,
            // dass Ollama aus ist.
            if (!Uri.TryCreate(adresse, UriKind.Absolute, out var geprueft)
                || (geprueft.Scheme != Uri.UriSchemeHttp && geprueft.Scheme != Uri.UriSchemeHttps))
            {
                throw new RuleViolationException(
                    "Die Adresse des Sprachmodells muss mit http:// oder https:// beginnen.");
            }
        }

        var zeile = await db.AiSettings.FirstOrDefaultAsync(ct);

        if (zeile is null)
        {
            zeile = new AiSettings();
            db.AiSettings.Add(zeile);
        }

        zeile.LocalEnabled = request.LocalEnabled;
        zeile.LocalUrl = adresse;
        zeile.LocalModel = request.LocalModel.Trim();
        zeile.LocalReadsDocuments = request.LocalReadsDocuments;
        zeile.LocalReaderModel = request.LocalReaderModel.Trim();
        zeile.ClaudeEnabled = request.ClaudeEnabled;
        zeile.ClaudeModel = request.ClaudeModel.Trim();
        zeile.ChangedAt = clock.Now;
        zeile.ChangedByUserId = current.UserId;

        if (request.ClearClaudeKey)
        {
            zeile.ClaudeSecretCipher = string.Empty;
        }
        else if (request.ClaudeKey is { Length: > 0 } neu)
        {
            zeile.ClaudeSecretCipher = Schutz.Protect(neu.Trim());
        }

        await db.SaveChangesAsync(ct);

        ablage.Uebernehmen(zeile, Entschluesselt(zeile.ClaudeSecretCipher, log));

        return Zeigen(zeile);
    }

    /// <summary>
    /// Was der Schirm zeigt: die eingestellten Werte und, davon getrennt, wer gerade antwortet.
    /// </summary>
    /// <remarks>
    /// Die drei Leser-Angaben kommen aus der Schnittstelle und nicht aus der Zeile. Stünde hier
    /// die Einstellung noch einmal, zeigte der Schirm die Absicht statt des Zustands: „Claude
    /// an" sähe aus wie „Claude antwortet", auch wenn der Schlüssel fehlt.
    /// </remarks>
    private AiSettingsDto Zeigen(AiSettings? zeile)
    {
        var gilt = ablage.Jetzt;

        return new AiSettingsDto
        {
            FromApp = gilt.AusApp,
            LocalEnabled = gilt.Sprachmodell.Enabled,
            LocalUrl = gilt.Sprachmodell.Url,
            LocalModel = gilt.Sprachmodell.Model,
            LocalReadsDocuments = gilt.Sprachmodell.ReadsDocuments,
            LocalReaderModel = gilt.Sprachmodell.ReaderModel,
            ClaudeEnabled = gilt.Claude.Enabled,
            ClaudeModel = gilt.Claude.Model,
            ClaudeKeySet = gilt.Claude.ApiKey.Length > 0,
            ReaderAvailable = leser.Available,
            ReaderModel = leser.ModelName,
            ReaderLocal = leser.Local,
            ChangedAt = zeile?.ChangedAt,
        };
    }

    /// <summary>
    /// Der Klartext — oder nichts, wenn der Schlüsselbund ein anderer ist.
    /// </summary>
    /// <remarks>
    /// Das ist der Normalfall in jeder Kopie dieser Datenbank, nicht die Ausnahme. Deshalb ein
    /// Protokolleintrag und kein Fehler: Die Anwendung läuft ohne Claude weiter, und der
    /// Schirm zeigt dann „kein Schlüssel hinterlegt" — was dort auch zutrifft.
    /// </remarks>
    private string Entschluesselt(string geheim, ILogger logger)
    {
        if (geheim.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            return Schutz.Unprotect(geheim);
        }
        catch (Exception fehler)
        {
            logger.LogWarning(
                "Der hinterlegte Claude-Schlüssel lässt sich mit diesem Schlüsselbund nicht "
                + "lesen ({Grund}). Die Anwendung läuft ohne ihn weiter.",
                fehler.Message);

            return string.Empty;
        }
    }
}
