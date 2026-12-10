using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Monta.Cli.Storage;

internal sealed class LocalDatabase(DbContextOptions<LocalDatabase> options) : DbContext(options)
{
    internal DbSet<Credential> Credentials => Set<Credential>();
    internal DbSet<LatestCharge> LatestCharges => Set<LatestCharge>();
    internal DbSet<KeyCleanup> KeyCleanups => Set<KeyCleanup>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Credential>().Property(x => x.Id).ValueGeneratedNever();
        modelBuilder.Entity<LatestCharge>().Property(x => x.Id).ValueGeneratedNever();
        modelBuilder.Entity<KeyCleanup>().Property(x => x.Id).ValueGeneratedNever();
    }
}

internal sealed class Credential
{
    public int Id { get; set; } = 1;
    public required byte[] EncryptedTokens { get; set; }
    public bool RefreshPending { get; set; }
    public KeyProvider KeyProvider { get; set; }
}

internal enum KeyProvider
{
    Native = 0,
    External = 1,
    File = 2,
}

internal sealed class KeyCleanup
{
    public int Id { get; set; } = 1;
    public KeyProvider KeyProvider { get; set; }
}

internal sealed class LatestCharge
{
    public int Id { get; set; } = 1;
    public long ChargeId { get; set; }
    public long ChargePointId { get; set; }
}

internal sealed class LocalDatabaseFactory : IDesignTimeDbContextFactory<LocalDatabase>
{
    public LocalDatabase CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<LocalDatabase>().UseSqlite("Data Source=monta.db").Options);
}
