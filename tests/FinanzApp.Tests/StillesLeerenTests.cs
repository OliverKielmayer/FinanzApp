namespace FinanzApp.Tests;

/// <summary>
/// Eine Angabe verschwindet nicht wortlos aus einem Beleg.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 21.12.2026 sollte ein falsches Belegdatum berichtigt
/// werden. Danach stand dort gar keines mehr. Ein Datumsfeld wird in drei Teilen getippt, und
/// solange einer fehlt, ist der ganze Wert leer — gespeichert wurde das ohne ein Wort,
/// obwohl vorher ein Datum dastand. Gesucht wurde der Beleg anschließend vergeblich, weil
/// keine Liste und kein Blatt die Lücke zeigte.</para>
/// <para><b>Der zweite Fund am selben Knopf.</b> Ein leerer Titel brach den Speicherweg
/// wortlos ab: Der Knopf tat nichts, die Maske blieb stehen, und warum, stand nirgends. Von
/// außen sieht das aus wie eine Anwendung, die hängt.</para>
/// <para><b>Was hier bewacht wird.</b> Dass beide Fälle sich melden. Dass die Rückfrage die
/// Folge nennt und nicht nur den Vorgang. Dass der Rückweg das Feld wirklich füllt — eine
/// Rückfrage, die nur sich selbst schließt, verzögert den Verlust und verhindert ihn nicht.
/// Und dass der scharfe Zustand beim Öffnen und nach dem Speichern wieder entschärft ist,
/// damit die nächste Änderung nicht in eine stehengebliebene Warnung läuft.</para>
/// </remarks>
public sealed class StillesLeerenTests
{
    /// <summary>Ein leerer Titel sagt Bescheid, statt wortlos abzubrechen.</summary>
    [Fact]
    public void Ein_leerer_Titel_meldet_sich()
    {
        var quelle = Blatt();

        var stelle = quelle.IndexOf("IsNullOrWhiteSpace(draftTitle)", StringComparison.Ordinal);
        Assert.True(stelle > 0, "Der Titelfall steht nicht mehr im Speicherweg.");

        Assert.Contains("ToastKind.Problem",
            quelle.Substring(stelle, Math.Min(260, quelle.Length - stelle)));
    }

    /// <summary>Ein geleertes Datum führt in die Rückfrage, nicht direkt ins Speichern.</summary>
    [Fact]
    public void Ein_geleertes_Datum_fragt_nach()
        => Assert.Contains(
            "if (dokument.DocumentDate is not null && draftDate is null && !confirmingDateLoss)",
            Blatt());

    /// <summary>Die Rückfrage nennt, was das Entfernen bewirkt.</summary>
    /// <remarks>
    /// Ohne Datum rutscht der Beleg ans Ende jeder nach Datum sortierten Liste, hinter den
    /// ältesten Beleg der Ablage. Das ist die Folge; der Vorgang allein („wird entfernt“)
    /// sagt niemandem, warum ihn das stören sollte.
    /// </remarks>
    [Fact]
    public void Die_Rueckfrage_nennt_die_Folge()
    {
        var quelle = Blatt();

        Assert.Contains("Das Belegdatum wird entfernt", quelle);
        Assert.Contains("ans Ende", quelle);
    }

    /// <summary>Der Rückweg füllt das Feld, statt nur die Rückfrage zu schließen.</summary>
    [Fact]
    public void Der_Rueckweg_holt_das_Datum_zurueck()
    {
        var quelle = Blatt();

        var stelle = quelle.IndexOf("private void DatumZurueckholen()", StringComparison.Ordinal);
        Assert.True(stelle > 0, "Es gibt keinen Rückweg aus der Rückfrage.");

        var rumpf = quelle.Substring(stelle, Math.Min(300, quelle.Length - stelle));
        Assert.Contains("draftDate = dokument.DocumentDate;", rumpf);
        Assert.Contains("confirmingDateLoss = false;", rumpf);
    }

    /// <summary>Der scharfe Zustand wird beim Öffnen und nach dem Speichern entschärft.</summary>
    /// <remarks>
    /// Zweimal, weil es zwei Wege hinein gibt und beide wieder herausführen müssen: Wer die
    /// Maske erneut öffnet, soll nicht in einer alten Warnung landen, und wer gespeichert hat,
    /// erst recht nicht.
    /// </remarks>
    [Fact]
    public void Der_scharfe_Zustand_wird_zweimal_entschaerft()
    {
        var treffer = Blatt().Split('\n')
            .Count(z => z.Contains("confirmingDateLoss = false;", StringComparison.Ordinal));

        Assert.True(treffer >= 3, $"Nur {treffer} Stellen setzen die Rückfrage zurück.");
    }

    /// <summary>Der Messgriff liest wirklich das Belegblatt.</summary>
    [Fact]
    public void Der_Messgriff_liest_das_Belegblatt()
    {
        var quelle = Blatt();

        Assert.Contains("SaveAsync", quelle);
        Assert.Contains("draftDate", quelle);
    }

    private static string Blatt()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        Assert.True(Directory.Exists(wurzel), $"Bildschirme fehlen: {wurzel}");

        var pfad = Directory
            .EnumerateFiles(wurzel, "DocumentPane.razor", SearchOption.AllDirectories)
            .FirstOrDefault();

        Assert.True(pfad is not null, "Das Belegblatt fehlt im Testverzeichnis.");
        return File.ReadAllText(pfad!);
    }
}
