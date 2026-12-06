using TechForge.Diagnostics;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class ContinuousMonitoringTests
{
    [Fact]
    public async Task SingleApprovedLiveSessionKeepsReadingUntilStopAndDisposesWithoutRestart()
    {
        var backend = new LiveFixtureBackend();
        var engine = new DiagnosticEngine(new([new LiveSensorsTool(backend)]), new TestEnvironment());
        var input = DiagnosticJson.Element(new { intervalMilliseconds = 500 });
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(LiveSensorsTool.Id, input)).State);
        Assert.Equal(0, backend.Opens);
        var approval = engine.ApproveMonitoring(LiveSensorsTool.Id, input);
        using var stop = new CancellationTokenSource();
        var progress = new InlineProgress(result => { if (backend.Reads >= 4) stop.Cancel(); });
        var result = await engine.ExecuteAsync(LiveSensorsTool.Id, input, approval, progress, stop.Token).WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(CompletionState.Cancelled, result.State);
        Assert.Equal(4, backend.Reads);
        Assert.Equal(1, backend.Opens);
        Assert.Equal(1, backend.Disposals);
        Assert.NotEmpty(result.Sensors);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(LiveSensorsTool.Id, input, approval)).State);
        Assert.Equal(1, backend.Opens);
    }

    [Fact]
    public void RollingHistoryAndExportBudgetDoNotStopOrGrowTheAcquisition()
    {
        var tool = new LiveSensorsTool(new LiveFixtureBackend());
        var parameters = tool.Validate(DiagnosticJson.Element(new { })) with { OutputBudgetBytes = 16384 };
        var context = new ToolExecutionContext(tool.Descriptor, parameters, Guid.NewGuid(), DateTimeOffset.UtcNow,
            PrivilegeCategory.StandardUser, null);
        var start = DateTimeOffset.UtcNow;
        for (int i = 0; i < 900; i++)
            context.AddSnapshot(LiveFixtureBackend.Snapshot(i, start.AddSeconds(i)), true);
        var result = context.Result(CompletionState.Completed);
        var statistics = Assert.Single(result.Statistics);
        Assert.Equal(900, statistics.ValidSamples);
        Assert.Equal(0, statistics.Minimum);
        Assert.Equal(899, statistics.Maximum);
        Assert.Equal(449.5, statistics.Average!.Value, precision: 9);
        Assert.InRange(statistics.Points.Count, 1, 300);
        Assert.Equal(899, statistics.Points[^1].Value);
        Assert.True(statistics.Points[0].Timestamp >= start.AddSeconds(600));
        Assert.True(DiagnosticJson.Serialize(result, 16384).Length <= 16384);
        context.AddSnapshot(LiveFixtureBackend.Snapshot(900, start.AddSeconds(900)), true);
        Assert.Equal(901, context.Result(CompletionState.Partial).Statistics.Single().ValidSamples);
    }

    [Fact]
    public void LiveInputsCannotRequestDurationSampleLimitOrProfessionalAccess()
    {
        var tool = new LiveSensorsTool(new LiveFixtureBackend());
        Assert.Throws<ArgumentException>(() => tool.Validate(DiagnosticJson.Element(new { durationSeconds = 5 })));
        Assert.Throws<ArgumentException>(() => tool.Validate(DiagnosticJson.Element(new { maxSamples = 100 })));
        Assert.Throws<ArgumentException>(() => tool.Validate(DiagnosticJson.Element(new { accessProfile = "Professional" })));
        Assert.True(tool.Validate(DiagnosticJson.Element(new { })).Continuous);
        Assert.Equal(0, tool.Descriptor.TimeoutSeconds);
    }

    private sealed class InlineProgress(Action<DiagnosticResult> action) : IProgress<DiagnosticResult>
    { public void Report(DiagnosticResult value) => action(value); }

    private sealed class LiveFixtureBackend : IHardwareSensorBackend
    {
        public int Opens, Reads, Disposals;
        public string Source => "SYNTHETIC LIVE SENSOR";
        public Task<IHardwareSensorSession> OpenAsync(CancellationToken token)
        { Opens++; return Task.FromResult<IHardwareSensorSession>(new Session(this)); }
        private sealed class Session(LiveFixtureBackend owner) : IHardwareSensorSession
        {
            public Task<SensorSnapshot> ReadAsync(CancellationToken token)
            { token.ThrowIfCancellationRequested(); return Task.FromResult(Snapshot(owner.Reads++, DateTimeOffset.UtcNow)); }
            public ValueTask DisposeAsync() { owner.Disposals++; return ValueTask.CompletedTask; }
        }
        public static SensorSnapshot Snapshot(int value, DateTimeOffset timestamp)
        {
            const string hardware = "493287dd-30e5-5ac1-bd13-837a69a6aebf", sensor = "cbaf2900-c9be-58f8-bf1a-a46ac2101d2c";
            return new([new(hardware, null, "Cpu", "SYNTHETIC CPU")],
                [new(sensor, hardware, "Cpu", "Data", "Synthetic counter", "units", value,
                    MeasurementAvailability.Available, timestamp, "SYNTHETIC FIXTURE")], []);
        }
    }
}
