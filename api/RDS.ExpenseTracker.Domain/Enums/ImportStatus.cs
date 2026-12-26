using System.Text.Json.Serialization;

namespace RDS.ExpenseTracker.Domain.Enums;

/// <summary>
/// Stato di un import registrato in ImportLogs. Quelli caricati dall'app partono da Queued;
/// quelli sincroni (HTTP, OneDrive) direttamente da Processing. Serializzato come stringa nelle API.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ImportStatus>))]
public enum ImportStatus
{
    Queued,
    Processing,
    Completed,
    Failed,
}
