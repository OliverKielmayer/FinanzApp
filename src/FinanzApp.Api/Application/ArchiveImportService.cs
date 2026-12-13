using System.Diagnostics;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Application;

/// <summary>
/// Einstellungen für das Nachziehen einer gewachsenen Ablage.
/// </summary>
/// <remarks>
/// Ein leerer <see cref="Folder"/> heißt: kein Nachziehen. Das ist die Voreinstellung und
/// soll es bleiben — der Weg liest einen Ordner des Benutzers, und welcher das ist, weiß
/// niemand außer ihm. Er gehört in die eigene Einrichtung, nicht in die mitgelieferte Datei.
/// </remarks>
public sealed class ArchiveOptions
{
    public const string SectionName = "Bestand";

    /// <summary>Die Wurzel der Ablage. Leer heißt: abgeschaltet.</summary>
    public string Folder { get; set; } = string.Empty;

    /// <summary>Welche Dateiarten geholt werden, mit Punkt, durch Strichpunkt getrennt.</summary>
    public string Extensions { get; set; } = ".pdf";

    /// <summary>
    /// Nur Dateien, die seitdem geändert wurden. Leer heißt: alle.
    /// </summary>
    /// <remarks>
    /// Das Dateidatum, nicht das Datum im Beleg — das kennt man erst nach dem Lesen. In diese
    /// Richtung ist das unbedenklich: Ein Schreiben von 2025 kann nicht vor 2025 auf der Platte
    /// gelegen haben. Es kommen nur ein paar ältere mit, und die bekommen beim Einlesen ihr
    /// richtiges Datum.
    /// </remarks>
    public DateOnly? From { get; set; }

    /// <summary>
    /// Ordnernamen, die übersprungen werden, durch Strichpunkt getrennt.
    /// </summary>
    /// <remarks>
    /// Voreingestellt sind die Arbeitskopien von Versionsverwaltungen und der überwachte
    /// Scaneingang. Wer eine Sicherungskopie seiner Ablage danebenliegen hat, trägt sie hier
    /// nach: Die Dublettenprüfung fängt sie zwar, aber erst nachdem jede Datei gelesen wurde.
    /// </remarks>
    public string Skip { get; set; } = ".svn;.git;Scaneingang";

    /// <summary>
    /// Wie lange ein Durchgang höchstens läuft, in Sekunden.
    /// </summary>
    /// <remarks>
    /// <para>Die Obergrenze an Belegen allein reicht nicht. Wie lange ein Beleg braucht, steht
    /// vorher nicht fest: Ein Text-PDF ist in Sekundenbruchteilen gelesen, ein eingescanntes
    /// Blatt geht durch die Texterkennung und braucht Sekunden bis Zehntelminuten — je Seite.
    /// Eine Zahl, die bei dem einen passt, lässt den anderen in die Zeitgrenze des Browsers
    /// laufen, und dann steht ein Fehler da, obwohl alles geklappt hat.</para>
    /// <para>Deshalb endet ein Durchgang an der Uhr, nicht am Zähler. Was er geschafft hat,
    /// ist abgelegt; der nächste setzt fort.</para>
    /// </remarks>
    public int MaxSecondsPerRun { get; set; } = 120;

    /// <summary>
    /// Auch ohne eingerichtete Texterkennung nachziehen.
    /// </summary>
    /// <remarks>
    /// Voreingestellt nein, und das ist eine Schranke und keine Schikane. Ein eingescanntes
    /// Blatt ist ein Bild; ohne Erkennung bekommt es keinen Text, kein Datum vom Blatt und
    /// keine Leseregel — es liegt in der Ablage und ist über die Suche nicht zu finden. Bei
    /// einem einzelnen Beleg sieht man das im Posteingang. Beim Bestand sieht es niemand: Der
    /// kommt dort nicht an, und hinterher weist die Dublettenprüfung ein zweites Einliefern ab.
    /// Wer eine Ablage aus lauter Text-PDF hat, setzt das hier auf wahr und weiß, was er tut.
    /// </remarks>
    public bool AllowWithoutRecognition { get; set; }

    public bool Configured => !string.IsNullOrWhiteSpace(Folder);
}

/// <summary>
/// Zieht eine über Jahre gewachsene Ablage in die Anwendung nach.
/// </summary>
/// <remarks>
/// <para>Derselbe Weg wie jede andere Einlieferung: ablegen, lesen, zuordnen. Zwei
/// Unterschiede, und beide stehen in <see cref="IntakeSource.Archive"/>: Es entsteht kein
/// Eintrag im Posteingang, und der Ordner, in dem eine Datei lag, gilt als Bereich, wenn
/// keine Leseregel etwas Besseres weiß.</para>
/// <para>Der Ordnername ist dabei ein schwaches, aber ehrliches Zeichen. Gemessen an einer
/// echten Ablage griff auf dem nachgezogenen Material fast nie eine Leseregel — die Regeln
/// sind für den täglichen Zulauf geschrieben. Ohne den Ordner läge danach alles unter
/// „Sonstiges“, und ein Bereichsfilter, der nur eine einzige Schublade kennt, ist keiner.</para>
/// </remarks>
public sealed class ArchiveImportService(
    ScanIntakeService intake,
    DocumentPathService paths,
    ImageTextReader erkennung,
    ArchiveOptions options,
    ILogger<ArchiveImportService> log)
{
    /// <summary>Höchstens so viele Fälle werden zurückgemeldet.</summary>
    private const int ProblemeHoechstens = 20;

    /// <summary>Was der Bildschirm zeigen kann, bevor jemand drückt.</summary>
    public ArchiveImportStateDto State() => new()
    {
        Configured = options.Configured,
        Folder = options.Folder,
        RecognitionReady = erkennung.Configured,
        From = options.From,
        Extensions = options.Extensions,
        Missing = Fehlt(),
    };

    private string Fehlt()
    {
        if (!options.Configured)
        {
            return "Es ist kein Ordner eingetragen. Er steht in der Einrichtung des Containers "
                   + "und nicht in der Anwendung.";
        }

        if (!Directory.Exists(options.Folder))
        {
            return "Den eingetragenen Ordner gibt es auf diesem Rechner nicht.";
        }

        if (!erkennung.Configured && !options.AllowWithoutRecognition)
        {
            return "Es ist keine Texterkennung eingerichtet. Eingescannte Blätter kämen stumm "
                   + "herein und wären über die Suche nicht zu finden.";
        }

        return string.Empty;
    }

    /// <param name="max">Höchstens so viele neue Belege in einem Durchgang.</param>
    /// <param name="abStelle">
    /// An welcher Stelle der Ablage angesetzt wird. Was davor liegt, wird übersprungen, ohne
    /// es zu lesen — das ist der Unterschied zwischen „schon geprüft“ und „noch einmal
    /// gigabyteweise durchgelesen“.
    /// </param>
    public async Task<ArchiveImportResultDto> RunAsync(
        int max, int abStelle = 0, CancellationToken ct = default)
    {
        if (!options.Configured)
        {
            return Leer("Es ist keine Ablage eingetragen — unter „Bestand“ fehlt der Ordner.");
        }

        if (!Directory.Exists(options.Folder))
        {
            return Leer("Den eingetragenen Ordner gibt es auf diesem Rechner nicht.");
        }

        // Lieber nichts als Hunderte stumme Belege. Siehe ArchiveOptions.AllowWithoutRecognition.
        if (!erkennung.Configured && !options.AllowWithoutRecognition)
        {
            return Leer(
                "Ohne Texterkennung nicht: Eingescannte Blätter kämen stumm herein — ohne Text, "
                + "ohne Datum vom Blatt und über die Suche nicht zu finden. Und ein zweites Mal "
                + "einliefern geht nicht, die Dublettenprüfung weist es ab.");
        }

        var endungen = Geteilt(options.Extensions);
        var auslassen = Geteilt(options.Skip);
        var ab = options.From?.ToDateTime(TimeOnly.MinValue);

        int gesehen = 0, neu = 0, doppelt = 0, uebergangen = 0, gescheitert = 0;
        var faelle = new List<ArchiveImportProblemDto>();
        var weitere = false;
        var uhr = Stopwatch.StartNew();

        var ueberspringen = Math.Max(abStelle, 0);
        var stelle = 0;

        foreach (var datei in Dateien(endungen, auslassen))
        {
            ct.ThrowIfCancellationRequested();

            // Vor der Stelle wird nur gezählt. Kein Öffnen, kein Lesen, keine Rückfrage ans
            // Dateisystem — sonst wäre das Fortsetzen keines.
            if (stelle < ueberspringen)
            {
                stelle++;
                continue;
            }

            if (neu >= max || uhr.Elapsed.TotalSeconds >= options.MaxSecondsPerRun)
            {
                weitere = true;
                break;
            }

            // Erst zählen, dann arbeiten: Bricht der Durchgang gleich danach ab, soll der
            // nächste bei dieser Datei wieder anfangen und nicht hinter ihr.
            stelle++;
            var weg = datei.FullName;

            if (ab is { } grenze && datei.LastWriteTime < grenze)
            {
                uebergangen++;
                continue;
            }

            if (datei.Length == 0 || datei.Length > paths.MaxFileSizeBytes)
            {
                uebergangen++;
                Merken(faelle, weg, datei.Length == 0
                    ? "leer"
                    : $"größer als {paths.MaxFileSizeBytes / 1024 / 1024} MB");
                continue;
            }

            gesehen++;

            try
            {
                await using var strom = File.OpenRead(weg);

                var ergebnis = await intake.TakeInAsync(
                    strom, datei.Name,
                    source: Herkunft(weg),
                    via: IntakeSource.Archive,
                    bereich: Bereich(Oberordner(weg)),
                    ct: ct);

                if (ergebnis.Outcome == ScanIntakeOutcome.Duplicate)
                {
                    doppelt++;
                }
                else
                {
                    neu++;
                }
            }
            catch (Exception ex)
            {
                gescheitert++;
                Merken(faelle, weg, ex.Message);
                log.LogWarning(ex, "Bestand: {Datei} ließ sich nicht einliefern", datei.Name);
            }
        }

        return new ArchiveImportResultDto
        {
            Seen = gesehen,
            Added = neu,
            Duplicates = doppelt,
            Skipped = uebergangen,
            Failed = gescheitert,
            More = weitere,
            Position = stelle,
            Note = Satz(neu, doppelt, uebergangen, gescheitert, weitere),
            Problems = faelle,
        };
    }

    /// <summary>
    /// Der Bereich aus dem Ordnernamen.
    /// </summary>
    /// <remarks>
    /// Wörter, nicht Ordner: Welche Ordner jemand führt, weiß die Anwendung nicht, und eine
    /// Tabelle mit den Ordnernamen eines bestimmten Menschen wäre in einem Programm, das viele
    /// benutzen, keine Regel, sondern ein Zufall. „Gesundheit“, „Arzt“ und „Medizin“ meinen
    /// dagegen überall dasselbe. Wo nichts passt, bleibt es bei „Sonstiges“ — das ist richtig
    /// und nicht etwa ein Versagen: Ein falsch geratener Bereich wäre schlimmer als keiner.
    /// </remarks>
    internal static DocumentArea Bereich(string ordner)
    {
        var o = ordner.ToLowerInvariant();

        return o switch
        {
            _ when Enthaelt(o, "versicher", "police") => DocumentArea.Insurance,
            _ when Enthaelt(o, "gesundheit", "arzt", "ärzt", "medizin", "zahn", "klinik")
                => DocumentArea.Health,
            _ when Enthaelt(o, "wohn", "immobil", "haus", "miet", "grundstück", "eigentum")
                => DocumentArea.Housing,
            _ when Enthaelt(o, "arbeit", "beruf", "gehalt", "lohn", "arbeitgeber")
                => DocumentArea.Work,
            _ when Enthaelt(o, "finanz", "steuer", "bank", "konto", "depot", "darlehen")
                => DocumentArea.Finance,
            _ when Enthaelt(o, "fahrzeug", "auto", "kfz", "wagen", "motorrad")
                => DocumentArea.Vehicle,
            _ when Enthaelt(o, "persönlich", "personlich", "privat", "ausweis", "urkunde")
                => DocumentArea.Personal,
            _ => DocumentArea.Other,
        };
    }

    private static bool Enthaelt(string wort, params string[] teile)
        => teile.Any(t => wort.Contains(t, StringComparison.Ordinal));

    /// <summary>
    /// Läuft die Ablage einmal ab und gibt zurück, was in Frage kommt.
    /// </summary>
    /// <remarks>
    /// <para>Einmal, nicht einmal je Dateiart. Vorher stand hier eine Schleife über die
    /// Endungen, und jede fragte das Dateisystem neu — bei vier Dateiarten also vier Läufe
    /// über denselben Baum. Auf einer Einhängung von Windows nach Linux kostet ein Lauf über
    /// eine gewachsene Ablage zehn Sekunden und mehr; viermal davon ist der größte Posten
    /// eines Durchgangs, noch bevor eine einzige Datei geöffnet wurde.</para>
    /// <para>Und <see cref="FileInfo"/> kommt aus der Abfrage selbst. Größe und Datum stehen
    /// dort schon; sie hinterher je Datei noch einmal zu erfragen, sind tausende Rückfragen
    /// über dieselbe langsame Einhängung.</para>
    /// </remarks>
    private IEnumerable<FileInfo> Dateien(string[] endungen, string[] auslassen)
    {
        var regeln = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
        };

        foreach (var datei in new DirectoryInfo(options.Folder).EnumerateFiles("*", regeln))
        {
            var passt = endungen.Any(
                e => datei.Extension.Equals(e, StringComparison.OrdinalIgnoreCase));

            if (passt && !Uebergehen(datei.FullName, auslassen))
            {
                yield return datei;
            }
        }
    }

    /// <summary>Ein Ordner der Auslassliste irgendwo im Weg — nicht ein Teil eines Namens.</summary>
    private bool Uebergehen(string weg, string[] auslassen)
        => Path.GetRelativePath(options.Folder, weg)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(teil => auslassen.Contains(teil, StringComparer.OrdinalIgnoreCase));

    private string Oberordner(string weg)
    {
        var kurz = Path.GetRelativePath(options.Folder, weg);
        var teile = kurz.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return teile.Length > 1 ? teile[0] : string.Empty;
    }

    /// <summary>Woher der Beleg stammt — der Ordner, nicht der ganze Weg.</summary>
    private string Herkunft(string weg)
    {
        var ordner = Path.GetDirectoryName(Path.GetRelativePath(options.Folder, weg));
        return string.IsNullOrEmpty(ordner) ? "Bestand" : ordner;
    }

    private static void Merken(List<ArchiveImportProblemDto> faelle, string weg, string grund)
    {
        if (faelle.Count < ProblemeHoechstens)
        {
            faelle.Add(new ArchiveImportProblemDto { Path = weg, Reason = grund });
        }
    }

    private static string[] Geteilt(string wert)
        => wert.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static ArchiveImportResultDto Leer(string hinweis) => new()
    {
        Seen = 0, Added = 0, Duplicates = 0, Skipped = 0, Failed = 0, More = false,
        Position = 0,
        Note = hinweis,
    };

    private static string Satz(int neu, int doppelt, int uebergangen, int gescheitert, bool weitere)
    {
        var teile = new List<string>();

        teile.Add(neu switch
        {
            0 => "Nichts Neues abgelegt",
            1 => "Ein Beleg abgelegt",
            _ => $"{neu} Belege abgelegt",
        });

        if (doppelt > 0) { teile.Add($"{doppelt} lagen schon da"); }
        if (uebergangen > 0) { teile.Add($"{uebergangen} übergangen"); }
        if (gescheitert > 0) { teile.Add($"{gescheitert} gescheitert"); }

        var satz = string.Join(", ", teile) + ".";
        return weitere ? satz + " Es liegt noch mehr da." : satz;
    }
}
