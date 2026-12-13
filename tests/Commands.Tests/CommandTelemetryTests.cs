namespace ArchPillar.Extensions.Commands;

public class CommandTelemetryTests
{
    // Subscribers and dashboards configure these strings, so they are part of the contract.
    [Fact]
    public void Constants_NamedByTheFeatureGuide_AreItsLiterals()
    {
        Assert.Equal("ArchPillar.Extensions.Commands", CommandTelemetry.Name);
        Assert.Equal("archpillar.commands.dispatch.duration", CommandTelemetry.DispatchDuration);
        Assert.Equal("command.type", CommandTelemetry.CommandTypeTag);
        Assert.Equal("command.status", CommandTelemetry.StatusTag);
        Assert.Equal("error.type", CommandTelemetry.ErrorTypeTag);
        Assert.Equal("command.dispatch.kind", CommandTelemetry.DispatchKindTag);
        Assert.Equal("command.batch.size", CommandTelemetry.BatchSizeTag);
        Assert.Equal("command.validate_only", CommandTelemetry.ValidateOnlyTag);
    }
}
