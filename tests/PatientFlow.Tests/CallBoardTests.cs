using PatientFlow.Core;

namespace PatientFlow.Tests;

public class CallBoardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    private static (CallBoard board, AppSettings s) Make(Action<AppSettings>? cfg = null)
    {
        var s = new AppSettings
        {
            Displays = [new DisplayConfig { Id = "tv1" }, new DisplayConfig { Id = "tv2" }],
            Doors = [new DoorConfig { Id = "1", Label = "1", DisplayId = "tv1" }, new DoorConfig { Id = "2", Label = "Sono", DisplayId = "tv2" }],
        };
        cfg?.Invoke(s);
        return (new CallBoard(() => s), s);
    }

    [Fact]
    public void Call_shows_for_Doba_seconds()
    {
        var (b, _) = Make();
        b.Add(new NisMessage("101", "1", null), T0);
        Assert.Equal("101", b.GetState("tv1", T0.AddSeconds(4.9)).Current?.PatientNo);
        Assert.Null(b.GetState("tv1", T0.AddSeconds(5)).Current);
    }

    [Fact]
    public void Calls_arriving_together_are_shown_one_after_another()
    {
        var (b, _) = Make();
        b.Add(new NisMessage("101", "1", null), T0);
        b.Add(new NisMessage("102", "1", null), T0);
        b.Add(new NisMessage("103", "1", null), T0.AddSeconds(1));
        Assert.Equal("101", b.GetState("tv1", T0.AddSeconds(1)).Current?.PatientNo);
        Assert.Equal(2, b.GetState("tv1", T0.AddSeconds(1)).Queued);
        Assert.Equal("102", b.GetState("tv1", T0.AddSeconds(6)).Current?.PatientNo);
        Assert.Equal("103", b.GetState("tv1", T0.AddSeconds(11)).Current?.PatientNo);
        Assert.Null(b.GetState("tv1", T0.AddSeconds(15)).Current);
    }

    [Fact]
    public void Info_keeps_newest_Radky_rows()
    {
        var (b, _) = Make();
        for (var i = 0; i < 5; i++) b.Add(new NisMessage($"{100 + i}", "1", null), T0.AddSeconds(i * 10));
        var info = b.GetState("tv1", T0.AddSeconds(45)).Info;
        Assert.Equal(["104", "103", "102"], info.Select(c => c.PatientNo));
    }

    [Fact]
    public void Rows_expire_after_Expirace()
    {
        var (b, _) = Make();
        b.Add(new NisMessage("101", "1", null), T0);
        Assert.Single(b.GetState("tv1", T0.AddSeconds(59)).Info);
        Assert.Empty(b.GetState("tv1", T0.AddSeconds(60)).Info);
    }

    [Fact]
    public void Expirace_zero_never_expires()
    {
        var (b, _) = Make(s => s.ExpiryS = 0);
        b.Add(new NisMessage("101", "1", null), T0);
        Assert.Single(b.GetState("tv1", T0.AddHours(5)).Info);
    }

    [Fact]
    public void Doors_route_to_their_display()
    {
        var (b, _) = Make();
        b.Add(new NisMessage("101", "1", null), T0);
        var c = b.Add(new NisMessage("201", "2", "z NIS"), T0);
        Assert.Equal("tv2", c.DisplayId);
        Assert.Equal("Sono", c.DoorLabel); // vlastný názov z konzoly má prednosť
        Assert.Equal("101", b.GetState("tv1", T0).Current?.PatientNo);
        Assert.Equal("201", b.GetState("tv2", T0).Current?.PatientNo);
    }

    [Fact]
    public void Unknown_door_goes_to_first_display_with_nis_label()
    {
        var (b, _) = Make();
        var c = b.Add(new NisMessage("301", "9", "Ambulancia 9"), T0);
        Assert.Equal(("tv1", "Ambulancia 9"), (c.DisplayId, c.DoorLabel));
    }
}
