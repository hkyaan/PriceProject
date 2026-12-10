using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Prices.Domain;

namespace Prices.Api.Controllers;

/// <summary>Общий CRUD: читать могут все вошедшие, изменять только администратор.</summary>
[ApiController, Authorize]
public abstract class CrudController<T>(IRepository<T> repository) : ControllerBase where T : class, IEntity
{
    protected virtual string ConflictMessage => "Такая запись уже есть.";

    [HttpGet]
    public Task<List<T>> List(CancellationToken token) => repository.ListAsync(token);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<T>> Get(int id, CancellationToken token)
    {
        var row = await repository.FindAsync(id, token);
        return row is null ? NotFound() : row;
    }

    [HttpPost, Authorize(Roles = "Administrator")]
    public async Task<IActionResult> Create(T row, CancellationToken token)
    {
        row.Id = 0;
        Prepare(row);
        try
        {
            await repository.AddAsync(row, token);
            return CreatedAtAction(nameof(Get), new { id = row.Id }, row);
        }
        catch (DbUpdateException error) when (IsConstraint(error))
        {
            return Conflict(ConflictMessage);
        }
    }

    [HttpPut("{id:int}"), Authorize(Roles = "Administrator")]
    public async Task<IActionResult> Update(int id, T row, CancellationToken token)
    {
        row.Id = id;
        Prepare(row);
        try
        {
            return await repository.UpdateAsync(row, token) ? NoContent() : NotFound();
        }
        catch (DbUpdateConcurrencyException) { return NotFound(); }
        catch (DbUpdateException error) when (IsConstraint(error))
        {
            return Conflict(ConflictMessage);
        }
    }

    [HttpDelete("{id:int}"), Authorize(Roles = "Administrator")]
    public async Task<IActionResult> Delete(int id, CancellationToken token)
    {
        try { return await repository.DeleteAsync(id, token) ? NoContent() : NotFound(); }
        catch (DbUpdateConcurrencyException) { return NotFound(); }
        catch (DbUpdateException error) when (IsConstraint(error))
        {
            return Conflict("Сначала удалите связанные записи цен.");
        }
    }

    // SQLITE_CONSTRAINT: нарушение уникальности или внешнего ключа.
    private static bool IsConstraint(DbUpdateException error) =>
        error.InnerException is SqliteException { SqliteErrorCode: 19 };

    private static void Prepare(T entity)
    {
        if (entity is PriceRecord row) row.Source = null;
    }
}

[Route("api/products")]
public sealed class ProductsController(IRepository<Product> repository) : CrudController<Product>(repository)
{
    protected override string ConflictMessage => "Товар с таким названием уже есть.";
}

[Route("api/regions")]
public sealed class RegionsController(IRepository<Region> repository) : CrudController<Region>(repository)
{
    protected override string ConflictMessage => "Регион с таким названием уже есть.";
}

[Route("api/prices")]
public sealed class PricesController(IPriceRepository repository) : CrudController<PriceRecord>(repository)
{
    protected override string ConflictMessage =>
        "Цена этого товара в регионе за выбранный месяц уже есть, либо товар, регион или источник недоступны.";
}
