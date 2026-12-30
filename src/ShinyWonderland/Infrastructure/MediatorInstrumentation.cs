using System.Diagnostics;
using System.Diagnostics.Metrics;
using Shiny.Mediator;
using Shiny.Mediator.Infrastructure;

namespace ShinyWonderland.Infrastructure;


/// <summary>
/// Mediator telemetry through System.Diagnostics, in place of the Sentry middleware: a counter and a duration histogram
/// for every request, command, event and stream (a <see cref="Meter"/> from <see cref="IMeterFactory"/>), and the
/// mediator's own span - <see cref="MediatorActivitySource"/> - named for the message and tagged with its handler,
/// contract key, headers and any error. Anything listening (Glint, OpenTelemetry, dotnet-counters) picks it up by name;
/// with nothing listening the span is null and the instruments are disabled, so it costs next to nothing.
/// </summary>
public sealed class MediatorInstrumentation : IDisposable
{
    /// <summary>The meter's name - the same as the mediator's <see cref="ActivitySource"/>, so one name finds both.</summary>
    public const string MeterName = "shiny.mediator";

    public const string KindTag = "mediator.kind";
    public const string MessageTypeTag = "mediator.message_type";
    public const string HandlerTag = "mediator.handler";
    public const string ContractKeyTag = "mediator.contract_key";
    public const string OutcomeTag = "mediator.outcome";
    public const string HeaderTagPrefix = "mediator.header.";
    public const string ErrorTypeTag = "error.type";

    public const string Success = "success";
    public const string Error = "error";

    readonly Meter meter;
    readonly Counter<long> messages;
    readonly Histogram<double> duration;
    readonly IContractKeyProvider contractKeys;


    public MediatorInstrumentation(IMeterFactory meterFactory, IContractKeyProvider contractKeys)
    {
        this.contractKeys = contractKeys;
        this.meter = meterFactory.Create(MeterName);
        this.messages = this.meter.CreateCounter<long>(
            "mediator.messages",
            "{message}",
            "Requests, commands, events and streams dispatched through the mediator"
        );
        this.duration = this.meter.CreateHistogram<double>(
            "mediator.message.duration",
            "s",
            "How long the mediator pipeline (middleware and handler) took for a message"
        );
    }


    /// <summary>Times a message through the rest of the pipeline, tags its span and records the outcome.</summary>
    public async Task<T> Track<T>(string kind, IMediatorContext context, Func<Task<T>> next, bool withContractKey)
    {
        var start = Stopwatch.GetTimestamp();
        this.Begin(kind, context, withContractKey);
        try
        {
            var result = await next().ConfigureAwait(false);
            this.End(kind, context, start, null);
            return result;
        }
        catch (Exception ex)
        {
            this.End(kind, context, start, ex);
            throw;
        }
    }


    /// <summary>Names and tags the message's span - before the handler, so its own child spans sit under a useful name.</summary>
    public void Begin(string kind, IMediatorContext context, bool withContractKey)
    {
        var activity = context.Activity;
        if (activity is not { IsAllDataRequested: true })
            return;

        var messageType = GetMessageType(context);
        activity.DisplayName = $"{kind} {messageType}";
        activity.SetTag(KindTag, kind);
        activity.SetTag(MessageTypeTag, messageType);

        if (context.MessageHandler is { } handler)
            activity.SetTag(HandlerTag, handler.GetType().FullName);

        // only worked out when the span is being recorded - building a key isn't free
        if (withContractKey && context.Message is { } message && this.TryGetContractKey(message) is { } key)
            activity.SetTag(ContractKeyTag, key);
    }


    // reflection keys are off in this app, so a contract without a generated key throws - telemetry must never fail the
    // request it's watching, so such a contract just goes without the tag
    string? TryGetContractKey(object message)
    {
        try
        {
            return this.contractKeys.GetContractKey(message);
        }
        catch (Exception)
        {
            return null;
        }
    }


    /// <summary>Records the message's count and duration and finishes tagging its span.</summary>
    public void End(string kind, IMediatorContext context, long startTimestamp, Exception? exception)
    {
        var messageType = GetMessageType(context);
        var outcome = exception == null ? Success : Error;

        if (this.messages.Enabled || this.duration.Enabled)
        {
            var tags = new TagList
            {
                { KindTag, kind },
                { MessageTypeTag, messageType },
                { OutcomeTag, outcome }
            };
            if (exception != null)
                tags.Add(ErrorTypeTag, exception.GetType().FullName);

            this.messages.Add(1, tags);
            this.duration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds, tags);
        }

        var activity = context.Activity;
        if (activity is not { IsAllDataRequested: true })
            return;

        // headers after the handler, so what the pipeline set (cache hits, offline replies, timestamps) is on the span
        foreach (var header in context.Headers)
            activity.SetTag(HeaderTagPrefix + header.Key, header.Value?.ToString());

        activity.SetTag(OutcomeTag, outcome);
        if (exception != null)
            MarkFailed(activity, exception);
    }


    /// <summary>Marks a span failed with the exception on it (the OpenTelemetry exception event).</summary>
    public static void MarkFailed(Activity activity, Exception exception)
    {
        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity.SetTag(ErrorTypeTag, exception.GetType().FullName);
        activity.AddException(exception);
    }


    // the message's type name keeps the metric's tag values few: never the message's values
    static string GetMessageType(IMediatorContext context) => context.Message?.GetType().Name ?? "unknown";


    public void Dispose() => this.meter.Dispose();
}
