namespace FinanzApp.Tests;

/// <summary>
/// „Holen und übernehmen“ — der eine Druck, der abruft, bucht und den Stand setzt.
/// </summary>
/// <remarks>
/// <para>Diese Prüfungen lesen den Schirm, weil die drei Schritte dort zusammengebunden
/// werden und nicht im Dienst. Jeder einzelne ist anderswo geprüft; hier geht es allein um
/// ihre <em>Reihenfolge</em> und darum, was gebucht wird.</para>
/// <para><b>Woran das hängt:</b> Ein Kontrollpunkt hält neben dem Stand der Bank fest, was
/// die Anwendung für denselben Tag rechnet, und friert beides ein. Steht er vor der Buchung,
/// fehlen der gerechneten Seite genau die Sätze, die der Abruf gerade bringt — die Differenz
/// wäre groß, falsch und bliebe stehen. Das ist kein Schönheitsfehler: Es ist derselbe
/// Tagesgrenzen-Fehler, der den alten Saldenabruf gekostet hat.</para>
/// </remarks>
public sealed class UmsatzUebernahmeTests
{
    private static string Schirm()
        => Quelltext.Datei("src", "FinanzApp.Client", "Pages", "Accounts.razor");

    private static string Uebernahme() => Quelltext.Rumpf(Schirm(), "RunStatementTakeover");

    [Fact]
    public void Der_Kontrollpunkt_steht_hinter_der_Buchung()
    {
        var rumpf = Uebernahme();

        var gebucht = rumpf.IndexOf("CommitImportAsync", StringComparison.Ordinal);
        var stand = rumpf.IndexOf("AddBalanceCheckpointAsync", StringComparison.Ordinal);

        Assert.True(gebucht >= 0, "Der Zug bucht gar nicht.");
        Assert.True(stand >= 0, "Der Zug setzt keinen Kontrollpunkt.");
        Assert.True(
            gebucht < stand,
            "Der Kontrollpunkt wird vor der Buchung gesetzt. Dann fehlen der gerechneten "
            + "Seite die Sätze, die derselbe Abruf gerade bringt, und die eingefrorene "
            + "Differenz ist falsch.");
    }

    /// <summary>
    /// Gebucht wird, was die Dublettenprüfung neu nennt — und sonst nichts.
    /// </summary>
    /// <remarks>
    /// Die zweite Hälfte ist die wichtigere. „Enthält <c>New</c>“ allein stimmte auch noch,
    /// wenn jemand ein <c>|| Duplicate</c> danebenschriebe — und dann buchte der eine Druck
    /// stillschweigend Sätze doppelt, die der Schirm sonst zur Entscheidung vorlegt.
    /// </remarks>
    [Fact]
    public void Gebucht_wird_nur_was_die_Pruefung_neu_nennt()
    {
        var rumpf = Uebernahme();

        Assert.Contains("ImportRowState.New", rumpf, StringComparison.Ordinal);

        foreach (var anderer in new[] { "Existing", "Duplicate", "Error" })
        {
            Assert.DoesNotContain("ImportRowState." + anderer, rumpf, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Ohne einen einzigen neuen Satz endet der Zug trotzdem am Kontrollpunkt.
    /// </summary>
    /// <remarks>
    /// Der Stand der Bank ist auch dann eine Feststellung, wenn sich nichts bewegt hat —
    /// und gerade dann ist er die Bestätigung, dass die Rechnung stimmt. Läge er im Zweig
    /// für „es gab Neues“, bliebe der Kontostand bei jedem ruhigen Abruf stehen.
    /// </remarks>
    [Fact]
    public void Ohne_neue_Saetze_endet_der_Zug_am_Kontrollpunkt()
    {
        var zeilen = File.ReadAllLines(Schirm());

        var ab = Array.FindIndex(
            zeilen, z => z.Contains("if (neue.Count > 0)", StringComparison.Ordinal));

        Assert.True(ab >= 0, "Die Entscheidung über die neuen Sätze fehlt.");

        var block = string.Join("\n", Quelltext.Block(zeilen, ab));

        Assert.DoesNotContain("AddBalanceCheckpointAsync", block, StringComparison.Ordinal);
    }

    /// <summary>Der zweite Weg bleibt, was er war: schauen, dann entscheiden.</summary>
    [Fact]
    public void Der_Vorschauweg_endet_weiter_in_der_Vorschau()
    {
        var rumpf = Quelltext.Rumpf(Schirm(), "RunStatementFetch");

        Assert.Contains("\"/import\"", rumpf, StringComparison.Ordinal);
        Assert.DoesNotContain("CommitImportAsync", rumpf, StringComparison.Ordinal);
    }

    /// <summary>
    /// Was am Abruffeld steht, muss für beide Knöpfe stimmen.
    /// </summary>
    /// <remarks>
    /// Die Zeile versprach „Ändert nichts am Konto“, und das war wahr, solange der Abruf in
    /// der Vorschau endete. Neben einem Knopf, der bucht, wäre derselbe Satz eine Unwahrheit
    /// an der Stelle, an der jemand gerade seine PIN eintippt.
    /// </remarks>
    [Fact]
    public void Die_Zusage_am_Abruffeld_verspricht_nichts_Falsches()
    {
        var schirm = File.ReadAllText(Schirm());

        if (!schirm.Contains("RunStatementTakeover", StringComparison.Ordinal))
        {
            return;
        }

        Assert.DoesNotContain("Ändert nichts am Konto", schirm, StringComparison.Ordinal);
    }
}
