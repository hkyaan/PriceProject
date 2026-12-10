using Microsoft.EntityFrameworkCore;
using Prices.Domain;

namespace Prices.Infrastructure;

/// <summary>
/// Заполняет пустую базу учебным набором: 4 региона, 14 товаров, цены с января 2022 по декабрь 2025.
/// Цены синтетические (тренд + сезонность + небольшой шум), это не официальная статистика.
/// </summary>
public static class DemoDataSeeder
{
    public const int FirstYear = 2022;
    public const int LastYear = 2025;

    private sealed record Item(string Name, string Category, string Unit, decimal BasePrice,
        double MonthlyGrowth, double Seasonality, int PeakMonth);

    private static readonly Item[] Items =
    [
        new("Хлеб пшеничный", "Хлеб и крупы", "кг", 70m, 0.007, 0.00, 1),
        new("Рис шлифованный", "Хлеб и крупы", "кг", 95m, 0.006, 0.00, 1),
        new("Крупа гречневая", "Хлеб и крупы", "кг", 110m, 0.004, 0.03, 3),
        new("Молоко питьевое", "Молочные продукты", "л", 72m, 0.006, 0.02, 12),
        new("Масло сливочное", "Молочные продукты", "кг", 760m, 0.011, 0.01, 12),
        new("Сыр твёрдый", "Молочные продукты", "кг", 650m, 0.008, 0.00, 1),
        new("Яйца куриные", "Мясо и яйца", "10 шт", 75m, 0.008, 0.07, 12),
        new("Говядина", "Мясо и яйца", "кг", 520m, 0.007, 0.01, 12),
        new("Куры (тушки)", "Мясо и яйца", "кг", 190m, 0.007, 0.03, 8),
        new("Картофель", "Овощи и фрукты", "кг", 38m, 0.006, 0.22, 6),
        new("Морковь", "Овощи и фрукты", "кг", 42m, 0.005, 0.20, 6),
        new("Яблоки", "Овощи и фрукты", "кг", 110m, 0.005, 0.10, 5),
        new("Сахар-песок", "Бакалея", "кг", 62m, 0.004, 0.03, 9),
        new("Масло подсолнечное", "Бакалея", "л", 145m, 0.003, 0.02, 4),
    ];

    private static readonly (string Name, string Type, decimal Factor)[] Regions =
    [
        ("Москва", "Город", 1.18m),
        ("Санкт-Петербург", "Город", 1.10m),
        ("Республика Татарстан", "Республика", 0.95m),
        ("Новосибирская область", "Область", 1.00m),
    ];

    public static async Task SeedAsync(PricesDb db, CancellationToken token)
    {
        if (await db.Set<Product>().AnyAsync(token) || await db.Set<Region>().AnyAsync(token) ||
            await db.Set<DataSource>().AnyAsync(token))
            return;

        var demo = new DataSource
        {
            SourceName = "Демонстрационный набор",
            DocumentType = SourceType.Manual,
            PublicationDate = new DateOnly(LastYear, 12, 31),
            Description = "Синтетические цены для учебного примера (не официальная статистика)."
        };
        var csv = new DataSource
        {
            SourceName = "Загрузка из CSV",
            DocumentType = SourceType.CsvFile,
            Description = "Источник для импорта файлов. Пример: samples/prices-2026.csv.",
            Url = "https://rosstat.gov.ru/statistics/price"
        };
        var products = Items.Select(i => new Product { Name = i.Name, Category = i.Category, Unit = i.Unit }).ToArray();
        var regions = Regions.Select(r => new Region { Name = r.Name, Type = r.Type }).ToArray();
        db.AddRange(demo, csv);
        db.AddRange(products);
        db.AddRange(regions);
        await db.SaveChangesAsync(token);

        for (var p = 0; p < Items.Length; p++)
        for (var r = 0; r < Regions.Length; r++)
        for (var year = FirstYear; year <= LastYear; year++)
        for (var month = 1; month <= 12; month++)
        {
            var item = Items[p];
            var step = (year - FirstYear) * 12 + month - 1;
            var trend = Math.Pow(1 + item.MonthlyGrowth, step);
            var season = 1 + item.Seasonality * Math.Cos(2 * Math.PI * (month - item.PeakMonth) / 12);
            var price = item.BasePrice * Regions[r].Factor * (decimal)(trend * season * (1 + Noise(p, r, step)));
            db.Add(new PriceRecord
            {
                ProductId = products[p].Id, RegionId = regions[r].Id, DataSourceId = demo.Id,
                Year = year, Month = month, Price = Math.Round(price, 2, MidpointRounding.AwayFromZero)
            });
        }
        await db.SaveChangesAsync(token);
    }

    /// <summary>Детерминированный шум ±1,5 %: при каждом запуске получаются одни и те же цены.</summary>
    private static double Noise(int product, int region, int step)
    {
        var hash = (uint)(product * 7919 + region * 104729 + step * 1299709);
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        hash ^= hash >> 15;
        return (hash % 3001 / 1000.0 - 1.5) / 100.0;
    }
}
