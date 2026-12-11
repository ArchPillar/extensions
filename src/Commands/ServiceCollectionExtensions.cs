using System.Diagnostics.CodeAnalysis;
using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Commands.Middlewares;
using ArchPillar.Extensions.Operations;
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
    /// telemetry and exception middlewares first, then every
    /// <see cref="IPipelineMiddleware{T}"/> of <see cref="CommandContext"/>
    /// you register, in registration order, then the handler.
    /// </summary>
    /// <remarks>
    /// The built-in middlewares run first whether your middlewares are
    /// registered before or after this call, so their exceptions become
    /// results and their work is part of the dispatch's span.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddCommands(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<CommandInvokerRegistry>();
        services.TryAddScoped<ICommandDispatcher, CommandDispatcher>();
        services.TryAddSingleton<CommandActivityMiddleware>();
        services.TryAddSingleton<ExceptionMiddleware>();
        services.TryAddScoped<CommandRouter>();
        services.TryAddScoped(static services => new Pipeline<CommandContext>(
            services.GetRequiredService<CommandRouter>(),
            [
                services.GetRequiredService<CommandActivityMiddleware>(),
                services.GetRequiredService<ExceptionMiddleware>(),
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
    public static IServiceCollection AddCommandHandler<
        TCommand,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : class, ICommand
        where THandler : class, ICommandHandler<TCommand>
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Add(ServiceDescriptor.Describe(
            typeof(ICommandHandler<TCommand>),
            typeof(THandler),
            lifetime));

        services.AddSingleton(new CommandInvokerDescriptor(
            typeof(TCommand),
            producesResult: false,
            ValidateAsync,
            InvokeAsync,
            ResolveHandler));

        return services;

        static async Task ValidateAsync(IServiceProvider services, IDispatchable command, Validation.IValidationContext validation, CancellationToken cancellationToken)
        {
            ICommandHandler<TCommand> handler = services.GetRequiredService<ICommandHandler<TCommand>>();
            await handler.ValidateAsync((TCommand)command, validation, cancellationToken).ConfigureAwait(false);
        }

        static async Task<OperationResult> InvokeAsync(IServiceProvider services, IDispatchable command, CancellationToken cancellationToken)
        {
            ICommandHandler<TCommand> handler = services.GetRequiredService<ICommandHandler<TCommand>>();
            return await handler.HandleAsync((TCommand)command, cancellationToken).ConfigureAwait(false);
        }

        static void ResolveHandler(IServiceProvider services)
        {
            services.GetRequiredService<ICommandHandler<TCommand>>();
        }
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
    public static IServiceCollection AddCommandHandler<
        TCommand,
        TResult,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : class, ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Add(ServiceDescriptor.Describe(
            typeof(ICommandHandler<TCommand, TResult>),
            typeof(THandler),
            lifetime));

        services.AddSingleton(new CommandInvokerDescriptor(
            typeof(TCommand),
            producesResult: true,
            ValidateAsync,
            InvokeAsync,
            ResolveHandler));

        return services;

        static async Task ValidateAsync(IServiceProvider services, IDispatchable command, Validation.IValidationContext validation, CancellationToken cancellationToken)
        {
            ICommandHandler<TCommand, TResult> handler = services.GetRequiredService<ICommandHandler<TCommand, TResult>>();
            await handler.ValidateAsync((TCommand)command, validation, cancellationToken).ConfigureAwait(false);
        }

        static async Task<OperationResult> InvokeAsync(IServiceProvider services, IDispatchable command, CancellationToken cancellationToken)
        {
            ICommandHandler<TCommand, TResult> handler = services.GetRequiredService<ICommandHandler<TCommand, TResult>>();
            return await handler.HandleAsync((TCommand)command, cancellationToken).ConfigureAwait(false);
        }

        static void ResolveHandler(IServiceProvider services)
        {
            services.GetRequiredService<ICommandHandler<TCommand, TResult>>();
        }
    }

    /// <summary>
    /// Registers an optional batch handler for <typeparamref name="TCommand"/>.
    /// Requires a single-command handler to also be registered for the same
    /// command type — the registry composes the batch leg onto the existing
    /// descriptor on first lookup. When dispatched as a batch, the batch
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

        services.AddSingleton(new BatchInvokerEntry(typeof(TCommand), ValidateBatchAsync, InvokeBatchAsync));

        return services;

        static async Task ValidateBatchAsync(
            IServiceProvider services,
            IReadOnlyList<IDispatchable> commands,
            Validation.IValidationContext validation,
            CancellationToken cancellationToken)
        {
            IBatchCommandHandler<TCommand> handler = services.GetRequiredService<IBatchCommandHandler<TCommand>>();
            var typed = new TCommand[commands.Count];
            for (var i = 0; i < commands.Count; i++)
            {
                typed[i] = (TCommand)commands[i];
            }

            await handler.ValidateAsync(typed, validation, cancellationToken).ConfigureAwait(false);
        }

        static async Task<OperationResult> InvokeBatchAsync(
            IServiceProvider services,
            IReadOnlyList<IDispatchable> commands,
            CancellationToken cancellationToken)
        {
            IBatchCommandHandler<TCommand> handler = services.GetRequiredService<IBatchCommandHandler<TCommand>>();
            var typed = new TCommand[commands.Count];
            for (var i = 0; i < commands.Count; i++)
            {
                typed[i] = (TCommand)commands[i];
            }

            return await handler.HandleBatchAsync(typed, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Registers an optional batch handler for a result-bearing command.
    /// Requires a single-command handler to also be registered for the same
    /// command type — the registry composes the batch leg onto the existing
    /// descriptor on first lookup. When dispatched as a batch, the batch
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

        services.AddSingleton(new BatchInvokerEntry(typeof(TCommand), ValidateBatchAsync, InvokeBatchAsync));

        return services;

        static async Task ValidateBatchAsync(
            IServiceProvider services,
            IReadOnlyList<IDispatchable> commands,
            Validation.IValidationContext validation,
            CancellationToken cancellationToken)
        {
            IBatchCommandHandler<TCommand, TResult> handler = services.GetRequiredService<IBatchCommandHandler<TCommand, TResult>>();
            var typed = new TCommand[commands.Count];
            for (var i = 0; i < commands.Count; i++)
            {
                typed[i] = (TCommand)commands[i];
            }

            await handler.ValidateAsync(typed, validation, cancellationToken).ConfigureAwait(false);
        }

        static async Task<OperationResult> InvokeBatchAsync(
            IServiceProvider services,
            IReadOnlyList<IDispatchable> commands,
            CancellationToken cancellationToken)
        {
            IBatchCommandHandler<TCommand, TResult> handler = services.GetRequiredService<IBatchCommandHandler<TCommand, TResult>>();
            var typed = new TCommand[commands.Count];
            for (var i = 0; i < commands.Count; i++)
            {
                typed[i] = (TCommand)commands[i];
            }

            return await handler.HandleBatchAsync(typed, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resolves every registered command handler from a freshly-created scope
    /// to verify constructor dependencies are satisfied. Throws on the first
    /// handler that fails to resolve, with the offending command type in the
    /// message.
    /// </summary>
    /// <remarks>
    /// Call this once after building the service provider when you want
    /// missing-handler errors to surface up front rather than at first
    /// dispatch. Off by default — host startup stays proportional to commands
    /// actually invoked.
    /// </remarks>
    /// <param name="services">A service provider built from the configured collection.</param>
    /// <returns>The service provider, for chaining.</returns>
    /// <exception cref="InvalidOperationException">Thrown when any handler fails to resolve.</exception>
    public static IServiceProvider ValidateCommandRegistrations(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        CommandInvokerRegistry registry = services.GetRequiredService<CommandInvokerRegistry>();
        using IServiceScope scope = services.CreateScope();

        foreach (CommandInvokerDescriptor descriptor in registry.Descriptors)
        {
            try
            {
                descriptor.ResolveHandler(scope.ServiceProvider);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Cannot resolve handler for command '{descriptor.CommandType.FullName}'. "
                    + $"See inner exception for the missing dependency.",
                    ex);
            }
        }

        return services;
    }
}
