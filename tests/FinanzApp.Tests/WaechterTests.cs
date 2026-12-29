using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Der Wächter am Schreibweg.
/// </summary>
/// <remarks>
/// <para><b>Lesen und Schreiben sind zwei Wege.</b> Den Lesezugriff setzt der Abfragefilter
/// durch — wer nichts tut, bekommt ihn. Beim Schreiben ist es umgekehrt: Wer nichts tut, prüft
/// nicht. Darum sitzt der Wächter im Speichern und nicht in den Diensten.</para>
/// <para>Was hier geprüft wird, ist die Kaskade <em>an echten Daten</em>. Dass die Reihenfolge
/// der sieben Regeln stimmt, steht in <see cref="ZugriffTests"/>; hier geht es darum, dass die
/// Regeln die richtigen Werte zu sehen bekommen.</para>
/// </remarks>
public sealed class WaechterTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int eigner;
    private readonly int mitglied;
    private readonly int gast;

    public WaechterTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");
        Assert.Equal(db.HouseholdId, haushalt);

        using var c = Ungeprueft();
        var a = Benutzer("Eigner", "eigner@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        var d = Benutzer("Gast", "gast@example.invalid", HouseholdRole.ReadOnly);
        c.Users.AddRange(a, b, d);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;
        gast = d.Id;
    }

    public void Dispose() => db.Dispose();

    // ── Die Freigabestufe am Konto ─────────────────────────────────────────────────────────

    /// <summary>
    /// Wer nur mitlesen darf, schreibt nicht.
    /// </summary>
    /// <remarks>
    /// Der Fall, für den es die Stufe an der Freigabe überhaupt gibt: Das Konto <em>ist</em>
    /// sichtbar — der Abfragefilter lässt es durch —, und trotzdem darf dieser Benutzer nichts
    /// daran ändern. Ein Abfragefilter kann das nicht; er entscheidet über Sichtbarkeit, nicht
    /// über das Ändern.
    /// </remarks>
    [Fact]
    public void Wer_nur_mitlesen_darf_schreibt_nicht()
    {
        var konto = Konto(SharingMode.Named, FreigabeFuer(mitglied, AccessLevel.Read));

        using var c = Als(mitglied, HouseholdRole.Member);

        // Gegenprobe: Sichtbar ist es sehr wohl.
        Assert.Single(c.Accounts);

        c.Transactions.Add(Buchung(konto));
        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Wer schreiben darf, schreibt.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe. Ohne sie spräche die Prüfung darüber auch dann, wenn der Wächter
    /// grundsätzlich alles verböte.
    /// </remarks>
    [Fact]
    public void Wer_schreiben_darf_schreibt()
    {
        var konto = Konto(SharingMode.Named, FreigabeFuer(mitglied, AccessLevel.Write));

        using var c = Als(mitglied, HouseholdRole.Member);
        c.Transactions.Add(Buchung(konto));
        c.SaveChanges();

        Assert.Single(c.Transactions);
    }

    /// <summary>
    /// An ein fremdes privates Konto kommt niemand.
    /// </summary>
    /// <remarks>
    /// Auch nicht über eine neue Buchung, die das Konto gar nicht erst lädt. Das ist die Lücke,
    /// die der Abfragefilter allein offen ließe: Was man nicht sieht, kann man nicht ändern —
    /// aber man könnte etwas Neues daranhängen.
    /// </remarks>
    [Fact]
    public void An_ein_fremdes_privates_Konto_kommt_niemand()
    {
        var konto = Konto(SharingMode.Private);

        using var c = Als(mitglied, HouseholdRole.Member);
        c.Transactions.Add(Buchung(konto));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Der Eigentümer darf, auch wenn seine Rolle nur lesen darf.
    /// </summary>
    /// <remarks>
    /// Regel 3 der Kaskade an echten Daten: Eigentum steht über dem Modulrecht und über der
    /// Rolle. Wer etwas angelegt hat, verliert es nicht durch eine Rollenbeschränkung.
    /// </remarks>
    [Fact]
    public void Der_Eigentuemer_darf_trotz_Leserolle()
    {
        var konto = Konto(SharingMode.Private, eigentuemer: gast);

        using var c = Als(gast, HouseholdRole.ReadOnly);
        c.Transactions.Add(Buchung(konto));
        c.SaveChanges();

        Assert.Single(c.Transactions);
    }

    /// <summary>
    /// Eine Freigabe auf „nichts“ entzieht auch dem Eigentümer sein Konto.
    /// </summary>
    /// <remarks>
    /// Regel 2 schlägt Regel 3. Der Grund, warum <see cref="AccessLevel.None"/> eine Stufe ist
    /// und nicht ihr Fehlen — nur so lässt sich etwas ausdrücklich abgeben.
    /// </remarks>
    [Fact]
    public void Eine_Freigabe_auf_nichts_entzieht_auch_dem_Eigentuemer()
    {
        var konto = Konto(SharingMode.Named, FreigabeFuer(eigner, AccessLevel.None));

        using var c = Als(eigner, HouseholdRole.Owner);
        c.Transactions.Add(Buchung(konto));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    // ── Das Modulrecht ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein Modulrecht beschneidet den Inhaber.
    /// </summary>
    /// <remarks>
    /// Regel 6 an echten Daten, nach unten. Ohne Modulrecht gäbe Regel 7 dem Inhaber
    /// <c>Manage</c>.
    /// </remarks>
    [Fact]
    public void Ein_Modulrecht_beschneidet_den_Inhaber()
    {
        var konto = Konto(SharingMode.Household, eigentuemer: mitglied);
        Modulrecht(eigner, AppModule.Finanzen, AccessLevel.Read);

        using var c = Als(eigner, HouseholdRole.Owner);
        c.Transactions.Add(Buchung(konto));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Ein Modulrecht hebt einen Mitleser.
    /// </summary>
    /// <remarks>
    /// Dieselbe Regel nach oben. Beide Richtungen, weil eine Regel, die nur beschneidet, etwas
    /// anderes wäre als die beschriebene.
    /// </remarks>
    [Fact]
    public void Ein_Modulrecht_hebt_einen_Mitleser()
    {
        var konto = Konto(SharingMode.Household, eigentuemer: mitglied);
        Modulrecht(gast, AppModule.Finanzen, AccessLevel.Write);

        using var c = Als(gast, HouseholdRole.ReadOnly);
        c.Transactions.Add(Buchung(konto));
        c.SaveChanges();

        Assert.Single(c.Transactions);
    }

    // ── Freigaben zu ändern ist mehr als zu schreiben ──────────────────────────────────────

    /// <summary>
    /// Eine Freigabe zu vergeben verlangt Verwalten, nicht bloß Schreiben.
    /// </summary>
    /// <remarks>
    /// Sonst trüge sich jeder ein, der schreiben darf, und die Freigabe wäre keine. Das Mitglied
    /// darf an diesem Haushaltskonto alles ändern — nur nicht, wer es sehen darf.
    /// </remarks>
    [Fact]
    public void Eine_Freigabe_zu_vergeben_verlangt_Verwalten()
    {
        var konto = Konto(SharingMode.Household, eigentuemer: eigner);

        // Gegenprobe: Schreiben darf das Mitglied an diesem Konto sehr wohl.
        using (var schreiben = Als(mitglied, HouseholdRole.Member))
        {
            schreiben.Transactions.Add(Buchung(konto));
            schreiben.SaveChanges();
        }

        using var c = Als(mitglied, HouseholdRole.Member);
        c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = gast });

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Die Freigabestufe eines Kontos umzustellen verlangt ebenfalls Verwalten.
    /// </summary>
    /// <remarks>
    /// Der stillere Weg zum selben Ziel: Wer ein Konto auf „privat“ stellt, nimmt allen anderen
    /// den Zugriff, ohne eine Freigabezeile anzufassen. Dieselbe Felderliste, die das
    /// protokolliert, verlangt hier die Stufe.
    /// </remarks>
    [Fact]
    public void Die_Freigabestufe_umzustellen_verlangt_Verwalten()
    {
        var konto = Konto(SharingMode.Household, eigentuemer: eigner);

        using var c = Als(mitglied, HouseholdRole.Member);
        c.Accounts.Single(k => k.Id == konto).Sharing = SharingMode.Private;

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Der Eigentümer darf beides.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zu den beiden Prüfungen darüber — sonst zeigten sie nur, dass irgendetwas
    /// verboten ist.
    /// </remarks>
    [Fact]
    public void Der_Eigentuemer_darf_Freigaben_aendern()
    {
        var konto = Konto(SharingMode.Household, eigentuemer: eigner);

        using var c = Als(eigner, HouseholdRole.Owner);
        c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = gast });
        c.Accounts.Single(k => k.Id == konto).Sharing = SharingMode.Named;
        c.SaveChanges();

        Assert.Single(c.AccountShares);
    }

    /// <summary>
    /// Modulrechte darf nur der Inhaber setzen.
    /// </summary>
    /// <remarks>
    /// Ein Modulrecht steht unter keiner einzelnen Sache — es gilt für ein ganzes Fachgebiet.
    /// Beide Hälften stehen hier: Das Mitglied darf nicht, der Inhaber darf.
    /// </remarks>
    [Fact]
    public void Modulrechte_darf_nur_der_Inhaber_setzen()
    {
        using (var c = Als(mitglied, HouseholdRole.Member))
        {
            c.ModulePermissions.Add(Recht(mitglied, AppModule.Steuern, AccessLevel.Manage));
            Assert.Throws<RuleViolationException>(() => c.SaveChanges());
        }

        using var inhaber = Als(eigner, HouseholdRole.Owner);
        inhaber.ModulePermissions.Add(Recht(mitglied, AppModule.Steuern, AccessLevel.Manage));
        inhaber.SaveChanges();

        Assert.Single(inhaber.ModulePermissions);
    }

    // ── Wo nicht geprüft wird ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Ohne angemeldeten Benutzer wird nicht geprüft.
    /// </summary>
    /// <remarks>
    /// Einrichtung, Wanderungen und Hintergrunddienste haben keine Rolle und kommen nicht aus
    /// dem Netz. Prüfte der Wächter auch sie, ließe sich der Bestand nicht mehr einrichten — und
    /// eine Anfrage von außen ohne Anmeldung kommt ohnehin nicht durch.
    /// </remarks>
    [Fact]
    public void Ohne_angemeldeten_Benutzer_wird_nicht_geprueft()
    {
        var konto = Konto(SharingMode.Private);

        using var c = Ungeprueft();
        c.Transactions.Add(Buchung(konto));
        c.SaveChanges();

        Assert.Single(c.Transactions.IgnoreQueryFilters());
    }

    /// <summary>
    /// Ein neues Konto anzulegen regiert niemand.
    /// </summary>
    /// <remarks>
    /// Es gibt die Sache ja noch nicht, also kann sie auch nicht über sich bestimmen. Wer
    /// überhaupt schreiben darf, darf ein Konto anlegen — darüber entscheidet die Rolle an der
    /// Schnittstelle, nicht der Wächter.
    /// </remarks>
    [Fact]
    public void Ein_neues_Konto_anzulegen_regiert_niemand()
    {
        using var c = Als(mitglied, HouseholdRole.Member);
        c.Accounts.Add(Neukonto(SharingMode.Private, eigner));
        c.SaveChanges();

        Assert.Single(c.Accounts.IgnoreQueryFilters());
    }

    /// <summary>
    /// Eine Freigabe zu löschen verlangt ebenfalls Verwalten.
    /// </summary>
    /// <remarks>
    /// Die dritte Art, ein Recht zu ändern. Wer eine Freigabe wieder einziehen darf, ohne sie
    /// vergeben zu dürfen, kann jeden anderen aussperren — das wäre dieselbe Macht von der
    /// anderen Seite.
    /// </remarks>
    [Fact]
    public void Eine_Freigabe_zu_loeschen_verlangt_Verwalten()
    {
        var konto = Konto(SharingMode.Household, FreigabeFuer(gast, AccessLevel.Read),
            eigentuemer: eigner);

        using var c = Als(mitglied, HouseholdRole.Member);
        c.AccountShares.Remove(c.AccountShares.Single(f => f.AccountId == konto));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Eine verschobene Freigabe wird am alten Konto geprüft, nicht am neuen.
    /// </summary>
    /// <remarks>
    /// <para>Der Umweg, den die Prüfung auf den Urzustand schließt: Das Mitglied hängt die
    /// Freigabezeile erst an sein eigenes Konto um — dort darf es alles — und löscht sie dann.
    /// Gefragt wird aber nach dem Konto, aus dessen Liste die Zeile verschwindet, und das ist
    /// das alte.</para>
    /// <para>Dass die Zeile beim Löschen ohnehin über ihren Schlüssel entfernt wird und der
    /// umgesetzte Fremdschlüssel nie in die Datenbank kommt, macht es nicht harmloser — es ist
    /// genau der Grund, warum der neue Wert hier nichts zu sagen hat.</para>
    /// </remarks>
    [Fact]
    public void Eine_verschobene_Freigabe_fragt_nach_dem_alten_Konto()
    {
        var fremd = Konto(SharingMode.Household, FreigabeFuer(gast, AccessLevel.Read),
            eigentuemer: eigner);
        var eigenes = Konto(SharingMode.Private, eigentuemer: mitglied);

        using var c = Als(mitglied, HouseholdRole.Member);
        var freigabe = c.AccountShares.Single(f => f.AccountId == fremd);
        freigabe.AccountId = eigenes;
        c.AccountShares.Remove(freigabe);

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Was es nicht gibt, ändert niemand.
    /// </summary>
    /// <remarks>
    /// Eine Buchung an einer Kontonummer, die es nicht gibt. Der Fremdschlüssel fänge das auch
    /// ab — aber erst in der Datenbank und mit einer Meldung über Schlüssel statt über Rechte.
    /// Was der Wächter nicht findet, gilt ihm als nicht erlaubt; die Umkehrung wäre, Unbekanntes
    /// durchzuwinken.
    /// </remarks>
    [Fact]
    public void Was_es_nicht_gibt_aendert_niemand()
    {
        using var c = Als(mitglied, HouseholdRole.Member);
        c.Transactions.Add(Buchung(konto: 999_999));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    // ── Dass die beiden Listen nicht auseinanderlaufen ─────────────────────────────────────

    /// <summary>
    /// Was die Einordnung einer Ressource unterstellt, kennt auch der Wächter.
    /// </summary>
    /// <remarks>
    /// <para>Es gibt zwei Listen: die Einordnung für den Lesefilter und die Regierung für den
    /// Schreibweg. Zwei Listen laufen auseinander — und die Folge wäre eine Zeilenart, die
    /// sichtbar eingeschränkt ist, sich aber ungeprüft ändern lässt.</para>
    /// <para>Beide Hälften stehen hier: Nichts aus der Einordnung fehlt beim Wächter, und was
    /// der Wächter darüber hinaus kennt, ist namentlich genannt — die Freigabeliste selbst, die
    /// im Lesen haushaltsweit ist und im Schreiben nicht.</para>
    /// <para>Die Prüfung hat am 08.12.2026 genau das getan, wofür sie da ist: Die gespeicherte
    /// Auswertung bekam eine Lesebedingung, und die Liste der begründeten Ausnahmen wuchs von
    /// zwei auf drei. Die Begründung stand nicht vorher da — die Prüfung hat sie verlangt.</para>
    /// </remarks>
    [Fact]
    public void Die_beiden_Listen_laufen_nicht_auseinander()
    {
        using var c = db.Context();
        var einordnung = c.Einordnung();

        var ausDerEinordnung = c.Model.GetEntityTypes()
            .Select(t => t.ClrType)
            .Where(t => typeof(IHouseholdOwned).IsAssignableFrom(t))
            .Distinct()
            .Where(t => einordnung.Bedingung(t) is not null)
            .ToList();

        Assert.NotEmpty(ausDerEinordnung);

        // Eingeschränkt sichtbar, aber ungeprüft beim Schreiben — sechs, jede mit Grund:
        //
        //   AuditEntry             schreibt der Kontext selbst, nach der Prüfung. Ein Dienst,
        //                          der Einträge anlegen könnte, wäre das Gegenteil eines
        //                          Protokolls.
        //   DepotStatementPosition liegt zwei Schritte vom Depot entfernt (über den Auszug). Der
        //                          Lesefilter folgt der Kette, der Wächter schlägt nur einen
        //                          Schritt nach. Lesen ist damit eingeschränkt, Schreiben nicht.
        //   MailAccount            seit dem 15.12.2026, und aus demselben Grund wie ReportView:
        //                          Ein Postfach gehört einem Menschen. Ein fremdes ist damit
        //                          unsichtbar, und was der Lesefilter nicht herausgibt, kann
        //                          kein Dienst laden und keiner ändern. Zu regieren gäbe es
        //                          auch nichts: Ein Zugang zum eigenen Postfach ist kein
        //                          Recht am Haushalt, sondern eine Angabe über sich selbst.
        //                          Was daraus ein Vorgang wird, ist danach gemeinsam — und
        //                          dafür gilt die Regierung über die Vorgänge, nicht die
        //                          über das Postfach.
        //   ReportView             gehört seit dem 08.12.2026 einer Person statt dem Haushalt.
        //                          Eine fremde Ansicht ist damit unsichtbar — und was der
        //                          Lesefilter nicht herausgibt, kann kein Dienst laden und
        //                          keiner ändern. Zu regieren gäbe es auch nichts: Eine
        //                          gespeicherte Ansicht trägt kein Recht, sondern eine
        //                          Einstellung ihres Eigners.
        //   Appointment            seit dem 09.12.2026, aus demselben Grund. Ein Termin auf
        //                          „nur für mich“ ist für die anderen nicht vorhanden; ein
        //                          offener gehört dem Haushalt, und dort darf ihn ändern, wer
        //                          schreiben darf. Es gibt keine dritte Lage, die ein Wächter
        //                          zu entscheiden hätte — der Schalter ist eine Einstellung
        //                          seines Eigners und kein Recht. Benannte Freigaben für
        //                          einzelne Termine sind bewusst nicht gebaut; käme eine Liste
        //                          dazu, gehörte der Termin in die Regierung und nicht mehr
        //                          hierher.
        //   TaskMail               seit dem 15.12.2026. Sie hat keinen eigenen Schreibweg: Sie
        //                          entsteht mit ihrem Vorgang in einem Zug und fällt mit ihm
        //                          (Kaskade). Es gibt keine Maske, keinen Endpunkt und keinen
        //                          Dienst, der eine Mail ändert — eine Mail ist eine Tatsache
        //                          und keine Einstellung. Ein Wächter davor regierte über
        //                          etwas, das niemand tun kann. Käme je ein Weg dazu, sie zu
        //                          ändern oder einzeln zu löschen, gehört sie in die Regierung
        //                          und nicht mehr hierher.
        //                          Ihr Lesen folgt dem Vorgang: dieselbe Modulbedingung, eine
        //                          Zeile daneben in der Einordnung.
        //   DocumentMail           seit dem 19.12.2026, und aus demselben Grund wie TaskMail:
        //                          Sie entsteht mit dem Beleg, mit dem sie kam, und fällt mit
        //                          ihm. Es gibt keinen Weg, eine Mail zu ändern. Ihr Lesen
        //                          folgt dem Beleg — abhängig eingeordnet, eine Zeile neben
        //                          den anderen Begleitern des Belegs.
        //   Newsletter             seit dem 29.12.2026, und aus demselben Grund wie MailAccount:
        //                          Der Eintrag gehört dem Besitzer des Postfachs, aus dem er
        //                          stammt — in ihm steht der Betreff einer fremden Mail. Ein
        //                          Mitbewohner sieht ihn nicht, und was der Lesefilter nicht
        //                          herausgibt, kann kein Dienst laden und keiner ändern. Die
        //                          Entscheidung, Post von einem Verteiler zu behalten, ist eine
        //                          Einstellung ihres Eigners und kein Recht über andere.
        //                          Käme je ein Weg dazu, den Verteiler eines anderen zu sehen
        //                          oder abzumelden, gehört er in die Regierung und nicht mehr
        //                          hierher.
        // Die Wartung zählt mit: Sie steht nicht in der Regierung, weil ihr Träger erst in der
        // Zeile steht — eine feste Spalte gibt es für sie nicht. Geprüft wird sie trotzdem, nur
        // über die zweite Liste. Sie hier zu vergessen hieße, eine dritte Ausnahme zu erfinden,
        // wo es keine gibt.
        var geprueft = Zugriffswaechter.Regierte
            .Concat(Zugriffswaechter.NachArtRegierte)
            .ToList();

        Assert.Equal(
            [
                typeof(Appointment), typeof(AuditEntry), typeof(DepotStatementPosition),
                typeof(DocumentMail), typeof(MailAccount), typeof(Newsletter),
                typeof(ReportView), typeof(TaskMail),
            ],
            ausDerEinordnung.Except(geprueft)
                .OrderBy(t => t.Name, StringComparer.Ordinal).ToList());

        // Umgekehrt: haushaltsweit sichtbar, beim Schreiben aber regiert — die neun
        // Freigabelisten. Sie zu ändern ist eine Rechteänderung, sie zu lesen bisher nicht
        // (Entwurf 7.4). Dass alle neun gleich behandelt werden, ist Absicht: Eine Entscheidung
        // zu 7.4 soll eine Stelle betreffen und nicht neun.
        Assert.Equal(
            [
                typeof(AccountShare), typeof(DepotShare), typeof(DocumentShare),
                typeof(EmploymentShare), typeof(LoanShare), typeof(MedicalBillShare),
                typeof(PolicyShare), typeof(PurchaseShare), typeof(VehicleShare),
            ],
            geprueft.Except(ausDerEinordnung)
                .OrderBy(t => t.Name, StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Beide Listen hängen eine Zeile an dieselbe Sache.
    /// </summary>
    /// <remarks>
    /// <para>Die Prüfung darüber fragt, <em>ob</em> eine Zeilenart in beiden Listen steht. Sie
    /// fragt nicht, <em>woran</em> sie dort jeweils hängt — und das ist eine zweite Lücke
    /// derselben Art. Eine Buchung, die beim Lesen dem Konto folgt und beim Schreiben dem
    /// Beleg, wäre in beiden Listen und trotzdem falsch.</para>
    /// <para><b>Gemessen am 08.12.2026, und sie war stumm.</b> Beim Umhängen des Ladestroms
    /// (Entwurf 7.2) wurde probeweise nur der Wächter ans Fahrzeug zurückgehängt, während der
    /// Lesefilter am Arbeitsverhältnis blieb: 1.802 grün, keine einzige Prüfung rot. Wer eine
    /// Stelle umhängt und die andere vergisst, bekam kein Wort darüber.</para>
    /// <para>Haushaltsweite Zeilenarten hängen an nichts und stehen darum nicht zur Frage —
    /// die neun Freigabelisten etwa, die der Wächter regiert und der Lesefilter offen
    /// lässt.</para>
    /// </remarks>
    [Fact]
    public void Beide_Listen_haengen_an_derselben_Sache()
    {
        using var c = db.Context();
        var einordnung = c.Einordnung();

        var geprueft = Zugriffswaechter.Regierte
            .Where(t => einordnung.Eltern(t) is not null)
            .ToList();

        // Ohne diese Schranke spräche die Prüfung auch dann, wenn die Liste leer bliebe.
        Assert.True(geprueft.Count >= 10, $"Nur {geprueft.Count} Zeilenarten — zählt das noch?");

        // Die Namen und nicht die Anzahl: Fällt die Prüfung, soll dastehen, welche auseinander
        // läuft und wohin die beiden Listen jeweils zeigen.
        var auseinander = geprueft
            .Where(t => Zugriffswaechter.Regierung(t)!.Value.Ressource != einordnung.Eltern(t))
            .Select(t => $"{t.Name}: Lesen folgt {einordnung.Eltern(t)!.Name}, "
                + $"Schreiben folgt {Zugriffswaechter.Regierung(t)!.Value.Ressource.Name}")
            .OrderBy(z => z, StringComparer.Ordinal)
            .ToList();

        Assert.Empty(auseinander);
    }

    /// <summary>
    /// Zu jeder regierenden Ressource weiß der Wächter, in welches Fachmodul sie gehört.
    /// </summary>
    /// <remarks>
    /// <para>Seit dem 08.12.2026 steht die Zuordnung in einer Liste statt neunmal als Wort in
    /// der Verzweigung — nur so lässt sich sagen, hinter welchen Modulen überhaupt etwas steht,
    /// und die Rechtetafel braucht das. Der Preis sind zwei Stellen, die auseinanderlaufen
    /// können: Eine neue Ressource bekommt einen Zweig und keinen Eintrag, und der erste
    /// Schreibzugriff auf sie fliegt auseinander.</para>
    /// <para><b>Gefragt wird die Zuordnung selbst und nicht der Wächter bei der Arbeit.</b> Der
    /// erste Versuch rief <c>Stufen</c> mit leerer Kennungsliste auf — und bewies nichts: Ohne
    /// Zeile läuft der Lambda nie, der nachschlägt, und ein fehlender Eintrag fällt nicht auf.
    /// Eine Prüfung, die bei entferntem Eintrag grün bleibt, ist keine.</para>
    /// </remarks>
    [Fact]
    public void Jede_regierende_Ressource_kennt_ihr_Modul()
    {
        var ressourcen = Zugriffswaechter.Regierte
            .Select(art => Zugriffswaechter.Regierung(art)!.Value.Ressource)
            .Distinct()
            .ToList();

        Assert.Equal(15, ressourcen.Count);

        Assert.Empty(ressourcen.Where(r => Zugriffswaechter.Modul(r) is null).Select(r => r.Name));
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    /// <summary>Ein Kontext ohne Rolle — wie Einrichtung und Hintergrunddienste.</summary>
    private FinanzAppDbContext Ungeprueft()
        => db.Context(haushalt, eigner);

    private FinanzAppDbContext Als(int benutzer, HouseholdRole rolle)
        => db.Context(haushalt, benutzer, rolle);

    private int Konto(
        SharingMode freigabe, (int Benutzer, AccessLevel Stufe)? freigabeFuer = null,
        int? eigentuemer = null)
    {
        using var c = Ungeprueft();
        var konto = Neukonto(freigabe, eigentuemer ?? eigner);
        c.Accounts.Add(konto);
        c.SaveChanges();

        if (freigabeFuer is { } f)
        {
            c.AccountShares.Add(new AccountShare
            {
                AccountId = konto.Id, UserId = f.Benutzer, Level = f.Stufe,
            });
            c.SaveChanges();
        }

        return konto.Id;
    }

    private static (int, AccessLevel) FreigabeFuer(int benutzer, AccessLevel stufe)
        => (benutzer, stufe);

    private static Account Neukonto(SharingMode freigabe, int eigentuemer) => new()
    {
        Name = "Prüfkonto",
        ShortName = "Prüf",
        BankName = "Prüfbank",
        Kind = AccountKind.Checking,
        BalanceAsOf = new DateOnly(2026, 1, 1),
        OwnerUserId = eigentuemer,
        Sharing = freigabe,
    };

    private void Modulrecht(int benutzer, AppModule modul, AccessLevel stufe)
    {
        using var c = Ungeprueft();
        c.ModulePermissions.Add(Recht(benutzer, modul, stufe));
        c.SaveChanges();
    }

    private static ModulePermission Recht(int benutzer, AppModule modul, AccessLevel stufe) => new()
    {
        UserId = benutzer, Module = modul, Level = stufe, GrantedAt = new DateTime(2026, 12, 7),
    };

    private static Transaction Buchung(int konto) => new()
    {
        AccountId = konto,
        BookingDate = new DateOnly(2026, 12, 7),
        Payee = "Prüfempfänger",
        Kind = TransactionKind.Expense,
        Amount = -1m,
        CreatedAt = new DateTime(2026, 12, 7),
    };

    private User Benutzer(string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        PasswordHash = "nicht geprüft",
        Role = rolle,
        CreatedAt = new DateTime(2026, 1, 1),
    };
}
