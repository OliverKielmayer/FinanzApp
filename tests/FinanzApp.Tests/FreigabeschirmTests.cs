using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Der Freigabeschirm: acht Arten von Sachen, eine Bedienung.
/// </summary>
/// <remarks>
/// <para>Seit Stufe 5 tragen Vertrag, Fahrzeug, Darlehen, Depot, Anschaffung,
/// Arbeitsverhältnis, Arztrechnung und Beleg je einen Eigentümer und eine Freigabe. Einstellen
/// ließ sich bis zum 08.12.2026 keine davon: Die Spalten lagen da, der Wächter setzte sie
/// durch, und es gab keinen Weg, sie zu füllen außer über die Datenbank.</para>
/// <para>Das Konto fehlt hier mit Absicht — es hat seine eigene Bedienung auf dem
/// Benutzerscreen, mitsamt Gemeinschaftskonto. Siehe <see cref="KontofreigabeStufeTests"/>.</para>
/// </remarks>
public sealed class FreigabeschirmTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int eigner;
    private readonly int mitglied;

    public FreigabeschirmTests()
    {
        haushalt = db.HouseholdId;

        using var c = db.Context(haushalt);
        c.Households.Add(new Household { Id = haushalt, Name = "Eigener Haushalt" });
        c.SaveChanges();

        var a = Benutzer(haushalt, "Eignerin", "eignerin@example.invalid", HouseholdRole.Owner);
        var b = Benutzer(haushalt, "Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;
    }

    public void Dispose() => db.Dispose();

    // ── Was der Schirm zeigt ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Jede Art steht auf dem Schirm, auch wenn sie leer ist.
    /// </summary>
    /// <remarks>
    /// Eine Art, die erst erscheint, wenn es etwas davon gibt, beantwortet die Frage „ist meine
    /// Arztrechnung freigegeben?“ mit Schweigen — und Schweigen liest sich wie „“.
    /// </remarks>
    [Fact]
    public async Task Jede_Art_steht_auf_dem_Schirm()
    {
        var schirm = await Schirm(eigner).GetAsync(CancellationToken.None);

        Assert.Equal(Ressourcennamen.Arten, [.. schirm.Arten.Select(a => a.Art)]);
        Assert.All(schirm.Arten, a => Assert.Equal(Ressourcennamen.Mehrzahl(a.Art), a.Name));
        Assert.All(schirm.Arten, a => Assert.Empty(a.Sachen));
    }

    /// <summary>
    /// Jede Sache steht mit dem Namen da, unter dem der Haushalt sie kennt.
    /// </summary>
    /// <remarks>
    /// Sechs der acht tragen ein Feld <c>Name</c>; das Arbeitsverhältnis trägt den Arbeitgeber,
    /// die Arztrechnung den Behandler, der Beleg den Titel. Wer das übersieht, bekommt auf dem
    /// Schirm leere Zeilen — und sie sähen aus wie Sachen ohne Namen, nicht wie ein Fehler.
    /// </remarks>
    [Fact]
    public async Task Jede_Sache_steht_mit_ihrer_Bezeichnung_da()
    {
        Anlegen();

        var schirm = await Schirm(eigner).GetAsync(CancellationToken.None);

        Dictionary<Ressourcenart, string> erwartet = new()
        {
            [Ressourcenart.Vertrag] = "Hausrat",
            [Ressourcenart.Fahrzeug] = "Kombi",
            [Ressourcenart.Darlehen] = "Anbaudarlehen",
            [Ressourcenart.Depot] = "Wertpapierdepot",
            [Ressourcenart.Anschaffung] = "Waschmaschine",
            [Ressourcenart.Arbeitsverhaeltnis] = "Prüfwerk GmbH",
            [Ressourcenart.Arztrechnung] = "Praxis am Markt",
            [Ressourcenart.Beleg] = "Jahresabrechnung",
        };

        foreach (var art in schirm.Arten)
        {
            var sache = Assert.Single(art.Sachen);
            Assert.Equal(erwartet[art.Art], sache.Bezeichnung);
            Assert.Equal(art.Art, sache.Art);
        }
    }

    /// <summary>
    /// Die Liste schneidet ab — und sagt dazu, wie viele es insgesamt gibt.
    /// </summary>
    /// <remarks>
    /// Belege gibt es tausende. Eine Liste, die stillschweigend abschneidet, wäre bei Rechten
    /// das Letzte: Wer unten ankommt, hielte sie für vollständig.
    /// </remarks>
    [Fact]
    public async Task Die_Liste_schneidet_ab_und_sagt_wie_viele_es_gibt()
    {
        using (var c = db.Context(haushalt, eigner, HouseholdRole.Owner))
        {
            for (var i = 0; i < FreigabeService.Hoechstmenge + 3; i++)
            {
                c.Purchases.Add(new Purchase { Name = $"Stück {i}", OwnerUserId = eigner });
            }

            c.SaveChanges();
        }

        var schirm = await Schirm(eigner).GetAsync(CancellationToken.None);
        var art = schirm.Arten.Single(a => a.Art == Ressourcenart.Anschaffung);

        Assert.Equal(FreigabeService.Hoechstmenge + 3, art.Gesamt);
        Assert.Equal(FreigabeService.Hoechstmenge, art.Sachen.Count);
        Assert.Equal(FreigabeService.Hoechstmenge, schirm.Hoechstmenge);

        // Die jüngste zuerst: Was gerade angelegt wurde, will man am ehesten noch einstellen.
        Assert.Equal($"Stück {FreigabeService.Hoechstmenge + 2}", art.Sachen[0].Bezeichnung);
    }

    /// <summary>
    /// Der Schalter steht nur da, wo der Angemeldete ihn auch drücken darf.
    /// </summary>
    /// <remarks>
    /// Die Auskunft kommt aus derselben Kaskade, die der Wächter beim Speichern fragt, und wird
    /// nicht in der Oberfläche nachgerechnet. Ein Schalter, den der Server danach abweist, ist
    /// schlimmer als keiner.
    /// </remarks>
    [Fact]
    public async Task Wer_die_Sache_nicht_verwaltet_bekommt_keinen_Schalter()
    {
        var vertrag = VertragAnlegen();

        var beimEigner = await Einzeln(eigner, Ressourcenart.Vertrag, vertrag);
        Assert.True(beimEigner.DarfVerwalten);

        var beimMitglied = await Einzeln(mitglied, Ressourcenart.Vertrag, vertrag, HouseholdRole.Member);
        Assert.False(beimMitglied.DarfVerwalten);
    }

    /// <summary>
    /// Was der Angemeldete nicht sieht, findet er auch nicht.
    /// </summary>
    /// <remarks>
    /// Der Abfragefilter entscheidet das, nicht dieser Dienst. Die Absage lautet darum gleich
    /// für „“ und „“ — alles andere verriete, dass es die Sache
    /// gibt.
    /// </remarks>
    [Fact]
    public async Task Eine_fremde_verschlossene_Sache_gibt_es_fuer_den_anderen_nicht()
    {
        var vertrag = VertragAnlegen(SharingMode.Private);

        var schirm = await Schirm(mitglied, HouseholdRole.Member).GetAsync(CancellationToken.None);
        Assert.Empty(schirm.Arten.Single(a => a.Art == Ressourcenart.Vertrag).Sachen);

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(mitglied, HouseholdRole.Member)
                .SetSharingAsync(Ressourcenart.Vertrag, vertrag, SharingMode.Household));
    }

    /// <summary>
    /// Der Schirm nennt niemanden aus einem anderen Haushalt beim Namen.
    /// </summary>
    /// <remarks>
    /// <para>Zugänge tragen keinen Abfragefilter — bei ihnen muss der Haushalt ausdrücklich
    /// in der Abfrage stehen. Ohne ihn lädt der Schirm jeden Zugang jedes Haushalts in den
    /// Speicher, und eine Sache, deren Eigentümer dort nicht hingehört, bekäme seinen Namen
    /// angeheftet.</para>
    /// <para>So eine Sache entsteht über diesen Dienst nicht — er weist einen fremden Zugang
    /// ab. Aus einer Wanderung oder einem Eingriff an der Datenbank kann sie aber kommen, und
    /// dann soll der Schirm schweigen statt zu verraten, wie jemand heißt.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_fremder_Eigentuemer_bekommt_keinen_Namen()
    {
        var fremd = FremderZugang();
        var vertrag = VertragAnlegen();

        // Am Dienst vorbei: Genau so, wie es aus einer Wanderung käme.
        using (var c = db.Context(haushalt))
        {
            c.Policies.Single(p => p.Id == vertrag).OwnerUserId = fremd;
            c.SaveChanges();
        }

        var sache = await Einzeln(eigner, Ressourcenart.Vertrag, vertrag);

        Assert.Equal(fremd, sache.OwnerUserId);
        Assert.Null(sache.OwnerName);
    }

    // ── Eigentum ───────────────────────────────────────────────────────────────────────────

    /// <summary>Der Eigentümer lässt sich setzen, und der Schirm trägt ihn mit Namen.</summary>
    [Fact]
    public async Task Der_Eigentuemer_laesst_sich_setzen()
    {
        var vertrag = VertragAnlegen(eigentuemer: null);

        var sache = await Schirm(eigner)
            .SetOwnerAsync(Ressourcenart.Vertrag, vertrag, mitglied);

        Assert.Equal(mitglied, sache.OwnerUserId);
        Assert.Equal("Mitglied", sache.OwnerName);
    }

    /// <summary>
    /// Eine verschlossene Sache gibt den Eigentümer nicht ab.
    /// </summary>
    /// <remarks>
    /// Sonst bliebe sie ohne Eigentümer und zugleich verschlossen zurück — und sähe niemand
    /// mehr außer den namentlich Berechtigten. Gibt es keine, verschwände sie für alle, und
    /// niemand könnte sie zurückholen.
    /// </remarks>
    [Fact]
    public async Task Eine_verschlossene_Sache_gibt_den_Eigentuemer_nicht_ab()
    {
        var vertrag = VertragAnlegen(SharingMode.Private);

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(eigner).SetOwnerAsync(Ressourcenart.Vertrag, vertrag, null));

        Assert.Contains("Eigentümer", fehler.Message);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(eigner, c.Policies.Single(p => p.Id == vertrag).OwnerUserId);
    }

    /// <summary>
    /// Eine Sache ohne Eigentümer lässt sich nicht verschließen.
    /// </summary>
    /// <remarks>
    /// Die Gegenrichtung derselben Regel: „“ ohne Eigentümer wäre „“.
    /// </remarks>
    [Fact]
    public async Task Eine_Sache_ohne_Eigentuemer_laesst_sich_nicht_verschliessen()
    {
        var vertrag = VertragAnlegen(eigentuemer: null);

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(eigner).SetSharingAsync(Ressourcenart.Vertrag, vertrag, SharingMode.Private));

        Assert.Contains("Eigentümer", fehler.Message);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(SharingMode.Household, c.Policies.Single(p => p.Id == vertrag).Sharing);
    }

    /// <summary>Ein Zugang aus einem anderen Haushalt wird nicht Eigentümer.</summary>
    [Fact]
    public async Task Ein_fremder_Zugang_wird_nicht_Eigentuemer()
    {
        var fremd = FremderZugang();
        var vertrag = VertragAnlegen();

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(eigner).SetOwnerAsync(Ressourcenart.Vertrag, vertrag, fremd));

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(eigner, c.Policies.Single(p => p.Id == vertrag).OwnerUserId);
    }

    // ── Sichtbarkeit ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Es gibt zwei Zustände, nicht drei.
    /// </summary>
    /// <remarks>
    /// <c>Named</c> wäre ein dritter Zustand ohne dritte Wirkung: Der Abfragefilter dieser acht
    /// Sachen fragt „“, und für die letzten beiden Fälle
    /// antwortet er gleich. Wer benannt ist, steht in der Freigabeliste — dort ist der
    /// Unterschied sichtbar und nachprüfbar.
    /// </remarks>
    [Fact]
    public async Task Ein_dritter_Zustand_wird_abgewiesen()
    {
        var vertrag = VertragAnlegen();

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(eigner).SetSharingAsync(Ressourcenart.Vertrag, vertrag, SharingMode.Named));

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(SharingMode.Household, c.Policies.Single(p => p.Id == vertrag).Sharing);
    }

    /// <summary>
    /// Der Beleg rechnet an beiden Stellen gleich.
    /// </summary>
    /// <remarks>
    /// Er führt als einziger eine eigene Aufzählung mit zwei Werten. Sie wird zweimal auf die
    /// gemeinsame Sprache abgebildet: in der Entität, für das Ändern, und im Dienst, für die
    /// Abfrage — dort ausgeschrieben, weil eine Projektion, die nur im Speicher läuft, sich
    /// nicht weiter filtern ließe. Zwei Umrechnungen, die auseinanderliefen, zeigten einen
    /// Zustand an, der nicht gespeichert ist.
    /// </remarks>
    [Theory]
    [InlineData(DocumentSharing.Household)]
    [InlineData(DocumentSharing.Private)]
    public async Task Der_Beleg_rechnet_an_beiden_Stellen_gleich(DocumentSharing gespeichert)
    {
        int beleg;

        using (var c = db.Context(haushalt, eigner, HouseholdRole.Owner))
        {
            var d = new Document
            {
                Title = "Jahresabrechnung",
                RelativePath = "prüfung",
                FileName = "jahresabrechnung.pdf",
                OwnerUserId = eigner,
                Sharing = gespeichert,
            };

            c.Documents.Add(d);
            c.SaveChanges();
            beleg = d.Id;
        }

        var vomSchirm = await Einzeln(eigner, Ressourcenart.Beleg, beleg);

        using var nach = db.Context(haushalt, eigner, HouseholdRole.Owner);
        var ausDerEntitaet = ((IGeteilteSache)nach.Documents.Single(d => d.Id == beleg)).Sharing;

        Assert.Equal(ausDerEntitaet, vomSchirm.Sharing);
    }

    /// <summary>
    /// Wer eine fremde Sache verschließt, verliert sie aus dem Blick — und erfährt es.
    /// </summary>
    /// <remarks>
    /// <para>Der Inhaber des Haushalts darf einen Vertrag, der einem Mitglied gehört, auf
    /// „nur der Eigentümer“ stellen. Danach sieht er ihn selbst nicht mehr: Der Abfragefilter
    /// fragt Haushalt, Eigentum und Freigabe, und auf keines davon trifft er noch zu.</para>
    /// <para><b>Am 08.12.2026 im Probelauf aufgefallen.</b> Die erste Fassung las nur durch den
    /// Filter zurück und antwortete dann „Diese Sache gibt es nicht“ — nachdem sie die
    /// Änderung geschrieben hatte. Auf dem Schirm stand eine Absage und der alte Zustand; in
    /// der Datenbank stand der neue. Keine der zwölf Prüfungen sah das, weil in allen der
    /// Angemeldete die Sache hinterher noch sah.</para>
    /// </remarks>
    [Fact]
    public async Task Wer_eine_fremde_Sache_verschliesst_erfaehrt_dass_er_sie_verliert()
    {
        var vertrag = VertragAnlegen(eigentuemer: mitglied);

        var geaendert = await Schirm(eigner)
            .SetSharingAsync(Ressourcenart.Vertrag, vertrag, SharingMode.Private);

        Assert.Equal(SharingMode.Private, geaendert.Sharing);
        Assert.False(geaendert.Sichtbar);
        Assert.False(geaendert.DarfVerwalten);

        // Geschrieben wurde sie, und zwar genau einmal.
        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Equal(SharingMode.Private, c.Policies.Single(p => p.Id == vertrag).Sharing);

        // Und vom Schirm des Handelnden ist sie fort.
        var schirm = await Schirm(eigner).GetAsync(CancellationToken.None);
        Assert.Empty(schirm.Arten.Single(a => a.Art == Ressourcenart.Vertrag).Sachen);
    }

    /// <summary>Was sichtbar bleibt, sagt das auch.</summary>
    /// <remarks>
    /// Die Gegenprobe: Ohne sie könnte <c>Sichtbar</c> immer <c>false</c> sein, und die
    /// Oberfläche nähme jede Zeile fort, die jemand anfasst.
    /// </remarks>
    [Fact]
    public async Task Was_sichtbar_bleibt_sagt_es_auch()
    {
        var vertrag = VertragAnlegen();

        var geaendert = await Schirm(eigner)
            .SetSharingAsync(Ressourcenart.Vertrag, vertrag, SharingMode.Private);

        Assert.True(geaendert.Sichtbar);
        Assert.True(geaendert.DarfVerwalten);
    }

    // ── Namentliche Freigabe ───────────────────────────────────────────────────────────────

    /// <summary>Eine Freigabe lässt sich vergeben, verändern und wieder herausnehmen.</summary>
    [Fact]
    public async Task Eine_Freigabe_laesst_sich_vergeben_aendern_und_herausnehmen()
    {
        var vertrag = VertragAnlegen();

        var mitFreigabe = await Schirm(eigner)
            .SetShareAsync(Ressourcenart.Vertrag, vertrag, mitglied, AccessLevel.Read);

        var freigabe = Assert.Single(mitFreigabe.Shares);
        Assert.Equal(mitglied, freigabe.UserId);
        Assert.Equal("Mitglied", freigabe.Name);
        Assert.Equal(AccessLevel.Read, freigabe.Level);

        var hoeher = await Schirm(eigner)
            .SetShareAsync(Ressourcenart.Vertrag, vertrag, mitglied, AccessLevel.Write);
        Assert.Equal(AccessLevel.Write, Assert.Single(hoeher.Shares).Level);

        var heraus = await Schirm(eigner)
            .SetShareAsync(Ressourcenart.Vertrag, vertrag, mitglied, null);
        Assert.Empty(heraus.Shares);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.PolicyShares);
    }

    /// <summary>Wer vergeben hat und wann, steht an der Freigabe.</summary>
    /// <remarks>
    /// Ab hier vergibt jemand Rechte, und das muss nachlesbar sein. Das Protokoll hält die
    /// Handlung fest; die Zeile selbst hält fest, von wem sie stammt.
    /// </remarks>
    [Fact]
    public async Task An_der_Freigabe_steht_wer_sie_vergeben_hat()
    {
        var vertrag = VertragAnlegen();

        await Schirm(eigner)
            .SetShareAsync(Ressourcenart.Vertrag, vertrag, mitglied, AccessLevel.Read);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        var zeile = Assert.Single(c.PolicyShares);

        Assert.Equal(eigner, zeile.GrantedByUserId);
        Assert.NotEqual(default, zeile.GrantedAt);
        Assert.Equal(haushalt, zeile.HouseholdId);
    }

    /// <summary>
    /// Die Stufe „nichts“ wird abgewiesen, und die bestehende bleibt stehen.
    /// </summary>
    /// <remarks>
    /// Wie an der Kontofreigabe: Wer nichts darf, gehört aus der Liste heraus. Eine Zeile, die
    /// „nichts“ sagt, stünde in jeder Aufzählung der Freigaben mit drin und sähe aus wie eine.
    /// </remarks>
    [Fact]
    public async Task Die_Stufe_Nichts_wird_abgewiesen()
    {
        var vertrag = VertragAnlegen();

        await Schirm(eigner)
            .SetShareAsync(Ressourcenart.Vertrag, vertrag, mitglied, AccessLevel.Read);

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(eigner).SetShareAsync(Ressourcenart.Vertrag, vertrag, mitglied, AccessLevel.None));

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(AccessLevel.Read, Assert.Single(c.PolicyShares).Level);
    }

    /// <summary>Ein Zugang aus einem anderen Haushalt bekommt keine Freigabe.</summary>
    [Fact]
    public async Task Ein_fremder_Zugang_bekommt_keine_Freigabe()
    {
        var fremd = FremderZugang();
        var vertrag = VertragAnlegen();

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(eigner).SetShareAsync(Ressourcenart.Vertrag, vertrag, fremd, AccessLevel.Read));

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.PolicyShares);
    }

    /// <summary>
    /// Wer die Sache nicht verwaltet, ändert ihre Freigabe nicht.
    /// </summary>
    /// <remarks>
    /// Geprüft am Dienst und damit über das Speichern: Der Wächter verlangt für eine
    /// Rechteänderung <see cref="AccessLevel.Manage"/>. Dieser Dienst prüft das nicht noch
    /// einmal — er soll es nicht, denn zwei Prüfungen laufen auseinander.
    /// </remarks>
    [Fact]
    public async Task Wer_die_Sache_nicht_verwaltet_aendert_ihre_Freigabe_nicht()
    {
        var vertrag = VertragAnlegen();

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Schirm(mitglied, HouseholdRole.Member)
                .SetShareAsync(Ressourcenart.Vertrag, vertrag, mitglied, AccessLevel.Manage));

        Assert.Contains("Verwalten", fehler.Message);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.PolicyShares);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private FreigabeService Schirm(int benutzer, HouseholdRole rolle = HouseholdRole.Owner)
        => new(db.Context(haushalt, benutzer, rolle));

    private async Task<SacheDto> Einzeln(
        int benutzer, Ressourcenart art, int id, HouseholdRole rolle = HouseholdRole.Owner)
    {
        var schirm = await Schirm(benutzer, rolle).GetAsync(CancellationToken.None);
        return schirm.Arten.Single(a => a.Art == art).Sachen.Single(s => s.Id == id);
    }

    private int VertragAnlegen(
        SharingMode freigabe = SharingMode.Household, int? eigentuemer = -1)
    {
        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        var vertrag = new Policy
        {
            Name = "Hausrat",
            Provider = "Prüfversicherung",
            OwnerUserId = eigentuemer == -1 ? eigner : eigentuemer,
            Sharing = freigabe,
        };

        c.Policies.Add(vertrag);
        c.SaveChanges();
        return vertrag.Id;
    }

    /// <summary>Je eine Sache jeder Art, alle der Eignerin und alle dem Haushalt offen.</summary>
    private void Anlegen()
    {
        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);

        c.Policies.Add(new Policy
        {
            Name = "Hausrat", Provider = "Prüfversicherung", OwnerUserId = eigner,
        });
        c.Vehicles.Add(new Vehicle { Name = "Kombi", Plate = "XX-YZ 123", OwnerUserId = eigner });
        c.Loans.Add(new Loan { Name = "Anbaudarlehen", Lender = "Prüfbank", OwnerUserId = eigner });
        c.Depots.Add(new Depot { Name = "Wertpapierdepot", OwnerUserId = eigner });
        c.Purchases.Add(new Purchase { Name = "Waschmaschine", OwnerUserId = eigner });
        c.Employments.Add(new Employment { Employer = "Prüfwerk GmbH", OwnerUserId = eigner });
        c.MedicalBills.Add(new MedicalBill { Provider = "Praxis am Markt", OwnerUserId = eigner });
        c.Documents.Add(new Document
        {
            Title = "Jahresabrechnung",
            RelativePath = "prüfung",
            FileName = "jahresabrechnung.pdf",
            OwnerUserId = eigner,
        });

        c.SaveChanges();
    }

    /// <summary>Ein Zugang in einem anderen Haushalt — es gibt ihn, aber nicht hier.</summary>
    private int FremderZugang()
    {
        using var c = db.Context(haushalt + 1);
        c.Households.Add(new Household { Id = haushalt + 1, Name = "Nachbarhaushalt" });
        c.SaveChanges();

        var wer = Benutzer(haushalt + 1, "Nachbar", "nachbar@example.invalid", HouseholdRole.Owner);
        c.Users.Add(wer);
        c.SaveChanges();
        return wer.Id;
    }

    private static User Benutzer(int wohin, string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = wohin,
        Name = name,
        Email = email,
        PasswordHash = "nicht geprüft",
        Role = rolle,
        CreatedAt = new DateTime(2026, 1, 1),
    };
}
