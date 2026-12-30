using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Shiny.Mediator;

namespace ShinyWonderland.Infrastructure;


// the outermost middleware of every pipeline, so the duration covers caching, offline, resilience and the handler
// with no reflection of their own - the instrumentation does the work, these only fit it to each pipeline


[MiddlewareOrder(Int32.MinValue)]
public sealed class DiagnosticsRequestMiddleware<TRequest, TResult>(MediatorInstrumentation instrumentation)
    : IRequestMiddleware<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public Task<TResult> Process(IMediatorContext context, RequestHandlerDelegate<TResult> next, CancellationToken cancellationToken)
        => instrumentation.Track("request", context, () => next(), true);
}


[MiddlewareOrder(Int32.MinValue)]
public sealed class DiagnosticsCommandMiddleware<TCommand>(MediatorInstrumentation instrumentation)
    : ICommandMiddleware<TCommand> where TCommand : ICommand
{
    public Task Process(IMediatorContext context, CommandHandlerDelegate next, CancellationToken cancellationToken)
        => instrumentation.Track("command", context, async () =>
        {
            await next().ConfigureAwait(false);
            return true;
        }, false);
}


[MiddlewareOrder(Int32.MinValue)]
public sealed class DiagnosticsEventMiddleware<TEvent>(MediatorInstrumentation instrumentation)
    : IEventMiddleware<TEvent> where TEvent : IEvent
{
    // runs once per event handler, so each handler is timed - and fails - on its own
    public Task Process(IMediatorContext context, EventHandlerDelegate next, CancellationToken cancellationToken)
        => instrumentation.Track("event", context, async () =>
        {
            await next().ConfigureAwait(false);
            return true;
        }, false);
}


[MiddlewareOrder(Int32.MinValue)]
public sealed class DiagnosticsStreamRequestMiddleware<TRequest, TResult>(MediatorInstrumentation instrumentation)
    : IStreamRequestMiddleware<TRequest, TResult> where TRequest : IStreamRequest<TResult>
{
    // timed from the first pull until the stream ends, fails or the caller stops reading
    public async IAsyncEnumerable<TResult> Process(
        IMediatorContext context,
        StreamRequestHandlerDelegate<TResult> next,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var start = Stopwatch.GetTimestamp();
        Exception? failure = null;
        instrumentation.Begin("stream", context, true);

        var enumerator = next().GetAsyncEnumerator(cancellationToken);
        try
        {
            var hasNext = true;
            while (hasNext)
            {
                // a yield can't sit inside a try with a catch, so only the pull is guarded
                try
                {
                    hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    failure = ex;
                    throw;
                }

                if (hasNext)
                    yield return enumerator.Current;
            }
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
            instrumentation.End("stream", context, start, failure);
        }
    }
}


/// <summary>
/// Marks the mediator's span failed for an exception thrown outside the middleware (no handler found, a contract that
/// didn't validate). Never handles it: the exception carries on to the caller, as it did with Sentry's.
/// </summary>
public sealed class DiagnosticsExceptionHandler : IExceptionHandler
{
    public Task<bool> Handle(IMediatorContext context, Exception exception)
    {
        if (context.Activity is { IsAllDataRequested: true } activity && activity.Status != ActivityStatusCode.Error)
            MediatorInstrumentation.MarkFailed(activity, exception);

        return Task.FromResult(false);
    }
}


public static class MediatorDiagnosticsExtensions
{
    /// <summary>
    /// Mediator telemetry through Microsoft.Extensions.Diagnostics - metrics on the <c>shiny.mediator</c> meter and the
    /// mediator's <c>shiny.mediator</c> spans named and tagged - in place of <c>UseSentry()</c>.
    /// </summary>
    public static ShinyMediatorBuilder UseDiagnostics(this ShinyMediatorBuilder builder)
    {
        builder.Services.AddMetrics();
        builder.Services.AddSingleton<MediatorInstrumentation>();
        builder.AddExceptionHandler<DiagnosticsExceptionHandler>();
        builder.AddOpenRequestMiddleware(typeof(DiagnosticsRequestMiddleware<,>), ServiceLifetime.Singleton);
        builder.AddOpenCommandMiddleware(typeof(DiagnosticsCommandMiddleware<>), ServiceLifetime.Singleton);
        builder.AddOpenEventMiddleware(typeof(DiagnosticsEventMiddleware<>), ServiceLifetime.Singleton);
        builder.AddOpenStreamMiddleware(typeof(DiagnosticsStreamRequestMiddleware<,>), ServiceLifetime.Singleton);
        return builder;
    }
}
