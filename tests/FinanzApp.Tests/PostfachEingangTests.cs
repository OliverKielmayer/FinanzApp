using FinanzApp.Client.Components;

namespace FinanzApp.Tests;

/// <summary>
/// Was nach einer Änderung an den Konten auf dem Schirm steht.
/// </summary>
/// <remarks>
/// Am 19.12.2026 gemeldet: „Wenn ich den Ordner in der App ändere, wird der Posteingang
/// nicht aktualisiert." Er wurde sehr wohl neu geholt — nur steht, solange die Verwaltung
/// offen ist, der Eingang gar nicht auf dem Schirm. Von außen sah es aus, als sei das
/// Speichern wirkungslos.
/// </remarks>
public class PostfachEingangTests
{
    [Fact]
    public void Nach_dem_Speichern_geht_es_zurueck_zum_Eingang()
        => Assert.True(MailAccountChange.Saved.BackToInbox());

    [Fact]
    public void Nach_dem_Loeschen_geht_es_zurueck_zum_Eingang()
        => Assert.True(MailAccountChange.Deleted.BackToInbox());

    [Fact]
    public void Nach_dem_Pruefen_bleibt_die_Verwaltung_stehen()
        => Assert.False(MailAccountChange.Probed.BackToInbox());

    /// <summary>
    /// Die Regel darf nicht bloß geprüft, sie muss auch angewandt werden.
    /// </summary>
    /// <remarks>
    /// Ohne diese Zusage bliebe eine Regel übrig, die in drei grünen Prüfungen das Richtige
    /// sagt, während die Seite daneben weiter nach eigenem Gutdünken verfährt.
    /// </remarks>
    [Fact]
    public void Die_Seite_wendet_die_gepruefte_Regel_an()
    {
        var rumpf = Quelltext.Rumpf(
            Quelltext.Datei("src", "FinanzApp.Client", "Pages", "Postfach.razor"),
            "NachAenderungAsync");

        Assert.Contains("BackToInbox()", rumpf, StringComparison.Ordinal);
        Assert.Contains("verwalten = false;", rumpf, StringComparison.Ordinal);
        Assert.Contains("ReloadAsync()", rumpf, StringComparison.Ordinal);
    }

    /// <summary>
    /// Jeder Auslöser meldet seinen eigenen Grund — keine zwei denselben.
    /// </summary>
    /// <remarks>
    /// Die drei Rufe sind im Quelltext wortgleich. Genau daran ist beim Bauen fast ein
    /// Fehler entstanden: Eine Ersetzung über den Text hätte dreimal denselben Grund
    /// eingetragen, und „Prüfen" hätte wieder aus der Verwaltung geworfen.
    /// </remarks>
    [Fact]
    public void Jeder_Ausloeser_meldet_seinen_eigenen_Grund()
    {
        var datei = Quelltext.Datei(
            "src", "FinanzApp.Client", "Components", "Kontenverwaltung.razor");

        var gemeldet = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (methode, erwartet) in new[]
                 {
                     ("SpeichernAsync", nameof(MailAccountChange.Saved)),
                     ("LoeschenAsync", nameof(MailAccountChange.Deleted)),
                     ("ProbeAsync", nameof(MailAccountChange.Probed)),
                 })
        {
            var rumpf = Quelltext.Rumpf(datei, methode);
            Assert.Contains(
                $"OnChanged.InvokeAsync(MailAccountChange.{erwartet})",
                rumpf,
                StringComparison.Ordinal);
            gemeldet[methode] = erwartet;
        }

        Assert.Equal(3, gemeldet.Values.Distinct(StringComparer.Ordinal).Count());
    }
}
