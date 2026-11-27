using Microsoft.EntityFrameworkCore;
using SignMy2257.Infrastructure;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Web;

/// <summary>Checks the database, the data directory, and the key.</summary>
public static class ReadinessCheck
{
    public static async Task<bool> IsReadyAsync(
        AppDbContext db, DataDirectory data, EnvelopeCipher cipher, CancellationToken cancellationToken)
    {
        try
        {
            data.Prepare();
            data.VerifyKey(cipher);
            await db.Users.AnyAsync(cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is SetupException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            return false;
        }
    }
}
