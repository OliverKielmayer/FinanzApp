using System.Runtime.CompilerServices;
using FinanzApp.Api.Infrastructure;

namespace FinanzApp.Tests;

/// <summary>
/// Was das Labor von draußen trennt — und was den Betrieb vom Labor.
/// </summary>
/// <remarks>
/// <para><b>Warum eine Prüfung auf eine Textdatei.</b> Die Trennung des Labors steht nicht
/// in C#, sondern in <c>docker-compose.labor.yml</c>: Dort sind Bank, Postausgang und die
/// Claude-Schnittstelle auf leere Werte festgenagelt, nicht auf <c>${...}</c>. Genau das ist
/// der Unterschied zwischen „ist gerade aus“ und „kann nicht an“ — und genau das ist die
/// Zeile, die jemand später bequem machen will, weil im Labor ja mal etwas zu testen
/// wäre.</para>
/// <para>Diese Prüfung hält die Zeile fest. Sie misst nicht, ob die Anwendung läuft; sie
/// misst, dass niemand den Riegel durch einen Schalter ersetzt hat.</para>
/// <para><b>Was hier nicht geprüft wird:</b> dass <c>/api/instanz</c> vor der Rückfallregel
/// steht und JSON statt der Startseite liefert. Dafür bräuchte es einen Testserver, den
/// dieses Projekt nicht hat. Das ist beim Ausliefern mit einem Abruf zu sehen — und es ist
/// ehrlicher, das hier zu sagen, als eine Prüfung zu bauen, die etwas anderes misst.</para>
/// </remarks>
public sealed class LaborAufstellungTests
{
    /// <summary>
    /// Im Betrieb steht kein Band.
    /// </summary>
    /// <remarks>
    /// Die Voreinstellung ist die Sicherheitseigenschaft: Trüge sie einen Namen, stünde das
    /// Band überall — und ein Band, das immer da ist, liest niemand mehr. Dann wäre es auch
    /// im Labor wirkungslos.
    /// </remarks>
    [Fact]
    public void Ohne_Angabe_traegt_eine_Aufstellung_keinen_Namen()
        => Assert.Equal(string.Empty, new OperationOptions().InstanceLabel);

    /// <summary>
    /// Die Wege nach draußen stehen im Labor fest und nicht als Einstellung.
    /// </summary>
    [Theory]
    [InlineData("Bankzugang__ProductId", "Ein Labor, das die Bank anrufen kann, ruft sie an.")]
    [InlineData("Mail__User", "Ein Labor, das Mail verschicken kann, verschickt eine.")]
    [InlineData("Mail__Password", "Dasselbe von der anderen Seite.")]
    [InlineData("Claude__ApiKey", "Im Labor liegen Kopien echter Belege.")]
    public void Das_Labor_haelt_den_Weg_nach_draussen_leer(string schluessel, string warum)
    {
        var zeile = Zeile(schluessel);

        Assert.True(
            zeile.EndsWith("\"\"", StringComparison.Ordinal),
            $"{schluessel} muss im Labor fest leer stehen, nicht aus der Umgebung kommen. "
            + $"{warum} Gefunden: {zeile}");
    }

    /// <summary>Und die beiden Schalter, die ausdrücklich „false“ tragen müssen.</summary>
    [Theory]
    [InlineData("Claude__Enabled")]
    [InlineData("Sprachmodell__Enabled")]
    public void Das_Labor_haelt_den_Schalter_aus(string schluessel)
    {
        var zeile = Zeile(schluessel);

        Assert.True(
            zeile.EndsWith("\"false\"", StringComparison.Ordinal),
            $"{schluessel} muss im Labor fest auf false stehen. Gefunden: {zeile}");
    }

    /// <summary>
    /// Das Labor steht nur auf diesem Rechner.
    /// </summary>
    /// <remarks>
    /// Der Betrieb horcht auf allen Schnittstellen, damit das Telefon im Tunnel herankommt.
    /// Das Labor trägt Kopien derselben Unterlagen und hat keinen solchen Grund. Was nicht
    /// erreichbar ist, muss auch nicht abgesichert werden.
    /// </remarks>
    [Fact]
    public void Das_Labor_horcht_nur_auf_diesem_Rechner()
        => Assert.Contains("127.0.0.1:", Aufstellung(), StringComparison.Ordinal);

    /// <summary>
    /// Im Labor läuft kein Ordnerdienst.
    /// </summary>
    /// <remarks>
    /// Er würde den echten Scaneingang leerräumen — dieselben Dateien, die der Betrieb
    /// gerade holen will. Zwei Dienste auf einem Eingang heißt: Wer zuerst kommt, nimmt ihn
    /// mit, und der andere findet nichts.
    /// </remarks>
    [Fact]
    public void Das_Labor_raeumt_den_Scaneingang_nicht_leer()
    {
        // Über den Anweisungen, nicht über der Datei: Der Kopf dieser Aufstellung erklärt in
        // Worten, warum es hier keinen Ordnerdienst gibt — und eine Prüfung, die den ganzen
        // Text durchsucht, fällt über die eigene Begründung. Sie hätte dann an einer
        // Formulierung gehangen und nicht am Bau.
        var anweisungen = OhneKommentare();

        Assert.DoesNotContain("ordnerdienst", anweisungen, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("scaneingang", anweisungen, StringComparison.OrdinalIgnoreCase);
    }

    // ── Gerüst ─────────────────────────────────────────────────────────────────────────────

    private static string Zeile(string schluessel)
    {
        var treffer = Aufstellung()
            .Split('\n')
            .Select(z => z.TrimEnd('\r').Trim())
            .Where(z => z.StartsWith(schluessel + ":", StringComparison.Ordinal))
            .ToList();

        Assert.True(treffer.Count == 1,
            $"{schluessel} steht {treffer.Count}-mal in docker-compose.labor.yml, erwartet genau einmal.");

        return treffer[0];
    }

    /// <summary>Die Aufstellung ohne ihre Kommentarzeilen.</summary>
    private static string OhneKommentare()
        => string.Join('\n', Aufstellung()
            .Split('\n')
            .Select(z => z.TrimEnd('\r'))
            .Where(z => !z.TrimStart().StartsWith('#')));

    private static string Aufstellung()
        => File.ReadAllText(Path.Combine(Wurzel(), "docker-compose.labor.yml"));

    /// <summary>Von dieser Quelldatei aufwärts, bis die Projektmappe dasteht.</summary>
    /// <remarks>
    /// <b>Nicht von der Testausgabe.</b> Die liegt hier nicht unter dem Projekt: Gebaut wird
    /// mit einem eigenen <c>BaseOutputPath</c> im Arbeitsordner, damit ein Testlauf die
    /// laufende Anwendung des Nutzers nicht abschießt. Ein Aufwärtsweg von dort fände die
    /// Projektmappe nie — und die Prüfung wäre rot bei dem, der so baut, und grün bei
    /// allen anderen. <c>CallerFilePath</c> füllt der Übersetzer mit dem Pfad dieser Datei;
    /// der liegt immer im Verzeichnisbaum.
    /// </remarks>
    private static string Wurzel([CallerFilePath] string hier = "")
    {
        var ordner = new DirectoryInfo(Path.GetDirectoryName(hier)!);

        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "FinanzApp.sln")))
        {
            ordner = ordner.Parent;
        }

        Assert.True(ordner is not null, $"FinanzApp.sln oberhalb von {hier} nicht gefunden.");
        return ordner!.FullName;
    }
}
