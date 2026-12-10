using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Prices.Domain;
using Prices.Infrastructure;

namespace Prices.Api.Controllers;

[Route("api/sources")]
public sealed class SourcesController(IRepository<DataSource> repository, CsvPriceImporter importer, SemaphoreSlim importGate)
    : CrudController<DataSource>(repository)
{
    /// <summary>Загрузка цен из CSV в выбранный источник.</summary>
    [HttpPost("{id:int}/import"), Authorize(Roles = "Administrator"), RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<ActionResult<ImportResult>> Import(int id, CsvImportRequest request, CancellationToken token)
    {
        await importGate.WaitAsync(token);
        try
        {
            var result = await importer.ImportAsync(id, request.Csv ?? "", token);
            return result is null ? NotFound() : result;
        }
        catch (InvalidOperationException error)
        {
            return Problem(statusCode: 422, detail: error.Message);
        }
        finally
        {
            importGate.Release();
        }
    }
}
