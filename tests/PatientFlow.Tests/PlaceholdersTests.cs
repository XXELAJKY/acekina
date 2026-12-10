using PatientFlow.Core;

namespace PatientFlow.Tests;

public class PlaceholdersTests
{
    private static Call C(string no, string door = "1") => new()
    {
        PatientNo = no, DoorId = door, DoorLabel = door, DisplayId = "tv1",
        ShowAt = DateTimeOffset.UnixEpoch, ShowUntil = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public void Builds_all_acekarna_placeholders()
    {
        var now = new DateTimeOffset(2026, 3, 7, 9, 5, 0, TimeSpan.Zero);
        var v = Placeholders.Build(C("112"), [C("112"), C("111", "2")], now);
        Assert.Equal("112", v["%CISPAC%"]);
        Assert.Equal(Placeholders.FormatInfo(C("112")), v["%INFO%"]);
        Assert.Equal(Placeholders.FormatInfo(C("111", "2")), v["%INFO1%"]);
        Assert.Equal("", v["%INFO2%"]);
        Assert.Contains("2026", v["%DATUM%"]);
        Assert.Matches(@"^\d{1,2}:\d{2}$", v["%CAS%"]);
        Assert.Equal(v["%STAPRO%"], v["%TICKER%"]);
    }

    [Fact]
    public void Apply_replaces_longest_keys_first()
    {
        var v = Placeholders.Build(C("5"), [C("5"), C("4")], DateTimeOffset.Now);
        var text = Placeholders.Apply("A:%INFO% B:%INFO1% C:%CISPAC%", v);
        Assert.Equal($"A:{v["%INFO%"]} B:{v["%INFO1%"]} C:5", text);
    }
}
