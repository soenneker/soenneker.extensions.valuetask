using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;

namespace Soenneker.Extensions.ValueTask.Tests;

public class ValueTaskExtensionTests
{
    [Test]
    public void AwaitSyncSafe_ShouldConsumePendingPooledResult()
    {
        var source = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        ValueTask<int> operation = ReadAsync(source.Task);
        ThreadPool.QueueUserWorkItem(_ => source.SetResult(42));
        operation.AwaitSyncSafe().Should().Be(42);

        [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder<>))]
        static async ValueTask<int> ReadAsync(Task<int> pending) => await pending.ConfigureAwait(false);
    }

    [Test]
    public void AwaitSyncSafe_ShouldCompleteSuccessfully_WhenValueTaskCompletes()
    {
        // Arrange
        System.Threading.Tasks.ValueTask task = new System.Threading.Tasks.ValueTask(Task.Delay(50, CancellationToken.None));

        // Act
        Action act = () => task.AwaitSyncSafe();

        // Assert
        act.Should().NotThrow();
    }

    [Test]
    public void AwaitSyncSafe_ShouldReturnResult_WhenValueTaskOfTCompletes()
    {
        // Arrange
        ValueTask<int> task = new ValueTask<int>(42);

        // Act
        int result = task.AwaitSyncSafe(CancellationToken.None);

        // Assert
        result.Should().Be(42);
    }

    [Test]
    public void AwaitSyncSafe_ShouldThrowException_WhenValueTaskThrows()
    {
        // Arrange
        System.Threading.Tasks.ValueTask task = new System.Threading.Tasks.ValueTask(Task.FromException(new InvalidOperationException("bad")));

        // Act
        Action act = () => task.AwaitSyncSafe();

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("bad");
    }

    [Test]
    public void AwaitSyncSafe_ShouldThrowException_WhenValueTaskOfTThrows()
    {
        // Arrange
        ValueTask<string> task = new ValueTask<string>(Task.FromException<string>(new ArgumentNullException("param")));

        // Act
        Action act = () => task.AwaitSyncSafe();

        // Assert
        act.Should().Throw<ArgumentNullException>().WithParameterName("param");
    }

    [Test]
    public void AwaitSyncSafe_ShouldHonorCancellationToken()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        System.Threading.Tasks.ValueTask task = new System.Threading.Tasks.ValueTask(Task.Delay(1000, cts.Token));

        // Act
        Action act = () => task.AwaitSyncSafe(cts.Token);

        // Assert
        act.Should().Throw<OperationCanceledException>();
    }

    [Test]
    public void AwaitSyncSafe_TOfT_ShouldHonorCancellationToken()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        ValueTask<string> task = new ValueTask<string>(Task.FromCanceled<string>(cts.Token));

        // Act
        Action act = () => task.AwaitSyncSafe(cts.Token);

        // Assert
        act.Should().Throw<OperationCanceledException>();
    }

    [Test]
    public void AwaitSyncSafe_CancelledWait_CanCompleteUnderlyingOperationLater()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var valueTask = new System.Threading.Tasks.ValueTask(source.Task);

        Action wait = () => valueTask.AwaitSyncSafe(cts.Token);
        wait.Should().Throw<OperationCanceledException>();

        Action complete = source.SetResult;
        complete.Should().NotThrow();
    }

    [Test]
    public async Task FireAndForgetSafe_reports_pending_faults_and_completed_cancellation_once()
    {
        var source = new TaskCompletionSource<int>();
        var error = new InvalidOperationException();
        Exception? received = null;
        var reported = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        new ValueTask<int>(source.Task).FireAndForgetSafe(ex =>
        {
            calls++;
            reported.SetResult(ex);
            throw new InvalidOperationException();
        });
        source.SetException(error);
        (await reported.Task.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeSameAs(error);
        System.Threading.Tasks.ValueTask.FromCanceled(new CancellationToken(true)).FireAndForgetSafe(ex =>
        {
            calls++;
            received = ex;
        });
        received.Should().BeAssignableTo<OperationCanceledException>();
        calls.Should().Be(2);
    }
}
