using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Notiz an einer Buchung hat zwei Wege — und darf nur einen Bauplan haben.
/// </summary>
/// <remarks>
/// <para><b>Woher die zwei Wege kommen:</b> Die Detailspalte ist unterhalb von 1760 Pixeln
/// Fensterbreite <c>display: none</c>; darunter zeigt die Seite stattdessen das Sheet. Wer
/// die Notiz nur in die Spalte baut, baut sie fuer ein Fenster, das die wenigsten je
/// aufziehen — genau das war der erste Wurf, und erst der Blick auf den Schirm zeigte es.
/// </para>
/// <para><b>Was hier festgehalten wird:</b> Beide Wege reichen den Baustein durch, keiner
/// baut Feld, Folge oder Knopf noch einmal selbst nach. Ein Nachbau liefe mit der Zeit
/// auseinander, und der erste, der es tut, speichert still nichts.</para>
/// </remarks>
public sealed class NotizbausteinTests
{
    private const string Baustein = "TransactionNote.razor";

    /// <summary>Der Satz, der nur an dieser einen Notiz steht.</summary>
    private const string Folge = "Leer speichern nimmt sie weg";

    /// <summary>Woran ein Notizfeld dieser Art zu erkennen ist.</summary>
    private static readonly string[] Merkmale = [Folge, "maxlength=\"500\"", ">Notiz</label>"];

    private static string Wurzel => Path.Combine(AppContext.BaseDirectory, "Bildschirme");

    private static IEnumerable<(string Name, string Text)> Schirme()
        => Directory.GetFiles(Wurzel, "*.razor", SearchOption.AllDirectories)
            .Select(p => (Path.GetFileName(p), File.ReadAllText(p)));

    [Fact]
    public void Den_Baustein_gibt_es()
    {
        Assert.Contains(Schirme(), s => s.Name == Baustein);
    }

    /// <summary>
    /// Beide Wege zur Buchung reichen den Baustein durch.
    /// </summary>
    [Theory]
    [InlineData("TransactionDetail.razor")]
    [InlineData("CategorySheet.razor")]
    public void Beide_Wege_reichen_den_Baustein_durch(string schirm)
    {
        var text = Schirme().Single(s => s.Name == schirm).Text;

        Assert.Contains("<TransactionNote", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die drei Merkmale eines Notizfeldes traegt der Baustein selbst.
    /// </summary>
    /// <remarks>
    /// Der Mindestfang. Ohne ihn suchten die beiden Pruefungen darunter eines Tages nach
    /// etwas, das es nicht mehr gibt, und blieben still gruen.
    /// </remarks>
    [Fact]
    public void Der_Baustein_traegt_alle_Merkmale()
    {
        var text = Schirme().Single(s => s.Name == Baustein).Text;

        Assert.All(Merkmale, m => Assert.Contains(m, text, StringComparison.Ordinal));
    }

    /// <summary>
    /// Die Folgezeile steht nur im Baustein — im ganzen Haus.
    /// </summary>
    /// <remarks>
    /// Das weite Netz: Es faengt eine abgeschriebene Fassung, egal auf welchem Schirm sie
    /// auftaucht. Die beiden anderen Merkmale taugen dafuer nicht — ein Notizfeld und eine
    /// Laengengrenze von fuenfhundert Zeichen gibt es anderswo voellig zu Recht.
    /// </remarks>
    [Fact]
    public void Die_Folgezeile_steht_nur_im_Baustein()
    {
        var anderswo = Schirme()
            .Where(s => s.Name != Baustein && s.Text.Contains(Folge, StringComparison.Ordinal))
            .Select(s => s.Name)
            .ToList();

        Assert.True(
            anderswo.Count == 0,
            "Diese Schirme tragen die Folgezeile selbst: " + string.Join(", ", anderswo));
    }

    /// <summary>
    /// Die beiden Wirte bauen gar kein Notizfeld nach.
    /// </summary>
    /// <remarks>
    /// Das enge Netz, und das schaerfere: Hier ist jedes der drei Merkmale ein Verstoss,
    /// denn diese beiden Schirme zeigen eine Kontobuchung und sonst nichts. Ein Feld hier
    /// waere das zweite fuer dieselbe Zeile.
    /// </remarks>
    [Theory]
    [InlineData("TransactionDetail.razor")]
    [InlineData("CategorySheet.razor")]
    public void Kein_Wirt_baut_das_Feld_selbst_nach(string schirm)
    {
        var text = Schirme().Single(s => s.Name == schirm).Text;

        Assert.All(Merkmale, m => Assert.DoesNotContain(m, text, StringComparison.Ordinal));
    }

    /// <summary>
    /// Die Kennung des Feldes wird erzeugt, nicht festgeschrieben.
    /// </summary>
    /// <remarks>
    /// Die Detailspalte ist unterhalb von 1760 Pixeln nur ausgeblendet und steht weiter im
    /// DOM. Eine feste Kennung gaebe es dann zweimal, und die Beschriftung des sichtbaren
    /// Feldes zeigte auf das unsichtbare.
    /// </remarks>
    [Fact]
    public void Die_Kennung_des_Feldes_ist_je_Baustein_eigen()
    {
        var text = Schirme().Single(s => s.Name == Baustein).Text;

        Assert.DoesNotMatch(new Regex(@"id=""tx-notiz"""), text);
        Assert.Matches(new Regex(@"id=""@\w+"""), text);
        Assert.Contains("Guid.NewGuid()", text, StringComparison.Ordinal);
    }
}
