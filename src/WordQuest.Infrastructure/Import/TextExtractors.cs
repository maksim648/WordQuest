using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;
using VersOne.Epub;
using WordQuest.Application.Text;
using WordQuest.Domain;

namespace WordQuest.Infrastructure.Import;

/// <summary>Реєстр витягувачів тексту: TXT, EPUB, FB2, PDF, DOCX та вставлений текст.</summary>
public sealed class TextExtractorRegistry : ITextExtractorRegistry
{
    private static readonly string[] Extensions = { ".txt", ".epub", ".fb2", ".pdf", ".docx" };

    static TextExtractorRegistry()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { /* необов'язково */ }
    }

    public IReadOnlyList<string> SupportedExtensions => Extensions;

    public ExtractedText ExtractFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Шлях до файлу порожній.", nameof(path));
        if (!File.Exists(path)) throw new FileNotFoundException("Файл не знайдено.", path);

        var ext = Path.GetExtension(path).ToLowerInvariant();
        var title = Path.GetFileNameWithoutExtension(path);
        switch (ext)
        {
            case ".txt":
                return new ExtractedText(title, ReadTextFile(path), SourceType.Text, path);
            case ".epub":
            {
                var text = ExtractEpub(path, ref title);
                return new ExtractedText(title, text, SourceType.Book, path);
            }
            case ".fb2":
            {
                var text = ExtractFb2(path, ref title);
                return new ExtractedText(title, text, SourceType.Book, path);
            }
            case ".pdf":
                return new ExtractedText(title, ExtractPdf(path), SourceType.Book, path);
            case ".docx":
                return new ExtractedText(title, ExtractDocx(path), SourceType.Book, path);
            default:
                throw new NotSupportedException($"Формат «{ext}» не підтримується. Доступні: {string.Join(", ", Extensions)}.");
        }
    }

    public ExtractedText FromPlainText(string text, string title)
    {
        var t = (title ?? string.Empty).Trim();
        if (t.Length == 0) t = "Вставлений текст";
        return new ExtractedText(t, Clean(text ?? string.Empty), SourceType.Text, null);
    }

    private static string ReadTextFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return Clean(utf8.GetString(bytes, offset, bytes.Length - offset));
        }
        catch (DecoderFallbackException)
        {
            try { return Clean(Encoding.GetEncoding(1251).GetString(bytes)); }
            catch { return Clean(Encoding.Latin1.GetString(bytes)); }
        }
    }

    private static string ExtractEpub(string path, ref string title)
    {
        try
        {
            var book = EpubReader.ReadBook(path);
            if (!string.IsNullOrWhiteSpace(book.Title)) title = book.Title.Trim();
            var sb = new StringBuilder();
            foreach (var chapter in book.ReadingOrder)
            {
                if (!string.IsNullOrWhiteSpace(chapter.Content))
                    sb.Append(HtmlToText(chapter.Content)).Append("\n\n");
            }
            if (sb.Length == 0 && book.Content?.Html is not null)
            {
                foreach (var file in book.Content.Html.Local.Values)
                    if (!string.IsNullOrWhiteSpace(file.Content)) sb.Append(HtmlToText(file.Content)).Append("\n\n");
            }
            return Clean(sb.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("Не вдалося прочитати EPUB-файл: " + ex.Message, ex);
        }
    }

    private static string ExtractFb2(string path, ref string title)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true, IgnoreProcessingInstructions = true };
            using var stream = File.OpenRead(path);
            using var reader = XmlReader.Create(stream, settings);
            var doc = XDocument.Load(reader);
            var ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            var bookTitle = doc.Root?.Element(ns + "description")?.Element(ns + "title-info")?.Element(ns + "book-title")?.Value;
            if (!string.IsNullOrWhiteSpace(bookTitle)) title = bookTitle.Trim();
            var sb = new StringBuilder();
            foreach (var body in doc.Root?.Elements(ns + "body") ?? Enumerable.Empty<XElement>())
            {
                if ((string?)body.Attribute("name") == "notes") continue;
                var bodyTitle = body.Element(ns + "title")?.Value;
                if (!string.IsNullOrWhiteSpace(bodyTitle)) sb.AppendLine(bodyTitle.Trim());
                foreach (var p in body.Descendants(ns + "p"))
                {
                    var text = p.Value.Trim();
                    if (text.Length > 0) sb.AppendLine(text);
                }
            }
            return Clean(sb.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("Не вдалося прочитати FB2-файл: " + ex.Message, ex);
        }
    }

    private static string ExtractPdf(string path)
    {
        try
        {
            using var doc = PdfDocument.Open(path);
            var sb = new StringBuilder();
            foreach (var page in doc.GetPages())
            {
                sb.Append(page.Text).Append("\n\n");
            }
            return Clean(sb.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("Не вдалося прочитати PDF-файл: " + ex.Message, ex);
        }
    }

    private static string ExtractDocx(string path)
    {
        try
        {
            using var doc = WordprocessingDocument.Open(path, false);
            var body = doc.MainDocumentPart?.Document?.Body;
            if (body is null) return string.Empty;
            var sb = new StringBuilder();
            foreach (var para in body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>())
            {
                var text = para.InnerText;
                if (!string.IsNullOrWhiteSpace(text)) sb.AppendLine(text.Trim());
            }
            return Clean(sb.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("Не вдалося прочитати DOCX-файл: " + ex.Message, ex);
        }
    }

    public static string HtmlToText(string html)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        var s = Regex.Replace(html, @"<(script|style|head)[^>]*>.*?</\1>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<br\s*/?>|</p>|</div>|</h[1-6]>|</li>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>]+>", " ");
        return System.Net.WebUtility.HtmlDecode(s);
    }

    private static string Clean(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var s = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ');
        s = Regex.Replace(s, @"[ \t]+", " ");
        s = Regex.Replace(s, @" *\n *", "\n");
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }
}
