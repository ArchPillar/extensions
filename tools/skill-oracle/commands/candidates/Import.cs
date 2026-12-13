// SKILL-GENERATED (archpillar-commands). Scenario: bulk product import dispatched as one all-or-nothing batch and stored with a single IProductStore.AddRange call.
// Regenerate by giving a fresh agent tools/skill-oracle/commands/scenarios.md and the skill, in an
// isolated folder outside the repository.

using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Oracle.Fakes;

namespace Oracle.Import;

public sealed record ImportProduct(string Sku, string Name) : ICommand;

public sealed class ImportProductHandler(IProductStore store) : CommandHandlerBase<ImportProduct>
{
    public override Task ValidateAsync(ImportProduct command, IValidationContext validation, CancellationToken cancellationToken)
    {
        validation.NotBlank(command.Sku);
        validation.NotBlank(command.Name);
        return Task.CompletedTask;
    }

    public override Task<OperationResult> HandleAsync(ImportProduct command, CancellationToken cancellationToken)
    {
        store.AddRange([new Product(command.Sku, command.Name)]);
        return NoContent();
    }
}

public sealed class ImportProductsHandler(IProductStore store) : IBatchCommandHandler<ImportProduct>
{
    public Task ValidateAsync(IReadOnlyList<ImportProduct> commands, IValidationContext validation, CancellationToken cancellationToken)
    {
        for (var i = 0; i < commands.Count; i++)
        {
            validation.NotBlank(commands[i].Sku, field: $"[{i}].Sku");
            validation.NotBlank(commands[i].Name, field: $"[{i}].Name");
        }

        return Task.CompletedTask;
    }

    public Task<OperationResult> HandleBatchAsync(IReadOnlyList<ImportProduct> commands, CancellationToken cancellationToken)
    {
        store.AddRange([.. commands.Select(command => new Product(command.Sku, command.Name))]);
        return OperationResult.NoContent();
    }
}

public static class ImportModule
{
    public static IServiceCollection AddImport(IServiceCollection services)
    {
        services.AddCommands();
        services.AddCommandHandler<ImportProduct, ImportProductHandler>();
        services.AddBatchCommandHandler<ImportProduct, ImportProductsHandler>();
        return services;
    }
}
