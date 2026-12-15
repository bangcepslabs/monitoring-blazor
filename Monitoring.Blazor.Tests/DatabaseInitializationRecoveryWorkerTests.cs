using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DatabaseInitializationRecoveryWorkerTests
{
    [Fact]
    public async Task RetriesFailedInitializationAndMarksDatabaseReadyAfterRecovery()
    {
        var healthState = new DatabaseInitializationHealthState();
        var initializer = new RecoveringDatabaseInitializer();
        var worker = new DatabaseInitializationRecoveryWorker(
            initializer,
            healthState,
            new DatabaseInitializationRetryOptions(TimeSpan.FromMilliseconds(1)),
            NullLogger<DatabaseInitializationRecoveryWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await initializer.SecondAttemptStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(healthState.IsReady);
            Assert.Equal(nameof(InvalidOperationException), healthState.FailureType);

            initializer.AllowSecondAttemptToSucceed();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!healthState.IsReady)
            {
                await Task.Delay(1, timeout.Token);
            }

            Assert.True(healthState.IsReady);
            Assert.Null(healthState.FailureType);
            Assert.Equal(2, initializer.Attempts);
        }
        finally
        {
            initializer.AllowSecondAttemptToSucceed();
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private sealed class RecoveringDatabaseInitializer : IDatabaseInitializationRunner
    {
        private readonly TaskCompletionSource _secondAttemptStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _allowSecondAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Attempts { get; private set; }

        public TaskCompletionSource SecondAttemptStarted => _secondAttemptStarted;

        public void AllowSecondAttemptToSucceed() => _allowSecondAttempt.TrySetResult();

        public async Task InitializeAsync(CancellationToken cancellationToken)
        {
            Attempts++;
            if (Attempts == 1)
            {
                throw new InvalidOperationException("Simulated database startup failure.");
            }

            _secondAttemptStarted.TrySetResult();
            await _allowSecondAttempt.Task.WaitAsync(cancellationToken);
        }
    }
}
