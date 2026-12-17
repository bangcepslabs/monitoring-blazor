using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class ActiveAdminInvariant
{
    public const string ViolationMessage = "At least one active, unlocked admin must remain.";

    private const string ApplicationLockResource = "OpsEye.ActiveAdminInvariant";

    public static bool IsAvailableAdmin(MemberEntity member, DateTime nowUtc) =>
        member.IsActive &&
        string.Equals(member.Role, "Admin", StringComparison.OrdinalIgnoreCase) &&
        (member.LockoutUntilUtc is null || member.LockoutUntilUtc <= nowUtc);

    public static async Task<IDbContextTransaction> BeginSerializedTransactionAsync(
        MonitoringDbContext db,
        CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            if (db.Database.IsSqlServer())
            {
                await AcquireSqlServerApplicationLockAsync(db, transaction, cancellationToken);
            }

            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public static async Task EnsureOtherAvailableAdminAsync(
        MonitoringDbContext db,
        long memberId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var anotherAvailableAdminExists = await db.Members.AnyAsync(
            member => member.Id != memberId &&
                      member.IsActive &&
                      member.Role == "Admin" &&
                      (member.LockoutUntilUtc == null || member.LockoutUntilUtc <= nowUtc),
            cancellationToken);
        if (!anotherAvailableAdminExists)
        {
            throw new InvalidOperationException(ViolationMessage);
        }
    }

    private static async Task AcquireSqlServerApplicationLockAsync(
        MonitoringDbContext db,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @lockResult int;
            EXEC @lockResult = sys.sp_getapplock
                @Resource = @resource,
                @LockMode = N'Exclusive',
                @LockOwner = N'Transaction',
                @LockTimeout = 30000;
            SELECT @lockResult;
            """;
        var resourceParameter = command.CreateParameter();
        resourceParameter.ParameterName = "@resource";
        resourceParameter.DbType = DbType.String;
        resourceParameter.Size = 255;
        resourceParameter.Value = ApplicationLockResource;
        command.Parameters.Add(resourceParameter);

        var lockResult = Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        if (lockResult < 0)
        {
            throw new InvalidOperationException("Could not serialize active administrator changes.");
        }
    }
}
