using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Prices.Domain;

namespace Prices.Api.Controllers;

[ApiController, Authorize, Route("api")]
public sealed class ReportsController(IRepository<Product> products, IRepository<Region> regions, IPriceRepository prices)
    : ControllerBase
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>Динамика цены одного товара в регионе за период.</summary>
    [HttpGet("report")]
    public async Task<IActionResult> Price(int productId, int regionId, string? from, string? to, string? format,
        CancellationToken token)
    {
        if (Validate(from, to, format, out var fromKey, out var toKey) is { } invalid) return invalid;
        var product = await products.FindAsync(productId, token);
        if (product is null) return NotFound("Товар не найден.");
        var region = await regions.FindAsync(regionId, token);
        if (region is null) return NotFound("Регион не найден.");

        var records = await prices.ForPeriodAsync(productId, regionId, fromKey, toKey, token);
        var report = new PriceReport(product.Name, product.Unit, region.Name, YearMonth.Format(fromKey),
            YearMonth.Format(toKey), PriceMath.Rows(records), PriceMath.Summary(records));
        if (format is null) return Ok(report);

        var title = $"{report.Product} · {report.Region} · {YearMonth.Display(fromKey)} — {YearMonth.Display(toKey)}";
        string[] header = ["Месяц", $"Цена, ₽/{report.Unit}", "Изменение к пред. месяцу, %", "Источник"];
        var rows = report.Rows.Select(r => new[]
        {
            $"{r.Year:0000}-{r.Month:00}", Number(r.Price), r.ChangePercent is { } c ? Number(c) : "", r.Source ?? ""
        });
        var footer = report.Summary is { } s
            ? $"Изменение за период: {s.Change.ToString("+0.00;-0.00;0", Ru)} ₽ ({s.ChangePercent.ToString("+0.00;-0.00;0", Ru)} %). " +
              $"Средняя цена: {s.Average.ToString("0.00", Ru)} ₽, минимум {s.Min.ToString("0.00", Ru)}, максимум {s.Max.ToString("0.00", Ru)}."
            : null;
        return Export(format, $"price-{productId}-{regionId}-{report.From}-{report.To}", title, header, rows, footer);
    }

    /// <summary>Сводка по всем товарам региона за период: для карточек-превью на главной странице.</summary>
    [HttpGet("overview")]
    public async Task<IActionResult> Overview(int regionId, string? from, string? to, CancellationToken token)
    {
        if (Validate(from, to, null, out var fromKey, out var toKey) is { } invalid) return invalid;
        var region = await regions.FindAsync(regionId, token);
        if (region is null) return NotFound("Регион не найден.");

        var byProduct = (await prices.ForRegionAsync(regionId, fromKey, toKey, token))
            .GroupBy(r => r.ProductId).ToDictionary(g => g.Key, g => g.ToList());
        var items = (await products.ListAsync(token)).Select(p =>
        {
            var series = byProduct.TryGetValue(p.Id, out var list) ? list : [];
            decimal? change = series.Count >= 2 ? PriceMath.Percent(series[0].Price, series[^1].Price) : null;
            return new OverviewItem(p.Id, p.Name, p.Category, p.Unit, series.LastOrDefault()?.Price, change,
                series.Count, series.Select(r => r.Price).ToList());
        }).ToList();
        return Ok(new Overview(region.Name, YearMonth.Format(fromKey), YearMonth.Format(toKey), items));
    }

    /// <summary>Индекс корзины: изменение цен всех товаров региона между двумя месяцами.</summary>
    [HttpGet("basket")]
    public async Task<IActionResult> Basket(int regionId, string? from, string? to, string? format, CancellationToken token)
    {
        if (Validate(from, to, format, out var fromKey, out var toKey) is { } invalid) return invalid;
        var region = await regions.FindAsync(regionId, token);
        if (region is null) return NotFound("Регион не найден.");

        var start = (await prices.AtMonthAsync(regionId, fromKey, token)).ToDictionary(r => r.ProductId);
        var end = (await prices.AtMonthAsync(regionId, toKey, token)).ToDictionary(r => r.ProductId);
        var rows = (await products.ListAsync(token))
            .Where(p => start.ContainsKey(p.Id) || end.ContainsKey(p.Id))
            .Select(p =>
            {
                decimal? a = start.TryGetValue(p.Id, out var s) ? s.Price : null;
                decimal? b = end.TryGetValue(p.Id, out var e) ? e.Price : null;
                return new BasketRow(p.Name, p.Category, p.Unit, a, b,
                    a is { } x && b is { } y ? PriceMath.Percent(x, y) : null);
            })
            .OrderBy(r => r.Category).ThenBy(r => r.Product)
            .ToList();
        var (startTotal, endTotal, index) = PriceMath.Basket(rows);
        var report = new BasketReport(region.Name, YearMonth.Format(fromKey), YearMonth.Format(toKey), rows,
            startTotal, endTotal, index);
        if (format is null) return Ok(report);

        var title = $"Корзина · {report.Region} · {YearMonth.Display(fromKey)} → {YearMonth.Display(toKey)}";
        string[] header = ["Товар", "Категория", "Ед.", $"Цена {report.From}, ₽", $"Цена {report.To}, ₽", "Изменение, %"];
        var lines = rows.Select(r => new[]
        {
            r.Product, r.Category, r.Unit, r.Start is { } a ? Number(a) : "", r.End is { } b ? Number(b) : "",
            r.ChangePercent is { } c ? Number(c) : ""
        });
        var footer = index is { } i
            ? $"Стоимость корзины: {startTotal!.Value.ToString("0.00", Ru)} ₽ → {endTotal!.Value.ToString("0.00", Ru)} ₽, " +
              $"изменение {i.ToString("+0.00;-0.00;0", Ru)} %."
            : null;
        return Export(format, $"basket-{regionId}-{report.From}-{report.To}", title, header, lines, footer);
    }

    private BadRequestObjectResult? Validate(string? from, string? to, string? format, out int fromKey, out int toKey)
    {
        toKey = 0;
        if (!YearMonth.TryParse(from, out fromKey) || !YearMonth.TryParse(to, out toKey))
            return BadRequest("Укажите месяцы в формате ГГГГ-ММ.");
        if (toKey < fromKey)
            return BadRequest("Начальный месяц должен быть не позже конечного.");
        if (format is not (null or "csv" or "html"))
            return BadRequest("Доступны форматы CSV и HTML.");
        return null;
    }

    private static string Number(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private FileContentResult Export(string format, string name, string title, string[] header,
        IEnumerable<string[]> rows, string? footer)
    {
        var table = new List<string[]> { header };
        table.AddRange(rows);
        if (format == "csv")
        {
            var text = string.Join("\r\n", table.Select(row => string.Join(';', row.Select(Cell)))) + "\r\n";
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();
            return File(bytes, "text/csv; charset=utf-8", name + ".csv");
        }

        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"ru\"><meta charset=\"utf-8\"><title>")
            .Append(WebUtility.HtmlEncode(title)).Append("</title>")
            .Append("<style>body{font-family:system-ui;margin:2rem}table{border-collapse:collapse}")
            .Append("td,th{border:1px solid #aaa;padding:.4rem .6rem;text-align:left}</style><body><h1>")
            .Append(WebUtility.HtmlEncode(title)).Append("</h1>");
        if (table.Count == 1) html.Append("<p>За выбранный период данных нет.</p>");
        html.Append("<table>");
        for (var i = 0; i < table.Count; i++)
        {
            var tag = i == 0 ? "th" : "td";
            html.Append("<tr>");
            foreach (var value in table[i]) html.Append($"<{tag}>{WebUtility.HtmlEncode(value)}</{tag}>");
            html.Append("</tr>");
        }
        html.Append("</table>");
        if (footer is not null) html.Append("<p>").Append(WebUtility.HtmlEncode(footer)).Append("</p>");
        html.Append("</body></html>");
        return File(Encoding.UTF8.GetBytes(html.ToString()), "text/html; charset=utf-8", name + ".html");
    }

    /// <summary>Ячейка CSV с защитой от формул Excel (=, +, -, @ в начале текста).</summary>
    private static string Cell(string value)
    {
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' &&
            !decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
