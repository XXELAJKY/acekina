namespace PatientFlow.Player.Engines;

public interface IDisplayEngine : IDisposable
{
    Task StartAsync(DisplayForm form, ServiceClient client, PlaylistInfo info);
    /// <summary>Nový stav obrazovky zo služby (vyvolanie, informačné okienko).</summary>
    void OnState(StateDto state);
    void OnPlaylistChanged() { }
    string? CurrentItem { get; }
    string? Error { get; }
}
