using RDS.ExpenseTracker.Domain.Dtos.Requests;
using RDS.ExpenseTracker.Domain.Entities;

namespace RDS.ExpenseTracker.Domain.Repositories;

public interface IImportLogRepository : IRepositoryBase
{
    // Salva subito il log, scartando eventuali modifiche non salvate lasciate nel contesto da un import fallito.
    Task SaveImportLog(ImportLog importLog);

    // Aggiorna un log esistente (stato ed esito dell'import), con la stessa pulizia del contesto di SaveImportLog.
    Task UpdateImportLog(ImportLog importLog);

    // Chiude come falliti gli import dell'utente rimasti in elaborazione da prima di startedBefore (processo interrotto).
    Task FailInterruptedImportLogs(int userId, DateTime startedBefore, string errorMessage);

    Task<ImportLog?> GetImportLog(int id);
    Task<(IEnumerable<ImportLog> Items, int TotalCount)> GetPagedImportLogs(ImportLogQueryRequest request, int userId);
}
