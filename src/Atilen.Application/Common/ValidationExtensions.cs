using FluentValidation;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Common;

internal static class ValidationExtensions
{
    public static IRuleBuilderOptions<T, TProperty> WithCatalogMessage<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule, string code, params object[] args) =>
        rule.WithErrorCode(code)
            .WithState(_ => args)
            .WithMessage(ErrorCatalog.Format(code, args));
}
