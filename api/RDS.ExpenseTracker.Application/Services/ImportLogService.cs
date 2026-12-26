using Microsoft.Extensions.Logging;
using RDS.ExpenseTracker.Domain.Entities;
using RDS.ExpenseTracker.Domain.Enums;
using RDS.ExpenseTracker.Domain.Models.DataImport;
using RDS.ExpenseTracker.Domain.Repositories;
using RDS.ExpenseTracker.Domain.Services;

namespace RDS.ExpenseTracker.Application.Services;

public class ImportLogService : IImportLogService
{
    internal const int SourceMaxLength = 50;
    internal const int FileNameMaxLength = 260;
    private const int ErrorMessageMaxLength = 4000;

    private readonly IImportLogRepository _importLogRepository;
    private readonly ILogger<ImportLogService> _logger;

    public ImportLogService(IImportLogRepository importLogRepository, ILogger<ImportLogService> logger)
    {
        _importLogRepository = importLogRepository ?? throw new ArgumentNullException(nameof(importLogRepository));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ImportLog> StartAsync(string source, string? fileName, int userId)
    {
        var now = DateTime.UtcNow;
        var importLog = new ImportLog
        {
            ImportedOn = now,
            StartedOn = now,
            UserId = userId,
            Status = ImportStatus.Processing,
            Source = Truncate(source, SourceMaxLength) ?? string.Empty,
            FileName = Truncate(fileName, FileNameMaxLength),
        };

        await TrySaveAsync(importLog);
        return importLog;
    }

    public async Task CompleteAsync(ImportLog importLog, ImportStatistics statistics, IEnumerable<string>? errors)
    {
        ArgumentNullException.ThrowIfNull(importLog);
        ArgumentNullException.ThrowIfNull(statistics);

        ApplyOutcome(importLog, statistics, errors);
        importLog.CompletedOn = DateTime.UtcNow;

        await TrySaveAsync(importLog);
    }

    private async Task TrySaveAsync(ImportLog importLog)
    {
        try
        {
            if (importLog.Id == 0)
                await _importLogRepository.SaveImportLog(importLog);
            else
                await _importLogRepository.UpdateImportLog(importLog);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record import log. Source={Source}, FileName={FileName}, UserId={UserId}, Status={Status}",
                importLog.Source, importLog.FileName, importLog.UserId, importLog.Status);
        }
    }

    /// <summary>
    /// Copia nel log statistiche ed errori dell'import e imposta lo stato finale:
    /// <see cref="ImportStatus.Failed"/> se ci sono errori, altrimenti <see cref="ImportStatus.Completed"/>.
    /// </summary>
    internal static void ApplyOutcome(ImportLog importLog, ImportStatistics statistics, IEnumerable<string>? errors)
    {
        var errorMessages = errors?.Where(e => !string.IsNullOrWhiteSpace(e)).ToList() ?? [];

        importLog.AccountId = statistics.AccountId ?? importLog.AccountId;
        importLog.MinTransactionDate = statistics.MinTransactionDate;
        importLog.MaxTransactionDate = statistics.MaxTransactionDate;
        importLog.NewTransactionsCount = statistics.NewTransactionsCount;
        importLog.NewTransfersCount = statistics.NewTransfersCount;
        importLog.SkippedDuplicatesCount = statistics.SkippedDuplicatesCount;
        importLog.ErrorMessage = errorMessages.Count > 0
            ? Truncate(string.Join(" | ", errorMessages), ErrorMessageMaxLength)
            : null;
        importLog.Status = errorMessages.Count > 0 ? ImportStatus.Failed : ImportStatus.Completed;
    }

    internal static string? Truncate(string? value, int maxLength)
        => value is { Length: > 0 } && value.Length > maxLength ? value[..maxLength] : value;
}
