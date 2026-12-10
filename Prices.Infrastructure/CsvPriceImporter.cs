using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Prices.Domain;

namespace Prices.Infrastructure;

/// <summary>
/// Импорт цен из CSV. Формат строки: Товар;Регион;Год;Месяц;Цена[;Категория;Единица].
/// Неизвестные товары и регионы создаются. Цена из другого источника не перезаписывается.
/// </summary>
public sealed class CsvPriceImporter(PricesDb db)
{
    public const int MaxLines = 50_000;
    private const int MaxErrors = 10;

    private sealed record Line(string Product, string Region, int Year, int Month, decimal Price,
        string? Category, string? Unit);

    public async Task<ImportResult?> ImportAsync(int sourceId, string csv, CancellationToken token)
    {
        var source = await db.Set<DataSource>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == sourceId, token);
        if (source is null) return null;
        if (source.DocumentType != SourceType.CsvFile)
            throw new InvalidOperationException("Загружать CSV можно только в источник типа «Файл CSV».");

        var lines = Parse(csv);
        await using var transaction = await db.Database.BeginTransactionAsync(token);

        var products = (await db.Set<Product>().ToListAsync(token))
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var regions = (await db.Set<Region>().ToListAsync(token))
            .ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        int newProducts = 0, newRegions = 0;
        foreach (var line in lines)
        {
            if (!products.ContainsKey(line.Product))
            {
                var product = new Product { Name = line.Product, Category = line.Category ?? "Без категории", Unit = line.Unit ?? "кг" };
                products.Add(product.Name, product);
                db.Add(product);
                newProducts++;
            }
            if (!regions.ContainsKey(line.Region))
            {
                var region = new Region { Name = line.Region, Type = "Регион" };
                regions.Add(region.Name, region);
                db.Add(region);
                newRegions++;
            }
        }
        await db.SaveChangesAsync(token);

        var productIds = lines.Select(l => products[l.Product].Id).Distinct().ToList();
        var existing = await db.Set<PriceRecord>().Where(r => productIds.Contains(r.ProductId)).ToListAsync(token);
        var byKey = existing.ToDictionary(r => (r.ProductId, r.RegionId, r.Year, r.Month));

        int added = 0, updated = 0, skipped = 0;
        foreach (var line in lines)
        {
            var key = (ProductId: products[line.Product].Id, RegionId: regions[line.Region].Id, line.Year, line.Month);
            if (!byKey.TryGetValue(key, out var record))
            {
                db.Add(new PriceRecord
                {
                    ProductId = key.ProductId, RegionId = key.RegionId, Year = line.Year, Month = line.Month,
                    Price = line.Price, DataSourceId = sourceId
                });
                added++;
            }
            else if (record.DataSourceId != sourceId)
            {
                skipped++;
            }
            else if (record.Price != line.Price)
            {
                record.Price = line.Price;
                updated++;
            }
        }

        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new(added, updated, skipped, newProducts, newRegions);
    }

    private static List<Line> Parse(string csv)
    {
        var result = new List<Line>();
        var errors = new List<string>();
        var seen = new Dictionary<(string, string, int, int), decimal>();
        var rows = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (rows.Length > MaxLines + 1)
            throw new InvalidOperationException($"Файл слишком большой: допускается не более {MaxLines} строк.");

        for (var i = 0; i < rows.Length && errors.Count < MaxErrors; i++)
        {
            var text = rows[i].Trim().TrimStart('﻿');
            if (text.Length == 0) continue;
            var cells = Split(text);
            if (i == 0 && cells[0].Equals("Товар", StringComparison.OrdinalIgnoreCase)) continue;

            var number = i + 1;
            if (cells.Count is < 5 or > 7)
            {
                errors.Add($"Строка {number}: ожидается 5–7 полей через «;», найдено {cells.Count}.");
                continue;
            }
            var (product, region) = (cells[0], cells[1]);
            if (product.Length is 0 or > 100) { errors.Add($"Строка {number}: укажите название товара (до 100 символов)."); continue; }
            if (region.Length is 0 or > 100) { errors.Add($"Строка {number}: укажите регион (до 100 символов)."); continue; }
            if (!int.TryParse(cells[2], NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year is < 1900 or > 2100)
            { errors.Add($"Строка {number}: год должен быть числом от 1900 до 2100."); continue; }
            if (!int.TryParse(cells[3], NumberStyles.None, CultureInfo.InvariantCulture, out var month) || month is < 1 or > 12)
            { errors.Add($"Строка {number}: месяц должен быть числом от 1 до 12."); continue; }
            var priceText = cells[4].Replace(" ", "").Replace(" ", "").Replace(',', '.');
            if (!decimal.TryParse(priceText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price)
                || price is < 0.01m or > 1_000_000m)
            { errors.Add($"Строка {number}: цена должна быть числом от 0,01 до 1 000 000."); continue; }
            price = Math.Round(price, 2, MidpointRounding.AwayFromZero);

            var key = (product.ToUpperInvariant(), region.ToUpperInvariant(), year, month);
            if (seen.TryGetValue(key, out var previous))
            {
                if (previous != price)
                    errors.Add($"Строка {number}: для «{product}» в «{region}» за {month:00}.{year} уже указана другая цена.");
                continue;
            }
            seen.Add(key, price);
            result.Add(new(product, region, year, month, price, Optional(cells, 5, 50), Optional(cells, 6, 20)));
        }

        if (errors.Count > 0)
            throw new InvalidOperationException("Файл не загружен. " + string.Join(" ", errors));
        if (result.Count == 0)
            throw new InvalidOperationException("В файле нет строк с ценами.");
        return result;
    }

    private static string? Optional(List<string> cells, int index, int max) =>
        cells.Count > index && cells[index].Length > 0 ? cells[index][..Math.Min(max, cells[index].Length)] : null;

    /// <summary>Разбивает строку по «;» с учётом кавычек.</summary>
    private static List<string> Split(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (ch == ';' && !quoted)
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else cell.Append(ch);
        }
        cells.Add(cell.ToString().Trim());
        return cells;
    }
}
