using System.Diagnostics.CodeAnalysis;
using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Commands.Middlewares;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArchPillar.Extensions.Commands;

/// <summary>
/// <see cref="IServiceCollection"/> extensions for registering the command
/// dispatcher, handlers, and the optional batch handlers.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the command dispatcher and its pipeline: the built-in
    /// telemetry and dispatch validation middlewares first, then every
    /// <see cref="IPipelineMiddleware{T}"/> of <see cref="CommandContext"/>
    /// you register, in registration order, then the handler.
    /// </summary>
    /// <remarks>
    /// The built-in middlewares run first whether your middlewares are
    /// registered before or after this call, so your middlewares' exceptions
    /// become results and their work is part of the dispatch's span. Dispatch
    /// validation makes every dispatch end with a result: it ends a dispatch
    /// before your middlewares run when the command has no handler (a 500 with
    /// problem type <c>command_handler_missing</c>), turns an exception into a
    /// failure, and fails a dispatch that ends without a result or with a
    /// success of the wrong type. An empty batch never enters the pipeline:
    /// the dispatcher returns <c>NotModified</c> for it.
    /// <para>
    /// Telemetry requires logging and metrics: an
    /// <see cref="Microsoft.Extensions.Logging.ILoggerFactory"/> and an
    /// <see cref="System.Diagnostics.Metrics.IMeterFactory"/> must be
    /// registered. A host registers both; on a bare
    /// <see cref="IServiceCollection"/>, call <c>AddLogging()</c> and
    /// <c>AddMetrics()</c>.
    /// </para>
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddCommands(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<CommandRegistry>();
        services.TryAddScoped<ICommandDispatcher, CommandDispatcher>();
        services.TryAddSingleton<CommandInstrumentation>();
        services.TryAddSingleton<CommandTelemetryMiddleware>();
        services.TryAddSingleton<DispatchValidationMiddleware>();
        services.TryAddScoped<CommandRouter>();
        services.TryAddScoped(static services => new Pipeline<CommandContext>(
            services.GetRequiredService<CommandRouter>(),
            [
                services.GetRequiredService<CommandTelemetryMiddleware>(),
                services.GetRequiredService<DispatchValidationMiddleware>(),
                .. services.GetServices<IPipelineMiddleware<CommandContext>>(),
            ]));

        return services;
    }

    /// <summary>
    /// Registers a command handler for a no-result command.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="THandler">The handler implementation.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="lifetime">Lifetime for <typeparamref name="THandler"/>. Defaults to <see cref="ServiceLifetime.Scoped"/>.</param>
    /// <returns>The service collection, for chaining.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <typeparamref name="TCommand"/> implements more than one of
    /// <see cref="ICommand"/> and <see cref="ICommand{TResult}"/>: a command
    /// type is one command with one handler.
    /// </exception>
    public static IServiceCollection AddCommandHandler<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TCommand,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : class, ICommand
        where THandler : class, ICommandHandler<TCommand>
    {
        ArgumentNullException.ThrowIfNull(services);
        CommandInterfaces.EnsureSingle(typeof(TCommand));

        services.Add(ServiceDescriptor.Describe(
            typeof(ICommandHandler<TCommand>),
            typeof(THandler),
            lifetime));

        services.AddSingleton<CommandRegistration>(new CommandHandlerRegistration<TCommand>());

        return services;
    }

    /// <summary>
    /// Registers a command handler for a result-bearing command.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="TResult">The payload type returned on success.</typeparam>
    /// <typeparam name="THandler">The handler implementation.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="lifetime">Lifetime for <typeparamref name="THandler"/>. Defaults to <see cref="ServiceLifetime.Scoped"/>.</param>
    /// <returns>The service collection, for chaining.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <typeparamref name="TCommand"/> implements more than one of
    /// <see cref="ICommand"/> and <see cref="ICommand{TResult}"/>: a command
    /// type is one command with one handler.
    /// </exception>
    public static IServiceCollection AddCommandHandler<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TCommand,
        TResult,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : class, ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
    {
        ArgumentNullException.ThrowIfNull(services);
        CommandInterfaces.EnsureSingle(typeof(TCommand));

        services.Add(ServiceDescriptor.Describe(
            typeof(ICommandHandler<TCommand, TResult>),
            typeof(THandler),
            lifetime));

        services.AddSingleton<CommandRegistration>(new CommandHandlerRegistration<TCommand, TResult>());

        return services;
    }

    /// <summary>
    /// Registers an optional batch handler for <typeparamref name="TCommand"/>.
    /// Requires a single-command handler to also be registered for the same
    /// command type. When dispatched as a batch, the batch
    /// handler owns validation across the whole list and is invoked
    /// all-or-nothing: if any validation entry was added, the handler is not
    /// called and the batch returns the validation failure.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="THandler">The batch handler implementation.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="lifetime">Lifetime for <typeparamref name="THandler"/>. Defaults to <see cref="ServiceLifetime.Scoped"/>.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddBatchCommandHandler<
        TCommand,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : class, ICommand
        where THandler : class, IBatchCommandHandler<TCommand>
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Add(ServiceDescriptor.Describe(
            typeof(IBatchCommandHandler<TCommand>),
            typeof(THandler),
            lifetime));

        services.AddSingleton(new BatchHandlerRegistration(typeof(TCommand), typeof(ICommandHandler<TCommand>)));

        return services;
    }

    /// <summary>
    /// Registers an optional batch handler for a result-bearing command.
    /// Requires a single-command handler to also be registered for the same
    /// command type. When dispatched as a batch, the batch
    /// handler owns validation across the whole list and is invoked
    /// all-or-nothing: if any validation entry was added, the handler is not
    /// called and the batch returns the validation failure.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="TResult">The payload type returned on success.</typeparam>
    /// <typeparam name="THandler">The batch handler implementation.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="lifetime">Lifetime for <typeparamref name="THandler"/>. Defaults to <see cref="ServiceLifetime.Scoped"/>.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddBatchCommandHandler<
        TCommand,
        TResult,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : class, ICommand<TResult>
        where THandler : class, IBatchCommandHandler<TCommand, TResult>
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Add(ServiceDescriptor.Describe(
            typeof(IBatchCommandHandler<TCommand, TResult>),
            typeof(THandler),
            lifetime));

        services.AddSingleton(new BatchHandlerRegistration(typeof(TCommand), typeof(ICommandHandler<TCommand, TResult>)));

        return services;
    }

    /// <summary>
    /// Resolves every registered command handler and batch handler from a
    /// freshly-created scope to verify constructor dependencies are satisfied,
    /// and checks that every batch handler has the command handler it requires.
    /// Throws on the first problem, with the offending command type in the
    /// message.
    /// </summary>
    /// <remarks>
    /// Call this once after building the service provider when you want a
    /// registered handler that cannot be constructed, or a batch handler
    /// without its command handler, to surface up front rather than at first
    /// dispatch. It sees only what was registered: a command type with no
    /// registration still fails at dispatch, with problem type
    /// <c>command_handler_missing</c>. Off by default — host startup stays
    /// proportional to commands actually invoked.
    /// </remarks>
    /// <param name="services">A service provider built from the configured collection.</param>
    /// <returns>The service provider, for chaining.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a batch handler is registered without a command handler, or
    /// when any handler fails to resolve.
    /// </exception>
    public static IServiceProvider ValidateCommandRegistrations(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        CommandRegistry registry = services.GetRequiredService<CommandRegistry>();
        BatchHandlerRegistration? batchOnly = registry.BatchOnlyHandlers.FirstOrDefault();
        if (batchOnly is not null)
        {
            throw new InvalidOperationException(DispatchFailures.CommandHandlerRequired(batchOnly));
        }

        using IServiceScope scope = services.CreateScope();

        foreach (CommandRegistration registration in registry.Registrations)
        {
            try
            {
                registration.ResolveHandler(scope.ServiceProvider);
                registration.ResolveBatchHandler(scope.ServiceProvider);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Cannot resolve handler for command '{registration.CommandType.FullName}'. "
                    + $"See inner exception for the missing dependency.",
                    ex);
            }
        }

        return services;
    }
}
