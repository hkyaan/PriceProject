using Microsoft.EntityFrameworkCore;
using Prices.Domain;

namespace Prices.Infrastructure;

public sealed class PricesDb(DbContextOptions<PricesDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Product>().ToTable("Products").HasIndex(p => p.Name).IsUnique();
        model.Entity<Region>().ToTable("Regions").HasIndex(r => r.Name).IsUnique();
        model.Entity<DataSource>().ToTable("Sources");

        var records = model.Entity<PriceRecord>().ToTable("Prices");
        records.Ignore(r => r.PeriodKey);
        // SQLite не умеет сортировать и сравнивать decimal, поэтому цена хранится как REAL.
        records.Property(r => r.Price).HasConversion<double>();
        // Одна цена товара в регионе за месяц.
        records.HasIndex(r => new { r.ProductId, r.RegionId, r.Year, r.Month }).IsUnique();
        records.HasOne(r => r.Product).WithMany().HasForeignKey(r => r.ProductId).OnDelete(DeleteBehavior.Restrict);
        records.HasOne(r => r.Region).WithMany().HasForeignKey(r => r.RegionId).OnDelete(DeleteBehavior.Restrict);
        records.HasOne(r => r.Source).WithMany().HasForeignKey(r => r.DataSourceId).OnDelete(DeleteBehavior.Restrict);
    }
}
