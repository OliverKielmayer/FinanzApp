using FinanzApp.Api.Application;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.AspNetCore.DataProtection;

namespace FinanzApp.Tests;

/// <summary>
/// Die Mailkonten: Sie gehören einem Menschen, und ihr Kennwort kommt nicht wieder heraus.
/// </summary>
/// <remarks>
/// <para>Geprüft wird alles, was <b>ohne Postfach</b> zu prüfen ist — Eintragen, Ändern,
/// Wegnehmen, der Schutz des Kennworts und die Trennung der Benutzer. Das Lesen selbst
/// braucht einen IMAP-Server und steht hier mit Absicht nicht: Eine nachgebaute Antwort
/// prüfte den Nachbau und nicht die Bibliothek.</para>
/// <para>Alle Zugangsdaten hier sind erfunden.</para>
/// </remarks>
public sealed class MailkontenTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 15);

    /// <summary>
    /// Das Kennwort steht verschlüsselt in der Datenbank.
    /// </summary>
    /// <remarks>
    /// Nicht „irgendwie anders“, sondern: Der Klartext taucht in der Spalte nicht auf. Eine
    /// Prüfung auf Ungleichheit genügte nicht — auch eine verdrehte Fassung wäre ungleich und
    /// trotzdem lesbar.
    /// </remarks>
    [Fact]
    public async Task Das_Kennwort_steht_nicht_im_Klartext_in_der_Datenbank()
    {
        await Dienst().CreateAsync(Wunsch(kennwort: "Hoppelhase-7!"));

        // Mit Benutzer, sonst zeigt der Lesefilter nichts — er gilt auch hier.
        using var context = database.Context(userId: 1);
        var zeile = context.MailAccounts.Single();

        Assert.DoesNotContain("Hoppelhase-7!", zeile.SecretCipher, StringComparison.Ordinal);
        Assert.NotEmpty(zeile.SecretCipher);
    }

    /// <summary>
    /// Der Dienst gibt das Kennwort nie heraus.
    /// </summary>
    /// <remarks>
    /// Geprüft am ganzen Vertrag und nicht an einer Aufzählung von Feldern: Käme morgen ein
    /// Feld dazu, das es doch mitführt, bliebe eine Feldliste grün.
    /// </remarks>
    [Fact]
    public async Task Kein_Feld_der_Antwort_traegt_das_Kennwort()
    {
        var angelegt = await Dienst().CreateAsync(Wunsch(kennwort: "Hoppelhase-7!"));
        var geaendert = await Dienst().UpdateAsync(angelegt.Id, Wunsch(kennwort: "Igelwiese-3?"));
        var liste = await Dienst().GetListAsync();

        // Alle drei Rückgaben, nicht nur die Liste: Angelegt und geändert laufen durch einen
        // eigenen Bauweg, und ein Leck dort fiele einer Prüfung auf die Liste allein nicht auf.
        var alles = System.Text.Json.JsonSerializer.Serialize(new object[]
        {
            angelegt, geaendert!, liste,
        });

        Assert.DoesNotContain("Hoppelhase-7!", alles, StringComparison.Ordinal);
        Assert.DoesNotContain("Igelwiese-3?", alles, StringComparison.Ordinal);
    }

    /// <summary>
    /// Verschlüsselt und wieder lesbar — der Zugang trägt das Kennwort im Klartext.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur ersten Prüfung. Ohne sie wäre „verschlüsselt“ auch von „kaputt“
    /// nicht zu unterscheiden: Ein Feld, das Unsinn enthält, besteht die erste Prüfung
    /// ebenfalls.
    /// </remarks>
    [Fact]
    public async Task Der_Zugang_traegt_das_Kennwort_wieder_im_Klartext()
    {
        var konto = await Dienst().CreateAsync(Wunsch(kennwort: "Hoppelhase-7!"));

        var zugang = await Dienst().GetAccessAsync(konto.Id);

        Assert.Equal("Hoppelhase-7!", zugang!.Secret);
    }

    /// <summary>
    /// Beim Ändern ohne Kennwort bleibt das hinterlegte stehen.
    /// </summary>
    /// <remarks>
    /// Der Alltagsfall: Jemand berichtigt einen Tippfehler im Servernamen. Müsste er dabei
    /// das Kennwort erneut eintippen, hätte er es gerade nicht zur Hand — und die naheliegende
    /// Abhilfe wäre, es vorauszufüllen. Genau das soll es nie geben.
    /// </remarks>
    [Fact]
    public async Task Ein_leeres_Kennwort_beim_Aendern_laesst_das_alte_stehen()
    {
        var konto = await Dienst().CreateAsync(Wunsch(kennwort: "Hoppelhase-7!"));

        await Dienst().UpdateAsync(konto.Id, Wunsch(kennwort: null) with
        {
            Host = "imap.anders.example",
        });

        var zugang = await Dienst().GetAccessAsync(konto.Id);

        Assert.Equal("imap.anders.example", zugang!.Host);
        Assert.Equal("Hoppelhase-7!", zugang.Secret);
    }

    /// <summary>Ein neues Kennwort ersetzt das alte.</summary>
    [Fact]
    public async Task Ein_neues_Kennwort_ersetzt_das_alte()
    {
        var konto = await Dienst().CreateAsync(Wunsch(kennwort: "Hoppelhase-7!"));

        await Dienst().UpdateAsync(konto.Id, Wunsch(kennwort: "Igelwiese-3?"));

        Assert.Equal("Igelwiese-3?", (await Dienst().GetAccessAsync(konto.Id))!.Secret);
    }

    /// <summary>
    /// Ein fremdes Postfach ist nicht da.
    /// </summary>
    /// <remarks>
    /// <b>Die eigentliche Zusage dieser Stufe.</b> Im Postfach steht die Rechnung des
    /// Elektrikers neben dem Brief des Arztes; wer es im Haushalt teilte, teilte beides.
    /// Geprüft wird am selben Haushalt — zwischen zwei Haushalten trennt schon der
    /// Mandantenfilter, und das wäre die leichtere Frage.
    /// </remarks>
    [Fact]
    public async Task Ein_Mitbewohner_sieht_das_Postfach_nicht()
    {
        await Dienst(benutzer: 1).CreateAsync(Wunsch());

        Assert.Empty(await Dienst(benutzer: 2).GetListAsync());
        Assert.Single(await Dienst(benutzer: 1).GetListAsync());
    }

    /// <summary>
    /// Ein fremdes Postfach lässt sich auch nicht über seine Nummer greifen.
    /// </summary>
    /// <remarks>
    /// Die Liste zu filtern und den Einzelzugriff offen zu lassen wäre die halbe Arbeit: Wer
    /// die Nummer rät, bekäme den Zugang samt Kennwort. Der Filter sitzt am Modell und gilt
    /// darum für beide Wege — diese Prüfung hält fest, dass das so bleibt.
    /// </remarks>
    [Fact]
    public async Task Ueber_die_Nummer_kommt_ein_Fremder_auch_nicht_heran()
    {
        var konto = await Dienst(benutzer: 1).CreateAsync(Wunsch());

        Assert.Null(await Dienst(benutzer: 2).GetAccessAsync(konto.Id));
        Assert.Null(await Dienst(benutzer: 2).UpdateAsync(konto.Id, Wunsch()));
        Assert.False(await Dienst(benutzer: 2).DeleteAsync(konto.Id));
    }

    /// <summary>Ohne Ordner wird der Posteingang gelesen.</summary>
    /// <remarks>
    /// Anders als beim Ordnerdienst, der mit Absicht einen eigenen Ordner liest: Dort legt
    /// ein Dienst selbsttätig Vorgänge an, hier sieht ein Mensch zu.
    /// </remarks>
    [Fact]
    public async Task Ohne_Angabe_wird_der_Posteingang_gelesen()
    {
        var konto = await Dienst().CreateAsync(Wunsch() with { Folder = "   " });

        Assert.Equal("INBOX", konto.Folder);
    }

    /// <summary>Was fehlt, wird benannt — nicht als Absturz zurückgegeben.</summary>
    [Theory]
    [InlineData("", "imap.example.net", 993, "name", "geheim")]
    [InlineData("Privat", "", 993, "name", "geheim")]
    [InlineData("Privat", "imap.example.net", 0, "name", "geheim")]
    [InlineData("Privat", "imap.example.net", 993, "", "geheim")]
    [InlineData("Privat", "imap.example.net", 993, "name", "")]
    public async Task Fehlende_Angaben_werden_benannt(
        string name, string server, int port, string benutzer, string kennwort)
    {
        var wunsch = new SaveMailAccountRequest
        {
            Label = name,
            Host = server,
            Port = port,
            UseSsl = true,
            Username = benutzer,
            Secret = kennwort,
        };

        await Assert.ThrowsAsync<ArgumentException>(() => Dienst().CreateAsync(wunsch));
    }

    /// <summary>Ein weggenommenes Konto ist weg.</summary>
    [Fact]
    public async Task Ein_weggenommenes_Konto_ist_weg()
    {
        var konto = await Dienst().CreateAsync(Wunsch());

        Assert.True(await Dienst().DeleteAsync(konto.Id));
        Assert.Empty(await Dienst().GetListAsync());
    }

    /// <summary>
    /// Nach dem Ändern steht kein alter Befund mehr da.
    /// </summary>
    /// <remarks>
    /// Wer das Kennwort berichtigt, weil der Anbieter es abgelehnt hat, sähe sonst weiter
    /// „Anmeldung abgelehnt“ — und zwar zu einem Zugang, den es so nicht mehr gibt.
    /// </remarks>
    [Fact]
    public async Task Das_Aendern_loescht_den_alten_Befund()
    {
        var konto = await Dienst().CreateAsync(Wunsch());

        using (var context = database.Context(userId: 1))
        {
            context.MailAccounts.Single(k => k.Id == konto.Id).LastError = "Anmeldung abgelehnt";
            await context.SaveChangesAsync();
        }

        var danach = await Dienst().UpdateAsync(konto.Id, Wunsch());

        Assert.Null(danach!.LastError);
    }

    /// <summary>
    /// Ohne Ziel wird nicht verschoben — und zwar bevor jemand das Postfach anruft.
    /// </summary>
    /// <remarks>
    /// Die Reihenfolge ist der Punkt. Ein leeres Ziel erst dem Server vorzulegen hieße, auf
    /// seine Fehlermeldung zu warten — die je nach Anbieter „Ordner nicht gefunden“ heißt
    /// oder den Posteingang trifft.
    /// </remarks>
    [Fact]
    public async Task Ohne_Ziel_wird_nicht_verschoben()
    {
        var konto = await Dienst().CreateAsync(Wunsch());

        await Assert.ThrowsAsync<ArgumentException>(
            () => Dienst().MoveAsync(konto.Id, 1, "   "));
    }

    /// <summary>
    /// Was es nicht gibt, lässt sich auch nicht verschieben oder wegwerfen.
    /// </summary>
    /// <remarks>
    /// <c>null</c> und keine Ausnahme: Der Endpunkt macht daraus „gibt es nicht“. Käme hier
    /// eine Ausnahme, stünde am Bildschirm „Das Postfach war nicht erreichbar“ — und jemand
    /// suchte beim Anbieter nach einem Fehler, den diese Anwendung gemacht hat.
    /// </remarks>
    [Fact]
    public async Task Ein_fremdes_Konto_laesst_sich_nicht_umraeumen()
    {
        var konto = await Dienst(benutzer: 1).CreateAsync(Wunsch());

        Assert.Null(await Dienst(benutzer: 2).MoveAsync(konto.Id, 1, "Rechnungen"));
        Assert.Null(await Dienst(benutzer: 2).TrashAsync(konto.Id, 1));
        Assert.Null(await Dienst(benutzer: 2).GetFoldersAsync(konto.Id));
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private MailAccountService Dienst(int benutzer = 1)
    {
        // Der Benutzer muss an zwei Stellen stehen: im Kontext, damit der Lesefilter greift,
        // und im CurrentUser, damit der Dienst weiß, wem ein neues Konto gehört. Nur eine
        // von beiden zu setzen ergäbe ein Konto, das sein Eigentümer selbst nicht sieht.
        var context = database.Context(userId: benutzer);

        return new MailAccountService(
            context,
            TestDatabase.SignedIn(benutzer, database.HouseholdId),
            clock,
            DataProtectionProvider.Create("FinanzApp.Pruefung"),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MailAccountService>.Instance);
    }

    private static SaveMailAccountRequest Wunsch(string? kennwort = "Hoppelhase-7!") => new()
    {
        Label = "Privat",
        Host = "imap.example.net",
        Port = 993,
        UseSsl = true,
        Username = "jemand@example.net",
        Secret = kennwort,
        Folder = "INBOX",
    };

    public void Dispose() => database.Dispose();
}
