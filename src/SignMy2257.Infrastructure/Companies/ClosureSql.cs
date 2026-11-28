using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Infrastructure.Companies;

/// <summary>
/// Writes the statements that put a closed company back. SQLite itself quotes every value, and the columns are
/// read from the database, so a new column is included without changes here.
/// </summary>
internal static class ClosureSql
{
    // Productions the company is the primary producer of. 0 is ProducerRole.Primary.
    private const string Productions =
        "SELECT \"ProductionId\" FROM \"ProductionProducers\" WHERE \"OrgId\" = $org AND \"Role\" = 0";

    private const string Participations =
        "SELECT \"Id\" FROM \"Participations\" WHERE \"ProductionId\" IN (" + Productions + ")";

    private const string Submissions =
        "SELECT \"Id\" FROM \"Submissions\" WHERE \"ParticipationId\" IN (" + Participations + ")";

    // In an order that satisfies the foreign keys.
    private static readonly (string Table, string Where)[] Records =
    [
        ("ProducerOrgs", "\"Id\" = $org"),
        ("OrgLimitOverrides", "\"OrgId\" = $org"),
        ("Entitlements", "\"OrgId\" = $org"),
        ("Productions", "\"Id\" IN (" + Productions + ")"),
        ("ProductionUrls", "\"ProductionId\" IN (" + Productions + ")"),
        ("Participations", "\"ProductionId\" IN (" + Productions + ")"),
        // A link that was still unused stays dead after a restore.
        ("Invitations", "\"ParticipationId\" IN (" + Participations + ") AND (\"UsedUtc\" IS NOT NULL OR \"RevokedUtc\" IS NOT NULL)"),
        ("Submissions", "\"ParticipationId\" IN (" + Participations + ")"),
        ("GeneratedPdfs", "\"SubmissionId\" IN (" + Submissions + ")"),
    ];

    public static async Task<string> ScriptAsync(
        AppDbContext db, Guid orgId, string company, CancellationToken cancellationToken)
    {
        var script = new StringBuilder();
        var name = company.ReplaceLineEndings(" ");
        script.Append(CultureInfo.InvariantCulture, $"-- SignMy2257 company restore\n-- company: {name}\n");
        foreach (var (table, where) in Records)
        {
            // A performer who has since deleted their account is not linked again.
            var replaced = table == "Submissions"
                ? ("PerformerUserId", "'(SELECT \"Id\" FROM \"AspNetUsers\" WHERE \"Id\" = ' || quote(\"PerformerUserId\") || ')'")
                : default((string, string)?);
            var columns = await ColumnsAsync(db, table, cancellationToken).ConfigureAwait(false);
            var values = columns.Select(c => c == replaced?.Item1 ? replaced.Value.Item2 : $"quote(\"{c}\")");
            var names = string.Join(", ", columns.Select(c => $"\"{c}\""));
            // Submissions use VALUES so that the account lookup can sit among the values.
            Append(script, await RowsAsync(db, orgId,
                $"SELECT 'INSERT INTO \"{table}\" ({names}) VALUES (' || {string.Join(" || ', ' || ", values)} || ');' FROM \"{table}\" WHERE {where} ORDER BY 1",
                cancellationToken).ConfigureAwait(false));
        }

        // Members return by confirmed email address, which still works after an account is made again.
        Append(script, await RowsAsync(db, orgId, """
            SELECT 'INSERT INTO "OrgMembers" ("OrgId", "UserId", "Role") SELECT ' || quote(m."OrgId")
                || ', "Id", ' || quote(m."Role") || ' FROM "AspNetUsers" WHERE "NormalizedEmail" = '
                || quote(u."NormalizedEmail") || ' AND "EmailConfirmed" = 1 LIMIT 1;'
            FROM "OrgMembers" m JOIN "AspNetUsers" u ON u."Id" = m."UserId" WHERE m."OrgId" = $org ORDER BY 1
            """, cancellationToken).ConfigureAwait(false));
        // A production or co-producer that has gone in the meantime is left out.
        Append(script, await RowsAsync(db, orgId,
            """
            SELECT 'INSERT INTO "ProductionProducers" ("ProductionId", "OrgId", "Role") SELECT '
                || quote("ProductionId") || ', ' || quote("OrgId") || ', ' || quote("Role")
                || ' WHERE EXISTS (SELECT 1 FROM "Productions" WHERE "Id" = ' || quote("ProductionId")
                || ') AND EXISTS (SELECT 1 FROM "ProducerOrgs" WHERE "Id" = ' || quote("OrgId") || ');'
            FROM "ProductionProducers" WHERE "OrgId" = $org OR "ProductionId" IN (
            """ + Productions + ") ORDER BY 1",
            cancellationToken).ConfigureAwait(false));
        return script.ToString();
    }

    /// <summary>
    /// A digest of the company's records. It leaves out memberships and performer account links, which may
    /// change while a company is closing without making its files wrong.
    /// </summary>
    public static async Task<string> FingerprintAsync(AppDbContext db, Guid orgId, CancellationToken cancellationToken)
    {
        var all = new StringBuilder();
        foreach (var (table, where) in Records)
        {
            var columns = await ColumnsAsync(db, table, cancellationToken).ConfigureAwait(false);
            var values = columns.Where(c => c != "PerformerUserId").Select(c => $"quote(\"{c}\")");
            all.Append(table).Append('\n');
            Append(all, await RowsAsync(db, orgId,
                $"SELECT {string.Join(" || ',' || ", values)} FROM \"{table}\" WHERE {where} ORDER BY 1",
                cancellationToken).ConfigureAwait(false));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())));
    }

    private static void Append(StringBuilder script, List<string> lines)
    {
        foreach (var line in lines)
        {
            script.Append(line).Append('\n');
        }
    }

    private static Task<List<string>> ColumnsAsync(AppDbContext db, string table, CancellationToken cancellationToken) =>
        ReadAsync(db, "SELECT name FROM pragma_table_info($value) ORDER BY cid", new SqliteParameter("$value", table), cancellationToken);

    private static Task<List<string>> RowsAsync(
        AppDbContext db, Guid orgId, string query, CancellationToken cancellationToken) =>
        ReadAsync(db, query, new SqliteParameter("$org", orgId), cancellationToken);

    private static async Task<List<string>> ReadAsync(
        AppDbContext db, string query, SqliteParameter parameter, CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var command = db.Database.GetDbConnection().CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
                // The text is built from constants and column names; values arrive as parameters.
#pragma warning disable CA2100
                command.CommandText = query;
#pragma warning restore CA2100
                command.Parameters.Add(parameter);
                var found = new List<string>();
                var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        found.Add(reader.GetString(0));
                    }
                }

                return found;
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }
}
