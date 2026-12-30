using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Shiny.Mediator.Infrastructure;
using ShinyWonderland.Infrastructure;

namespace ShinyWonderland.Tests.Infrastructure;


public class MediatorDiagnosticsTests : IDisposable
{
    public record TestRequest(int Value) : IRequest<int>;
    public record TestCommand(int Value) : ICommand;
    public record TestStream(int Count) : IStreamRequest<int>;
    class TestHandler;

    class FixedContractKeys : IContractKeyProvider
    {
        public string GetContractKey(object contract) => $"key:{contract}";
    }

    // what this app's provider does for a contract with no generated key (reflection keys are off)
    class NoContractKeys : IContractKeyProvider
    {
        public string GetContractKey(object contract) => throw new InvalidOperationException("No contract key available");
    }

    record Measurement(string Instrument, double Value, Dictionary<string, object?> Tags);


    readonly ServiceProvider services;
    readonly IMeterFactory meterFactory;
    readonly MediatorInstrumentation instrumentation;
    readonly MeterListener meterListener = new();
    readonly List<Measurement> measurements = [];

    // a source of our own per test: listeners are process wide and tests run in parallel
    readonly ActivitySource source = new($"tests.mediator.{Guid.NewGuid():N}");
    readonly ActivityListener activityListener;


    public MediatorDiagnosticsTests()
    {
        this.services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        this.meterFactory = this.services.GetRequiredService<IMeterFactory>();
        this.instrumentation = new MediatorInstrumentation(this.meterFactory, new FixedContractKeys());

        // only this test's meter - its scope is this test's factory
        this.meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == MediatorInstrumentation.MeterName && ReferenceEquals(instrument.Meter.Scope, this.meterFactory))
                listener.EnableMeasurementEvents(instrument);
        };
        this.meterListener.SetMeasurementEventCallback<long>((i, v, tags, _) => this.Record(i, v, tags));
        this.meterListener.SetMeasurementEventCallback<double>((i, v, tags, _) => this.Record(i, v, tags));
        this.meterListener.Start();

        this.activityListener = new ActivityListener
        {
            ShouldListenTo = s => s == this.source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(this.activityListener);
    }


    void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var tag in tags)
            dict[tag.Key] = tag.Value;

        lock (this.measurements)
            this.measurements.Add(new Measurement(instrument.Name, value, dict));
    }


    TestMediatorContext Context(object message, bool withActivity = true) => new()
    {
        Message = message,
        MessageHandler = new TestHandler(),
        Activity = withActivity ? this.source.StartActivity("Request") : null
    };


    List<Measurement> Of(string instrument)
    {
        lock (this.measurements)
            return this.measurements.Where(x => x.Instrument == instrument).ToList();
    }


    [Test]
    public async Task Request_Success_CountsAndTimesIt()
    {
        var middleware = new DiagnosticsRequestMiddleware<TestRequest, int>(this.instrumentation);
        var context = this.Context(new TestRequest(1));

        var result = await middleware.Process(context, () => Task.FromResult(42), CancellationToken.None);

        await Assert.That(result).IsEqualTo(42);
        var count = this.Of("mediator.messages").Single();
        await Assert.That(count.Value).IsEqualTo(1);
        await Assert.That(count.Tags[MediatorInstrumentation.KindTag]).IsEqualTo("request");
        await Assert.That(count.Tags[MediatorInstrumentation.MessageTypeTag]).IsEqualTo(nameof(TestRequest));
        await Assert.That(count.Tags[MediatorInstrumentation.OutcomeTag]).IsEqualTo(MediatorInstrumentation.Success);
        await Assert.That(count.Tags.ContainsKey(MediatorInstrumentation.ErrorTypeTag)).IsFalse();

        var duration = this.Of("mediator.message.duration").Single();
        await Assert.That(duration.Value).IsGreaterThanOrEqualTo(0);
    }


    [Test]
    public async Task Request_Success_NamesAndTagsTheSpan()
    {
        var middleware = new DiagnosticsRequestMiddleware<TestRequest, int>(this.instrumentation);
        var context = this.Context(new TestRequest(7));
        context.AddHeader("Cache.Hit", true);

        await middleware.Process(context, () => Task.FromResult(1), CancellationToken.None);

        var activity = context.Activity!;
        await Assert.That(activity.DisplayName).IsEqualTo($"request {nameof(TestRequest)}");
        await Assert.That(activity.GetTagItem(MediatorInstrumentation.HandlerTag)).IsEqualTo(typeof(TestHandler).FullName);
        await Assert.That(activity.GetTagItem(MediatorInstrumentation.ContractKeyTag)).IsEqualTo("key:TestRequest { Value = 7 }");
        await Assert.That(activity.GetTagItem(MediatorInstrumentation.HeaderTagPrefix + "Cache.Hit")).IsEqualTo("True");
        await Assert.That(activity.Status).IsEqualTo(ActivityStatusCode.Unset);
    }


    [Test]
    public async Task Request_Failure_RecordsTheErrorAndRethrows()
    {
        var middleware = new DiagnosticsRequestMiddleware<TestRequest, int>(this.instrumentation);
        var context = this.Context(new TestRequest(1));

        await Assert.ThrowsAsync<TimeoutException>(() =>
            middleware.Process(context, () => throw new TimeoutException("too slow"), CancellationToken.None)
        );

        var count = this.Of("mediator.messages").Single();
        await Assert.That(count.Tags[MediatorInstrumentation.OutcomeTag]).IsEqualTo(MediatorInstrumentation.Error);
        await Assert.That(count.Tags[MediatorInstrumentation.ErrorTypeTag]).IsEqualTo(typeof(TimeoutException).FullName);

        var activity = context.Activity!;
        await Assert.That(activity.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(activity.StatusDescription).IsEqualTo("too slow");
        await Assert.That(activity.Events.Any(x => x.Name == "exception")).IsTrue();
    }


    [Test]
    public async Task Request_WithoutAContractKey_StillSucceeds()
    {
        using var noKeys = new MediatorInstrumentation(this.meterFactory, new NoContractKeys());
        var middleware = new DiagnosticsRequestMiddleware<TestRequest, int>(noKeys);
        var context = this.Context(new TestRequest(1));

        var result = await middleware.Process(context, () => Task.FromResult(3), CancellationToken.None);

        await Assert.That(result).IsEqualTo(3);
        await Assert.That(context.Activity!.GetTagItem(MediatorInstrumentation.ContractKeyTag)).IsNull();
        await Assert.That(context.Activity.Status).IsEqualTo(ActivityStatusCode.Unset);
    }


    [Test]
    public async Task Command_IsCountedAsACommand()
    {
        var middleware = new DiagnosticsCommandMiddleware<TestCommand>(this.instrumentation);
        var context = this.Context(new TestCommand(1));
        var ran = false;

        await middleware.Process(context, () =>
        {
            ran = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        await Assert.That(ran).IsTrue();
        var count = this.Of("mediator.messages").Single();
        await Assert.That(count.Tags[MediatorInstrumentation.KindTag]).IsEqualTo("command");
        // commands have no contract key - it's only worked out for requests and streams
        await Assert.That(context.Activity!.GetTagItem(MediatorInstrumentation.ContractKeyTag)).IsNull();
    }


    [Test]
    public async Task WithoutASpan_StillRecordsMetrics()
    {
        var middleware = new DiagnosticsRequestMiddleware<TestRequest, int>(this.instrumentation);
        var context = this.Context(new TestRequest(1), withActivity: false);

        var result = await middleware.Process(context, () => Task.FromResult(5), CancellationToken.None);

        await Assert.That(result).IsEqualTo(5);
        await Assert.That(this.Of("mediator.messages").Count).IsEqualTo(1);
    }


    [Test]
    public async Task Stream_YieldsEverythingAndRecordsOnceAtTheEnd()
    {
        var middleware = new DiagnosticsStreamRequestMiddleware<TestStream, int>(this.instrumentation);
        var context = this.Context(new TestStream(3));

        var items = new List<int>();
        await foreach (var item in middleware.Process(context, () => Count(3), CancellationToken.None))
        {
            items.Add(item);
            // nothing is recorded until the stream is done
            await Assert.That(this.Of("mediator.messages").Count).IsEqualTo(0);
        }

        await Assert.That(items).IsEquivalentTo([0, 1, 2]);
        var count = this.Of("mediator.messages").Single();
        await Assert.That(count.Tags[MediatorInstrumentation.KindTag]).IsEqualTo("stream");
        await Assert.That(count.Tags[MediatorInstrumentation.OutcomeTag]).IsEqualTo(MediatorInstrumentation.Success);
    }


    [Test]
    public async Task Stream_FailingPartWay_RecordsTheError()
    {
        var middleware = new DiagnosticsStreamRequestMiddleware<TestStream, int>(this.instrumentation);
        var context = this.Context(new TestStream(3));

        var items = new List<int>();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in middleware.Process(context, () => FailAfter(2), CancellationToken.None))
                items.Add(item);
        });

        await Assert.That(items).IsEquivalentTo([0, 1]);
        var count = this.Of("mediator.messages").Single();
        await Assert.That(count.Tags[MediatorInstrumentation.OutcomeTag]).IsEqualTo(MediatorInstrumentation.Error);
        await Assert.That(context.Activity!.Status).IsEqualTo(ActivityStatusCode.Error);
    }


    [Test]
    public async Task ExceptionHandler_MarksTheSpanButNeverHandles()
    {
        var context = this.Context(new TestRequest(1));

        var handled = await new DiagnosticsExceptionHandler().Handle(context, new InvalidOperationException("no handler"));

        await Assert.That(handled).IsFalse();
        await Assert.That(context.Activity!.Status).IsEqualTo(ActivityStatusCode.Error);
    }


    public class EchoHandler : IRequestHandler<TestRequest, int>
    {
        public Task<int> Handle(TestRequest request, IMediatorContext context, CancellationToken cancellationToken)
            => request.Value < 0
                ? throw new ArgumentOutOfRangeException(nameof(request))
                : Task.FromResult(request.Value * 2);
    }


    // through the real pipeline: UseDiagnostics registers the middleware, and the mediator runs it
    [Test]
    public async Task UseDiagnostics_RunsInTheRealMediatorPipeline()
    {
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddShinyMediator(x =>
        {
            x.UseDiagnostics();
            x.Services.AddSingleton<IRequestHandler<TestRequest, int>, EchoHandler>();
        });
        await using var provider = collection.BuildServiceProvider();

        // listen to the app's own factory's meter - the one UseDiagnostics registered
        var appFactory = provider.GetRequiredService<IMeterFactory>();
        var seen = new List<(string Name, string? Outcome)>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == MediatorInstrumentation.MeterName && ReferenceEquals(instrument.Meter.Scope, appFactory))
                    l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((i, _, tags, _) =>
        {
            string? outcome = null;
            foreach (var tag in tags)
                if (tag.Key == MediatorInstrumentation.OutcomeTag)
                    outcome = tag.Value as string;

            lock (seen)
                seen.Add((i.Name, outcome));
        });
        listener.Start();

        var mediator = provider.GetRequiredService<IMediator>();
        var (_, result) = await mediator.Request(new TestRequest(21));
        await Assert.That(result).IsEqualTo(42);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => mediator.Request(new TestRequest(-1)));

        await Assert.That(seen).IsEquivalentTo(new[]
        {
            ("mediator.messages", (string?)MediatorInstrumentation.Success),
            ("mediator.messages", (string?)MediatorInstrumentation.Error)
        });
    }


    static async IAsyncEnumerable<int> Count(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await Task.Yield();
            yield return i;
        }
    }


    static async IAsyncEnumerable<int> FailAfter(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await Task.Yield();
            yield return i;
        }
        throw new InvalidOperationException("stream broke");
    }


    public void Dispose()
    {
        this.meterListener.Dispose();
        this.activityListener.Dispose();
        this.source.Dispose();
        this.instrumentation.Dispose();
        this.services.Dispose();
    }
}
