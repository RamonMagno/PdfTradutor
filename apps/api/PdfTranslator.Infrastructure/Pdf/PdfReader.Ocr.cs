using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig.Content;

namespace PdfTranslator.Infrastructure.Pdf;

// Páginas escaneadas (sem camada de texto): OCR com o Tesseract (CLI, instalado no Dockerfile com eng/por/spa).
// O resultado vira linhas (PdfLine) e segue o mesmo caminho do texto nativo (SplitBlock, Classify...).
// shortcut: figuras de página escaneada se perdem (a imagem da página inteira não entra); recortar regiões grandes sem
// texto do OCR se fizer falta.
public partial class PdfReader
{
    const int OcrDpi = 300;
    const string OcrLanguages = "eng+por+spa";
    const int MinTextLettersPerPage = 20;

    // Colunas do TSV do Tesseract.
    const int TsvLevel = 0, TsvBlock = 2, TsvParagraph = 3, TsvLine = 4;
    const int TsvLeft = 6, TsvTop = 7, TsvWidth = 8, TsvHeight = 9, TsvConfidence = 10, TsvText = 11;
    const string TsvWordLevel = "5";

    // Sem camada de texto e com uma imagem cobrindo metade da página ou mais. Uma capa ilustrada também é assim: por isso o
    // Read só faz OCR se a maioria das páginas do documento for desse jeito (livro escaneado).
    internal static bool IsImageOnly(Page page)
    {
        int visibleLetters = page.Letters.Count(letter => !string.IsNullOrWhiteSpace(letter.Value));
        double halfPageArea = page.Width * page.Height * .5;
        bool hasLargeImage = page.GetImages().Any(image => image.BoundingBox.Width * image.BoundingBox.Height > halfPageArea);
        return visibleLetters < MinTextLettersPerPage && hasLargeImage;
    }

    // Em cache ao lado do PDF ({arquivo}.ocr/{página}.tsv): o OCR leva segundos por página e o Read roda a cada retomada
    // e a cada prévia parcial. Também deixa o texto estável, então os trechos salvos continuam valendo.
    static string OcrTsv(string path, byte[] pdf, Page page)
    {
        var cachePath = Path.Combine(path + ".ocr", $"{page.Number}.tsv");
        if (File.Exists(cachePath))
        {
            return File.ReadAllText(cachePath);
        }

        var fullPage = new Box(page.Height, 0, 0, page.Width);
        var png = Snapshot(pdf, page.Number - 1, page.Height, fullPage, OcrDpi);
        var tsv = RunTesseract(png);

        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        File.WriteAllText(cachePath, tsv);
        return tsv;
    }

    static string RunTesseract(byte[] png)
    {
        var startInfo = new ProcessStartInfo("tesseract")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "stdin", "stdout", "-l", OcrLanguages, "--psm", "1", "tsv" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)!;
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Página escaneada: o OCR precisa do tesseract instalado (o Dockerfile já instala).");
        }

        using (process)
        {
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            process.StandardInput.BaseStream.Write(png);
            process.StandardInput.Close();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"OCR falhou (tesseract {process.ExitCode}): {errorTask.Result.Trim()}");
            }

            return outputTask.Result;
        }
    }

    /// <summary>
    /// TSV do Tesseract → blocos (um por parágrafo do OCR) de linhas, em pontos com origem embaixo (como o PdfPig).
    /// Colunas: level page block par line word left top width height conf text; só as palavras (level 5) com conf ≥ 0.
    /// Tamanho da fonte ≈ altura das palavras da linha.
    /// </summary>
    internal static List<List<PdfLine>> ParseTsv(string tsv, double pageHeight, int dpi)
    {
        double pointsPerPixel = 72.0 / dpi;

        var words = tsv.Split('\n')
            .Skip(1) // cabeçalho
            .Select(row => row.TrimEnd('\r').Split('\t'))
            .Where(columns => columns.Length >= 12
                && columns[TsvLevel] == TsvWordLevel
                && double.Parse(columns[TsvConfidence], CultureInfo.InvariantCulture) >= 0
                && columns[TsvText].Trim().Length > 0)
            .Select(columns => new
            {
                Paragraph = (columns[TsvBlock], columns[TsvParagraph]),
                Line = (columns[TsvBlock], columns[TsvParagraph], columns[TsvLine]),
                Left = int.Parse(columns[TsvLeft]) * pointsPerPixel,
                Top = int.Parse(columns[TsvTop]) * pointsPerPixel,
                Width = int.Parse(columns[TsvWidth]) * pointsPerPixel,
                Height = int.Parse(columns[TsvHeight]) * pointsPerPixel,
                Text = columns[TsvText].Trim(),
            });

        return words
            .GroupBy(word => word.Paragraph)
            .Select(paragraph => paragraph
                .GroupBy(word => word.Line)
                .Select(line =>
                {
                    double medianHeight = line.Select(word => word.Height).Order().ElementAt(line.Count() / 2);
                    return new PdfLine(
                        Top: pageHeight - line.Min(word => word.Top),
                        Bottom: pageHeight - line.Max(word => word.Top + word.Height),
                        Left: line.Min(word => word.Left),
                        Right: line.Max(word => word.Left + word.Width),
                        Size: RoundToHalf(medianHeight),
                        Text: string.Join(" ", line.Select(word => word.Text)),
                        BoldTerm: "",
                        AllBold: false);
                })
                .OrderByDescending(line => line.Top)
                .ToList())
            .ToList();
    }
}
