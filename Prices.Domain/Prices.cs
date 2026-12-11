using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Prices.Domain;

public interface IEntity
{
    int Id { get; set; }
}

/// <summary>Товар из потребительской корзины.</summary>
public sealed class Product : IEntity
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Введите название товара."), StringLength(100)] public string Name { get; set; } = "";
    [Required(ErrorMessage = "Введите категорию."), StringLength(50)] public string Category { get; set; } = "";
    [Required(ErrorMessage = "Введите единицу измерения."), StringLength(20)] public string Unit { get; set; } = "кг";
}

/// <summary>Регион или город, в котором наблюдаются цены.</summary>
public sealed class Region : IEntity
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Введите название региона."), StringLength(100)] public string Name { get; set; } = "";
    [Required(ErrorMessage = "Введите тип."), StringLength(50)] public string Type { get; set; } = "Город";
}

public enum SourceType
{
    Manual,
    CsvFile
}

/// <summary>Источник данных о ценах: ручной ввод, файл CSV, сайт статистики.</summary>
public sealed class DataSource : IEntity, IValidatableObject
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Введите название источника."), StringLength(150)] public string SourceName { get; set; } = "";
    public DateOnly? PublicationDate { get; set; }
    [StringLength(500)] public string Description { get; set; } = "";
    public SourceType DocumentType { get; set; }
    [StringLength(500)] public string? Url { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Enum.IsDefined(DocumentType))
            yield return new("Выберите тип источника.", [nameof(DocumentType)]);
        if (!string.IsNullOrWhiteSpace(Url) && !IsWebLink(Url))
            yield return new("Ссылка должна начинаться с http:// или https://.", [nameof(Url)]);
    }

    public static bool IsWebLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}

/// <summary>Средняя цена товара в регионе за месяц.</summary>
public sealed class PriceRecord : IEntity
{
    public int Id { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Выберите товар.")] public int ProductId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Выберите регион.")] public int RegionId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Выберите источник.")] public int DataSourceId { get; set; }
    [Range(1900, 2100, ErrorMessage = "Год должен быть от 1900 до 2100.")] public int Year { get; set; } = DateTime.Today.Year;
    [Range(1, 12, ErrorMessage = "Месяц должен быть от 1 до 12.")] public int Month { get; set; } = DateTime.Today.Month;
    [Range(typeof(decimal), "0.01", "1000000", ErrorMessage = "Цена должна быть от 0,01 до 1 000 000 ₽.")]
    public decimal Price { get; set; }

    [JsonIgnore] public Product? Product { get; set; }
    [JsonIgnore] public Region? Region { get; set; }
    public DataSource? Source { get; set; }

    /// <summary>Порядковый номер месяца: удобен для сравнения и фильтрации периодов.</summary>
    [JsonIgnore] public int PeriodKey => YearMonth.Key(Year, Month);
}

/// <summary>Работа с периодами вида «2024-03».</summary>
public static class YearMonth
{
    private static readonly string[] Names =
        ["янв", "фев", "мар", "апр", "май", "июн", "июл", "авг", "сен", "окт", "ноя", "дек"];

    public static int Key(int year, int month) => year * 12 + month - 1;
    public static (int Year, int Month) FromKey(int key) => (key / 12, key % 12 + 1);

    public static bool TryParse(string? text, out int key)
    {
        key = 0;
        if (!DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || date.Year is < 1900 or > 2100)
            return false;
        key = Key(date.Year, date.Month);
        return true;
    }

    public static string Format(int key)
    {
        var (year, month) = FromKey(key);
        return $"{year:0000}-{month:00}";
    }

    public static string Display(int year, int month) => $"{Names[month - 1]} {year}";
    public static string Display(int key) => Display(FromKey(key).Year, FromKey(key).Month);
}

// ---------- Отчёты ----------

public sealed record PriceRow(int Year, int Month, decimal Price, decimal? ChangePercent, string? Source);

public sealed record PriceSummary(decimal First, decimal Last, decimal Change, decimal ChangePercent,
    decimal Average, decimal Min, decimal Max);

public sealed record PriceReport(string Product, string Unit, string Region, string From, string To,
    List<PriceRow> Rows, PriceSummary? Summary);

public sealed record BasketRow(string Product, string Category, string Unit, decimal? Start, decimal? End, decimal? ChangePercent);

public sealed record BasketReport(string Region, string From, string To, List<BasketRow> Rows,
    decimal? StartTotal, decimal? EndTotal, decimal? IndexPercent);

/// <summary>Краткая сводка по товару для карточки-превью: последняя цена, изменение и ряд цен для мини-графика.</summary>
public sealed record OverviewItem(int ProductId, string Product, string Category, string Unit,
    decimal? Last, decimal? ChangePercent, int Months, List<decimal> Series);

public sealed record Overview(string Region, string From, string To, List<OverviewItem> Items);

public sealed record ImportResult(int Added, int Updated, int Skipped, int NewProducts, int NewRegions);

public sealed record CsvImportRequest(string Csv);

/// <summary>Расчёты по ценам: изменение к предыдущему месяцу, итоги периода, индекс корзины.</summary>
public static class PriceMath
{
    public static decimal Percent(decimal from, decimal to) =>
        from == 0 ? 0 : Math.Round((to - from) / from * 100m, 2, MidpointRounding.AwayFromZero);

    public static List<PriceRow> Rows(IReadOnlyList<PriceRecord> records)
    {
        var rows = new List<PriceRow>(records.Count);
        for (var i = 0; i < records.Count; i++)
        {
            var row = records[i];
            // Изменение считается только к соседнему месяцу: при пропуске данных сравнивать некорректно.
            decimal? change = i > 0 && records[i - 1].PeriodKey == row.PeriodKey - 1
                ? Percent(records[i - 1].Price, row.Price)
                : null;
            rows.Add(new(row.Year, row.Month, row.Price, change, row.Source?.SourceName));
        }
        return rows;
    }

    public static PriceSummary? Summary(IReadOnlyList<PriceRecord> records)
    {
        if (records.Count == 0) return null;
        var first = records[0].Price;
        var last = records[^1].Price;
        return new(first, last, last - first, Percent(first, last),
            Math.Round(records.Average(r => r.Price), 2, MidpointRounding.AwayFromZero),
            records.Min(r => r.Price), records.Max(r => r.Price));
    }

    /// <summary>
    /// Индекс корзины: стоимость набора товаров в конце периода к стоимости в начале.
    /// Учитываются только товары, для которых есть цены на обе даты.
    /// </summary>
    public static (decimal? Start, decimal? End, decimal? Index) Basket(IEnumerable<BasketRow> rows)
    {
        var complete = rows.Where(r => r.Start is not null && r.End is not null).ToList();
        if (complete.Count == 0) return (null, null, null);
        var start = complete.Sum(r => r.Start!.Value);
        var end = complete.Sum(r => r.End!.Value);
        return (start, end, Percent(start, end));
    }
}

// ---------- Репозитории ----------

public interface IRepository<T> where T : class, IEntity
{
    Task<List<T>> ListAsync(CancellationToken token);
    Task<T?> FindAsync(int id, CancellationToken token);
    Task AddAsync(T entity, CancellationToken token);
    Task<bool> UpdateAsync(T entity, CancellationToken token);
    Task<bool> DeleteAsync(int id, CancellationToken token);
}

public interface IPriceRepository : IRepository<PriceRecord>
{
    Task<List<PriceRecord>> ForPeriodAsync(int productId, int regionId, int fromKey, int toKey, CancellationToken token);
    Task<List<PriceRecord>> AtMonthAsync(int regionId, int key, CancellationToken token);
    Task<List<PriceRecord>> ForRegionAsync(int regionId, int fromKey, int toKey, CancellationToken token);
}
