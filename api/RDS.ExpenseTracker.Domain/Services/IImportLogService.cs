using RDS.ExpenseTracker.Domain.Common;
using RDS.ExpenseTracker.Domain.Entities;
using RDS.ExpenseTracker.Domain.Models.DataImport;

namespace RDS.ExpenseTracker.Domain.Services;

/// <summary>
/// Registra in <c>ImportLogs</c> i flussi di import sincroni (HTTP, OneDrive): in elaborazione all'avvio, poi con l'esito.
/// Non solleva eccezioni: un errore di scrittura del log non deve far fallire l'import.
/// </summary>
public interface IImportLogService : IService
{
    /// <summary>Registra l'import come in elaborazione, così è visibile nello storico mentre è in corso.</summary>
    /// <param name="source">Tipo di import (es. "BBVA CSV").</param>
    /// <param name="fileName">Nome del file ricevuto.</param>
    /// <param name="userId">Utente proprietario dei dati importati.</param>
    /// <returns>Il log da passare a <see cref="CompleteAsync"/>.</returns>
    Task<ImportLog> StartAsync(string source, string? fileName, int userId);

    /// <summary>Chiude il log con l'esito dell'import; se la registrazione iniziale non era riuscita lo inserisce ora.</summary>
    /// <param name="importLog">Log restituito da <see cref="StartAsync"/>.</param>
    /// <param name="statistics">Statistiche compilate dal servizio di import.</param>
    /// <param name="errors">Messaggi di errore; vuoto o null se l'import è riuscito.</param>
    Task CompleteAsync(ImportLog importLog, ImportStatistics statistics, IEnumerable<string>? errors);
}
