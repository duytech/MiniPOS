using FluentValidation;
using Pos.Domain.Common;

namespace Pos.Application.Common;

/// <summary>Runs the query's validators before the handler; fails with <see cref="ErrorCode.ValidationFailed"/>.</summary>
internal sealed class ValidatingQueryHandler<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner,
    IEnumerable<IValidator<TQuery>> validators) : IQueryHandler<TQuery, TResult>
{
    public async Task<Result<TResult>> HandleAsync(TQuery query, CancellationToken cancellationToken)
    {
        var error = await validators.FirstErrorAsync(query, cancellationToken);
        if (error is not null)
        {
            return Result.Fail<TResult>(error);
        }

        return await inner.HandleAsync(query, cancellationToken);
    }
}
