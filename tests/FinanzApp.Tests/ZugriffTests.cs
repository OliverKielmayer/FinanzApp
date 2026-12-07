using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Die Kaskade: Welche Regel gewinnt, und in welcher Reihenfolge?
/// </summary>
/// <remarks>
/// <para>Sieben Regeln, von speziell nach allgemein; die erste zutreffende gewinnt. Eine Prüfung,
/// die bloß „Eigner darf alles“ festhielte, wäre hier wertlos — fast jede Lage trifft mehrere
/// Regeln, und richtig ist die Antwort nur, wenn die <em>richtige</em> zuerst greift.</para>
/// <para><b>Darum ist jede Prüfung so gebaut, dass die nächste Regel etwas anderes sagen
/// würde.</b> In jeder Bemerkung steht, was. Wer eine Regel entfernt oder verschiebt, macht
/// genau die Prüfungen rot, die auf ihr stehen — nachgemessen, nicht gehofft.</para>
/// </remarks>
public class ZugriffTests
{
    // ── Regel 1: fremder Haushalt ──────────────────────────────────────────────────────────

    /// <summary>
    /// Wer nicht zum Haushalt gehört, bekommt nichts — auch nicht mit Freigabe und Eigentum.
    /// </summary>
    /// <remarks>
    /// Die Lage ist sonst so günstig wie möglich: eigene Sache, Freigabe auf <c>Manage</c>,
    /// Modulrecht auf <c>Manage</c>, Rolle <c>Owner</c>. Ohne Regel 1 gäbe Regel 2
    /// <c>Manage</c>. Dass sie <em>vor</em> der Freigabe steht, ist der Punkt: Eine Freigabe aus
    /// einem fremden Haushalt darf nie zum Zug kommen.
    /// </remarks>
    [Fact]
    public void Regel1_Ein_Fremder_bekommt_nichts()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            imHaushalt: false,
            freigabe: AccessLevel.Manage,
            eigentuemer: true,
            modulrecht: AccessLevel.Manage,
            rolle: HouseholdRole.Owner));

        Assert.Equal(AccessLevel.None, stufe);
    }

    // ── Regel 2: die ausdrückliche Freigabe ────────────────────────────────────────────────

    /// <summary>
    /// Eine Freigabe auf <c>None</c> entzieht dem Eigner seine eigene Sache.
    /// </summary>
    /// <remarks>
    /// Der Grund, warum <c>None</c> eine Stufe ist und nicht ihr Fehlen. Ohne Regel 2 gäbe
    /// Regel 3 <c>Manage</c> — er ist ja der Eigentümer.
    /// </remarks>
    [Fact]
    public void Regel2_Eine_Freigabe_auf_Nichts_entzieht_auch_dem_Eigner()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            freigabe: AccessLevel.None,
            eigentuemer: true,
            rolle: HouseholdRole.Owner));

        Assert.Equal(AccessLevel.None, stufe);
    }

    /// <summary>
    /// Eine Freigabe gibt einem Mitleser Schreibrecht an genau einer Sache.
    /// </summary>
    /// <remarks>
    /// Die Gegenrichtung zur Prüfung darüber. Die Sache steht auf „privat“ und gehört ihm nicht;
    /// ohne Regel 2 gäbe Regel 4 <c>None</c>. Dass die Freigabe über der Privatheit steht, ist
    /// gewollt: Privat heißt „niemand automatisch“, nicht „niemand“.
    /// </remarks>
    [Fact]
    public void Regel2_Eine_Freigabe_hebt_einen_Mitleser_ueber_seine_Rolle()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            freigabe: AccessLevel.Write,
            stufe: SharingMode.Private,
            rolle: HouseholdRole.ReadOnly));

        Assert.Equal(AccessLevel.Write, stufe);
    }

    // ── Regel 3: Eigentum ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Eigentum schlägt das Modulrecht.
    /// </summary>
    /// <remarks>
    /// Die Sache ist privat, das Modulrecht steht auf <c>Read</c>, die Rolle ist <c>ReadOnly</c>
    /// — nichts davon spricht für <c>Manage</c>. Ohne Regel 3 gäbe Regel 4 <c>None</c>. Wer
    /// etwas angelegt hat, verliert es nicht durch eine Modulbeschränkung.
    /// </remarks>
    [Fact]
    public void Regel3_Dem_Eigentuemer_nimmt_keine_Modulsperre_seine_Sache()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            eigentuemer: true,
            stufe: SharingMode.Private,
            modulrecht: AccessLevel.Read,
            rolle: HouseholdRole.ReadOnly));

        Assert.Equal(AccessLevel.Manage, stufe);
    }

    // ── Regel 4: privat ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Privat heißt: nicht einmal für den Eigner des Haushalts.
    /// </summary>
    /// <remarks>
    /// Modulrecht <c>Manage</c>, Rolle <c>Owner</c> — ohne Regel 4 gäbe Regel 6 <c>Manage</c>.
    /// Dass eine Rolle allein nicht an eine private Sache kommt, ist die ganze Zusage, die das
    /// Wort „privat“ macht.
    /// </remarks>
    [Fact]
    public void Regel4_An_eine_private_Sache_kommt_auch_der_Eigner_nicht()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            stufe: SharingMode.Private,
            modulrecht: AccessLevel.Manage,
            rolle: HouseholdRole.Owner));

        Assert.Equal(AccessLevel.None, stufe);
    }

    // ── Regel 5: namentlich, aber nicht benannt ────────────────────────────────────────────

    /// <summary>
    /// Namentlich freigegeben und nicht benannt heißt: nichts.
    /// </summary>
    /// <remarks>
    /// Hätte eine Freigabe für diesen Benutzer bestanden, hätte Regel 2 längst gegriffen. Also
    /// steht er nicht in der Liste. Ohne Regel 5 gäbe Regel 6 <c>Manage</c>.
    /// </remarks>
    [Fact]
    public void Regel5_Wer_nicht_in_der_Liste_steht_bekommt_nichts()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            stufe: SharingMode.Named,
            modulrecht: AccessLevel.Manage,
            rolle: HouseholdRole.Owner));

        Assert.Equal(AccessLevel.None, stufe);
    }

    // ── Regel 6: das Modulrecht ────────────────────────────────────────────────────────────

    /// <summary>
    /// Das Modulrecht beschneidet den Eigner.
    /// </summary>
    /// <remarks>
    /// Ohne Regel 6 gäbe Regel 7 <c>Manage</c>. Das Modulrecht wirkt also nach unten.
    /// </remarks>
    [Fact]
    public void Regel6_Ein_Modulrecht_wirkt_nach_unten()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            modulrecht: AccessLevel.Read,
            rolle: HouseholdRole.Owner));

        Assert.Equal(AccessLevel.Read, stufe);
    }

    /// <summary>
    /// Das Modulrecht hebt einen Mitleser.
    /// </summary>
    /// <remarks>
    /// Die Gegenrichtung. Ohne Regel 6 gäbe Regel 7 <c>Read</c>. Beide Richtungen stehen hier,
    /// weil eine Regel, die nur beschneidet, etwas anderes wäre als die beschriebene.
    /// </remarks>
    [Fact]
    public void Regel6_Ein_Modulrecht_wirkt_auch_nach_oben()
    {
        var stufe = Zugriff.Aufloesen(Lage(
            modulrecht: AccessLevel.Write,
            rolle: HouseholdRole.ReadOnly));

        Assert.Equal(AccessLevel.Write, stufe);
    }

    // ── Regel 7: die Rolle ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Greift sonst nichts, entscheidet die Rolle.
    /// </summary>
    /// <remarks>
    /// Haushaltsweite Sache, keine Freigabe, kein Eigentum, kein Modulrecht — der häufigste Fall
    /// überhaupt.
    /// </remarks>
    [Theory]
    [InlineData(HouseholdRole.Owner, AccessLevel.Manage)]
    [InlineData(HouseholdRole.Member, AccessLevel.Write)]
    [InlineData(HouseholdRole.ReadOnly, AccessLevel.Read)]
    public void Regel7_Sonst_entscheidet_die_Rolle(HouseholdRole rolle, AccessLevel erwartet)
        => Assert.Equal(erwartet, Zugriff.Aufloesen(Lage(rolle: rolle)));

    /// <summary>
    /// Eine Rolle, die es noch nicht gab, darf nichts.
    /// </summary>
    /// <remarks>
    /// Zeigt die Anwendung nach einer neuen Rolle zu wenig, fällt es sofort auf. Zeigte sie zu
    /// viel, fiele es niemandem auf — das ist der Grund für diese Richtung.
    /// </remarks>
    [Fact]
    public void Regel7_Eine_unbekannte_Rolle_darf_nichts()
        => Assert.Equal(AccessLevel.None, Zugriff.Aufloesen(Lage(rolle: (HouseholdRole)99)));

    // ── Die Stufen selbst ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Stufen sind aufsteigend.
    /// </summary>
    /// <remarks>
    /// Jede Prüfung im Betrieb wird <c>stufe >= AccessLevel.Write</c> fragen. Dreht jemand die
    /// Zahlenwerte, kippt damit jede einzelne davon — lautlos.
    /// </remarks>
    [Fact]
    public void Die_Stufen_sind_aufsteigend()
    {
        Assert.True(AccessLevel.None < AccessLevel.Read);
        Assert.True(AccessLevel.Read < AccessLevel.Write);
        Assert.True(AccessLevel.Write < AccessLevel.Manage);
    }

    // ── Der Übergang aus den vorhandenen Aufzählungen ──────────────────────────────────────

    /// <summary>
    /// Ein Gemeinschaftskonto verhält sich im Zugriff wie ein namentliches.
    /// </summary>
    /// <remarks>
    /// <c>Shared</c> ist eine Aussage über das Einzahlungssoll, keine über den Zugriff — genau so
    /// steht es seit jeher im Abfragefilter. Hier ist es als Satz festgehalten statt als
    /// Nebenwirkung. Ob die beiden Begriffe auseinandergezogen werden, ist noch offen.
    /// </remarks>
    [Theory]
    [InlineData(AccountSharing.Household, SharingMode.Household)]
    [InlineData(AccountSharing.Private, SharingMode.Private)]
    [InlineData(AccountSharing.Named, SharingMode.Named)]
    [InlineData(AccountSharing.Shared, SharingMode.Named)]
    public void Ein_Konto_findet_seine_Zugriffsdimension(AccountSharing sharing, SharingMode erwartet)
        => Assert.Equal(erwartet, Zugriff.Modus(sharing));

    /// <summary>
    /// Ein Beleg kennt heute nur zwei Dimensionen.
    /// </summary>
    /// <remarks>
    /// Eine namentliche Freigabe für Belege gibt es noch nicht — die Liste dazu kommt mit
    /// Stufe 5.
    /// </remarks>
    [Theory]
    [InlineData(DocumentSharing.Household, SharingMode.Household)]
    [InlineData(DocumentSharing.Private, SharingMode.Private)]
    public void Ein_Beleg_findet_seine_Zugriffsdimension(DocumentSharing sharing, SharingMode erwartet)
        => Assert.Equal(erwartet, Zugriff.Modus(sharing));

    /// <summary>
    /// Ein Freigabewert, den es noch nicht gab, gilt als privat.
    /// </summary>
    /// <remarks>
    /// Beide Übergänge in einer Prüfung. Ein neuer Wert, der versehentlich alles öffnete, wäre
    /// der teurere Fehler — und der stillere.
    /// </remarks>
    [Fact]
    public void Ein_unbekannter_Freigabewert_gilt_als_privat()
    {
        Assert.Equal(SharingMode.Private, Zugriff.Modus((AccountSharing)99));
        Assert.Equal(SharingMode.Private, Zugriff.Modus((DocumentSharing)99));
    }

    // ── Handreichung ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Eine Lage, in der nur das benannt ist, worauf es in der jeweiligen Prüfung ankommt.
    /// </summary>
    /// <remarks>
    /// Die Vorgaben sind der harmloseste Fall: im Haushalt, keine Freigabe, kein Eigentum,
    /// haushaltsweit, kein Modulrecht, gewöhnliches Mitglied. Was eine Prüfung nicht nennt,
    /// spielt in ihr keine Rolle — das soll man ihr ansehen.
    /// </remarks>
    private static Zugriffslage Lage(
        bool imHaushalt = true,
        AccessLevel? freigabe = null,
        bool eigentuemer = false,
        SharingMode stufe = SharingMode.Household,
        AccessLevel? modulrecht = null,
        HouseholdRole rolle = HouseholdRole.Member) => new()
    {
        ImHaushalt = imHaushalt,
        Freigabe = freigabe,
        IstEigentuemer = eigentuemer,
        Freigabestufe = stufe,
        Modulrecht = modulrecht,
        Rolle = rolle,
    };
}
