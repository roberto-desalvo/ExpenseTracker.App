using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RDS.ExpenseTracker.Application.Services;
using RDS.ExpenseTracker.Domain.Dtos.Requests;
using RDS.ExpenseTracker.Domain.Entities;
using RDS.ExpenseTracker.Domain.Enums;
using RDS.ExpenseTracker.Domain.Models.DataImport;
using RDS.ExpenseTracker.Domain.Repositories;

namespace RDS.ExpenseTracker.Tests;

public class ImportLogServiceTests
{
    private const int TestUserId = 1;

    [Fact]
    public async Task CompleteAsync_SavesStatistics_WithoutError_WhenImportSucceeded()
    {
        var repository = new FakeImportLogRepository();
        var service = new ImportLogService(repository, NullLogger<ImportLogService>.Instance);

        var statistics = new ImportStatistics
        {
            AccountId = 7,
            NewTransactionsCount = 5,
            NewTransfersCount = 1,
            SkippedDuplicatesCount = 3,
        };
        statistics.TrackDates([new DateTime(2026, 3, 10), null, new DateTime(2026, 1, 2), new DateTime(2026, 2, 15)]);

        var started = await service.StartAsync("Sella CSV", "sella.csv", TestUserId);
        repository.SavedLogs.Should().ContainSingle().Which.Status.Should().Be(ImportStatus.Processing);
        started.StartedOn.Should().NotBeNull();
        started.CompletedOn.Should().BeNull();

        await service.CompleteAsync(started, statistics, errors: null);

        repository.UpdateCount.Should().Be(1);

        var log = repository.SavedLogs.Should().ContainSingle().Subject;
        log.Status.Should().Be(ImportStatus.Completed);
        log.CompletedOn.Should().NotBeNull();
        log.UserId.Should().Be(TestUserId);
        log.Source.Should().Be("Sella CSV");
        log.FileName.Should().Be("sella.csv");
        log.AccountId.Should().Be(7);
        log.MinTransactionDate.Should().Be(new DateTime(2026, 1, 2));
        log.MaxTransactionDate.Should().Be(new DateTime(2026, 3, 10));
        log.NewTransactionsCount.Should().Be(5);
        log.NewTransfersCount.Should().Be(1);
        log.SkippedDuplicatesCount.Should().Be(3);
        log.ErrorMessage.Should().BeNull();
        log.ImportedOn.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task CompleteAsync_JoinsAndTruncatesErrors_WhenImportFailed()
    {
        var repository = new FakeImportLogRepository();
        var service = new ImportLogService(repository, NullLogger<ImportLogService>.Instance);

        var started = await service.StartAsync("BBVA CSV", "bbva.csv", TestUserId);
        await service.CompleteAsync(started, new ImportStatistics(),
            ["Import failed: first", "", new string('x', 5000)]);

        var log = repository.SavedLogs.Should().ContainSingle().Subject;
        log.Status.Should().Be(ImportStatus.Failed);
        log.ErrorMessage.Should().StartWith("Import failed: first | xxx");
        log.ErrorMessage!.Length.Should().Be(4000);
    }

    [Fact]
    public async Task StartAndComplete_DoNotThrow_WhenRepositoryFails()
    {
        var repository = new FakeImportLogRepository { ThrowOnSave = true };
        var service = new ImportLogService(repository, NullLogger<ImportLogService>.Instance);

        var act = async () =>
        {
            var started = await service.StartAsync("Excel", "import.xlsx", TestUserId);
            await service.CompleteAsync(started, new ImportStatistics(), null);
        };

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task CompleteAsync_InsertsTheLog_WhenTheInitialSaveFailed()
    {
        var repository = new FakeImportLogRepository { ThrowOnSave = true };
        var service = new ImportLogService(repository, NullLogger<ImportLogService>.Instance);

        var started = await service.StartAsync("Sella CSV", "sella.csv", TestUserId);
        repository.ThrowOnSave = false;
        await service.CompleteAsync(started, new ImportStatistics(), null);

        repository.SavedLogs.Should().ContainSingle().Which.Status.Should().Be(ImportStatus.Completed);
        repository.UpdateCount.Should().Be(0);
    }

    private sealed class FakeImportLogRepository : IImportLogRepository
    {
        public List<ImportLog> SavedLogs { get; } = [];
        public bool ThrowOnSave { get; set; }
        public int UpdateCount { get; private set; }

        public Task SaveImportLog(ImportLog importLog)
        {
            if (ThrowOnSave)
                throw new InvalidOperationException("Database unavailable");

            importLog.Id = SavedLogs.Count + 1;
            SavedLogs.Add(importLog);
            return Task.CompletedTask;
        }

        public Task UpdateImportLog(ImportLog importLog)
        {
            UpdateCount++;
            return Task.CompletedTask;
        }

        public Task FailInterruptedImportLogs(int userId, DateTime startedBefore, string errorMessage) => throw new NotSupportedException();
        public Task<ImportLog?> GetImportLog(int id) => throw new NotSupportedException();
        public Task<(IEnumerable<ImportLog> Items, int TotalCount)> GetPagedImportLogs(ImportLogQueryRequest request, int userId) => throw new NotSupportedException();

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }
}
