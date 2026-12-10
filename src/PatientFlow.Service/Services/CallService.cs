using PatientFlow.Core;

namespace PatientFlow.Service.Services;

/// <summary>Zaregistruje volanie (z XML alebo z API), uloží ho a oznámi prehrávačom.</summary>
public sealed class CallService(AppState state, EventHub hub, ILogger<CallService> log)
{
    public Call Register(NisMessage msg, string source, string? sourceFile = null)
    {
        var now = state.Time.GetUtcNow();
        var call = state.Board.Add(msg, now, source, sourceFile);
        try
        {
            var id = state.Store.InsertCall(call);
            state.Board.SetId(call, id);
            call = call with { Id = id };
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Volanie sa nepodarilo uložiť do databázy");
        }
        state.LastCallAt = now;
        hub.Publish("call", call, call.DisplayId);
        log.LogInformation("Vyvolanie {Patient} -> dvere {Door} ({Display}), zdroj {Source}", call.PatientNo, call.DoorLabel, call.DisplayId, source);
        return call;
    }
}
