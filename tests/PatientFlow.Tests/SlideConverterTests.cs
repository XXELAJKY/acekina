using Microsoft.Extensions.Logging.Abstractions;
using PatientFlow.Core;
using PatientFlow.Service.Services;

namespace PatientFlow.Tests;

public class SlideConverterTests
{
    /// <summary>Prevod pptx -> PNG cez LibreOffice; ak LibreOffice alebo pdftoppm chýba, test sa preskočí.</summary>
    [Fact]
    public async Task Converts_sample_presentation_to_slide_images()
    {
        if (LibreOfficeLocator.Find() is null || OperatingSystem.IsWindows() || !File.Exists("/usr/bin/pdftoppm") && !File.Exists("/usr/local/bin/pdftoppm"))
            return;
        using var t = new TempDir();
        var conv = new SlideConverter(NullLogger<SlideConverter>.Instance);
        var n = await conv.ConvertAsync(Path.Combine(Samples.Dir, "prezentace", "oznamy.pptx"), t.Sub("out"), CancellationToken.None);
        Assert.Equal(3, n);
        Assert.True(File.Exists(Path.Combine(t.Path, "out", "slide-001.png")));
    }
}
