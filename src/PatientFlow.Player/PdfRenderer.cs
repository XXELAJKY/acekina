using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PatientFlow.Player;

/// <summary>PDF -> PNG cez Windows.Data.Pdf (súčasť Windows 10/11, bez ďalších knižníc). Volá ho služba pri náhľadoch.</summary>
public static class PdfRenderer
{
    public static async Task<int> Render(string pdfPath, string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdfPath));
            var doc = await PdfDocument.LoadFromFileAsync(file);
            for (uint i = 0; i < doc.PageCount; i++)
            {
                using var page = doc.GetPage(i);
                var target = Path.Combine(Path.GetFullPath(outDir), $"slide-{i + 1:000}.png");
                using var stream = new InMemoryRandomAccessStream();
                // šírka 1920 px stačí pre Full HD TV
                var scale = 1920.0 / Math.Max(1, page.Size.Width);
                await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
                {
                    DestinationWidth = 1920,
                    DestinationHeight = (uint)(page.Size.Height * scale),
                    BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,
                });
                stream.Seek(0);
                await using var fs = File.Create(target);
                await stream.AsStreamForRead().CopyToAsync(fs);
            }
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync(ex.Message);
            return 1;
        }
    }
}
