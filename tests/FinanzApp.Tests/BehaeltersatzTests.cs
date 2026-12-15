using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jedes Dockerfile holt sich die Projektdateien, die sein Projekt braucht.
/// </summary>
/// <remarks>
/// <para><b>Anlass: 15.12.2026.</b> Ein neues Projekt kam dazu, die Mappe baute, alle
/// Prüfungen liefen grün — und das Abbild scheiterte. Die Dockerfiles zählen ihre
/// Projektdateien einzeln auf und stellen damit wieder her; danach veröffentlichen sie mit
/// <c>--no-restore</c>. Ein Verweis, der in dieser Aufzählung fehlt, ist beim
/// Veröffentlichen nicht wiederhergestellt, und der Bau bricht ab.</para>
/// <para>Das ist genau die Art Fehler, die kein örtlicher Bau findet: Dort liegt alles schon
/// da. Gemerkt hat ihn das Bereitstellen — also eine Minute, nachdem der Stand gepusht war.
/// Eine Aufzählung von Hand neben einer Wahrheit im Projektbaum läuft auseinander; hier
/// werden beide nebeneinandergelegt.</para>
/// <para>Zu viel zu kopieren ist kein Fehler und wird nicht bemängelt: Die API holt sich die
/// Texterkennung, auf die sie nicht verweist, weil sie erst zur Laufzeit geladen wird.</para>
/// </remarks>
public sealed class BehaeltersatzTests
{
    [Fact]
    public void Jedes_Dockerfile_kopiert_alle_Projekte_die_es_braucht()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Behaelter");
        var dockerfiles = Directory.GetFiles(wurzel, "Dockerfile", SearchOption.AllDirectories);

        // Zuerst messen, ob überhaupt gemessen wird. Fände die Auslese keine Dockerfiles
        // mehr — ein verschobener Pfad, ein vergessener Eintrag im Prüfprojekt —, bliebe
        // diese Prüfung grün und sagte nichts mehr aus.
        Assert.True(
            dockerfiles.Length >= 2,
            $"Nur {dockerfiles.Length} Dockerfile(s) gefunden — die Auslese greift nicht mehr.");

        var fehlt = new List<string>();

        foreach (var datei in dockerfiles)
        {
            var inhalt = File.ReadAllText(datei);

            // Welches Projekt veröffentlicht wird, steht im Dockerfile selbst. So bleibt die
            // Prüfung richtig, wenn ein Dockerfile einmal ein anderes Projekt baut.
            var wurzelprojekt = Regex.Match(
                inhalt, @"dotnet publish src/(?<name>[\w.]+)/\k<name>\.csproj");

            Assert.True(
                wurzelprojekt.Success,
                $"In {Path.GetFileName(Path.GetDirectoryName(datei))}/Dockerfile ist nicht zu "
                + "erkennen, welches Projekt veröffentlicht wird.");

            var kopiert = Regex.Matches(inhalt, @"COPY src/(?<name>[\w.]+)/\k<name>\.csproj")
                .Select(m => m.Groups["name"].Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var gebraucht = Geschlossen(wurzelprojekt.Groups["name"].Value);

            fehlt.AddRange(gebraucht.Except(kopiert, StringComparer.OrdinalIgnoreCase)
                .Select(p => $"{Path.GetFileName(Path.GetDirectoryName(datei))}/Dockerfile: "
                             + $"{p} fehlt vor dem Wiederherstellen"));
        }

        Assert.True(fehlt.Count == 0, string.Join("\n", fehlt));
    }

    /// <summary>Ein Projekt und alles, worauf es mittelbar verweist.</summary>
    private static HashSet<string> Geschlossen(string start)
    {
        var gefunden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var offen = new Queue<string>([start]);

        while (offen.Count > 0)
        {
            var name = offen.Dequeue();
            if (!gefunden.Add(name))
            {
                continue;
            }

            var datei = Path.Combine(
                AppContext.BaseDirectory, "Behaelter", name, name + ".csproj");

            if (!File.Exists(datei))
            {
                continue;
            }

            foreach (Match verweis in Regex.Matches(
                         File.ReadAllText(datei),
                         @"ProjectReference\s+Include=""[^""]*?(?<name>[\w.]+)\.csproj"""))
            {
                offen.Enqueue(verweis.Groups["name"].Value);
            }
        }

        return gefunden;
    }
}
