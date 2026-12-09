using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Der Lebenslauf eines zweiten Faktors: einrichten, scharfschalten, benutzen, abschalten.
/// </summary>
/// <remarks>
/// Der Einmalcode selbst ist in <see cref="EinmalcodeTests"/> gegen die Testwerte der RFC
/// geprüft. Hier geht es um das, was die Anwendung darum herum baut — vor allem um die beiden
/// Stellen, an denen man sich aussperren könnte.
/// </remarks>
public sealed class ZweiterFaktorTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 9);
    private readonly int haushalt;

    public ZweiterFaktorTests() => haushalt = database.AddHousehold("Pruefhaushalt");

    // ── Einrichten ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Das Einrichten allein schaltet noch nichts scharf.
    /// </summary>
    /// <remarks>
    /// <b>Die wichtigste Prüfung von allen.</b> Wäre der zweite Faktor schon mit dem Geheimnis
    /// aktiv, dann hätte sich ausgesperrt, wer den QR-Code anzeigt und das Fenster schließt —
    /// ohne je einen Code gesehen zu haben, und ohne Rettungsschlüssel, denn die entstehen
    /// erst beim Scharfschalten.
    /// </remarks>
    [Fact]
    public async Task Einrichten_allein_schaltet_nichts_scharf()
    {
        var id = await BenutzerAsync();

        var setup = await Dienst().BeginSetupAsync(id);

        Assert.NotNull(setup);
        Assert.StartsWith("otpauth://totp/FinanzApp:", setup.Uri);

        using var pruefen = database.Context();
        var user = pruefen.Users.Single(u => u.Id == id);

        Assert.False(user.TwoFactorEnabled);
        Assert.NotNull(user.TwoFactorSecret);
        Assert.Null(user.TwoFactorEnabledAt);
    }

    /// <summary>
    /// Ein richtiger Code schaltet scharf und bringt die Rettungsschlüssel.
    /// </summary>
    [Fact]
    public async Task Ein_richtiger_Code_schaltet_scharf()
    {
        var id = await BenutzerAsync();
        var setup = await Dienst().BeginSetupAsync(id);

        var codes = await Dienst().ConfirmSetupAsync(id, CodeFuer(setup!.Secret));

        Assert.NotNull(codes);
        Assert.Equal(TwoFactorService.RecoveryCodeCount, codes.Count);
        Assert.Equal(codes.Count, codes.Distinct().Count());

        using var pruefen = database.Context();
        var user = pruefen.Users.Single(u => u.Id == id);

        Assert.True(user.TwoFactorEnabled);
        Assert.NotNull(user.TwoFactorEnabledAt);
    }

    /// <summary>
    /// Ein falscher Code schaltet nicht scharf.
    /// </summary>
    [Fact]
    public async Task Ein_falscher_Code_schaltet_nicht_scharf()
    {
        var id = await BenutzerAsync();
        await Dienst().BeginSetupAsync(id);

        Assert.Null(await Dienst().ConfirmSetupAsync(id, "000000"));

        using var pruefen = database.Context();
        Assert.False(pruefen.Users.Single(u => u.Id == id).TwoFactorEnabled);
        Assert.Empty(pruefen.TwoFactorRecoveryCodes);
    }

    /// <summary>
    /// Die Rettungsschlüssel liegen nicht im Klartext in der Datenbank.
    /// </summary>
    /// <remarks>
    /// Sonst wäre jede Sicherungskopie ein Satz Generalschlüssel, und das ganze Verfahren
    /// hinge daran, dass niemand die Datei liest.
    /// </remarks>
    [Fact]
    public async Task Die_Rettungsschluessel_stehen_nicht_im_Klartext()
    {
        var id = await BenutzerAsync();
        var setup = await Dienst().BeginSetupAsync(id);
        var codes = await Dienst().ConfirmSetupAsync(id, CodeFuer(setup!.Secret));

        using var pruefen = database.Context();
        var gespeichert = pruefen.TwoFactorRecoveryCodes.Select(r => r.CodeHash).ToList();

        foreach (var klartext in codes!)
        {
            Assert.DoesNotContain(klartext, gespeichert);
            Assert.DoesNotContain(klartext.Replace("-", string.Empty), gespeichert);
        }
    }

    // ── Benutzen ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Code aus der App öffnet.
    /// </summary>
    [Fact]
    public async Task Der_Code_aus_der_App_oeffnet()
    {
        var (id, secret, _) = await ScharfAsync();

        Assert.True(await Dienst().VerifyAsync(id, CodeFuer(secret)));
    }

    /// <summary>
    /// Ein Rettungsschlüssel öffnet auch — aber nur einmal.
    /// </summary>
    /// <remarks>
    /// <b>Ohne die Entwertung wäre ein einziger abgelesener Zettel ein Dauerschlüssel.</b> Wer
    /// ihn einmal über die Schulter sieht, käme damit für immer hinein, und niemand merkte es.
    /// </remarks>
    [Fact]
    public async Task Ein_Rettungsschluessel_oeffnet_genau_einmal()
    {
        var (id, _, codes) = await ScharfAsync();

        Assert.True(await Dienst().VerifyAsync(id, codes[0]));
        Assert.False(await Dienst().VerifyAsync(id, codes[0]));

        // Die anderen gelten weiter.
        Assert.True(await Dienst().VerifyAsync(id, codes[1]));
        Assert.Equal(TwoFactorService.RecoveryCodeCount - 2, await Dienst().RemainingCodesAsync(id));
    }

    /// <summary>
    /// Ein Rettungsschlüssel gilt auch ohne Bindestrich und in Kleinschrift.
    /// </summary>
    /// <remarks>
    /// Er wird ausgedruckt und abgetippt, oft Monate später und unter Druck. An der
    /// Schreibweise darf es nicht scheitern.
    /// </remarks>
    [Fact]
    public async Task Ein_Rettungsschluessel_gilt_auch_anders_geschrieben()
    {
        var (id, _, codes) = await ScharfAsync();

        var anders = codes[0].Replace("-", string.Empty).ToLowerInvariant();

        Assert.True(await Dienst().VerifyAsync(id, anders));
    }

    /// <summary>
    /// Der Rettungsschlüssel eines anderen öffnet nicht.
    /// </summary>
    [Fact]
    public async Task Ein_fremder_Rettungsschluessel_oeffnet_nicht()
    {
        var (einer, _, _) = await ScharfAsync();
        var (anderer, _, fremdeCodes) = await ScharfAsync("zweite@example.de");

        Assert.False(await Dienst().VerifyAsync(einer, fremdeCodes[0]));

        // Und beim Eigentümer gilt er weiterhin — der Fehlversuch hat ihn nicht verbraucht.
        Assert.True(await Dienst().VerifyAsync(anderer, fremdeCodes[0]));
    }

    /// <summary>
    /// Wer keinen zweiten Faktor hat, wird auch mit einem Code nicht durchgewinkt.
    /// </summary>
    /// <remarks>
    /// <c>VerifyAsync</c> ist die Stelle, an der die Anmeldung fragt. Gäbe sie für einen
    /// Benutzer ohne zweiten Faktor <c>true</c> zurück, wäre das harmlos — aber ein
    /// <c>true</c> aus Versehen wäre es nicht, und die Grenze gehört geprüft.
    /// </remarks>
    [Fact]
    public async Task Ohne_eingerichteten_Faktor_oeffnet_nichts()
    {
        var id = await BenutzerAsync();

        Assert.False(await Dienst().VerifyAsync(id, "123456"));
        Assert.False(await Dienst().VerifyAsync(id, null));
    }

    /// <summary>
    /// Eine laufende Einrichtung öffnet noch nichts.
    /// </summary>
    /// <remarks>
    /// <b>Der Fall, den die Eichung zutage brachte.</b> Zwischen <c>BeginSetupAsync</c> und
    /// der Bestätigung steht ein Geheimnis am Benutzer, und der Code dazu stimmt bereits —
    /// scharf ist der zweite Faktor aber nicht. Prüfte <c>VerifyAsync</c> nur das Geheimnis
    /// und nicht das Kennzeichen, ließe die Anmeldung jemanden durch, der gerade erst
    /// anfängt, und zwar ohne einen einzigen Rettungsschlüssel in der Hand.
    /// </remarks>
    [Fact]
    public async Task Eine_laufende_Einrichtung_oeffnet_noch_nichts()
    {
        var id = await BenutzerAsync();
        var setup = await Dienst().BeginSetupAsync(id);

        // Der Code stimmt — das Geheimnis steht ja schon da.
        var code = CodeFuer(setup!.Secret);

        Assert.False(await Dienst().VerifyAsync(id, code));

        // Und nach der Bestätigung öffnet derselbe Code sehr wohl.
        Assert.NotNull(await Dienst().ConfirmSetupAsync(id, code));
        Assert.True(await Dienst().VerifyAsync(id, CodeFuer(setup.Secret)));
    }

    // ── Abschalten ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Abschalten geht nur mit gültigem Code.
    /// </summary>
    /// <remarks>
    /// <b>Sonst genügte ein übernommenes Sitzungs-Cookie</b>, um den Schutz zu entfernen — und
    /// er wäre genau dann weg, wenn er gebraucht wird.
    /// </remarks>
    [Fact]
    public async Task Abschalten_geht_nur_mit_Code()
    {
        var (id, secret, _) = await ScharfAsync();

        Assert.False(await Dienst().DisableAsync(id, "000000"));

        using (var pruefen = database.Context())
        {
            Assert.True(pruefen.Users.Single(u => u.Id == id).TwoFactorEnabled);
        }

        Assert.True(await Dienst().DisableAsync(id, CodeFuer(secret)));

        using var danach = database.Context();
        var user = danach.Users.Single(u => u.Id == id);

        Assert.False(user.TwoFactorEnabled);
        Assert.Null(user.TwoFactorSecret);
    }

    /// <summary>
    /// Beim Abschalten gehen die Rettungsschlüssel mit.
    /// </summary>
    /// <remarks>
    /// Blieben sie stehen, öffneten sie beim nächsten Einschalten eine Tür, von der niemand
    /// mehr weiß — und auf einem Zettel, den man längst weggeworfen hat.
    /// </remarks>
    [Fact]
    public async Task Beim_Abschalten_gehen_die_Rettungsschluessel_mit()
    {
        var (id, secret, _) = await ScharfAsync();

        Assert.True(await Dienst().DisableAsync(id, CodeFuer(secret)));

        using var pruefen = database.Context();
        Assert.Empty(pruefen.TwoFactorRecoveryCodes.Where(r => r.UserId == id));
    }

    /// <summary>
    /// Neu einrichten wirft die alten Rettungsschlüssel weg.
    /// </summary>
    /// <remarks>
    /// Zwei gültige Sätze nebeneinander wären einer zu viel, und niemand wüsste, welcher
    /// Zettel noch zählt.
    /// </remarks>
    [Fact]
    public async Task Neu_einrichten_wirft_die_alten_Schluessel_weg()
    {
        var (id, secret, alte) = await ScharfAsync();

        Assert.True(await Dienst().DisableAsync(id, CodeFuer(secret)));

        var neu = await Dienst().BeginSetupAsync(id);
        var neueCodes = await Dienst().ConfirmSetupAsync(id, CodeFuer(neu!.Secret));

        Assert.NotNull(neueCodes);
        Assert.Equal(TwoFactorService.RecoveryCodeCount, await Dienst().RemainingCodesAsync(id));
        Assert.False(await Dienst().VerifyAsync(id, alte[0]));
    }

    // ── Der Zwischenschein ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Zwischenschein gibt zurück, wer ihn bekommen hat.
    /// </summary>
    [Fact]
    public void Der_Zwischenschein_nennt_seinen_Benutzer()
    {
        var scheine = Scheine();

        Assert.Equal(42, scheine.Read(scheine.Issue(42)));
    }

    /// <summary>
    /// Ein verfälschter oder fremder Schein gilt nicht.
    /// </summary>
    /// <remarks>
    /// Der zweite Fall ist der wichtigere: Ein Schein aus einer anderen Anwendung oder einem
    /// anderen Zweck darf hier nicht gelten, sonst wäre jedes geschützte Datenpaket der
    /// Anwendung ein möglicher Anmeldeschein.
    /// </remarks>
    [Fact]
    public void Ein_verfaelschter_Schein_gilt_nicht()
    {
        var scheine = Scheine();
        var echt = scheine.Issue(42);

        Assert.Null(scheine.Read(echt[..^4] + "XXXX"));
        Assert.Null(scheine.Read("Unfug"));
        Assert.Null(scheine.Read(string.Empty));
        Assert.Null(scheine.Read(null));
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private TwoFactorService Dienst() => new(database.Context(), clock);

    private static LoginTicketService Scheine()
        => new(DataProtectionProvider.Create(nameof(ZweiterFaktorTests)));

    private string CodeFuer(string secret)
        => TimeBasedCode.Generate(
            secret, new DateTimeOffset(DateTime.SpecifyKind(clock.Now, DateTimeKind.Local)));

    private async Task<int> BenutzerAsync(string email = "wer@example.de")
    {
        using var context = database.Context();

        var user = new User
        {
            HouseholdId = haushalt,
            Name = "Wer",
            Email = email,
            PasswordHash = "egal",
            Role = HouseholdRole.Owner,
            CreatedAt = clock.Now,
        };

        context.Users.Add(user);
        await context.SaveChangesAsync();

        return user.Id;
    }

    private async Task<(int Id, string Secret, IReadOnlyList<string> Codes)> ScharfAsync(
        string email = "wer@example.de")
    {
        var id = await BenutzerAsync(email);
        var setup = await Dienst().BeginSetupAsync(id);
        var codes = await Dienst().ConfirmSetupAsync(id, CodeFuer(setup!.Secret));

        return (id, setup.Secret, codes!);
    }

    public void Dispose() => database.Dispose();
}
