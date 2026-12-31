using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Seeding;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Infrastructure;

internal sealed class WarehouseLayoutValidator : IValidateOptions<WarehouseLayout>
{
    public ValidateOptionsResult Validate(string? name, WarehouseLayout options) => OptionsResult.From(options.Validate());
}

internal sealed class CraneSpecValidator : IValidateOptions<CraneSpec>
{
    public ValidateOptionsResult Validate(string? name, CraneSpec options) => OptionsResult.From(options.Validate());
}

internal sealed class DemoDataOptionsValidator : IValidateOptions<DemoDataOptions>
{
    public ValidateOptionsResult Validate(string? name, DemoDataOptions options) => OptionsResult.From(options.Validate());
}

file static class OptionsResult
{
    public static ValidateOptionsResult From(IReadOnlyList<string> errors) =>
        errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
}
