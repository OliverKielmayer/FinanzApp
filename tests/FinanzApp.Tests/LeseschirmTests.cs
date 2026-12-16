using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Dass ein wartender Benutzer sieht, dass gearbeitet wird.
/// </summary>
/// <remarks>
/// <para><b>Der Anlass.</b> Ein Scan mit achtzehn Seiten brauchte vier Minuten, und der
/// Prüfschritt zeigte in dieser Zeit den <em>Erfassungsschritt</em> — den leeren Anfang mit
/// dem Hochladeknopf. Der Ladeblock gab es zwar, aber nur der Weg über den Hochladeknopf
/// schaltete ihn ein. Wer aus dem Vorgang kam, sah eine Seite, auf der nichts passierte, und
/// lud neu. Jedes Neuladen warf den fast fertigen Lauf weg.</para>
/// <para><b>Was hier gemessen wird.</b> Diese Prüfungen lesen den Quelltext des Bildschirms,
/// nicht sein Bild: Das Testprojekt hat keinen Razor-Darsteller. Gemessen wird damit die
/// Reihenfolge im Quelltext und das Vorhandensein der Teile — nicht, wie sie aussehen. Was
/// sie nicht messen können, steht hier, damit niemand sie für mehr hält: ob die Zeit auf dem
/// Schirm wirklich weiterzählt, zeigt nur ein Blick auf die laufende Anwendung.</para>
/// </remarks>
public sealed class LeseschirmTests
{
    private static string Quelle(params string[] weg)
        => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "Bildschirme", .. weg]));

    private static string Scanschirm() => Quelle("Pages", "Scan.razor");

    // ── Der Ladeschirm ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Weg über den abgelegten Beleg schaltet den Leseschritt ein.
    /// </summary>
    /// <remarks>
    /// Die eigentliche Lücke. Ohne diese Zeile steht beim ersten Aufruf der Erfassungsschritt
    /// da und beim Blättern der vorige Beleg mit seinen Werten — beides sieht aus, als sei
    /// nichts passiert.
    /// </remarks>
    [Fact]
    public void Der_Weg_ueber_den_Beleg_zeigt_den_Leseschritt()
    {
        var quelle = Scanschirm();

        var vorbereitet = quelle.IndexOf("step = Step.Analysis;", StringComparison.Ordinal);
        var geholt = quelle.IndexOf("await Api.GetScanReviewAsync", StringComparison.Ordinal);

        Assert.True(vorbereitet > 0, "Der Leseschritt wird auf diesem Weg nie eingeschaltet.");
        Assert.True(
            vorbereitet < geholt,
            "Der Leseschritt muss stehen, bevor gewartet wird — danach ist das Warten vorbei.");
    }

    /// <summary>
    /// Was beim Lesen stehen bleibt, ist nicht der vorige Beleg.
    /// </summary>
    /// <remarks>
    /// Ab Tablet bleibt die Seite stehen und bekommt beim Blättern nur eine andere Nummer.
    /// Ohne das Zurücksetzen stünden minutenlang die Werte des vorigen Belegs da — mit einem
    /// Übernehmen-Knopf darunter, der dann den <em>neuen</em> Beleg meint.
    /// </remarks>
    [Fact]
    public void Der_vorige_Beleg_bleibt_beim_Blaettern_nicht_stehen()
    {
        var quelle = Scanschirm();

        var geleert = quelle.IndexOf("analysis = null;", StringComparison.Ordinal);
        var geholt = quelle.IndexOf("await Api.GetScanReviewAsync", StringComparison.Ordinal);

        Assert.True(geleert > 0, "Die vorige Lesung wird nie geleert.");
        Assert.True(geleert < geholt, "Geleert wird vor dem Warten, nicht danach.");
    }

    /// <summary>
    /// Der Leseschirm zählt die verstrichene Zeit mit.
    /// </summary>
    /// <remarks>
    /// Ein Satz allein steht genauso still da wie eine hängende Seite. Die Zahl, die jede
    /// Sekunde weiterzählt, ist das Einzige auf diesem Schirm, das beweist, dass gearbeitet
    /// wird.
    /// </remarks>
    [Fact]
    public void Der_Leseschirm_zaehlt_die_verstrichene_Zeit()
    {
        var quelle = Scanschirm();

        Assert.Contains("@Dauer", quelle, StringComparison.Ordinal);
        Assert.Contains("TaktStarten();", quelle, StringComparison.Ordinal);
        Assert.Contains("InvokeAsync(StateHasChanged)", quelle, StringComparison.Ordinal);
    }

    /// <summary>
    /// Der Leseschirm sagt, dass Neuladen von vorn beginnt.
    /// </summary>
    /// <remarks>
    /// Die teuerste Handlung, die ein Wartender tun kann — und die naheliegendste. Ohne diesen
    /// Satz ist Neuladen das, was jeder versucht.
    /// </remarks>
    [Fact]
    public void Der_Leseschirm_warnt_vor_dem_Neuladen()
    {
        Assert.Contains("nicht neu laden", Scanschirm(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Der Takt hört auf, wenn das Lesen vorbei ist — auch wenn es schiefging.
    /// </summary>
    /// <remarks>
    /// Ein Takt, der weiterläuft, zeichnet die Seite jede Sekunde neu und zählt eine Zeit,
    /// die nichts mehr misst. Im <c>finally</c> hört er auf, nicht hinter dem Erfolgsfall.
    /// </remarks>
    [Fact]
    public void Der_Takt_hoert_auch_nach_einem_Fehlschlag_auf()
    {
        var quelle = Scanschirm();

        var finallyAb = quelle.IndexOf("finally", StringComparison.Ordinal);
        var beendet = quelle.IndexOf("TaktBeenden();", finallyAb + 1, StringComparison.Ordinal);

        Assert.True(finallyAb > 0, "Es gibt kein finally, in dem der Takt aufhören könnte.");
        Assert.True(
            beendet > finallyAb && beendet - finallyAb < 120,
            "Der Takt muss im finally aufhören — sonst läuft er nach einem Fehlschlag weiter.");
    }

    /// <summary>
    /// Verlässt jemand die Seite mitten im Lesen, hört der Takt ebenfalls auf.
    /// </summary>
    [Fact]
    public void Der_Takt_hoert_auf_wenn_die_Seite_verlassen_wird()
    {
        var quelle = Scanschirm();

        var entsorgt = quelle.IndexOf("public override void Dispose()", StringComparison.Ordinal);

        Assert.True(entsorgt > 0, "Die Seite räumt den Takt beim Verlassen nicht weg.");
        Assert.Contains(
            "TaktBeenden();",
            quelle[entsorgt..],
            StringComparison.Ordinal);
    }

    // ── Der Weg zum neuen Lauf ─────────────────────────────────────────────────────────────

    /// <summary>
    /// „Noch einmal einlesen“ führt auf einen Weg, der wirklich noch einmal liest.
    /// </summary>
    /// <remarks>
    /// Ohne den Zusatz führte der Schalter auf denselben Weg wie jeder andere — und der nimmt
    /// seit dem Zwischenspeicher den aufgehobenen Text. Die Beschriftung verspräche dann
    /// etwas, was nicht passiert, und zwar genau in dem Fall, in dem jemand ihr glauben muss:
    /// wenn er einer gelesenen Zahl nicht traut.
    /// </remarks>
    [Fact]
    public void Noch_einmal_einlesen_fuehrt_auf_einen_neuen_Lauf()
    {
        Assert.Equal("/scannen/42?neu=true", ScanReview.Href("stromvertrag", 42, neu: true));
        Assert.Equal("/scannen/42", ScanReview.Href("stromvertrag", 42));
    }

    /// <summary>
    /// Der gewöhnliche Weg zum Prüfschritt liest nicht neu.
    /// </summary>
    /// <remarks>
    /// Sonst wäre der ganze Zwischenspeicher wirkungslos: Der Weg, den fast jeder nimmt — aus
    /// dem Vorgang, über „Werte übernehmen“ —, ist dieser hier.
    /// </remarks>
    [Fact]
    public void Der_gewoehnliche_Weg_nimmt_den_aufgehobenen_Text()
    {
        Assert.DoesNotContain("neu=", ScanReview.Href("stromrechnung", 7), StringComparison.Ordinal);
    }
    /// <summary>
    /// Der Schalter aus der Adresse kommt beim Aufruf an.
    /// </summary>
    /// <remarks>
    /// Die Kette hat drei Glieder — Adresse, Seite, Aufruf —, und jedes für sich sähe heil
    /// aus, wenn eines fehlte. Was diese Prüfung <em>nicht</em> kann: zeigen, dass Blazor den
    /// Wert wirklich einsetzt. Dafür bräuchte es einen Darsteller, den das Testprojekt nicht
    /// hat. Sie zeigt, dass niemand den Schalter unterwegs gegen eine feste Antwort getauscht
    /// hat — der Fehler, der beim Lesen nicht auffällt, weil beide Wege dieselbe Seite zeigen.
    /// </remarks>
    [Fact]
    public void Der_Schalter_aus_der_Adresse_erreicht_den_Aufruf()
    {
        var quelle = Scanschirm();

        Assert.Contains("NeuAusAdresse is \"true\"", quelle, StringComparison.Ordinal);
        Assert.Contains("GetScanReviewAsync(beleg, neu: Neu)", quelle, StringComparison.Ordinal);
    }
}
