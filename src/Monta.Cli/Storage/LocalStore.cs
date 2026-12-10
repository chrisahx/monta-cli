using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Monta.Cli.Storage;

internal sealed class LocalStore(string directory)
{
    private readonly string _directory = Path.GetFullPath(directory);
    internal string DatabasePath => Path.Combine(_directory, "monta.db");

    internal async Task<FileStream> LockAsync(CancellationToken ct)
    {
        PrivateFiles.PrepareDirectory(_directory);
        var path = Path.Combine(_directory, "state.lock");
        var wait = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return PrivateFiles.Open(path, FileShare.None);
            }
            catch (IOException) when (wait.Elapsed < TimeSpan.FromSeconds(20))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
            }
        }
    }

    // Call under the state lock, including the first time migrations are applied.
    internal async Task<LocalDatabase> OpenAsync(CancellationToken ct)
    {
        using (PrivateFiles.Open(DatabasePath, FileShare.ReadWrite)) { }
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Pooling = false,
            DefaultTimeout = 5,
        };
        var db = new LocalDatabase(
            new DbContextOptionsBuilder<LocalDatabase>().UseSqlite(connection.ToString()).Options
        );
        try
        {
            await db.Database.MigrateAsync(ct);
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    internal async Task RememberChargeAsync(long chargePointId, long chargeId, CancellationToken ct)
    {
        await using var stateLock = await LockAsync(ct);
        await using var db = await OpenAsync(ct);
        var latest = await db.LatestCharges.SingleOrDefaultAsync(ct);
        if (latest is null)
        {
            latest = new LatestCharge();
            db.LatestCharges.Add(latest);
        }
        latest.ChargeId = chargeId;
        latest.ChargePointId = chargePointId;
        await db.SaveChangesAsync(ct);
    }
}
