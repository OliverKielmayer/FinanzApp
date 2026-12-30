using System.Text.RegularExpressions;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Welche Kategorien eine Buchung angeboten bekommt — und dass alle Masken dieselbe Grenze
/// benutzen wie der Server.
/// </summary>
/// <remarks>
/// <para><b>Der Fehler, gegen den das steht.</b> Dieselbe Regel stand viermal im Quelltext.
/// Der Server und der Import zogen die Grenze bei <c>&gt;= 0</c>, die beiden Zuordnungsmasken
/// bei <c>&gt; 0</c>. Zwei Schreibweisen einer Regel widersprechen sich genau an dem Wert, den
/// niemand prüft — hier an der Null.</para>
/// <para>Banken schicken Mitteilungen ohne Betrag. Als Buchung kommen die mit der Art Einnahme
/// herein — und bekamen von der Maske die Ausgabenkategorien angeboten, landeten also auf der
/// falschen Seite. In der Detailspalte stand derselbe Widerspruch innerhalb einer einzigen
/// Maske: Der Satz versprach „macht daraus wieder eine Einnahme“, das Feld darunter zeigte nur
/// Ausgaben.</para>
/// <para><b>Die zweite Hälfte ist schwerer zu sehen.</b> Das Vorzeichen ist auch dort falsch,
/// wo es zufällig stimmt. Eine Erstattung ist eine Ausgabe mit positivem Betrag und bleibt eine
/// Ausgabe; eine zurückgegangene Einnahme bleibt eine Einnahme. Die <em>Art</em> entscheidet.
/// Nur wo es keine gibt — Umbuchung, Einlage, ein Importstapel —, entscheidet der Betrag, und
/// dann muss es dieselbe Grenze sein, weil der Server die Buchung gleich danach umstuft.</para>
/// <para><b>Warum ein Stapel anders rechnet.</b> Beim Stapel werden Umbuchungen nicht
/// umgewandelt, sondern übergangen und gezählt. Sie haben deshalb keine Stimme. Einigen sich
/// die übrigen nicht, gibt es keine Vorauswahl — dann stehen alle da, und dann müssen doppelt
/// vergebene Namen ihre Richtung tragen, sonst sind zwei Knöpfe mit demselben Wort nicht zu
/// unterscheiden.</para>
/// <para>Die letzte Prüfung ist die Form gegen den Rückfall: Sie sucht die abgeschriebene Regel
/// in jeder Maske und in jedem Clientdienst. Eine neue Abschrift fällt damit auf, bevor sie
/// auseinanderläuft — und nicht erst an dem einen Betrag, den niemand erwartet.</para>
/// </remarks>
public sealed class RichtungDerKategorieTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 30);

    // ── Die Grenze selbst ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Ohne_Betrag_gilt_eine_Buchung_als_Einnahme()
    {
        Assert.Equal(TransactionKind.Income, Categorization.KindOf(0m));
        Assert.Equal(TransactionKind.Income, Categorization.KindOf(0.01m));
        Assert.Equal(TransactionKind.Expense, Categorization.KindOf(-0.01m));
    }

    [Fact]
    public void Dieselbe_Grenze_gilt_wo_es_keine_Buchungsart_gibt()
    {
        Assert.Equal(CategoryDirection.Income, Categorization.DirectionOf(0m));
        Assert.Equal(CategoryDirection.Expense, Categorization.DirectionOf(-0.01m));
    }

    // ── Die Art schlaegt das Vorzeichen ────────────────────────────────────────────────────

    [Fact]
    public void Eine_Erstattung_bleibt_eine_Ausgabe()
    {
        // Positiver Betrag, aber als Ausgabe gebucht: Geld, das zurueckkommt, gehoert in die
        // Kategorie, aus der es ausgegeben wurde.
        Assert.Equal(
            CategoryDirection.Expense,
            Categorization.DirectionFor(TransactionKind.Expense, 44.90m));
    }

    [Fact]
    public void Eine_zurueckgegangene_Einnahme_bleibt_eine_Einnahme()
    {
        Assert.Equal(
            CategoryDirection.Income,
            Categorization.DirectionFor(TransactionKind.Income, -44.90m));
    }

    [Fact]
    public void Eine_Einnahme_ohne_Betrag_bekommt_Einnahmekategorien()
    {
        // Der Fall, der es ans Licht brachte: eine Mitteilung der Bank — Art Einnahme,
        // kein Betrag.
        Assert.Equal(
            CategoryDirection.Income,
            Categorization.DirectionFor(TransactionKind.Income, 0m));
    }

    // ── Wo die Art nichts sagt ─────────────────────────────────────────────────────────────

    [Fact]
    public void Eine_Umbuchung_zeigt_die_Kategorien_der_Art_die_aus_ihr_wird()
    {
        Assert.Equal(
            CategoryDirection.Income,
            Categorization.DirectionFor(TransactionKind.Transfer, 0m));
        Assert.Equal(
            CategoryDirection.Expense,
            Categorization.DirectionFor(TransactionKind.Transfer, -44.90m));
        Assert.Equal(
            CategoryDirection.Income,
            Categorization.DirectionFor(TransactionKind.Deposit, 44.90m));
    }

    // ── Der Stapel ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Ein_einheitlicher_Stapel_bekommt_seine_Richtung()
    {
        Assert.Equal(
            CategoryDirection.Expense,
            Categorization.CommonDirection([TransactionKind.Expense, TransactionKind.Expense]));
        Assert.Equal(
            CategoryDirection.Income,
            Categorization.CommonDirection([TransactionKind.Income]));
    }

    [Fact]
    public void Umbuchungen_haben_im_Stapel_keine_Stimme()
    {
        // Der Server fasst sie nicht an, sondern zaehlt sie als geschuetzt. Ein Stapel aus
        // Ausgaben und einer Umbuchung ist deshalb ein Stapel aus Ausgaben.
        Assert.Equal(
            CategoryDirection.Expense,
            Categorization.CommonDirection(
                [TransactionKind.Expense, TransactionKind.Transfer, TransactionKind.Deposit]));
    }

    [Fact]
    public void Ein_gemischter_Stapel_bekommt_keine_Vorauswahl()
    {
        Assert.Null(Categorization.CommonDirection(
            [TransactionKind.Expense, TransactionKind.Income]));
        Assert.Null(Categorization.CommonDirection([TransactionKind.Transfer]));
        Assert.Null(Categorization.CommonDirection([]));
    }

    // ── Maske und Server an derselben Grenze ───────────────────────────────────────────────

    [Fact]
    public async Task Die_Maske_bietet_an_was_der_Server_daraus_macht()
    {
        // Eine Umbuchung ohne Betrag. Genau der Wert, an dem die beiden Schreibweisen
        // auseinanderliefen: Die Maske zeigte Ausgaben, der Server machte eine Einnahme.
        int buchung;
        int kategorie;

        using (var vorbereitung = database.Context())
        {
            var konto = new Account
            {
                Name = "Musterbank Giro", ShortName = "Musterbank", BankName = "Musterbank",
                Kind = AccountKind.Checking, BalanceAsOf = new DateOnly(2026, 12, 30),
            };
            var einnahmeKategorie = new Category
            {
                Name = "Sonstiges", Direction = CategoryDirection.Income,
            };

            vorbereitung.Accounts.Add(konto);
            vorbereitung.Categories.Add(einnahmeKategorie);
            vorbereitung.SaveChanges();

            var zeile = new Transaction
            {
                BookingDate = new DateOnly(2026, 12, 30),
                Payee = "Musterbank",
                Kind = TransactionKind.Transfer,
                Amount = 0m,
                AccountId = konto.Id,
                CreatedAt = new DateTime(2026, 12, 30),
            };

            vorbereitung.Transactions.Add(zeile);
            vorbereitung.SaveChanges();

            buchung = zeile.Id;
            kategorie = einnahmeKategorie.Id;
        }

        // Was die Maske anbietet, bevor jemand tippt.
        var angeboten = Categorization.DirectionFor(TransactionKind.Transfer, 0m);

        var dienst = new TransactionService(database.Context(), clock);
        await dienst.AssignCategoryAsync(buchung, new AssignCategoryRequest { CategoryId = kategorie });

        using var pruefung = database.Context();
        var danach = pruefung.Transactions.Single(t => t.Id == buchung);

        // Die eine Aussage, die beide Seiten zusammenhaelt.
        Assert.Equal(Categorization.KindOf(0m), danach.Kind);
        Assert.Equal(
            angeboten == CategoryDirection.Income
                ? TransactionKind.Income
                : TransactionKind.Expense,
            danach.Kind);
        Assert.Equal(kategorie, danach.CategoryId);
    }

    // ── Die Zeichnung ──────────────────────────────────────────────────────────────────────

    private static string Bildschirm(params string[] teile)
        => File.ReadAllText(Path.Combine(
            [AppContext.BaseDirectory, "Bildschirme", .. teile]));

    [Fact]
    public void Das_Blatt_beschriftet_doppelt_vergebene_Namen()
    {
        var blatt = Bildschirm("Components", "CategorySheet.razor");

        // Gegen die gezeigte Liste, nicht gegen die gebundene: Seit es den Erstattungsweg
        // gibt, sind das zwei verschiedene. Stünde hier weiter „Categories“, trüge ein
        // doppelter Name im Erstattungsfall seine Richtung nicht.
        Assert.Contains("CategoryChips.Label(category, Gezeigt)", blatt, StringComparison.Ordinal);
        Assert.DoesNotContain(">@category.Name<", blatt, StringComparison.Ordinal);
    }

    [Fact]
    public void Das_Stapelblatt_bekommt_die_vorgewaehlte_Liste()
    {
        var schirm = Bildschirm("Pages", "Accounts.razor");

        Assert.Contains("Categories=\"BatchCategories()\"", schirm, StringComparison.Ordinal);
    }

    [Fact]
    public void Keine_Maske_rechnet_die_Richtung_selbst_aus()
    {
        // Die Form gegen den Rueckfall: Wer die Regel neu abschreibt, faellt hier auf — und
        // nicht erst an dem einen Betrag, bei dem die Abschrift abweicht.
        //
        // Leerraum wird vorher eingeebnet. Zwei der Abschriften standen ueber zwei Zeilen, und
        // eine Suche nach der Zeichenkette ging an ihnen vorbei: Der Waechter war gruen, weil
        // er den zerrissenen Satz nicht als denselben erkannte.
        string[] orte = ["Bildschirme", "Quellen"];
        List<string> treffer = [];

        foreach (var ort in orte)
        {
            var wurzel = Path.Combine(AppContext.BaseDirectory, ort);
            if (!Directory.Exists(wurzel))
            {
                continue;
            }

            foreach (var datei in Directory.EnumerateFiles(wurzel, "*.*", SearchOption.AllDirectories))
            {
                var text = Regex.Replace(File.ReadAllText(datei), @"\s+", " ");
                if (text.Contains("CategoryDirection.Income : CategoryDirection.Expense", StringComparison.Ordinal)
                    || text.Contains("TransactionKind.Income : TransactionKind.Expense", StringComparison.Ordinal))
                {
                    treffer.Add(Path.GetFileName(datei));
                }
            }
        }

        Assert.True(
            treffer.Count == 0,
            "Die Richtung wird wieder selbst ausgerechnet statt über Categorization: "
                + string.Join(", ", treffer));
    }

    public void Dispose() => database.Dispose();
}
