using Microsoft.EntityFrameworkCore;
using Prices.Domain;

namespace Prices.Infrastructure;

public class Repository<T>(PricesDb db) : IRepository<T> where T : class, IEntity
{
    protected PricesDb Db => db;
    protected virtual IQueryable<T> Query => db.Set<T>().AsNoTracking();

    public Task<List<T>> ListAsync(CancellationToken token) => Query.OrderBy(x => x.Id).ToListAsync(token);
    public Task<T?> FindAsync(int id, CancellationToken token) => Query.SingleOrDefaultAsync(x => x.Id == id, token);

    public async Task AddAsync(T entity, CancellationToken token)
    {
        db.Set<T>().Add(entity);
        await db.SaveChangesAsync(token);
    }

    public async Task<bool> UpdateAsync(T entity, CancellationToken token)
    {
        var existing = await db.Set<T>().FindAsync([entity.Id], token);
        if (existing is null) return false;
        db.Entry(existing).CurrentValues.SetValues(entity);
        await db.SaveChangesAsync(token);
        return true;
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        var existing = await db.Set<T>().FindAsync([id], token);
        if (existing is null) return false;
        db.Set<T>().Remove(existing);
        await db.SaveChangesAsync(token);
        return true;
    }
}

public sealed class PriceRepository(PricesDb db) : Repository<PriceRecord>(db), IPriceRepository
{
    protected override IQueryable<PriceRecord> Query => base.Query.Include(r => r.Source);

    public Task<List<PriceRecord>> ForPeriodAsync(int productId, int regionId, int fromKey, int toKey, CancellationToken token) =>
        Query.Where(r => r.ProductId == productId && r.RegionId == regionId &&
                         r.Year * 12 + r.Month - 1 >= fromKey && r.Year * 12 + r.Month - 1 <= toKey)
            .OrderBy(r => r.Year).ThenBy(r => r.Month).ToListAsync(token);

    public Task<List<PriceRecord>> ForRegionAsync(int regionId, int fromKey, int toKey, CancellationToken token) =>
        Db.Set<PriceRecord>().AsNoTracking()
            .Where(r => r.RegionId == regionId &&
                        r.Year * 12 + r.Month - 1 >= fromKey && r.Year * 12 + r.Month - 1 <= toKey)
            .OrderBy(r => r.Year).ThenBy(r => r.Month).ToListAsync(token);

    public Task<List<PriceRecord>> AtMonthAsync(int regionId, int key, CancellationToken token)
    {
        var (year, month) = YearMonth.FromKey(key);
        return Query.Include(r => r.Product)
            .Where(r => r.RegionId == regionId && r.Year == year && r.Month == month)
            .ToListAsync(token);
    }
}
