using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Die Bedienung der Modulrechte — der Weg vom Knopf bis in die Tabelle.
/// </summary>
/// <remarks>
/// <para><b>Was es vorher gab und was fehlte.</b> Seit Stufe 3 liegt die Tabelle da, seit
/// Stufe 4 liest der Wächter sie beim Speichern, und das Protokoll schreibt jede Änderung mit.
/// Nur anlegen ließ sich kein Eintrag: Der Knopf „Rechte“ auf dem Benutzerscreen zeigte einen
/// Hinweis an. Diese Prüfungen hängen am Dienst dahinter und nicht am Modell — ein Modell, das
/// stimmt, und ein Dienst, der es nicht benutzt, sind zusammen immer noch nichts.</para>
/// <para><b>Die beiden letzten Prüfungen hielten bis zum 08.12.2026 eine Grenze fest: Ein
/// Modulrecht nahm das Schreiben und nicht das Sehen.</b> Die Grenze ist an jenem Tag
/// verschoben worden, und zwar als Entscheidung — <c>Ein_Modulrecht_nimmt_nicht_das_Sehen</c>
/// wurde rot und hat danach gefragt. Genau dafür stand sie da.</para>
/// <para><b>Jetzt halten sie zwei verschiedene Dinge fest.</b> „Nichts“ verbirgt die Sache; wer
/// sie nicht sieht, kommt zum Schreibverbot gar nicht erst. Dass der Wächter trotzdem
/// gebraucht wird, zeigt die Stufe „Lesen“: Dort bleibt die Sache sichtbar, und erst im
/// Speichern fällt die Absage.</para>
/// </remarks>
public sealed class RechtetafelTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int nachbarhaushalt;

    private readonly int inhaber;
    private readonly int mitglied;
    private readonly int fremder;

    private int rechnung;

    public RechtetafelTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");
        nachbarhaushalt = db.AddHousehold("Nachbarhaushalt");

        using var c = db.Context(haushalt);
        var a = Benutzer(haushalt, "Inhaberin", "inhaberin@example.invalid", HouseholdRole.Owner);
        var b = Benutzer(haushalt, "Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        var d = Benutzer(nachbarhaushalt, "Nachbar", "nachbar@example.invalid", HouseholdRole.Owner);
        c.Users.AddRange(a, b, d);
        c.SaveChanges();

        inhaber = a.Id;
        mitglied = b.Id;
        fremder = d.Id;

        var beleg = new MedicalBill
        {
            HouseholdId = haushalt,
            Provider = "Prüfpraxis",
            BillDate = new DateOnly(2026, 11, 2),
            GrossAmount = 0m,
            OwnShare = 0m,
            ExpectedReimbursement = 0m,
            Status = MedicalBillStatus.Recorded,
        };

        c.MedicalBills.Add(beleg);
        c.SaveChanges();
        rechnung = beleg.Id;
    }

    public void Dispose() => db.Dispose();

    // ── Was die Tafel zeigt ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Tafel führt jedes Modul genau einmal auf, auch die ohne Eintrag.
    /// </summary>
    /// <remarks>
    /// <para>Eine Tafel, die nur Vergebenes zeigt, taugt zum Nachlesen und nicht zum Vergeben:
    /// Was noch nie gesetzt wurde, stünde nirgends, und niemand käme an das Modul heran.</para>
    /// <para><b>Gemessen wird an der Aufzählung, nicht an der Reihenfolgeliste</b>, aus der die
    /// Tafel gebaut wird. Beides gegeneinander zu halten hieße, dieselbe Liste zweimal zu
    /// lesen: Wer dort ein Modul vergisst, verlöre es auf beiden Seiten, und die Prüfung bliebe
    /// grün.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Tafel_fuehrt_jedes_Modul_genau_einmal_auf()
    {
        var tafel = await Tafel(inhaber).GetAsync(mitglied, CancellationToken.None);

        Assert.NotNull(tafel);
        Assert.Equal(
            [.. Enum.GetValues<AppModule>().Order()],
            [.. tafel.Rights.Select(r => r.Module).Order()]);

        Assert.All(tafel.Rights, r => Assert.Null(r.Level));
    }

    /// <summary>
    /// Ohne Eintrag steht in der Tafel, was stattdessen gilt.
    /// </summary>
    /// <remarks>
    /// „Kein Eintrag“ allein sagt nichts darüber, was jemand darf. Die Stufe kommt vom Server
    /// aus derselben Kaskade, die der Wächter benutzt — nicht aus einer zweiten Zuordnung in
    /// der Oberfläche.
    /// </remarks>
    [Fact]
    public async Task Ohne_Eintrag_nennt_die_Tafel_die_Stufe_der_Rolle()
    {
        Assert.Equal(AccessLevel.Write,
            (await Tafel(inhaber).GetAsync(mitglied, CancellationToken.None))!.RoleLevel);

        Assert.Equal(AccessLevel.Manage,
            (await Tafel(inhaber).GetAsync(inhaber, CancellationToken.None))!.RoleLevel);
    }

    /// <summary>
    /// Als belegt ausgewiesen sind genau die Module, hinter denen eine Ressource steht.
    /// </summary>
    /// <remarks>
    /// <para>Zwei der zwölf Module sind heute leer. Stünden sie unbeschriftet neben den anderen,
    /// hielte der Haushalt eine Sache für geschützt, die niemand schützt — das ist der Schalter,
    /// der nichts bewirkt, und er ist schlimmer als keiner.</para>
    /// <para>Zehn sind belegt: sechs, seit die Versicherungen am 08.12.2026 aus <c>Finanzen</c>
    /// herausgelöst wurden, am selben Tag kamen Wohnen und Aufgaben dazu — hinter ihnen stand
    /// ein Inhalt, der nur nirgends eingehängt war —, und am 09.12.2026 die Verträge und,
    /// mit der Steuerakte, die Steuern.</para>
    /// </remarks>
    [Fact]
    public async Task Nur_Module_mit_Daten_dahinter_gelten_als_belegt()
    {
        var tafel = await Tafel(inhaber).GetAsync(mitglied, CancellationToken.None);

        AppModule[] belegt =
            [AppModule.Finanzen, AppModule.Versicherungen, AppModule.Dokumente,
                AppModule.Fahrzeuge, AppModule.Gesundheit, AppModule.Beruf,
                AppModule.Wohnen, AppModule.Aufgaben, AppModule.Vertraege,
                AppModule.Steuern];

        Assert.Equal(
            [.. belegt.Order()],
            [.. tafel!.Rights.Where(r => r.InUse).Select(r => r.Module).Order()]);
    }

    // ── Setzen und Herausnehmen ────────────────────────────────────────────────────────────

    /// <summary>Ein gesetztes Recht steht danach in der Tafel und in der Tabelle.</summary>
    [Fact]
    public async Task Ein_gesetztes_Recht_steht_in_der_Tafel()
    {
        var tafel = await Tafel(inhaber)
            .SetAsync(mitglied, AppModule.Gesundheit, AccessLevel.None, CancellationToken.None);

        Assert.Equal(AccessLevel.None,
            tafel.Rights.Single(r => r.Module == AppModule.Gesundheit).Level);

        using var c = db.Context(haushalt, inhaber, HouseholdRole.Owner);
        var zeile = Assert.Single(c.ModulePermissions.Where(m => m.UserId == mitglied));
        Assert.Equal(AppModule.Gesundheit, zeile.Module);
        Assert.Equal(AccessLevel.None, zeile.Level);
        Assert.Equal(inhaber, zeile.GrantedByUserId);
    }

    /// <summary>
    /// Ein Recht herauszunehmen löscht die Zeile — es setzt sie nicht auf Null.
    /// </summary>
    /// <remarks>
    /// Der Unterschied, an dem die ganze Kaskade hängt: Keine Zeile heißt „frag weiter“,
    /// <see cref="AccessLevel.None"/> heißt „ausdrücklich nichts“ und beendet sie. Wer beim
    /// Herausnehmen <c>None</c> schriebe, sperrte das Modul in dem Moment, in dem er es
    /// freigeben will — und niemand sähe den Unterschied in der Tafel, denn „Rolle“ und
    /// „Nichts“ stehen dort als zwei Chips nebeneinander.
    /// </remarks>
    [Fact]
    public async Task Herausnehmen_loescht_die_Zeile_statt_sie_auf_Nichts_zu_setzen()
    {
        var dienst = Tafel(inhaber);
        await dienst.SetAsync(mitglied, AppModule.Beruf, AccessLevel.Read, CancellationToken.None);

        var tafel = await dienst.SetAsync(mitglied, AppModule.Beruf, null, CancellationToken.None);

        Assert.Null(tafel.Rights.Single(r => r.Module == AppModule.Beruf).Level);

        using var c = db.Context(haushalt, inhaber, HouseholdRole.Owner);
        Assert.Empty(c.ModulePermissions.Where(m => m.UserId == mitglied));
    }

    /// <summary>Zweimal dasselbe Modul setzen ändert die Zeile, statt eine zweite anzulegen.</summary>
    [Fact]
    public async Task Ein_zweites_Setzen_legt_keine_zweite_Zeile_an()
    {
        var dienst = Tafel(inhaber);
        await dienst.SetAsync(mitglied, AppModule.Fahrzeuge, AccessLevel.Read, CancellationToken.None);
        await dienst.SetAsync(mitglied, AppModule.Fahrzeuge, AccessLevel.Manage, CancellationToken.None);

        using var c = db.Context(haushalt, inhaber, HouseholdRole.Owner);
        var zeile = Assert.Single(c.ModulePermissions.Where(m => m.UserId == mitglied));
        Assert.Equal(AccessLevel.Manage, zeile.Level);
    }

    // ── Wer darf ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Wer nicht Inhaber ist, vergibt keine Modulrechte.
    /// </summary>
    /// <remarks>
    /// Geprüft wird hier am Dienst und damit über das Speichern — die Schranke liegt dort und
    /// nicht am Endpunkt. Ein Dienst, der sie umgeht, kommt nicht vorbei.
    /// </remarks>
    [Fact]
    public async Task Wer_nicht_Inhaber_ist_vergibt_kein_Modulrecht()
    {
        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Tafel(mitglied, HouseholdRole.Member)
                .SetAsync(mitglied, AppModule.Finanzen, AccessLevel.Manage, CancellationToken.None));

        Assert.Contains("Inhaber", fehler.Message);
    }

    /// <summary>
    /// Ein Zugang aus einem anderen Haushalt bekommt kein Recht und keine Tafel.
    /// </summary>
    /// <remarks>
    /// <para><b>Die dritte Zusicherung sieht im eigenen Haushalt nach, nicht im fremden</b> —
    /// und sie ist die einzige, die den Fall wirklich prüft. Ohne die Vorprüfung im Dienst legt
    /// das Speichern eine Zeile an, die den <em>eigenen</em> Haushalt trägt und einen fremden
    /// Zugang nennt; erst danach stellt sich beim Zurücklesen heraus, dass es den Zugang hier
    /// nicht gibt, und es fliegt eine Absage. Von außen sähe das richtig aus: Die Absage kommt,
    /// und der Nachbar sieht nichts. Die Zeile stünde trotzdem da.</para>
    /// <para>Bei der Eichung am 08.12.2026 war genau das der einzige Fehler, den keine Prüfung
    /// rot machte.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Zugang_aus_einem_anderen_Haushalt_bleibt_aussen_vor()
    {
        Assert.Null(await Tafel(inhaber).GetAsync(fremder, CancellationToken.None));

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Tafel(inhaber).SetAsync(fremder, AppModule.Finanzen, AccessLevel.Read, CancellationToken.None));

        using var beimNachbarn = db.Context(nachbarhaushalt, fremder, HouseholdRole.Owner);
        Assert.Empty(beimNachbarn.ModulePermissions);

        using var beiMir = db.Context(haushalt, inhaber, HouseholdRole.Owner);
        Assert.Empty(beiMir.ModulePermissions);
    }

    /// <summary>
    /// Wer ein Modulrecht vergibt, hinterlässt eine Spur — und keine Beträge.
    /// </summary>
    /// <remarks>
    /// Das Protokoll stand vor der Bedienung, und das war Absicht: Die erste vergebene Freigabe
    /// soll schon nachlesbar sein. Die zweite Hälfte der Prüfung ist die wichtigere — im
    /// Protokoll stehen Kennungen und Stufen und sonst nichts.
    /// </remarks>
    [Fact]
    public async Task Wer_ein_Modulrecht_vergibt_hinterlaesst_eine_Spur()
    {
        await Tafel(inhaber)
            .SetAsync(mitglied, AppModule.Gesundheit, AccessLevel.None, CancellationToken.None);

        using var c = db.Context(haushalt, inhaber, HouseholdRole.Owner);
        var spur = Assert.Single(c.AuditEntries.Where(a => a.Subject == nameof(ModulePermission)));

        Assert.Equal(AuditAction.Created, spur.Action);
        Assert.Equal(inhaber, spur.ActorUserId);
        Assert.Contains(nameof(AppModule.Gesundheit), spur.Detail);
        Assert.Contains(nameof(AccessLevel.None), spur.Detail);
        Assert.DoesNotContain("Prüfpraxis", spur.Detail);
    }

    // ── Was ein Modulrecht heute wirklich tut ──────────────────────────────────────────────

    /// <summary>
    /// Ein Modulrecht <see cref="AccessLevel.Read"/> nimmt das Schreiben.
    /// </summary>
    /// <remarks>
    /// <para>Die Prüfung, die den ganzen Screen rechtfertigt. Beide Hälften, denn eine Absage
    /// allein könnte auch daher kommen, dass dieser Benutzer die Rechnung ohnehin nicht ändern
    /// darf: ohne Eintrag geht es, mit Eintrag nicht.</para>
    /// <para><b>Gemessen wird „Lesen“ und nicht mehr „Nichts“.</b> Seit dem 08.12.2026 verbirgt
    /// „Nichts“ die Sache — dann gäbe es nichts mehr zu ändern, und die Absage käme nicht mehr
    /// vom Wächter, sondern vom leeren Ergebnis. Das stünde dann für den Wächter gerade, ohne
    /// ihn zu prüfen.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Modulrecht_Lesen_nimmt_das_Schreiben()
    {
        Aendern(mitglied, "Vorher");

        await Tafel(inhaber)
            .SetAsync(mitglied, AppModule.Gesundheit, AccessLevel.Read, CancellationToken.None);

        var fehler = Assert.Throws<RuleViolationException>(() => Aendern(mitglied, "Nachher"));
        Assert.Contains("Schreibberechtigung", fehler.Message);
    }

    /// <summary>
    /// Ein Modulrecht <see cref="AccessLevel.None"/> nimmt auch das Sehen.
    /// </summary>
    /// <remarks>
    /// <para><b>Seit 08.12.2026.</b> Vorher hielt hier eine Prüfung die Gegenrichtung fest: Der
    /// Abfragefilter kannte kein Modulrecht, er fragte Haushalt, Eigentum und Einzelfreigabe.
    /// Abschnitt 4 des Entwurfs versprach etwas anderes, und der Haushalt hat entschieden, dass
    /// das Versprechen gelten soll.</para>
    /// <para>Drei Hälften, genauer gesagt: ohne Eintrag sichtbar, mit Eintrag nicht — und für
    /// <em>die andere</em> weiter sichtbar. Ohne die erste spräche die Prüfung auch dann, wenn
    /// der Filter für alle gleich leer wäre; ohne die dritte auch dann, wenn ein Recht für
    /// jeden gälte statt für den, auf dessen Namen es steht.</para>
    /// <para><b>Die dritte kam aus der Eichung.</b> Am 08.12.2026 wurde probeweise
    /// <c>m.UserId == CurrentUserId</c> aus der Regel genommen — ein Modulrecht hätte die
    /// Arztrechnung dann dem ganzen Haushalt genommen, und <em>keine</em> Prüfung wurde
    /// rot.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Modulrecht_Nichts_nimmt_auch_das_Sehen()
    {
        using (var vorher = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(vorher.MedicalBills);
        }

        await Tafel(inhaber)
            .SetAsync(mitglied, AppModule.Gesundheit, AccessLevel.None, CancellationToken.None);

        using (var c = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Empty(c.MedicalBills);
        }

        // Ein Recht steht auf einen Namen. Die Inhaberin hat keines bekommen und sieht weiter.
        using var andere = db.Context(haushalt, inhaber, HouseholdRole.Owner);
        Assert.Single(andere.MedicalBills);
    }

    /// <summary>
    /// Die eigene Sache bleibt sichtbar, auch wenn das Modul verschlossen ist.
    /// </summary>
    /// <remarks>
    /// <para>Die Kaskade aus Abschnitt 4 stellt Eigentum <em>vor</em> das Modulrecht, und der
    /// Filter hält sich daran. Täte er es nicht, verlöre jemand seine eigene Arztrechnung aus
    /// dem Blick, weil ihm jemand anderes ein Modul zugedreht hat — das wäre keine
    /// Einschränkung, sondern ein Verlust.</para>
    /// <para>Dieselbe Reihenfolge gilt für die namentliche Freigabe. Wer ausdrücklich benannt
    /// ist, wurde ausdrücklich gemeint.</para>
    /// </remarks>
    [Fact]
    public async Task Die_eigene_Sache_bleibt_trotz_verschlossenem_Modul_sichtbar()
    {
        using (var eigen = db.Context(haushalt, inhaber, HouseholdRole.Owner))
        {
            var meine = eigen.MedicalBills.Single(r => r.Id == rechnung);
            meine.Sharing = SharingMode.Private;
            meine.OwnerUserId = mitglied;
            eigen.SaveChanges();
        }

        await Tafel(inhaber)
            .SetAsync(mitglied, AppModule.Gesundheit, AccessLevel.None, CancellationToken.None);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Single(c.MedicalBills);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private PermissionService Tafel(int benutzer, HouseholdRole rolle = HouseholdRole.Owner)
        => new(
            db.Context(haushalt, benutzer, rolle),
            TestDatabase.SignedIn(benutzer, haushalt, rolle),
            TestDatabase.ZeitAm(2026, 12, 8));

    /// <summary>Die Arztrechnung anfassen — als Probe darauf, ob jemand schreiben darf.</summary>
    private void Aendern(int benutzer, string nummer)
    {
        using var c = db.Context(haushalt, benutzer, HouseholdRole.Member);
        var beleg = c.MedicalBills.Single(r => r.Id == rechnung);
        beleg.BillNumber = nummer;
        c.SaveChanges();
    }

    private static User Benutzer(int haushalt, string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        PasswordHash = "nicht geprüft",
        Role = rolle,
        CreatedAt = new DateTime(2026, 1, 1),
    };
}
