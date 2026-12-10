namespace PatientFlow.Core;

public sealed record HealthEvent(DateTimeOffset Time, string Component, string Level, string Message);
