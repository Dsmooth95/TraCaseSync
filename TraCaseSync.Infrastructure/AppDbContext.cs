using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<CrmCase> CrmCases => Set<CrmCase>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<ImportRecordResult> ImportRecordResults => Set<ImportRecordResult>();
    public DbSet<FailedRecord> FailedRecords => Set<FailedRecord>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<CrmCase>(e =>
        {
            e.HasKey(c => c.CrmRecordId);
            e.HasAlternateKey(c => c.LogicsCaseId);
            e.Property(c => c.Version).IsConcurrencyToken();
        });
        model.Entity<Activity>().HasIndex(a => a.CrmRecordId);
        model.Entity<IdempotencyRecord>().HasKey(r => r.Key);
        model.Entity<ImportBatch>().HasKey(b => b.BatchId);
        model.Entity<ImportRecordResult>().HasIndex(r => new { r.BatchId, r.SourceIndex }).IsUnique();
        model.Entity<FailedRecord>().HasIndex(r => r.BatchId);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=tracase.db").Options);
}
