using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Monitoring.Blazor.Services;

internal static class MonitoringSchemaValidator
{
    private const int MaxColumnsPerQuery = 600;

    private const string ValidateColumnsSql = """
WITH ExpectedColumns AS (
    SELECT expected.[SchemaName], expected.[TableName], expected.[ColumnName]
    FROM (VALUES
        {{expectedRows}}
    ) AS expected([SchemaName], [TableName], [ColumnName])
)
SELECT expected.[SchemaName], expected.[TableName], expected.[ColumnName]
FROM ExpectedColumns AS expected
LEFT JOIN INFORMATION_SCHEMA.COLUMNS AS actual
    ON actual.TABLE_SCHEMA = expected.[SchemaName]
    AND actual.TABLE_NAME = expected.[TableName]
    AND actual.COLUMN_NAME = expected.[ColumnName]
WHERE actual.COLUMN_NAME IS NULL
ORDER BY expected.[SchemaName], expected.[TableName], expected.[ColumnName];
""";

    public static async Task ValidateAsync(MonitoringDbContext db, CancellationToken cancellationToken)
    {
        var expectedColumns = db.Model.GetEntityTypes()
            .Where(entity => entity.FindPrimaryKey() is not null)
            .SelectMany(entity =>
            {
                var tableName = entity.GetTableName();
                if (string.IsNullOrWhiteSpace(tableName))
                {
                    return [];
                }

                var schema = entity.GetSchema() ?? "dbo";
                var table = StoreObjectIdentifier.Table(tableName, entity.GetSchema());
                return entity.GetProperties()
                    .Select(property => property.GetColumnName(table))
                    .Where(column => !string.IsNullOrWhiteSpace(column))
                    .Select(column => new ExpectedColumn(schema, tableName, column!));
            })
            .Distinct()
            .ToArray();

        var missingColumns = new List<string>();
        foreach (var batch in expectedColumns.Chunk(MaxColumnsPerQuery))
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            var rows = new string[batch.Length];
            for (var index = 0; index < batch.Length; index++)
            {
                var column = batch[index];
                var schemaParameter = $"@schema{index}";
                var tableParameter = $"@table{index}";
                var columnParameter = $"@column{index}";
                AddStringParameter(command, schemaParameter, column.Schema);
                AddStringParameter(command, tableParameter, column.Table);
                AddStringParameter(command, columnParameter, column.Column);
                rows[index] = $"({schemaParameter}, {tableParameter}, {columnParameter})";
            }

            command.CommandText = ValidateColumnsSql.Replace(
                "{{expectedRows}}",
                string.Join(",\n        ", rows),
                StringComparison.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                missingColumns.Add($"[{reader.GetString(0)}].[{reader.GetString(1)}].[{reader.GetString(2)}]");
            }
        }

        if (missingColumns.Count > 0)
        {
            throw new InvalidOperationException(
                $"The database schema is missing columns required by the current model: {string.Join(", ", missingColumns)}.");
        }
    }

    private static void AddStringParameter(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType.String;
        parameter.Size = 128;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private sealed record ExpectedColumn(string Schema, string Table, string Column);
}
