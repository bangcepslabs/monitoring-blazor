using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

internal static class RetentionBatchDelete
{
    internal const int DefaultBatchSize = 500;

    public static async Task<int> DeleteAsync<TEntity>(
        IQueryable<TEntity> query,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        var totalDeleted = 0;
        while (true)
        {
            var ids = await query
                .Select(entity => EF.Property<long>(entity, "Id"))
                .Take(batchSize)
                .ToArrayAsync(cancellationToken);
            if (ids.Length == 0)
            {
                return totalDeleted;
            }

            var deleted = await query
                .Where(entity => ids.Contains(EF.Property<long>(entity, "Id")))
                .ExecuteDeleteAsync(cancellationToken);
            totalDeleted += deleted;
        }
    }
}
