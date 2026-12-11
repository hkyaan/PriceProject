using Microsoft.EntityFrameworkCore;
using Prices.Domain;

namespace Prices.Infrastructure;

/// <summary>
/// Заполняет пустую базу реальными данными Росстата: средние потребительские цены на конец месяца
/// по 18 продуктам в 4 регионах за январь 2022 — декабрь 2025.
/// CSV собран скриптом tools/extract.py из файлов sred_potreb_cen_2022…2025.xlsx.
/// </summary>
public static class RosstatSeeder
{
    public const string SourcePage = "https://rosstat.gov.ru/statistics/price";

    private static readonly (string Name, string Type)[] Regions =
    [
        ("Москва", "Город федерального значения"),
        ("Санкт-Петербург", "Город федерального значения"),
        ("Республика Татарстан", "Республика"),
        ("Новосибирская область", "Область"),
    ];

    public static async Task SeedAsync(PricesDb db, CancellationToken token)
    {
        if (await db.Set<Product>().AnyAsync(token) || await db.Set<Region>().AnyAsync(token) ||
            await db.Set<DataSource>().AnyAsync(token))
            return;

        var rosstat = new DataSource
        {
            SourceName = "Росстат: средние потребительские цены",
            DocumentType = SourceType.CsvFile,
            Url = SourcePage,
            Description = "Средние потребительские цены на конец месяца по субъектам РФ, 2022–2025 " +
                          "(файлы sred_potreb_cen_ГГГГ.xlsx). Хлеб — «хлеб и булочные изделия из пшеничной муки», " +
                          "сыр — «сыры твёрдые, полутвёрдые и мягкие» (в 2022 г. — «сыры сычужные»)."
        };
        var uploads = new DataSource
        {
            SourceName = "Загрузка из CSV",
            DocumentType = SourceType.CsvFile,
            Description = "Источник для собственных файлов импорта."
        };
        db.AddRange(rosstat, uploads);
        db.AddRange(Regions.Select(r => new Region { Name = r.Name, Type = r.Type }));
        await db.SaveChangesAsync(token);

        // Товары с категориями и единицами создаёт импорт по данным CSV.
        await using var stream = typeof(RosstatSeeder).Assembly.GetManifestResourceStream("rosstat-prices.csv")
            ?? throw new InvalidOperationException("Не найден встроенный файл rosstat-prices.csv.");
        using var reader = new StreamReader(stream);
        await new CsvPriceImporter(db).ImportAsync(rosstat.Id, await reader.ReadToEndAsync(token), token);
    }
}
