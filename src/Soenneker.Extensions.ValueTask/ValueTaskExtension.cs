using Soenneker.Extensions.ValueTask.Utils;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Extensions.ValueTask;

/// <summary>
/// A collection of high-performance extension methods for working with <see cref="ValueTask"/> and <see cref="ValueTask{TResult}"/>.
/// These helpers focus on avoiding synchronization-context capture, minimizing allocations, and safely bridging
/// asynchronous code into synchronous execution when required.
/// </summary>
public static class ValueTaskExtension
{
    /// <summary>
    /// Configures an awaiter for the specified <see cref="ValueTask"/> that does not capture
    /// the current synchronization context.
    /// Equivalent to calling <c>ConfigureAwait(false)</c>.
    /// </summary>
    /// <param name="valueTask">The <see cref="ValueTask"/> to configure.</param>
    /// <returns>A configured awaitable that will not resume on the captured context.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ConfiguredValueTaskAwaitable NoSync(this System.Threading.Tasks.ValueTask valueTask) => valueTask.ConfigureAwait(false);

    /// <summary>
    /// Configures an awaiter for the specified <see cref="ValueTask{TResult}"/> that does not capture
    /// the current synchronization context.
    /// Equivalent to calling <c>ConfigureAwait(false)</c>.
    /// </summary>
    /// <typeparam name="T">The result type of the <see cref="ValueTask{TResult}"/>.</typeparam>
    /// <param name="valueTask">The <see cref="ValueTask{TResult}"/> to configure.</param>
    /// <returns>A configured awaitable that will not resume on the captured context.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ConfiguredValueTaskAwaitable<T> NoSync<T>(this ValueTask<T> valueTask) => valueTask.ConfigureAwait(false);

    /// <summary>
    /// Synchronously blocks until the specified <see cref="ValueTask{TResult}"/> completes
    /// and returns its result.
    /// </summary>
    /// <typeparam name="T">The result type of the <see cref="ValueTask{TResult}"/>.</typeparam>
    /// <param name="valueTask">The <see cref="ValueTask{TResult}"/> to wait on.</param>
    /// <returns>The result of the completed operation.</returns>
    /// <remarks>
    /// This method will synchronously block the calling thread and may cause deadlocks
    /// if invoked on a thread with a synchronization context (e.g., UI or ASP.NET).
    /// Prefer <see cref="AwaitSyncSafe{T}(ValueTask{T}, CancellationToken)"/> when safety is required.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T AwaitSync<T>(this ValueTask<T> valueTask) => valueTask.GetAwaiter()
                                                                          .GetResult();

    /// <summary>
    /// Synchronously blocks until the specified <see cref="ValueTask"/> completes.
    /// </summary>
    /// <param name="valueTask">The <see cref="ValueTask"/> to wait on.</param>
    /// <remarks>
    /// This method will synchronously block the calling thread and may cause deadlocks
    /// if invoked on a thread with a synchronization context (e.g., UI or ASP.NET).
    /// Prefer <see cref="AwaitSyncSafe(System.Threading.Tasks.ValueTask, CancellationToken)"/> when a synchronous bridge is unavoidable.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void AwaitSync(this System.Threading.Tasks.ValueTask valueTask) => valueTask.GetAwaiter()
                                                                                              .GetResult();

    /// <summary>
    /// Synchronously waits for a <see cref="ValueTask"/> to complete.
    /// </summary>
    /// <param name="valueTask">The <see cref="ValueTask"/> to wait on.</param>
    /// <param name="cancellationToken">
    /// An optional <see cref="CancellationToken"/> used to cancel the wait operation.
    /// </param>
    /// <exception cref="OperationCanceledException">
    /// Thrown if the provided <paramref name="cancellationToken"/> is canceled.
    /// </exception>
    /// <remarks>
    /// Without cancellation, a pending operation reuses its backing task when available.
    /// Cancelable waits register a continuation so the underlying operation is consumed
    /// even if the caller stops waiting. Avoid blocking a thread required by the operation.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void AwaitSyncSafe(this System.Threading.Tasks.ValueTask valueTask, CancellationToken cancellationToken = default)
    {
        if (valueTask.IsCompleted)
        {
            valueTask.GetAwaiter()
                     .GetResult();
            return;
        }

        WaitPending(valueTask, cancellationToken);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WaitPending(System.Threading.Tasks.ValueTask valueTask, CancellationToken cancellationToken)
    {
        // A pending source cannot be consumed directly. AsTask reuses a backing
        // Task and avoids a separate wait state, event and delegate in that case.
        if (!cancellationToken.CanBeCanceled)
        {
            valueTask.AsTask().GetAwaiter().GetResult();
            return;
        }

        var state = new SyncWaitState(valueTask.ConfigureAwait(false).GetAwaiter());
        state.Wait(cancellationToken);
        state.RethrowIfFaulted();
    }

    /// <summary>
    /// Synchronously waits for a <see cref="ValueTask{TResult}"/> and returns its result.
    /// </summary>
    /// <typeparam name="T">The result type of the <see cref="ValueTask{TResult}"/>.</typeparam>
    /// <param name="valueTask">The <see cref="ValueTask{TResult}"/> to wait on.</param>
    /// <param name="cancellationToken">
    /// An optional <see cref="CancellationToken"/> used to cancel the wait operation.
    /// </param>
    /// <returns>The result of the completed operation.</returns>
    /// <exception cref="OperationCanceledException">
    /// Thrown if the provided <paramref name="cancellationToken"/> is canceled.
    /// </exception>
    /// <remarks>
    /// Without cancellation, a pending operation reuses its backing task when available.
    /// Avoid blocking a thread required by the operation.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T AwaitSyncSafe<T>(this ValueTask<T> valueTask, CancellationToken cancellationToken = default)
    {
        if (valueTask.IsCompleted)
            return valueTask.GetAwaiter()
                            .GetResult();

        return WaitPending(valueTask, cancellationToken);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T WaitPending<T>(ValueTask<T> valueTask, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
            return valueTask.AsTask().GetAwaiter().GetResult();

        var state = new SyncWaitState<T>(valueTask.ConfigureAwait(false).GetAwaiter());
        state.Wait(cancellationToken);
        return state.GetResultOrThrow();
    }

    /// <summary>
    /// Executes the specified <see cref="ValueTask"/> in a fire-and-forget manner,
    /// optionally invoking a callback if an exception occurs.
    /// </summary>
    /// <param name="valueTask">The <see cref="ValueTask"/> to execute.</param>
    /// <param name="onException">
    /// An optional callback invoked if the task faults or is canceled.
    /// If <c>null</c>, exceptions are silently ignored.
    /// </param>
    /// <remarks>
    /// This method ensures that exceptions are always observed to prevent unobserved-task exceptions.
    /// For incomplete tasks, a continuation is registered directly on the awaiter to avoid
    /// async state machine allocations.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FireAndForgetSafe(this System.Threading.Tasks.ValueTask valueTask, Action<Exception>? onException = null)
    {
        if (valueTask.IsCompletedSuccessfully)
        {
            valueTask.GetAwaiter().GetResult();
            return;
        }

        ObserveIncomplete(valueTask, onException);
    }

    private static void ObserveIncomplete(System.Threading.Tasks.ValueTask valueTask, Action<Exception>? onException)
    {
        ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter awaiter = valueTask.ConfigureAwait(false).GetAwaiter();

        if (awaiter.IsCompleted)
        {
            try
            {
                awaiter.GetResult();
            }
            catch (Exception ex)
            {
                InvokeExceptionHandler(onException, ex);
            }

            return;
        }

        var state = new ObserveState(awaiter, onException);
        awaiter.UnsafeOnCompleted(state.Continue);
    }

    /// <summary>
    /// Executes the specified <see cref="ValueTask{TResult}"/> in a fire-and-forget manner,
    /// optionally invoking a callback if an exception occurs.
    /// </summary>
    /// <typeparam name="T">The result type of the <see cref="ValueTask{TResult}"/>.</typeparam>
    /// <param name="valueTask">The <see cref="ValueTask{TResult}"/> to execute.</param>
    /// <param name="onException">
    /// An optional callback invoked if the task faults or is canceled.
    /// If <c>null</c>, exceptions are silently ignored.
    /// </param>
    /// <remarks>
    /// The task result is always consumed to ensure proper completion semantics.
    /// Incomplete tasks are observed via a continuation attached directly to the awaiter
    /// to minimize allocations.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FireAndForgetSafe<T>(this ValueTask<T> valueTask, Action<Exception>? onException = null)
    {
        if (valueTask.IsCompletedSuccessfully)
        {
            _ = valueTask.GetAwaiter()
                         .GetResult();
            return;
        }

        ObserveIncomplete(valueTask, onException);
    }

    private static void ObserveIncomplete<T>(ValueTask<T> valueTask, Action<Exception>? onException)
    {
        ConfiguredValueTaskAwaitable<T>.ConfiguredValueTaskAwaiter awaiter = valueTask.ConfigureAwait(false).GetAwaiter();

        if (awaiter.IsCompleted)
        {
            try
            {
                _ = awaiter.GetResult();
            }
            catch (Exception ex)
            {
                InvokeExceptionHandler(onException, ex);
            }

            return;
        }

        var state = new ObserveState<T>(awaiter, onException);
        awaiter.UnsafeOnCompleted(state.Continue);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void InvokeExceptionHandler(Action<Exception>? handler, Exception exception)
    {
        if (handler is null)
            return;

        try
        {
            handler(exception);
        }
        catch
        {
            // Detached diagnostics must not create another unobserved or unhandled failure.
        }
    }
}
