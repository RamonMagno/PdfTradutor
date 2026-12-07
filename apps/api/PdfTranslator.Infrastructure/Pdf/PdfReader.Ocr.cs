using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig.Content;

namespace PdfTranslator.Infrastructure.Pdf;

// Páginas escaneadas (sem camada de texto): OCR com o Tesseract (CLI, instalado no Dockerfile com eng/por/spa).
// O resultado vira linhas (Ln) e segue o mesmo caminho do texto nativo (SplitBlock, Classify...).
// shortcut: figuras de página escaneada se perdem (a imagem da página inteira não entra); recortar regiões grandes sem
// texto do OCR se fizer falta.
public partial class PdfReader
{
    const int OcrDpi = 300;
    const string OcrLanguages = "eng+por+spa";

    // Sem camada de texto e com uma imagem cobrindo metade da página ou mais. Uma capa ilustrada também é assim: por isso o
    // Read só faz OCR se a maioria das páginas do documento for desse jeito (livro escaneado).
    internal static bool IsImageOnly(Page page) =>
        page.Letters.Count(l => !string.IsNullOrWhiteSpace(l.Value)) < 20
        && page.GetImages().Any(i => i.BoundingBox.Width * i.BoundingBox.Height > page.Width * page.Height * .5);

    // Em cache ao lado do PDF ({arquivo}.ocr/{página}.tsv): o OCR leva segundos por página e o Read roda a cada retomada
    // e a cada prévia parcial. Também deixa o texto estável, então os trechos salvos continuam valendo.
    static string OcrTsv(string path, byte[] pdf, Page page)
    {
        var cache = Path.Combine(path + ".ocr", $"{page.Number}.tsv");
        if (File.Exists(cache)) return File.ReadAllText(cache);
        var png = Snapshot(pdf, page.Number - 1, page.Height, new(page.Height, 0, 0, page.Width), OcrDpi);
        var tsv = RunTesseract(png);
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        File.WriteAllText(cache, tsv);
        return tsv;
    }

    static string RunTesseract(byte[] png)
    {
        var psi = new ProcessStartInfo("tesseract") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "stdin", "stdout", "-l", OcrLanguages, "--psm", "1", "tsv" }) psi.ArgumentList.Add(a);
        Process p;
        try { p = Process.Start(psi)!; }
        catch (Win32Exception) { throw new InvalidOperationException("Página escaneada: o OCR precisa do tesseract instalado (o Dockerfile já instala)."); }
        using (p)
        {
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            p.StandardInput.BaseStream.Write(png);
            p.StandardInput.Close();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new InvalidOperationException($"OCR falhou (tesseract {p.ExitCode}): {errors.Result.Trim()}");
            return output.Result;
        }
    }

    /// <summary>
    /// TSV do Tesseract → blocos (um por parágrafo do OCR) de linhas, em pontos com origem embaixo (como o PdfPig).
    /// Colunas: level page block par line word left top width height conf text; só as palavras (level 5) com conf ≥ 0.
    /// Tamanho da fonte ≈ altura das palavras da linha.
    /// </summary>
    internal static List<List<Ln>> ParseTsv(string tsv, double pageH, int dpi)
    {
        double k = 72.0 / dpi;
        var words = tsv.Split('\n').Skip(1).Select(l => l.TrimEnd('\r').Split('\t'))
            .Where(c => c.Length >= 12 && c[0] == "5" && double.Parse(c[10], CultureInfo.InvariantCulture) >= 0 && c[11].Trim().Length > 0)
            .Select(c => (Par: (c[2], c[3]), Line: (c[2], c[3], c[4]), L: int.Parse(c[6]) * k, T: int.Parse(c[7]) * k, W: int.Parse(c[8]) * k, H: int.Parse(c[9]) * k, Text: c[11].Trim()));
        return [.. words.GroupBy(w => w.Par).Select(par => par.GroupBy(w => w.Line)
            .Select(line => new Ln(pageH - line.Min(w => w.T), pageH - line.Max(w => w.T + w.H), line.Min(w => w.L), line.Max(w => w.L + w.W),
                R(line.Select(w => w.H).Order().ElementAt(line.Count() / 2)), string.Join(" ", line.Select(w => w.Text)), "", false))
            .OrderByDescending(l => l.Top).ToList())];
    }
}
