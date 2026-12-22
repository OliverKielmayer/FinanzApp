namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Belege, die nichts als Geldbewegungen protokollieren: Kontoauszüge und Umsatzlisten.
/// </summary>
/// <remarks>
/// <para>Auf einem Kontoauszug nennt jede Lastschrift ihre Vertragsnummer im
/// Verwendungszweck. Der Auszug nennt damit jeden Vertrag, der je abgebucht hat — und
/// gehört an keinen davon, sondern ans Konto. Hängte man ihn überall an, fände man den
/// Versicherungsschein später nicht mehr zwischen den Auszügen.</para>
/// <para>Das ist die Kontonummernfalle gespiegelt: Dort nannte <em>ein Objekt</em> jeden
/// Beleg, hier nennt <em>ein Beleg</em> jedes Objekt. Gemessen trugen solche Belege elf bis
/// dreizehn Vorschläge, während der Benutzer selbst nie mehr als eine Handvoll Objekte an
/// einen Beleg gehängt hat.</para>
/// <para>Erkannt am Titel, und das ist hier nachgemessen vertretbar: Zwei von drei dieser
/// Belege tragen schlicht „Kontoauszug" als gepflegte Beschriftung, nicht als Dateinamen.
/// Der Text taugt dafür nicht — er nennt das Wort bei einem Sechstel der Auszüge gar nicht,
/// dafür aber in Bankunterlagen wie einer Sammelmappe mit Vertragsdokumenten, die sehr wohl
/// zugeordnet werden wollen.</para>
/// <para>Ein Depotauszug ist keiner: Er gehört an ein Depot und wird nicht erfasst.</para>
/// </remarks>
public static class LedgerDocuments
{
    /// <summary>
    /// Die Wörter, an denen ein solcher Beleg erkannt wird.
    /// </summary>
    /// <remarks>
    /// „Umsätze" steht neben „Kontoauszug", weil dieselbe Bank dieselbe Liste unter beiden
    /// Namen ausgibt. Beide Schreibweisen, weil ein Dateiname keine Umlaute tragen muss.
    /// </remarks>
    private static readonly string[] Woerter = ["kontoauszug", "umsätze", "umsaetze"];

    /// <summary>Sagt, ob ein Beleg nur Geldbewegungen protokolliert.</summary>
    public static bool IstKontobuch(string? titel)
    {
        if (titel is not { Length: > 0 })
        {
            return false;
        }

        var klein = titel.ToLowerInvariant();

        // Ein Depotauszug traegt „auszug", aber nicht „kontoauszug" — er bleibt also schon
        // durch die Wortwahl aussen vor. Der Hinweis steht hier, weil der naechste, der
        // „auszug" fuer das kuerzere und darum bessere Wort haelt, ihn mitnaehme.
        return Woerter.Any(w => klein.Contains(w, StringComparison.Ordinal));
    }
}
