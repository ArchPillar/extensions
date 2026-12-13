using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class CommandContextTests
{
    [Fact]
    public async Task CommandAndCommandType_SeenByAMiddleware_AreTheDispatchedCommandAsync()
    {
        var log = new ContextLog();
        var command = new Ship("parcel");
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddPipelineMiddleware<CommandContext, ContextRecordingMiddleware>();
            services.AddCommandHandler<Ship, ShipHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(command));

        Assert.Equal(typeof(Ship), log.CommandType);
        Assert.Same(command, log.Command);
    }

    private sealed record Ship(string Parcel) : ICommand;

    private sealed class ShipHandler : ICommandHandler<Ship>
    {
        public Task<OperationResult> HandleAsync(Ship command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    private sealed class ContextLog
    {
        public Type? CommandType { get; set; }

        public IDispatchable? Command { get; set; }
    }

    // What a middleware targeting one command type branches on.
    private sealed class ContextRecordingMiddleware(ContextLog log) : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            log.CommandType = context.CommandType;
            log.Command = context.Command;
            return next(context, cancellationToken);
        }
    }
}
