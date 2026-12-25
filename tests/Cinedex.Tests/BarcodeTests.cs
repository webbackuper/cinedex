using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>Codes-barres des boîtiers : forme canonique, et « je l'ai déjà ? » dans le catalogue, hors ligne.</summary>
public sealed class BarcodeTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;

    public BarcodeTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
    }

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("3333297205825", "3333297205825")] // EAN-13
    [InlineData("3 333297 205825", "3333297205825")] // espaces du boîtier
    [InlineData("036000291452", "0036000291452")] // UPC-A → EAN-13
    [InlineData("0036000291452", "0036000291452")]
    [InlineData("96385074", "96385074")] // EAN-8
    [InlineData("04252614", "0042100005264")] // UPC-E → UPC-A → EAN-13
    [InlineData("3333297205826", null)] // chiffre de contrôle faux
    [InlineData("1917", null)] // une année n'est pas un code
    [InlineData("33332972058", null)]
    [InlineData("", null)]
    [InlineData("abc3333297205825", null)]
    public void Codes_are_brought_to_one_form_and_bad_check_digits_are_refused(string input, string? expected) =>
        Assert.Equal(expected, Barcode.Normalize(input));

    [Fact]
    public void A_scanned_code_finds_the_title_whatever_way_its_copy_was_typed()
    {
        var heat = Title("Heat", "3 333297-205825");
        var alien = Title("Alien", "36000291452"); // UPC-A saisi sans espace : 11 chiffres, invalide, gardé tel quel
        var brazil = Title("Brazil", "036000291452");
        Title("Sans code", null);

        Assert.Equal([heat], _titles.FindByBarcode("3333297205825"));
        Assert.Equal([brazil], _titles.FindByBarcode("0036000291452")); // lu en EAN-13, saisi en UPC-A
        Assert.Empty(_titles.FindByBarcode("4006381333931")); // valide, pas au catalogue
        Assert.Empty(_titles.FindByBarcode("pas un code"));
        Assert.DoesNotContain(alien, _titles.FindByBarcode("0036000291452"));
    }

    [Fact]
    public void Two_editions_with_the_same_code_are_both_found()
    {
        var first = Title("Heat", "3333297205825");
        var second = Title("Heat (édition collector)", "3333297205825");
        Assert.Equal([first, second], _titles.FindByBarcode("3333297205825"));
    }

    private long Title(string name, string? ean)
    {
        var id = _titles.Add(new NewTitle(TitleKind.Movie, name, 1995));
        using var connection = _db.Open();
        connection.Execute("UPDATE copy SET ean = @ean WHERE title_id = @id;", new { ean, id });
        if (connection.ExecuteScalar<long>("SELECT count(*) FROM copy WHERE title_id = @id;", new { id }) == 0)
        {
            connection.Execute("INSERT INTO copy (title_id, ean) VALUES (@id, @ean);", new { id, ean });
        }

        return id;
    }
}

/// <summary>Le décodeur d'Android (ZXing.Net) sur des photos fabriquées : droites, de côté, floues de taille.</summary>
public sealed class BarcodeDecoderTests
{
    [Theory]
    [InlineData(ZXing.BarcodeFormat.EAN_13, "3333297205825", "3333297205825", false)]
    [InlineData(ZXing.BarcodeFormat.EAN_13, "3333297205825", "3333297205825", true)] // boîtier photographié de côté
    [InlineData(ZXing.BarcodeFormat.UPC_A, "036000291452", "0036000291452", false)]
    [InlineData(ZXing.BarcodeFormat.EAN_8, "96385074", "96385074", false)]
    public void A_photographed_box_code_is_read(ZXing.BarcodeFormat format, string printed, string expected, bool sideways)
    {
        var (pixels, width, height) = Photo(format, printed, sideways);
        Assert.Equal(expected, Cinedex.Android.Scanning.BarcodeDecoder.Decode(pixels, width, height));
    }

    [Fact]
    public void A_photo_without_a_code_gives_nothing()
    {
        var random = new Random(3);
        var pixels = new byte[640 * 480 * 4];
        random.NextBytes(pixels);
        Assert.Null(Cinedex.Android.Scanning.BarcodeDecoder.Decode(pixels, 640, 480));
    }

    /// <summary>Code imprimé au centre d'une « photo » plus grande, fond gris bruité ; tourné d'un quart de tour au besoin.</summary>
    private static (byte[] Pixels, int Width, int Height) Photo(ZXing.BarcodeFormat format, string text, bool sideways)
    {
        var writer = new ZXing.BarcodeWriterPixelData { Format = format, Options = new ZXing.Common.EncodingOptions { Width = 600, Height = 300, Margin = 10 } };
        var code = writer.Write(text);
        const int Width = 1200, Height = 900;
        var random = new Random(5);
        var photo = new byte[Width * Height * 4];
        for (var i = 0; i < photo.Length; i += 4)
        {
            var grey = (byte)(150 + random.Next(40));
            photo[i] = photo[i + 1] = photo[i + 2] = grey;
            photo[i + 3] = 255;
        }

        int offsetX = (Width - code.Width) / 2, offsetY = (Height - code.Height) / 2;
        for (var y = 0; y < code.Height; y++)
        {
            Buffer.BlockCopy(code.Pixels, y * code.Width * 4, photo, ((offsetY + y) * Width + offsetX) * 4, code.Width * 4);
        }

        if (!sideways)
        {
            return (photo, Width, Height);
        }

        var turned = new byte[photo.Length];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                Buffer.BlockCopy(photo, (y * Width + x) * 4, turned, (x * Height + (Height - 1 - y)) * 4, 4);
            }
        }

        return (turned, Height, Width);
    }
}

/// <summary>« Je l'ai déjà ? » sur le téléphone : le modèle de vue d'Android, sur un catalogue importé.</summary>
public sealed class AndroidBarcodeTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly Cinedex.Android.ViewModels.CatalogViewModel _vm;
    private readonly long _heat;

    public AndroidBarcodeTests()
    {
        var phone = new PortableCatalog(_temp.Path);
        Directory.CreateDirectory(phone.CatalogDirectory);
        var db = new CatalogDatabase(phone.DatabasePath);
        db.Initialize(phone.CatalogDirectory);
        var titles = new TitleRepository(db);
        _heat = titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        titles.Add(new NewTitle(TitleKind.Movie, "Alien", 1979));
        using (var connection = db.Open())
        {
            connection.Execute("UPDATE copy SET ean = '3 333297 205825' WHERE title_id = @id;", new { id = _heat });
            if (connection.ExecuteScalar<long>("SELECT count(*) FROM copy WHERE title_id = @id;", new { id = _heat }) == 0)
            {
                connection.Execute("INSERT INTO copy (title_id, ean) VALUES (@id, '3 333297 205825');", new { id = _heat });
            }
        }

        _vm = new Cinedex.Android.ViewModels.CatalogViewModel(phone);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void A_code_in_the_catalog_opens_its_record()
    {
        _vm.ShowBarcode("3333297205825");
        Assert.Equal("Heat", _vm.Detail?.Title);
        Assert.Contains("déjà dans le catalogue", _vm.BarcodeMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_code_not_in_the_catalog_says_so()
    {
        _vm.ShowBarcode("4006381333931");
        Assert.Null(_vm.Detail);
        Assert.Equal("4006381333931 : pas dans le catalogue.", _vm.BarcodeMessage);
    }

    [Fact]
    public void An_unreadable_photo_says_what_to_do()
    {
        _vm.ShowBarcode(null);
        Assert.Contains("tapez ses chiffres dans la recherche", _vm.BarcodeMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Typing_the_digits_of_a_code_finds_the_box_and_a_year_is_still_a_search()
    {
        _vm.SearchText = "3333297205825";
        Assert.Equal(["Heat"], _vm.Titles.Select(t => t.Title));
        Assert.True(_vm.HasBarcodeMessage);

        _vm.SearchText = "Alien";
        Assert.Equal(["Alien"], _vm.Titles.Select(t => t.Title));
        Assert.False(_vm.HasBarcodeMessage);
    }
}
