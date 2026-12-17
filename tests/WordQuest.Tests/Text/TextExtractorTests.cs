using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using FluentAssertions;
using WordQuest.Domain;
using WordQuest.Infrastructure.Import;

namespace WordQuest.Tests.Text;

public class TextExtractorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wq-extract-" + Guid.NewGuid().ToString("N"));
    private readonly TextExtractorRegistry _registry = new();

    public TextExtractorTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* тимчасові файли */ }
    }

    private string PathOf(string name) => Path.Combine(_dir, name);

    [Fact]
    public void SupportedExtensions_ListsAllFiveFormats()
    {
        _registry.SupportedExtensions.Should().Equal(".txt", ".epub", ".fb2", ".pdf", ".docx");
    }

    [Fact]
    public void FromPlainText_CleansWhitespace_AndDefaultsTitle()
    {
        var r = _registry.FromPlainText("  Hello\u00A0  world\r\n\r\n\r\n\r\nNext\tline  ", "   ");

        r.Title.Should().Be("Вставлений текст");
        r.Type.Should().Be(SourceType.Text);
        r.Path.Should().BeNull();
        r.Text.Should().Be("Hello world\n\nNext line");

        _registry.FromPlainText(null!, "").Text.Should().BeEmpty();
        _registry.FromPlainText("abc", "  My title ").Title.Should().Be("My title");
    }

    [Fact]
    public void ExtractFile_Txt_Utf8WithBom()
    {
        var path = PathOf("sample.txt");
        var payload = Encoding.UTF8.GetBytes("The quick brown fox.\n\n\n\nJumps over the dog.");
        File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(payload).ToArray());

        var r = _registry.ExtractFile(path);

        r.Title.Should().Be("sample");
        r.Type.Should().Be(SourceType.Text);
        r.Path.Should().Be(path);
        r.Text.Should().Be("The quick brown fox.\n\nJumps over the dog.");
    }

    [Fact]
    public void ExtractFile_Txt_Cp1251Fallback()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var path = PathOf("cyrillic.txt");
        File.WriteAllBytes(path, Encoding.GetEncoding(1251).GetBytes("Привіт, світе!"));

        var r = _registry.ExtractFile(path);

        r.Text.Should().Be("Привіт, світе!");
    }

    [Fact]
    public void ExtractFile_Fb2_ExtractsTitleAndBody_SkipsNotes()
    {
        var path = PathOf("book.fb2");
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0">
              <description>
                <title-info>
                  <book-title>Казка про кота</book-title>
                </title-info>
              </description>
              <body>
                <title><p>Розділ перший</p></title>
                <p>Жив собі кіт.</p>
                <p>   </p>
                <p>Він любив рибу.</p>
              </body>
              <body name="notes">
                <title><p>Примітки</p></title>
                <p>Цього тексту не має бути.</p>
              </body>
            </FictionBook>
            """;
        File.WriteAllText(path, xml, Encoding.UTF8);

        var r = _registry.ExtractFile(path);

        r.Title.Should().Be("Казка про кота");
        r.Type.Should().Be(SourceType.Book);
        r.Text.Should().Contain("Розділ перший").And.Contain("Жив собі кіт.").And.Contain("Він любив рибу.");
        r.Text.Should().NotContain("Цього тексту не має бути");
        r.Text.Should().StartWith("Розділ перший");
    }

    [Fact]
    public void ExtractFile_Docx_ExtractsParagraphs()
    {
        var path = PathOf("document.docx");
        using (var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(
                new Body(
                    new Paragraph(new Run(new DocumentFormat.OpenXml.Wordprocessing.Text("First paragraph about cats."))),
                    new Paragraph(new Run(new DocumentFormat.OpenXml.Wordprocessing.Text("   "))),
                    new Paragraph(new Run(new DocumentFormat.OpenXml.Wordprocessing.Text("Second paragraph about dogs.")))));
            main.Document.Save();
        }

        var r = _registry.ExtractFile(path);

        r.Title.Should().Be("document");
        r.Type.Should().Be(SourceType.Book);
        r.Text.Should().Be("First paragraph about cats.\nSecond paragraph about dogs.");
    }

    [Fact]
    public void ExtractFile_Epub_ExtractsTitleAndChapterText()
    {
        var path = PathOf("mini.epub");
        CreateEpub(path, "The Little Book", "Once upon a time there was a brave cat.");

        var r = _registry.ExtractFile(path);

        r.Title.Should().Be("The Little Book");
        r.Type.Should().Be(SourceType.Book);
        r.Text.Should().Contain("Once upon a time there was a brave cat.");
    }

    [Fact]
    public void ExtractFile_Pdf_ExtractsText()
    {
        var path = PathOf("mini.pdf");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(BuildPdf("Hello observable world")));

        var r = _registry.ExtractFile(path);

        r.Title.Should().Be("mini");
        r.Type.Should().Be(SourceType.Book);
        r.Text.Should().Contain("Hello observable world");
    }

    [Fact]
    public void ExtractFile_Errors_AreReportedCorrectly()
    {
        var missing = PathOf("missing.txt");
        var actMissing = () => _registry.ExtractFile(missing);
        actMissing.Should().Throw<FileNotFoundException>();

        var blank = () => _registry.ExtractFile("   ");
        blank.Should().Throw<ArgumentException>();

        var unsupportedPath = PathOf("book.mobi");
        File.WriteAllText(unsupportedPath, "data");
        var actUnsupported = () => _registry.ExtractFile(unsupportedPath);
        actUnsupported.Should().Throw<NotSupportedException>().WithMessage("*mobi*");

        var badFb2 = PathOf("bad.fb2");
        File.WriteAllText(badFb2, "not xml at all");
        var actFb2 = () => _registry.ExtractFile(badFb2);
        actFb2.Should().Throw<InvalidDataException>().WithMessage("*FB2*");

        var badEpub = PathOf("bad.epub");
        File.WriteAllText(badEpub, "not a zip");
        var actEpub = () => _registry.ExtractFile(badEpub);
        actEpub.Should().Throw<InvalidDataException>().WithMessage("*EPUB*");

        var badPdf = PathOf("bad.pdf");
        File.WriteAllText(badPdf, "not a pdf");
        var actPdf = () => _registry.ExtractFile(badPdf);
        actPdf.Should().Throw<InvalidDataException>().WithMessage("*PDF*");

        var badDocx = PathOf("bad.docx");
        File.WriteAllText(badDocx, "not a docx");
        var actDocx = () => _registry.ExtractFile(badDocx);
        actDocx.Should().Throw<InvalidDataException>().WithMessage("*DOCX*");
    }

    [Fact]
    public void HtmlToText_StripsScriptsStylesAndTags_DecodesEntities()
    {
        var html = "<html><head><title>T</title><style>p{color:red}</style></head><body><h1>Title</h1><p>Hello&nbsp;<b>world</b> &amp; friends</p><script>alert(1)</script><br/>Line two</body></html>";

        var text = TextExtractorRegistry.HtmlToText(html);

        text.Should().NotContain("alert").And.NotContain("color:red").And.NotContain("<");
        text.Should().Contain("Title").And.Contain("Hello").And.Contain("world").And.Contain("& friends").And.Contain("Line two");
        TextExtractorRegistry.HtmlToText("").Should().BeEmpty();
    }

    // ── Допоміжні генератори тестових файлів ─────────────────────────────

    private static void CreateEpub(string path, string title, string chapterText)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        WriteEntry(zip, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
        WriteEntry(zip, "META-INF/container.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles>
                <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
              </rootfiles>
            </container>
            """);
        WriteEntry(zip, "OEBPS/content.opf", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" unique-identifier="bookid" version="2.0">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:title>{title}</dc:title>
                <dc:language>en</dc:language>
                <dc:identifier id="bookid">urn:uuid:12345678-1234-1234-1234-123456789012</dc:identifier>
                <dc:creator>Test Author</dc:creator>
              </metadata>
              <manifest>
                <item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/>
                <item id="chap1" href="chapter1.xhtml" media-type="application/xhtml+xml"/>
              </manifest>
              <spine toc="ncx">
                <itemref idref="chap1"/>
              </spine>
            </package>
            """);
        WriteEntry(zip, "OEBPS/toc.ncx", """
            <?xml version="1.0" encoding="utf-8"?>
            <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1">
              <head><meta name="dtb:uid" content="urn:uuid:12345678-1234-1234-1234-123456789012"/></head>
              <docTitle><text>Test</text></docTitle>
              <navMap>
                <navPoint id="nav1" playOrder="1">
                  <navLabel><text>Chapter 1</text></navLabel>
                  <content src="chapter1.xhtml"/>
                </navPoint>
              </navMap>
            </ncx>
            """);
        WriteEntry(zip, "OEBPS/chapter1.xhtml", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml">
              <head><title>Chapter 1</title></head>
              <body><h1>Chapter One</h1><p>{chapterText}</p></body>
            </html>
            """);
    }

    private static void WriteEntry(ZipArchive zip, string name, string content, CompressionLevel level = CompressionLevel.Optimal)
    {
        var entry = zip.CreateEntry(name, level);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string BuildPdf(string text)
    {
        var stream = $"BT /F1 18 Tf 72 720 Td ({text}) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream",
        };

        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(sb.Length);
            sb.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = sb.Length;
        sb.Append("xref\n0 ").Append(objects.Length + 1).Append("\n");
        sb.Append("0000000000 65535 f \n");
        foreach (var off in offsets) sb.Append(off.ToString("D10")).Append(" 00000 n \n");
        sb.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF");
        return sb.ToString();
    }
}
