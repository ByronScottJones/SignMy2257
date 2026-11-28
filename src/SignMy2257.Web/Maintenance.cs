using System.Globalization;
using SignMy2257.Infrastructure.Companies;

namespace SignMy2257.Web;

/// <summary>Operator commands that run against the data directory instead of serving requests.</summary>
public static class Maintenance
{
    /// <summary>Runs the requested command and returns the exit code.</summary>
    public static async Task<int> RunAsync(
        IServiceProvider services, CommandLine command, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(command);
        await using var scope = services.CreateAsyncScope();
        var closures = scope.ServiceProvider.GetRequiredService<ClosureService>();
        if (command.RestoreCompany is { } company)
        {
            var result = await closures.RestoreAsync(company, CancellationToken.None);
            if (result.Outcome == Outcome.Ok)
            {
                await output.WriteLineAsync($"Restored company {company:D}. Its closure files were deleted.");
                return 0;
            }

            await error.WriteLineAsync($"signmy2257: {string.Join(" ", result.Errors.Select(e => e.Message))}");
            return 1;
        }

        var closed = await closures.ClosedAsync(CancellationToken.None);
        if (closed.Count == 0)
        {
            await output.WriteLineAsync("No closed companies are held.");
        }

        foreach (var item in closed)
        {
            await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"{item.OrgId:D}  closed {item.ClosedUtc:yyyy-MM-dd}  deleted {item.ExpiresUtc:yyyy-MM-dd}  {item.Company}"));
        }

        return 0;
    }
}
