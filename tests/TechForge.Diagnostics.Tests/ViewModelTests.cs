using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class ViewModelTests
{
    [Fact] public void StartupDoesNotCollectAndFutureModulesAreUnavailable()
    {
        var backend = new FixtureBackend(); var inventory = new FixtureInventory();
        var vm = new DiagnosticCenterViewModel(Fixture.Engine(backend, inventory), new FixtureInteraction());
        Assert.Equal(0, backend.Opens); Assert.Equal(0, inventory.Calls); Assert.Empty(vm.Sensors);
        vm.NavigateCommand.Execute("Benchmark"); Assert.True(vm.IsUpcoming); Assert.Contains("non disponibile", vm.UpcomingText);
    }
    [Fact] public async Task ExplicitCollectUsesEngineAndExportsRealContract()
    {
        var backend = new FixtureBackend(); var inventory = new FixtureInventory(); var interaction = new FixtureInteraction();
        var vm = new DiagnosticCenterViewModel(Fixture.Engine(backend, inventory), interaction);
        await vm.CollectCommand.ExecuteAsync(null);
        Assert.Equal(1, inventory.Calls); Assert.Equal(1, backend.Opens); Assert.Single(vm.Sensors); Assert.NotEmpty(vm.Inventory);
        Assert.Contains("Synthetic processor", vm.Overview);
        vm.Search = "does not exist"; Assert.Empty(vm.Sensors);
        vm.Search = ""; Assert.Single(vm.Sensors);
        await vm.ExportCommand.ExecuteAsync(null); Assert.NotNull(interaction.Export);
    }
    [Fact] public async Task MonitoringRequiresLocalConfirmationAndValidParameters()
    {
        var backend = new FixtureBackend(); var interaction = new FixtureInteraction();
        var vm = new DiagnosticCenterViewModel(Fixture.Engine(backend), interaction) { LimitedMonitoring = true, DurationSeconds = "0" };
        await vm.StartMonitoringCommand.ExecuteAsync(null); Assert.Equal(0, interaction.Confirmations);
        vm.DurationSeconds = "1"; vm.MaxSamples = "1";
        await vm.StartMonitoringCommand.ExecuteAsync(null); Assert.Equal(0, backend.Opens); Assert.Equal(1, interaction.Confirmations);
        interaction.Approve = true;
        await vm.StartMonitoringCommand.ExecuteAsync(null); Assert.Equal(1, backend.Opens); Assert.False(vm.IsBusy);
        Assert.NotNull(vm.Sensors[0].Statistics);
        vm.Sensors[0].IsGraphed = true; Assert.Single(vm.GraphSeries);
        vm.ResetStatisticsCommand.Execute(null); Assert.Empty(vm.GraphSeries); Assert.Null(vm.Sensors[0].Statistics);
    }
    [Fact] public async Task DefaultUiMonitoringIgnoresFiniteDurationAndRunsUntilExplicitStop()
    {
        var backend = new FixtureBackend();
        var interaction = new FixtureInteraction { Approve = true };
        var vm = new DiagnosticCenterViewModel(Fixture.Engine(backend), interaction)
            { DurationSeconds = "1", MaxSamples = "1", IntervalMilliseconds = "500" };
        Assert.False(vm.LimitedMonitoring);
        Assert.Contains("continuo", vm.MonitoringActionLabel);
        var running = vm.StartMonitoringCommand.ExecuteAsync(null);
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(1600);
        Assert.False(running.IsCompleted);
        Assert.Equal(1, interaction.Confirmations);
        Assert.Equal(1, backend.Opens);
        Assert.True(backend.Reads > 1);
        await vm.StopAndWaitAsync();
        await running;
        Assert.Equal(1, backend.Disposals);
        Assert.False(vm.IsBusy);
        Assert.NotEmpty(vm.Sensors);
    }
    [Fact] public async Task StopAndShutdownCancelActiveExecution()
    {
        var backend = new FixtureBackend { BlockRead = true };
        var vm = new DiagnosticCenterViewModel(Fixture.Engine(backend), new FixtureInteraction());
        var running = vm.SnapshotCommand.ExecuteAsync(null);
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.True(vm.IsBusy);
        Assert.False(vm.CollectCommand.CanExecute(null));
        await vm.StopAndWaitAsync(); await running;
        Assert.False(vm.IsBusy); Assert.Equal(1, backend.Disposals); Assert.Contains("Annullato", vm.Status);
    }
}
